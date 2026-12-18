using System;
using System.Collections.Generic;
using Coachbots.Punch;

namespace Coachbots.PunchWire
{
    public enum WirePart { Head, Neck, Torso, Trunks, UpperArmL, ForearmL, GloveL, UpperArmR, ForearmR, GloveR, ThighL, ShinL, FootL, ThighR, ShinR, FootR }
    public enum WireRegion { None, CheekL, CheekR, EyeL, EyeR, RibsL, RibsR }
    public enum DrawKind { Polygon, Line, Circle }
    public enum CameraMode { Behind, Side, Overhead }

    /// <summary>One thing to draw, in screen coordinates. Polygons are filled (when Fill.A &gt; 0) then outlined.</summary>
    public struct DrawItem
    {
        public DrawKind Kind;
        /// <summary>Into <see cref="DrawList.Points"/>: a polygon's corners, a line's two ends, or a circle's centre.</summary>
        public int Start, Count;
        public float Radius, Width, Depth;
        public Rgba Fill, Stroke;
        /// <summary>Drawn without the glow halo (the crowd: hundreds of them, the halo would cost more than it shows).</summary>
        public bool NoGlow;
    }

    /// <summary>A line of text in the scene (a spectator's sign): centre, cap height, colour, depth.</summary>
    public struct DrawLabel
    {
        public P2 At;
        public float Height, Depth;
        public string Text;
        public Rgba Colour;
    }

    /// <summary>What a frame draws, in order: crowd, ring, opponent (back to front), the player's ghost.</summary>
    public sealed class DrawList
    {
        public readonly List<P2> Points = new List<P2>(8192);
        public readonly List<DrawItem> Items = new List<DrawItem>(2048);
        /// <summary>Text to draw over the frame (the crowd's signs), with the depth it sits at.</summary>
        public readonly List<DrawLabel> Labels = new List<DrawLabel>(16);
        public void Clear() { Points.Clear(); Items.Clear(); Labels.Clear(); }
    }

    /// <summary>The colours a frame uses (the view passes its palette in; this side has no engine colours).</summary>
    public sealed class WireStyle
    {
        public Rgba Background = new Rgba(0.020f, 0.027f, 0.059f);
        public Rgba Floor = new Rgba(0.10f, 0.15f, 0.30f);
        public Rgba Ropes = new Rgba(0.40f, 0.50f, 0.78f);
        public Rgba Crowd = new Rgba(0.22f, 0.29f, 0.48f);
        public Rgba[] Fighters = { new Rgba(0.243f, 0.949f, 1f), new Rgba(1f, 0.310f, 0.847f) };
        public Rgba Tell = new Rgba(1f, 0.706f, 0.243f);
        public Rgba Hurt = new Rgba(1f, 0.231f, 0.306f);
        public Rgba Swelling = new Rgba(0.75f, 0.30f, 1f);
        public Rgba Flash = new Rgba(0.95f, 0.97f, 1f);
        /// <summary>The referee (phase 10): a pale grey, out of both fighters' colours.</summary>
        public Rgba Referee = new Rgba(0.78f, 0.80f, 0.86f);
    }

    /// <summary>
    /// Builds each frame of the Punch! view: the ring and crowd as lines, the opponent as a low-poly model with hidden
    /// lines removed (faces back to front, each filled before it's outlined), and the player's own fighter as a faint
    /// see-through wireframe in the foreground. Engine-free, so the checks can render whole fights.
    /// </summary>
    public sealed class WireScene
    {
        public readonly WireCamera Camera = new WireCamera();
        public CameraMode Mode = CameraMode.Behind;
        public WireStyle Style = new WireStyle();
        /// <summary>The fighter the player coaches (the camera sits behind it, and it's drawn as a ghost).</summary>
        public int Player;
        /// <summary>0-1: how loud the crowd is (bounces the heads).</summary>
        public float Excitement;
        /// <summary>Phase 12: a cut to the stands, seconds left (0: none), and where round the arena to look (radians, as <see cref="WireCrowd.Angle"/>).</summary>
        public float CrowdShot, CrowdShotAngle;
        /// <summary>Between rounds: the camera leans in through the ropes at the player's fighter on its stool (you're the coach).</summary>
        public bool Corner;
        /// <summary>Who the crowd roots for and how they feel (null: an anonymous grey crowd).</summary>
        public WireCrowd People;
        /// <summary>The opponent's screen bounds this frame (signs' text is kept off it).</summary>
        public P2 OpponentMin, OpponentMax;

        /// <summary>Where the opponent's head and the player's head landed on screen this frame (for the HUD and checks).</summary>
        public P2 OpponentHead, PlayerHead;
        public float OpponentHeadDepth, OpponentHeight;
        public bool OpponentHeadVisible;

        private readonly List<V3> _verts = new List<V3>(4096);
        private readonly List<Face> _faces = new List<Face>(512);
        private readonly List<(float depth, int face)> _order = new List<(float, int)>(512);
        private bool _cameraStarted;
        private float _time;

        private struct Face
        {
            public int Start, Count;
            public WirePart Part;
            public WireRegion Region;
            public V3 Normal, Centre;
            /// <summary>The ref's kit (phase 10): 0 the fighter's colour, 1 white, 2 black.</summary>
            public byte Shade;
        }

        /// <summary>While building the ref: the shade new faces get, and whether a prism's sides alternate white and black (the striped shirt).</summary>
        private byte _shade;
        private bool _stripes;

        // ============================================================ frame

        private PunchFighter _refBody;

        /// <param name="referee">The ref's figure (phase 10), or null for none.</param>
        public void Build(PunchMatch m, WireRig[] rigs, float dt, DrawList list, WireRig referee = null)
        {
            _time += dt;
            list.Clear();
            WireRig me = rigs[Player], them = rigs[1 - Player];
            // Last frame's shake comes off before the camera is placed, so it never builds up.
            Camera.Position = Camera.Position - _shakePos; Camera.Target = Camera.Target - _shakeTarget;
            _shakePos = V3.Zero; _shakeTarget = V3.Zero;
            if (Corner && me.Seat.HasValue) PlaceCornerCamera(me, dt);
            else PlaceCamera(me, them, m.Config.RingSize, dt);
            Jolt();

            Crowd(m.Config.RingSize, list);
            Ring(m.Config.RingSize, list);
            foreach (WireRig r in rigs) if (r.Seat.HasValue) Stool(r.Seat.Value, r.SeatFacing, list);

            // The ref: behind the opponent drawn first, in front of him drawn after (painter's order).
            if (referee != null && _refBody == null) _refBody = new PunchFighter(0, "REF", m.Config, null);
            bool refFirst = referee != null && Camera.ToCamera(referee.Position).Z > Camera.ToCamera(them.Position).Z;
            if (refFirst) { BuildModel(referee); EmitSolid(referee, _refBody, Style.Referee, list); }

            // The opponent: solid, hidden lines removed.
            BuildModel(them);
            int firstPoint = list.Points.Count;
            EmitSolid(them, m.Fighters[them.Index], Style.Fighters[them.Index], list);
            OpponentMin = new P2(float.MaxValue, float.MaxValue); OpponentMax = new P2(float.MinValue, float.MinValue);
            for (int k = firstPoint; k < list.Points.Count; k++)
            {
                P2 q = list.Points[k];
                OpponentMin = new P2(MathF.Min(OpponentMin.X, q.X), MathF.Min(OpponentMin.Y, q.Y));
                OpponentMax = new P2(MathF.Max(OpponentMax.X, q.X), MathF.Max(OpponentMax.Y, q.Y));
            }
            Head(them, out OpponentHead, out OpponentHeadDepth, out OpponentHeadVisible);
            Stars(them, list);
            if (referee != null && !refFirst)
            {
                // In the lens's way (nearer than our own fighter): faint, like our ghost, so he never hides the fight.
                BuildModel(referee);
                bool inTheWay = Camera.ToCamera(referee.Position).Z < Camera.ToCamera(me.Position).Z + 40f;
                if (inTheWay) EmitGhost(referee, _refBody, Style.Referee, list, true); else EmitSolid(referee, _refBody, Style.Referee, list);
            }
            OpponentHeight = Camera.ScreenSize(190f, MathF.Max(1f, OpponentHeadDepth));

            // The player: a ghost in front (solid when the camera isn't behind it).
            BuildModel(me);
            if (Mode == CameraMode.Behind && !Corner) EmitGhost(me, m.Fighters[me.Index], Style.Fighters[me.Index], list, false, m.IsOver ? 0.6f : 0f); // it's over: let him be seen
            else EmitSolid(me, m.Fighters[me.Index], Style.Fighters[me.Index], list);
            Head(me, out PlayerHead, out _, out _);
            Stars(me, list);
            Bursts(dt, list);
        }

        private void Head(WireRig r, out P2 screen, out float depth, out bool visible) =>
            visible = Camera.Project(r.World[(int)Joint.Head], out screen, out depth);

        // ============================================================ camera

        private void PlaceCamera(WireRig me, WireRig them, float ring, float dt)
        {
            V3 d = new V3(them.Position.X - me.Position.X, 0f, them.Position.Z - me.Position.Z).Normalized;
            V3 right = new V3(d.Z, 0f, -d.X);
            V3 pos, target;
            float fov;
            if (CrowdShot > 0f)
            {
                // From the middle of the ring, up high, at a block of seats a few rows back.
                int seat = Math.Clamp((int)(CrowdShotAngle / (MathF.PI * 0.5f)), 0, WireCrowd.Sides - 1) * WireCrowd.Rows * WireCrowd.PerRow
                    + 2 * WireCrowd.PerRow + Math.Clamp((int)(CrowdShotAngle / (MathF.PI * 0.5f) % 1f * WireCrowd.PerRow), 0, WireCrowd.PerRow - 1);
                V3 at = Seat(seat, ring, out _, out _);
                V3 c = new V3(ring * 0.5f, 0f, ring * 0.5f);
                V3 toward = new V3(at.X - c.X, 0f, at.Z - c.Z).Normalized;
                pos = c - toward * 60f + V3.Up * 230f;
                target = at + V3.Up * 40f;
                fov = 58f;
                Camera.Position = pos; Camera.Target = target; Camera.FovDegrees = fov; // a cut, not a pan
                CrowdShot -= RealDt > 0f ? RealDt : dt; // real seconds: slow motion doesn't stretch it
                _cameraStarted = CrowdShot > 0f;        // and back to the fight with a cut, too
                return;
            }
            switch (Mode)
            {
                case CameraMode.Side:
                {
                    V3 mid = V3.Lerp(me.Position, them.Position, 0.5f);
                    pos = mid + right * 430f + V3.Up * 180f;
                    // From whichever side stays over the ring.
                    if (!InRing(pos, ring)) pos = mid - right * 430f + V3.Up * 180f;
                    target = mid + V3.Up * 115f;
                    fov = 44f;
                    break;
                }
                case CameraMode.Overhead:
                {
                    V3 c = new V3(ring * 0.5f, 0f, ring * 0.5f);
                    pos = c + new V3(0f, 900f, -330f);
                    target = c;
                    fov = 50f;
                    break;
                }
                default:
                    // Behind and a little to the right of the player's fighter, above its head, looking at the opponent.
                    // With its back to the ropes that spot is out in the seats: swing round the fighter, a step at a time
                    // either way, to the first spot still over the ring (the view turns to the side rather than
                    // looking through the crowd), and as a last resort pull in to the ring's edge.
                    // Having gone one way it keeps to that side, so it doesn't jump across him and back along the ropes.
                    V3 Round(int step)
                    {
                        float a = step * 0.26f, ca = MathF.Cos(a), sa = MathF.Sin(a);
                        V3 dd = new V3(d.X * ca - d.Z * sa, 0f, d.X * sa + d.Z * ca), rr = new V3(dd.Z, 0f, -dd.X);
                        return me.Position - dd * 170f + rr * 128f + V3.Up * 320f; // further round since the fighters are drawn closer together
                    }
                    int way = _round >= 0 ? 1 : -1, found = InRing(Round(0), ring) ? 0 : 99;
                    for (int step = 1; step <= 6 && found == 99; step++) if (InRing(Round(way * step), ring)) found = way * step;
                    for (int step = 1; step <= 6 && found == 99; step++) if (InRing(Round(-way * step), ring)) found = -way * step;
                    if (found != 99 && found != 0) _round = found;
                    pos = Round(found == 99 ? 0 : found);
                    if (!InRing(pos, ring)) pos = new V3(Math.Clamp(pos.X, -CameraMargin, ring + CameraMargin), pos.Y, Math.Clamp(pos.Z, -CameraMargin, ring + CameraMargin));
                    target = V3.Lerp(me.Position, them.Position, 0.9f) + V3.Up * 138f;
                    fov = 52f;
                    break;
            }
            if (!_cameraStarted) { Camera.Position = pos; Camera.Target = target; _cameraStarted = true; }
            else
            {
                float k = 1f - MathF.Exp(-dt * 6f);
                Camera.Position = V3.Lerp(Camera.Position, pos, k);
                Camera.Target = V3.Lerp(Camera.Target, target, k);
            }
            Camera.FovDegrees = fov;
            Camera.Update();
        }

        /// <summary>
        /// The corner: in front of the fighter on its stool and a little to one side, at a coach's eye height, looking at
        /// its face, so the talk happens face to face with its own corner post and the crowd behind it.
        /// </summary>
        private void PlaceCornerCamera(WireRig me, float dt)
        {
            V3 seat = me.Seat.Value, f = me.SeatFacing;
            V3 right = new V3(f.Z, 0f, -f.X);
            V3 pos = seat + f * 285f + right * 70f + V3.Up * 150f;
            V3 target = seat + V3.Up * 74f + right * 10f;
            float k = _cameraStarted ? 1f - MathF.Exp(-dt * 2.5f) : 1f;
            _cameraStarted = true;
            Camera.Position = V3.Lerp(Camera.Position, pos, k);
            Camera.Target = V3.Lerp(Camera.Target, target, k);
            Camera.FovDegrees = 46f;
            Camera.Update();
        }

        /// <summary>A corner stool: a square seat on four splayed legs, under where the fighter sits.</summary>
        private void Stool(V3 seat, V3 facing, DrawList list)
        {
            V3 r = new V3(facing.Z, 0f, -facing.X), b = seat - facing * 4f;
            const float h = WirePoses.StoolHeight, top = 15f, foot = 19f;
            var c = new V3[4];
            var g = new V3[4];
            for (int i = 0; i < 4; i++)
            {
                float sx = i == 0 || i == 3 ? -1f : 1f, sz = i < 2 ? -1f : 1f;
                c[i] = b + r * (sx * top) + facing * (sz * top) + V3.Up * h;
                g[i] = b + r * (sx * foot) + facing * (sz * foot);
            }
            Rgba col = Style.Ropes.Scaled(0.8f);
            for (int i = 0; i < 4; i++)
            {
                Line(c[i], c[(i + 1) % 4], col, 1.8f, list);
                Line(c[i], g[i], col, 1.6f, list);
                Line(c[i] - V3.Up * 22f + (g[i] - c[i]) * 0.55f, c[(i + 1) % 4] - V3.Up * 22f + (g[(i + 1) % 4] - c[(i + 1) % 4]) * 0.55f, col, 1.1f, list);
            }
        }

        /// <summary>Which way round the fighter the camera last had to go at the ropes (its sign is the side).</summary>
        private int _round = 1;

        /// <summary>How far past the ropes the camera may go: over the apron, short of the first row.</summary>
        private const float CameraMargin = 70f;

        private static bool InRing(V3 p, float ring) =>
            p.X >= -CameraMargin && p.X <= ring + CameraMargin && p.Z >= -CameraMargin && p.Z <= ring + CameraMargin;

        // ============================================================ ring and crowd

        private void Ring(float s, DrawList list)
        {
            // Canvas: a grid, then the ring's edge.
            for (float x = 0f; x <= s + 0.1f; x += s / 8f)
            {
                Line(new V3(x, 0f, 0f), new V3(x, 0f, s), Style.Floor, 1.2f, list);
                Line(new V3(0f, 0f, x), new V3(s, 0f, x), Style.Floor, 1.2f, list);
            }
            V3[] post = { new V3(0f, 0f, 0f), new V3(s, 0f, 0f), new V3(s, 0f, s), new V3(0f, 0f, s) };
            const float apron = 40f;
            V3[] edge = { new V3(-apron, 0f, -apron), new V3(s + apron, 0f, -apron), new V3(s + apron, 0f, s + apron), new V3(-apron, 0f, s + apron) };
            for (int i = 0; i < 4; i++)
            {
                Line(edge[i], edge[(i + 1) % 4], Style.Ropes.Scaled(0.5f), 1.6f, list);
                Line(post[i], post[i] + V3.Up * 150f, Style.Ropes, 3f, list);
                foreach (float h in new[] { 55f, 90f, 125f })
                    Line(post[i] + V3.Up * h, post[(i + 1) % 4] + V3.Up * h, Style.Ropes, 2.2f, list);
            }
        }

        // ------------------------------------------------------------ the crowd: low-poly meeples

        /// <summary>A meeple's outline, right half from the top of the head down to the crotch, arms down and arms up.</summary>
        private static readonly float[] MeepleDown = { 6, 57, 7.5f, 50, 5, 46, 15, 43, 17, 35, 9, 32, 10, 14, 12, 0, 4, 0 };
        private static readonly float[] MeepleUp = { 6, 57, 7.5f, 50, 5, 47, 9, 63, 14.5f, 61, 10, 38, 10, 14, 12, 0, 4, 0 };
        private const int MeepleHalf = 9, MeeplePoints = MeepleHalf * 2 + 2;
        private const float MeepleDepth = 4.5f;
        /// <summary>A booing crowd's colour (phase 12).</summary>
        private static readonly Rgba AngryRed = new Rgba(1f, 0.18f, 0.12f, 1f);

        private readonly List<(float depth, int index)> _crowdOrder = new List<(float, int)>(WireCrowd.Count);
        private readonly V3[] _front = new V3[MeeplePoints], _back = new V3[MeeplePoints];
        private readonly V3[] _quad = new V3[4];

        /// <summary>Where spectator <paramref name="i"/> stands, the way it faces (towards the ring) and its row's rise.</summary>
        private static V3 Seat(int i, float s, out V3 facing, out float rise)
        {
            int side = i / (WireCrowd.Rows * WireCrowd.PerRow), row = i / WireCrowd.PerRow % WireCrowd.Rows, k = i % WireCrowd.PerRow;
            float away = 110f + row * 60f;
            rise = row * 34f;
            float along = -90f + (s + 180f) * (k + 0.5f * (row & 1)) / WireCrowd.PerRow;
            switch (side)
            {
                case 0: facing = new V3(0f, 0f, 1f); return new V3(along, rise, -away);
                case 1: facing = new V3(-1f, 0f, 0f); return new V3(s + away, rise, along);
                case 2: facing = new V3(0f, 0f, -1f); return new V3(s - along, rise, s + away);
                default: facing = new V3(1f, 0f, 0f); return new V3(-away, rise, s - along);
            }
        }

        private void Crowd(float s, DrawList list)
        {
            // Far to near, so nearer meeples hide the ones behind them.
            _crowdOrder.Clear();
            for (int i = 0; i < WireCrowd.Count; i++)
            {
                V3 at = Seat(i, s, out _, out _);
                float depth = Camera.ToCamera(at + V3.Up * 40f).Z;
                if (depth > 2600f || depth < 380f) continue; // none right on the lens
                _crowdOrder.Add((depth, i));
            }
            _crowdOrder.Sort((a, b) => b.depth.CompareTo(a.depth));
            foreach ((float depth, int i) in _crowdOrder) Meeple(i, s, depth, list);
        }

        private void Meeple(int i, float s, float depth, DrawList list)
        {
            V3 at = Seat(i, s, out V3 n, out _);
            V3 across = new V3(n.Z, 0f, -n.X);
            Spectator who = People != null ? People.People[i] : default;
            if (People == null) who.Side = -1;
            float mood = who.Mood, phase = (i * 7 + (i / WireCrowd.PerRow) * 17) * 0.37f;
            bool sign = who.Sign != null;

            // On its feet and bouncing when its fighter is doing well (or anyone's excited); slumped when it isn't.
            float up = MathF.Max(0f, mood);
            float bounce = MathF.Abs(MathF.Sin(_time * (5.5f + i % 3) + phase));
            float jump = bounce * (Excitement * 6f + up * 16f);
            float arms = sign ? 1f : Math.Clamp((up - 0.25f) * 2f, 0f, 1f) * (0.6f + 0.4f * bounce);
            float slump = MathF.Max(0f, -mood);
            float tall = 1.05f * (1f - 0.14f * slump);
            float lean = slump * 10f;
            float sway = MathF.Sin(_time * 1.3f + phase) * 1.5f * (1f + Excitement);
            // Phase 12: booing (fists up and shaking, stamping), bored (arms folded, sat back), the slow handclap, the wave.
            float angry = who.Angry;
            if (angry > 0.05f)
            {
                float shake = MathF.Sin(_time * 19f + phase * 3f);
                arms = MathF.Max(arms, angry * (0.75f + 0.2f * shake));
                jump = MathF.Max(jump * (1f - angry), angry * MathF.Abs(MathF.Sin(_time * 7f + phase)) * 5f);
                sway += shake * 2.5f * angry;
                slump *= 1f - angry; tall = MathF.Max(tall, 1.05f * (1f - 0.14f * slump)); lean = -3f * angry;
            }
            else if (who.Clapping)
            {
                float clap = MathF.Abs(MathF.Sin(_time * MathF.PI * 0.8f)); // slow, together: the whole house on one beat
                arms = 0.35f + 0.25f * clap;
                jump = 0f; sway = 0f;
            }
            else if (who.Bored)
            {
                arms = 0f; jump = 0f; sway *= 0.3f; lean = -6f; tall = 1.0f;
            }
            if (who.Wave > 0.02f)
            {
                jump = MathF.Max(jump, who.Wave * 26f);
                arms = MathF.Max(arms, who.Wave);
            }

            // Its colour: the fighter it's rooting for (neutrals stay grey), faded with distance.
            float fade = Math.Clamp(0.95f - depth / 2400f, 0.3f, 0.75f) * (0.75f + 0.25f * ((i * 7) % 5) / 4f);
            Rgba colour = who.Side >= 0 ? Rgba.Lerp(Style.Crowd, Style.Fighters[who.Side], who.Tint * (0.55f + 0.45f * MathF.Abs(mood))) : Style.Crowd;
            if (angry > 0.05f) colour = Rgba.Lerp(colour, AngryRed, angry * 0.75f);
            colour = colour.Scaled(fade * (0.8f + 0.35f * MathF.Max(up, angry)));

            for (int k = 0; k < MeeplePoints; k++)
            {
                float x, y;
                if (k == 0) { x = 0f; y = 60f; }
                else if (k == MeepleHalf + 1) { x = 0f; y = 9f; }
                else
                {
                    int h = k <= MeepleHalf ? k - 1 : MeeplePoints - 1 - k;   // the same point on either half
                    x = Lerp(MeepleDown[h * 2], MeepleUp[h * 2], arms) * (k <= MeepleHalf ? 1f : -1f);
                    y = Lerp(MeepleDown[h * 2 + 1], MeepleUp[h * 2 + 1], arms);
                }
                V3 p = at + across * (x * 1.05f + sway * y / 60f) + V3.Up * (y * tall + jump) + n * (lean * y / 60f);
                _front[k] = p + n * MeepleDepth;
                _back[k] = p - n * MeepleDepth;
            }

            Rgba fill = Style.Background;
            V3 centre = at + V3.Up * 32f;
            // Near ones are solid: the sides that face the camera, then the face. Far ones are just the face.
            if (depth < 720f)
                for (int k = 0; k < MeeplePoints; k++)
                {
                    int k2 = (k + 1) % MeeplePoints;
                    _quad[0] = _front[k]; _quad[1] = _front[k2]; _quad[2] = _back[k2]; _quad[3] = _back[k];
                    V3 qc = (_quad[0] + _quad[2]) * 0.5f;
                    V3 normal = V3.Cross(_quad[1] - _quad[0], _quad[3] - _quad[0]);
                    if (V3.Dot(normal, qc - centre) < 0f) normal = -normal;
                    if (V3.Dot(normal, Camera.Position - qc) <= 0f) continue;
                    Poly(_quad, 4, fill, colour.Scaled(0.6f), 1f, depth, list);
                }
            V3[] face = V3.Dot(n, Camera.Position - at) > 0f ? _front : _back;
            Poly(face, MeeplePoints, fill, colour, depth < 720f ? 1.4f : 1.1f, depth, list);

            if (sign)
            {
                // The sign, held up over its head, and the words on it.
                V3 c = at + V3.Up * (63f * tall + jump + 18f) + n * (MeepleDepth + 2f);
                float half = 9f + who.Sign.Length * 4.1f; // sized to the words
                _quad[0] = c - across * half + V3.Up * 13f; _quad[1] = c + across * half + V3.Up * 13f;
                _quad[2] = c + across * half - V3.Up * 13f; _quad[3] = c - across * half - V3.Up * 13f;
                Rgba team = who.Side >= 0 ? Style.Fighters[who.Side] : Style.Flash;
                Poly(_quad, 4, Style.Background.Scaled(1.6f), team, 1.6f, depth, list);
                if (Camera.Project(c, out P2 sc, out float sd))
                    list.Labels.Add(new DrawLabel { At = sc, Height = Camera.ScreenSize(11f, sd), Depth = sd, Text = who.Sign, Colour = team });
            }
        }

        private void Poly(V3[] pts, int count, Rgba fill, Rgba stroke, float width, float depth, DrawList list)
        {
            int start = list.Points.Count;
            for (int k = 0; k < count; k++)
            {
                if (!Camera.Project(pts[k], out P2 p, out _)) { list.Points.RemoveRange(start, list.Points.Count - start); return; }
                list.Points.Add(p);
            }
            list.Items.Add(new DrawItem { Kind = DrawKind.Polygon, Start = start, Count = count, Fill = fill, Stroke = stroke, Width = width, Depth = depth, NoGlow = true });
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        // ============================================================ the model

        private void BuildModel(WireRig r)
        {
            _verts.Clear(); _faces.Clear();
            if (r.IsRef) { BuildRef(r); return; }
            V3[] j = r.World;
            V3 right = r.Right, fwd = r.Forward;

            V3 pelvis = j[(int)Joint.Pelvis], chest = j[(int)Joint.Chest];
            V3 spine = (chest - pelvis).Normalized;
            Prism(pelvis - spine * 18f, pelvis + spine * 2f, 20f, 14f, 19f, 13f, 8, right, WirePart.Trunks, false);
            Prism(pelvis + spine * 2f, chest + spine * 10f, 19f, 13f, 33f, 17f, 8, right, WirePart.Torso, true);
            Prism(j[(int)Joint.Neck], j[(int)Joint.Neck] + spine * 10f, 8f, 8f, 7f, 7f, 6, right, WirePart.Neck, false);
            HeadModel(j[(int)Joint.Head], right, fwd);

            Limb(j[(int)Joint.ShoulderL], j[(int)Joint.ElbowL], 10f, 7.5f, WirePart.UpperArmL, right);
            Limb(j[(int)Joint.ElbowL], j[(int)Joint.GloveL], 7.5f, 6.5f, WirePart.ForearmL, right);
            Glove(j[(int)Joint.ElbowL], j[(int)Joint.GloveL], WirePart.GloveL, right);
            Limb(j[(int)Joint.ShoulderR], j[(int)Joint.ElbowR], 10f, 7.5f, WirePart.UpperArmR, right);
            Limb(j[(int)Joint.ElbowR], j[(int)Joint.GloveR], 7.5f, 6.5f, WirePart.ForearmR, right);
            Glove(j[(int)Joint.ElbowR], j[(int)Joint.GloveR], WirePart.GloveR, right);

            Limb(j[(int)Joint.HipL], j[(int)Joint.KneeL], 12f, 9f, WirePart.ThighL, right);
            Limb(j[(int)Joint.KneeL], j[(int)Joint.FootL], 7.5f, 5.5f, WirePart.ShinL, right);
            Limb(j[(int)Joint.FootL], j[(int)Joint.FootL] + fwd * 17f, 5f, 4.5f, WirePart.FootL, right);
            Limb(j[(int)Joint.HipR], j[(int)Joint.KneeR], 12f, 9f, WirePart.ThighR, right);
            Limb(j[(int)Joint.KneeR], j[(int)Joint.FootR], 7.5f, 5.5f, WirePart.ShinR, right);
            Limb(j[(int)Joint.FootR], j[(int)Joint.FootR] + fwd * 17f, 5f, 4.5f, WirePart.FootR, right);
        }

        /// <summary>The referee: striped shirt, black trousers and shoes, bare hands, no gloves.</summary>
        private void BuildRef(WireRig r)
        {
            V3[] j = r.World;
            V3 right = r.Right, fwd = r.Forward;
            V3 pelvis = j[(int)Joint.Pelvis], chest = j[(int)Joint.Chest];
            V3 spine = (chest - pelvis).Normalized;

            _shade = 2;
            Prism(pelvis - spine * 18f, pelvis + spine * 2f, 19f, 13f, 18f, 12f, 8, right, WirePart.Trunks, false);
            _stripes = true;
            Prism(pelvis + spine * 2f, chest + spine * 10f, 18f, 12f, 30f, 16f, 16, right, WirePart.Torso, false);
            Prism(j[(int)Joint.ShoulderL] - spine * 2f, j[(int)Joint.ShoulderL] + (j[(int)Joint.ElbowL] - j[(int)Joint.ShoulderL]) * 0.45f, 10f, 10f, 9f, 9f, 8, right, WirePart.UpperArmL, false);
            Prism(j[(int)Joint.ShoulderR] - spine * 2f, j[(int)Joint.ShoulderR] + (j[(int)Joint.ElbowR] - j[(int)Joint.ShoulderR]) * 0.45f, 10f, 10f, 9f, 9f, 8, right, WirePart.UpperArmR, false);
            _stripes = false;
            _shade = 0;
            Prism(j[(int)Joint.Neck], j[(int)Joint.Neck] + spine * 10f, 7f, 7f, 6f, 6f, 6, right, WirePart.Neck, false);
            HeadModel(j[(int)Joint.Head], right, fwd);
            Limb(j[(int)Joint.ShoulderL], j[(int)Joint.ElbowL], 7f, 6f, WirePart.UpperArmL, right);
            Limb(j[(int)Joint.ElbowL], j[(int)Joint.GloveL], 6f, 5f, WirePart.ForearmL, right);
            Limb(j[(int)Joint.GloveL], j[(int)Joint.GloveL] + (j[(int)Joint.GloveL] - j[(int)Joint.ElbowL]).Normalized * 9f, 5f, 4f, WirePart.ForearmL, right);
            Limb(j[(int)Joint.ShoulderR], j[(int)Joint.ElbowR], 7f, 6f, WirePart.UpperArmR, right);
            Limb(j[(int)Joint.ElbowR], j[(int)Joint.GloveR], 6f, 5f, WirePart.ForearmR, right);
            Limb(j[(int)Joint.GloveR], j[(int)Joint.GloveR] + (j[(int)Joint.GloveR] - j[(int)Joint.ElbowR]).Normalized * 9f, 5f, 4f, WirePart.ForearmR, right);

            _shade = 2;
            Limb(j[(int)Joint.HipL], j[(int)Joint.KneeL], 11f, 9f, WirePart.ThighL, right);
            Limb(j[(int)Joint.KneeL], j[(int)Joint.FootL], 8.5f, 7.5f, WirePart.ShinL, right);
            Limb(j[(int)Joint.FootL], j[(int)Joint.FootL] + fwd * 17f, 5f, 4.5f, WirePart.FootL, right);
            Limb(j[(int)Joint.HipR], j[(int)Joint.KneeR], 11f, 9f, WirePart.ThighR, right);
            Limb(j[(int)Joint.KneeR], j[(int)Joint.FootR], 8.5f, 7.5f, WirePart.ShinR, right);
            Limb(j[(int)Joint.FootR], j[(int)Joint.FootR] + fwd * 17f, 5f, 4.5f, WirePart.FootR, right);
            _shade = 0;
        }

        private void Limb(V3 a, V3 b, float ra, float rb, WirePart part, V3 right) => Prism(a, b, ra, ra, rb, rb, 6, right, part, false);

        private void Glove(V3 elbow, V3 wrist, WirePart part, V3 right)
        {
            V3 dir = (wrist - elbow).Normalized;
            Prism(wrist - dir * 3f, wrist + dir * 17f, 12f, 12f, 11f, 11f, 8, right, part, false);
        }

        /// <summary>A tapered prism from a to b with elliptical ends (radii along <paramref name="right"/> and across it).</summary>
        private void Prism(V3 a, V3 b, float raU, float raV, float rbU, float rbV, int sides, V3 right, WirePart part, bool ribs)
        {
            V3 axis = (b - a).Normalized;
            V3 u = right - axis * V3.Dot(right, axis);
            if (u.Length < 0.2f) u = V3.Cross(axis, V3.Up);
            u = u.Normalized;
            V3 v = V3.Cross(axis, u).Normalized;
            int baseA = _verts.Count;
            for (int i = 0; i < sides; i++)
            {
                float t = (i + 0.5f) * MathF.PI * 2f / sides, c = MathF.Cos(t), s = MathF.Sin(t);
                _verts.Add(a + u * (c * raU) + v * (s * raV));
            }
            int baseB = _verts.Count;
            for (int i = 0; i < sides; i++)
            {
                float t = (i + 0.5f) * MathF.PI * 2f / sides, c = MathF.Cos(t), s = MathF.Sin(t);
                _verts.Add(b + u * (c * rbU) + v * (s * rbV));
            }
            V3 mid = (a + b) * 0.5f;
            for (int i = 0; i < sides; i++)
            {
                int n = (i + 1) % sides;
                int start = _verts.Count;
                _verts.Add(_verts[baseA + i]); _verts.Add(_verts[baseA + n]); _verts.Add(_verts[baseB + n]); _verts.Add(_verts[baseB + i]);
                V3 centre = (_verts[start] + _verts[start + 1] + _verts[start + 2] + _verts[start + 3]) * 0.25f;
                V3 normal = centre - (mid + axis * V3.Dot(centre - mid, axis));
                WireRegion region = WireRegion.None;
                if (ribs)
                {
                    float side = V3.Dot(normal.Normalized, right);
                    if (side > 0.55f) region = WireRegion.RibsR; else if (side < -0.55f) region = WireRegion.RibsL;
                }
                byte shade = _stripes ? (byte)(i % 2 == 0 ? 1 : 2) : _shade;
                _faces.Add(new Face { Start = start, Count = 4, Part = part, Region = region, Normal = normal.Normalized, Centre = centre, Shade = shade });
            }
            AddCap(baseA, sides, -axis, part);
            AddCap(baseB, sides, axis, part);
        }

        private void AddCap(int ringStart, int sides, V3 normal, WirePart part)
        {
            int start = _verts.Count;
            V3 c = V3.Zero;
            for (int i = 0; i < sides; i++) { V3 p = _verts[ringStart + i]; _verts.Add(p); c = c + p; }
            _faces.Add(new Face { Start = start, Count = sides, Part = part, Normal = normal, Centre = c * (1f / sides), Shade = _stripes ? (byte)1 : _shade });
        }

        /// <summary>A faceted head: jaw, cheek, brow and crown rings of eight, a chin point and a top point.</summary>
        private void HeadModel(V3 centre, V3 right, V3 fwd)
        {
            (float y, float rx, float rz, float dz)[] rings = { (-12f, 8f, 9f, 2f), (-2f, 11f, 12f, 1f), (8f, 11f, 12f, 0f), (15f, 7.5f, 8.5f, -1f) };
            const int n = 8;
            int first = _verts.Count;
            foreach (var (y, rx, rz, dz) in rings)
                for (int k = 0; k < n; k++)
                {
                    float t = (k + 0.5f) * MathF.PI * 2f / n;   // 0 = straight ahead
                    _verts.Add(centre + right * (MathF.Sin(t) * rx) + V3.Up * y + fwd * (MathF.Cos(t) * rz + dz));
                }
            V3 chin = centre + V3.Up * -17f + fwd * 6f, top = centre + V3.Up * 19f;

            for (int ring = 0; ring < rings.Length - 1; ring++)
                for (int k = 0; k < n; k++)
                {
                    int a = first + ring * n + k, b = first + ring * n + (k + 1) % n;
                    int start = _verts.Count;
                    _verts.Add(_verts[a]); _verts.Add(_verts[b]); _verts.Add(_verts[b + n]); _verts.Add(_verts[a + n]);
                    V3 c = (_verts[start] + _verts[start + 1] + _verts[start + 2] + _verts[start + 3]) * 0.25f;
                    float t = (k + 1f) * MathF.PI * 2f / n;     // the face's middle angle
                    float side = MathF.Sin(t), front = MathF.Cos(t);
                    WireRegion region = WireRegion.None;
                    if (ring == 1 && front > 0.3f) region = side < 0f ? WireRegion.EyeL : WireRegion.EyeR;
                    else if (ring <= 1 && front > -0.5f && MathF.Abs(side) > 0.3f) region = side < 0f ? WireRegion.CheekL : WireRegion.CheekR;
                    _faces.Add(new Face { Start = start, Count = 4, Part = WirePart.Head, Region = region, Normal = (c - centre).Normalized, Centre = c });
                }
            for (int k = 0; k < n; k++)
            {
                int a = first + k, b = first + (k + 1) % n;
                Tri(_verts[b], _verts[a], chin, centre);
                int ta = first + (rings.Length - 1) * n + k, tb = first + (rings.Length - 1) * n + (k + 1) % n;
                Tri(_verts[ta], _verts[tb], top, centre);
            }
        }

        private void Tri(V3 a, V3 b, V3 c, V3 headCentre)
        {
            int start = _verts.Count;
            _verts.Add(a); _verts.Add(b); _verts.Add(c);
            V3 centre = (a + b + c) * (1f / 3f);
            _faces.Add(new Face { Start = start, Count = 3, Part = WirePart.Head, Normal = (centre - headCentre).Normalized, Centre = centre });
        }

        // ============================================================ emitting

        private bool FacesCamera(in Face f) => V3.Dot(f.Normal, Camera.Position - f.Centre) > 0f;

        private void EmitSolid(WireRig rig, PunchFighter f, Rgba colour, DrawList list)
        {
            _order.Clear();
            for (int i = 0; i < _faces.Count; i++)
            {
                Face face = _faces[i];
                if (!FacesCamera(face)) continue;
                float depth = Camera.ToCamera(face.Centre).Z;
                if (depth < Camera.Near) continue;
                _order.Add((depth, i));
            }
            _order.Sort((a, b) => b.depth.CompareTo(a.depth)); // far first
            Rgba fill = Rgba.Lerp(Style.Background, colour, 0.06f);
            foreach (var (depth, i) in _order)
            {
                Face face = _faces[i];
                if (!ProjectFace(face, list, out int start)) continue;
                Rgba stroke = FaceColour(rig, f, face, colour);
                float fade = Math.Clamp(1.15f - depth / 1400f, 0.5f, 1f);
                if (face.Shade != 0)
                {
                    // The ref's kit: filled white and black panels, so the stripes read at any distance.
                    bool white = face.Shade == 1;
                    Rgba panel = white ? new Rgba(0.92f, 0.93f, 0.95f) : new Rgba(0.04f, 0.04f, 0.05f);
                    Rgba edge = white ? new Rgba(0.55f, 0.57f, 0.62f) : new Rgba(0.42f, 0.44f, 0.50f);
                    list.Items.Add(new DrawItem { Kind = DrawKind.Polygon, Start = start, Count = face.Count, Fill = panel.Scaled(fade), Stroke = edge.Scaled(fade), Width = 1.1f, Depth = depth });
                    continue;
                }
                float width = Math.Clamp(Camera.ScreenSize(0.75f, depth), 1.1f, 3.2f) * (1f + 0.5f * TellAmount(rig, face.Part));
                list.Items.Add(new DrawItem { Kind = DrawKind.Polygon, Start = start, Count = face.Count, Fill = fill, Stroke = stroke.Scaled(fade), Width = width, Depth = depth });
            }
        }

        /// <summary>
        /// See-through, so he never hides the man in front of him; but the arm that's punching is drawn plainly (it's the
        /// player's own work), and the whole of him comes up for a moment when he lands one or takes one.
        /// <paramref name="faint"/>: the ref, who's only in the way.
        /// </summary>
        private void EmitGhost(WireRig rig, PunchFighter f, Rgba colour, DrawList list, bool faint = false, float atLeast = 0f)
        {
            float body = faint ? GhostAlpha : GhostAlpha + (0.32f - GhostAlpha) * Math.Clamp((MathF.Max(rig.GloveFlash, rig.Flash) - 0.1f) * 2f, 0f, 1f);
            body = MathF.Max(body, atLeast);
            for (int i = 0; i < _faces.Count; i++)
            {
                Face face = _faces[i];
                if (!FacesCamera(face)) continue;
                float depth = Camera.ToCamera(face.Centre).Z;
                if (depth < Camera.Near || !ProjectFace(face, list, out int start)) continue;
                float arm = faint || !IsArm(face.Part, rig.TellHand) ? 0f : rig.ArmLive;
                Rgba stroke = FaceColour(rig, f, face, colour).WithAlpha(body + (0.7f - body) * arm);
                list.Items.Add(new DrawItem { Kind = DrawKind.Polygon, Start = start, Count = face.Count, Fill = default, Stroke = stroke, Width = 1.1f + arm * (0.7f + 0.8f * TellAmount(rig, face.Part)), Depth = depth });
            }
        }

        private const float GhostAlpha = 0.17f;

        private static bool IsArm(WirePart part, Side side) => side == Side.Left
            ? part == WirePart.UpperArmL || part == WirePart.ForearmL || part == WirePart.GloveL
            : part == WirePart.UpperArmR || part == WirePart.ForearmR || part == WirePart.GloveR;

        private bool ProjectFace(in Face face, DrawList list, out int start)
        {
            start = list.Points.Count;
            for (int k = 0; k < face.Count; k++)
            {
                if (!Camera.Project(_verts[face.Start + k], out P2 p, out _)) { list.Points.RemoveRange(start, list.Points.Count - start); return false; }
                list.Points.Add(p);
            }
            return true;
        }

        private static float TellAmount(WireRig rig, WirePart part)
        {
            if (rig.Tell <= 0f) return 0f;
            if (!IsArm(part, rig.TellHand)) return 0f;
            return MathF.Pow(rig.Tell, 1.5f);
        }

        private Rgba FaceColour(WireRig rig, PunchFighter f, in Face face, Rgba colour)
        {
            Rgba c = colour;
            float flicker = 0.75f + 0.25f * MathF.Sin(_time * 17f + (int)face.Region);
            switch (face.Region)
            {
                case WireRegion.CheekL: c = Rgba.Lerp(c, Style.Hurt, f.Cheek[0] * 0.85f * flicker); break;
                case WireRegion.CheekR: c = Rgba.Lerp(c, Style.Hurt, f.Cheek[1] * 0.85f * flicker); break;
                case WireRegion.EyeL: c = Rgba.Lerp(c, Style.Swelling, f.Eye[0] * 0.9f * flicker); break;
                case WireRegion.EyeR: c = Rgba.Lerp(c, Style.Swelling, f.Eye[1] * 0.9f * flicker); break;
                case WireRegion.RibsL: c = Rgba.Lerp(c, Style.Hurt, f.Ribs[0] * 0.85f * flicker); break;
                case WireRegion.RibsR: c = Rgba.Lerp(c, Style.Hurt, f.Ribs[1] * 0.85f * flicker); break;
            }
            float tell = TellAmount(rig, face.Part);
            if (tell > 0f) c = Rgba.Lerp(c, rig.TellHaymaker ? Style.Hurt : Style.Tell, MathF.Min(1f, tell * (rig.TellHaymaker ? 1.3f : 1f)));
            bool glove = face.Part == WirePart.GloveL || face.Part == WirePart.GloveR;
            if (glove && rig.GloveFlash > 0.02f) c = Rgba.Lerp(c, Style.Flash, rig.GloveFlash);
            // Stunned: the whole figure flickers, like a bad signal.
            if (rig.Stun > 0.02f) c = Rgba.Lerp(c, Style.Tell, rig.Stun * (0.45f + 0.35f * MathF.Sin(_time * 23f + (int)face.Part)));
            bool flashHere = rig.FlashZone == Zone.Head ? face.Part == WirePart.Head || face.Part == WirePart.Neck : face.Part == WirePart.Torso;
            if (flashHere && rig.Flash > 0.02f) c = Rgba.Lerp(c, Style.Flash, rig.Flash);
            return c;
        }

        // ============================================================ impact

        /// <summary>Set by the view each frame: how hard the camera shakes (0-1), how far it punches in (0-1), and
        /// the frame's real seconds (the fight's own clock stops in a hit-stop; the effects don't).</summary>
        public float Shake, Zoom, RealDt;
        /// <summary>How much of everything (designer 2026-12-18: "about 40% juicier ... and i mean everything"). One dial
        /// for the freezes, the shake, the bursts, the slow motion, the punch-in and the fighters' reactions.</summary>
        public const float Juice = 1.4f;
        private V3 _shakePos, _shakeTarget;
        private float _shakeClock;
        private readonly Random _fx = new Random(7);

        private struct Spark { public V3 Pos, Vel; public float Age, Life; public Rgba Colour; }
        private struct ShockRing { public V3 At; public float Age, Life, Size; public Rgba Colour; public int Seed, Spokes; }
        private readonly List<Spark> _sparks = new List<Spark>(128);
        private readonly List<ShockRing> _rings = new List<ShockRing>(16);

        /// <summary>The camera's jolt and punch-in, on top of wherever it was placed.</summary>
        private void Jolt()
        {
            _shakeClock += RealDt;
            if (Shake > 0.001f)
            {
                float t = _shakeClock;
                float x = MathF.Sin(t * 61f) + 0.6f * MathF.Sin(t * 37.3f + 1.3f), y = MathF.Sin(t * 53f + 2.1f) + 0.6f * MathF.Sin(t * 29.7f);
                float z = MathF.Sin(t * 43f + 0.7f);
                _shakePos = new V3(x, y, z) * (7f * Juice * Shake);
                _shakeTarget = new V3(-y, x, z) * (9f * Juice * Shake);
                Camera.Position = Camera.Position + _shakePos; Camera.Target = Camera.Target + _shakeTarget;
            }
            if (Zoom > 0.001f) Camera.FovDegrees *= 1f - 0.17f * Juice * Zoom;
            Camera.Update();
        }

        /// <summary>A punch arrives at <paramref name="at"/>: sparks thrown the way it was travelling, a shock ring, and
        /// sweat off the head. <paramref name="power"/> is 0-1.</summary>
        public void Burst(V3 at, V3 away, float power, bool head, Rgba colour, bool sparksOnly = false)
        {
            if (_rings.Count < 16 && !sparksOnly)
                _rings.Add(new ShockRing { At = at, Life = (0.16f + 0.2f * power) * 1.15f, Size = (12f + 40f * power) * Juice, Colour = Rgba.Lerp(colour, Style.Flash, 0.35f + 0.5f * power), Seed = _fx.Next(1000), Spokes = 5 + (int)(power * 9f * Juice) });
            V3 side = new V3(away.Z, 0f, -away.X);
            int n = (int)((sparksOnly ? 4 + power * 10f : 5 + power * 16f) * Juice);
            for (int i = 0; i < n && _sparks.Count < 220; i++)
            {
                float speed = Juice * 90f + Juice * 330f * power * (0.4f + 0.6f * (float)_fx.NextDouble());
                V3 vel = away * (speed * (0.3f + 0.7f * (float)_fx.NextDouble())) + side * (speed * ((float)_fx.NextDouble() - 0.5f) * 1.5f)
                    + V3.Up * (speed * ((float)_fx.NextDouble() * 1.1f - 0.25f));
                _sparks.Add(new Spark { Pos = at, Vel = vel, Life = 0.18f + 0.3f * (float)_fx.NextDouble() * (0.5f + power), Colour = i % 3 == 0 ? Style.Flash : colour });
            }
            // Sweat: slower, heavier, off the head only.
            if (head && !sparksOnly)
                for (int i = 0; i < (int)((3 + power * 8f) * Juice) && _sparks.Count < 220; i++)
                {
                    V3 vel = away * (60f + 120f * (float)_fx.NextDouble()) + side * (140f * ((float)_fx.NextDouble() - 0.5f)) + V3.Up * (80f + 160f * (float)_fx.NextDouble());
                    _sparks.Add(new Spark { Pos = at + V3.Up * 6f, Vel = vel * (0.6f + 0.7f * power), Life = 0.35f + 0.3f * (float)_fx.NextDouble(), Colour = Style.Ropes });
                }
        }

        private static Rgba Faded(Rgba c, float k) => new Rgba(c.R, c.G, c.B, c.A * Math.Clamp(k, 0f, 1f));

        private void Bursts(float dt, DrawList list)
        {
            // The effects keep moving through a hit-stop, and don't crawl in slow motion.
            float step = MathF.Max(dt, RealDt * 0.5f);
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                ShockRing r = _rings[i];
                r.Age += step;
                if (r.Age >= r.Life) { _rings.RemoveAt(i); continue; }
                _rings[i] = r;
                if (!Camera.Project(r.At, out P2 c, out float depth)) continue;
                float t = r.Age / r.Life, grow = 1f - (1f - t) * (1f - t), px = Camera.ScreenSize(1f, depth);
                float radius = r.Size * grow * px;
                Circle(c, radius, Faded(r.Colour, 1f - t), (1f + 5f * (1f - t)) , depth, list);
                if (t < 0.35f) Circle(c, r.Size * 0.3f * px * (1f - t), Faded(Style.Flash, 1f - t * 2.5f), 0f, depth, list); // the white of the hit itself
                for (int k = 0; k < r.Spokes; k++)
                {
                    float a = (r.Seed + k * 360f / r.Spokes + (k * 37 % 23)) * MathF.PI / 180f;
                    float r0 = radius * 0.7f, r1 = radius * (1.25f + 0.5f * ((k * 13 + r.Seed) % 7) / 7f);
                    int start = list.Points.Count;
                    list.Points.Add(new P2(c.X + MathF.Cos(a) * r0, c.Y + MathF.Sin(a) * r0));
                    list.Points.Add(new P2(c.X + MathF.Cos(a) * r1, c.Y + MathF.Sin(a) * r1));
                    list.Items.Add(new DrawItem { Kind = DrawKind.Line, Start = start, Count = 2, Stroke = Faded(r.Colour, 1f - t), Width = 1f + 3f * (1f - t), Depth = depth });
                }
            }
            for (int i = _sparks.Count - 1; i >= 0; i--)
            {
                Spark s = _sparks[i];
                s.Age += step;
                if (s.Age >= s.Life || s.Pos.Y < 0f) { _sparks.RemoveAt(i); continue; }
                s.Vel = new V3(s.Vel.X * (1f - 2.2f * step), s.Vel.Y - 620f * step, s.Vel.Z * (1f - 2.2f * step));
                s.Pos = s.Pos + s.Vel * step;
                _sparks[i] = s;
                float left = 1f - s.Age / s.Life;
                Line(s.Pos, s.Pos - s.Vel * 0.035f, Faded(s.Colour, left * 1.4f), 1.2f + 1.6f * left, list);
            }
        }

        /// <summary>Stunned: stars wheeling round his head on a tilted ring, so nobody can miss it.</summary>
        private void Stars(WireRig r, DrawList list)
        {
            if (r.Stun <= 0.02f) return;
            V3 head = r.World[(int)Joint.Head];
            V3 c = new V3(head.X, head.Y + 24f, head.Z);
            const int Ring = 20, Count = 5;
            const float Radius = 22f, Tilt = 5f;
            Rgba ring = Style.Tell.Scaled(0.55f * r.Stun), star = Style.Flash.Scaled(r.Stun);
            float spin = _time * 5.5f;
            V3 At(float a, float rad) => new V3(c.X + MathF.Cos(a) * rad, c.Y + MathF.Sin(a + spin * 0.3f) * Tilt, c.Z + MathF.Sin(a) * rad);
            for (int i = 0; i < Ring; i++) Line(At(i * Dsp2Pi / Ring, Radius), At((i + 1) * Dsp2Pi / Ring, Radius), ring, 1.5f, list);
            for (int i = 0; i < Count; i++)
            {
                float a = spin + i * Dsp2Pi / Count;
                V3 p = At(a, Radius);
                float size = 5.5f + 2f * MathF.Sin(_time * 12f + i * 2f);
                Line(new V3(p.X, p.Y - size, p.Z), new V3(p.X, p.Y + size, p.Z), star, 2.6f, list);
                Line(At(a - size / Radius, Radius), At(a + size / Radius, Radius), star, 2.6f, list);
                Line(At(a, Radius - size * 0.6f), At(a, Radius + size * 0.6f), Style.Tell.Scaled(r.Stun), 2f, list);
            }
        }
        private const float Dsp2Pi = 6.2831853f;

        private void Line(V3 a, V3 b, Rgba colour, float width, DrawList list)
        {
            if (!Camera.ProjectSegment(a, b, out P2 sa, out P2 sb, out float depth)) return;
            float fade = Math.Clamp(1.2f - depth / 1500f, 0.3f, 1f);
            int start = list.Points.Count;
            list.Points.Add(sa); list.Points.Add(sb);
            list.Items.Add(new DrawItem { Kind = DrawKind.Line, Start = start, Count = 2, Stroke = colour.Scaled(fade), Width = width * Math.Clamp(500f / MathF.Max(depth, 1f), 0.5f, 1.4f), Depth = depth });
        }

        private static void Circle(P2 c, float r, Rgba colour, float width, float depth, DrawList list)
        {
            int start = list.Points.Count;
            list.Points.Add(c);
            list.Items.Add(new DrawItem { Kind = DrawKind.Circle, Start = start, Count = 1, Radius = r, Stroke = colour, Width = width, Depth = depth });
        }
    }
}
