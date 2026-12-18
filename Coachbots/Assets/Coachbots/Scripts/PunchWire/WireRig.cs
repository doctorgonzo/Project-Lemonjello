using System;
using Coachbots.Punch;

namespace Coachbots.PunchWire
{
    /// <summary>
    /// One fighter's animation: reads its state in the fight each frame and blends the pose library to match. Display
    /// only: the fight never reads anything back from here.
    /// </summary>
    public sealed class WireRig
    {
        public readonly int Index;
        public WirePose Pose;
        /// <summary>Where the fighter stands (world, floor level), and which way it faces (unit, on the floor).</summary>
        public V3 Position, Forward = new V3(1f, 0f, 0f);
        /// <summary>Joints in the fighter's frame, and in the world.</summary>
        public readonly V3[] Local = new V3[(int)Joint.Count], World = new V3[(int)Joint.Count];

        /// <summary>0-1: how close the current punch is to landing (the tell glows with it), and which hand.</summary>
        public float Tell;
        public Side TellHand;
        /// <summary>A hit flash on the head or body, 1 at impact, fading.</summary>
        public float Flash;
        public Zone FlashZone;
        /// <summary>Phase 9: the gloves flash on a parry; the current wind-up is a haymaker (a bigger, hotter tell); how stunned it looks (0-1).</summary>
        public float GloveFlash;
        public bool TellHaymaker;
        public float Stun;

        /// <summary>
        /// A southpaw: every pose is drawn in the mirror, so his right foot and hand lead and the power comes from his left.
        /// The pose library and everything that picks from it stay orthodox ("left" there is the lead side); only the
        /// joints that come out (<see cref="Local"/>, <see cref="World"/>) and <see cref="TellHand"/> are his real left and right.
        /// </summary>
        public bool Mirrored;
        private Side Real(Side lead) => !Mirrored ? lead : lead == Side.Left ? Side.Right : Side.Left;
        /// <summary>0-1: an arm is at work (winding up, landing, just coming back): which one is <see cref="TellHand"/>. Draws the player's own punches clearly.</summary>
        public float ArmLive;

        private bool _started;
        private float _hurt, _hitPower, _defenseWeight, _downTime, _time;
        /// <summary>Knocked back by a punch: a shove away from the other fighter that springs back.</summary>
        private V3 _knock, _knockGoal;
        /// <summary>The other fighter's rig: what a punch is aimed at. Null: punches play their set poses.</summary>
        public WireRig Other;
        // Reaching for the target: the step in toward it, where the punch arrived, and how long the glove stays there.
        private float _lunge, _lungeTarget, _stick;
        private V3 _contact;
        private bool _snap, _striking, _stickLanded, _stickHead;
        private Side _stickHand;

        /// <summary>
        /// How far apart two fighters are drawn for a distance in the sim. The sim's ranges (95 inside, 195 outside)
        /// are further than an arm reaches, so punches used to stop well short of the man they hit (designer 2026-12-18:
        /// "the punches still don't really look like they're connecting"). The picture closes the gap; the fight doesn't change.
        /// </summary>
        public static float Shown(float distance) => distance <= 70f ? distance * 62f / 70f : 62f + 0.42f * (distance - 70f);

        /// <summary>The spot on the other man a landed punch is touching, as he is right now.</summary>
        private V3 OnHim() => Other.World[(int)(_stickHead ? Joint.Head : Joint.Chest)] + Other.Forward * (_stickHead ? 8f : 10f) + (_stickHead ? V3.Zero : V3.Up * -10f);

        /// <summary>
        /// Call on both rigs after both have updated: a glove that has just landed is put on the other man where he
        /// ended up this frame, so it stays on him as he's moved by it whichever of the two was updated first.
        /// </summary>
        public void Connect()
        {
            if (_stick <= 0f || !_stickLanded || Other == null) return;
            _contact = OnHim();
            WirePose pose = Pose;
            Aim(ref pose, _stickHand, _contact, 1f);
            Pose = pose; _lunge = _lungeTarget;
            Solve();
        }

        /// <summary>Where a punch to this zone is thrown: the other man's head or body as he stands, wherever he then moves it.</summary>
        private V3 Spot(Zone zone) => Other.Position + Other._knock + V3.Up * (zone == Zone.Head ? 170f : 128f) + Other.Forward * (zone == Zone.Head ? 7f : 9f);

        /// <summary>Sends this hand's glove to a spot in the ring (by <paramref name="weight"/>), stepping in as far as the arm falls short.</summary>
        private void Aim(ref WirePose pose, Side hand, V3 spot, float weight)
        {
            const float reach = 60f; // of 64: the elbow keeps a little bend
            bool left = hand == Side.Left;
            V3 sl = WireSkeleton.Shoulder(pose, left), r = Right;
            if (Mirrored) r = -r; // the pose's own right
            V3 d = spot - (Position + _knock + r * sl.X + V3.Up * sl.Y + Forward * sl.Z);
            V3 v = new V3(V3.Dot(d, r), d.Y, V3.Dot(d, Forward));
            float off = v.X * v.X + v.Y * v.Y;
            float step = Math.Clamp(off >= reach * reach ? v.Z : v.Z - MathF.Sqrt(reach * reach - off), 0f, 80f);
            V3 glove = new V3(v.X, v.Y, v.Z - step);
            if (left) pose.GloveL = V3.Lerp(pose.GloveL, glove, weight); else pose.GloveR = V3.Lerp(pose.GloveR, glove, weight);
            _lungeTarget = step * weight;
            _striking = true;
        }
        private Zone _hurtZone;
        private Side _hurtSide;
        private Defense _shownDefense;
        private bool _slipToLeft, _bodyShotComing;
        private int _eventsSeen;

        public WireRig(int index) { Index = index; Pose = WirePoses.GuardNormal; }

        // ------------------------------------------------------------ the referee (phase 10)

        /// <summary>The referee's figure: no fighter behind it (Index -1); it follows PunchMatch.Ref.</summary>
        public static WireRig Referee() => new WireRig(-1) { IsRef = true };
        public bool IsRef;
        private float _gesture;
        private int _gestureKind; // 1 break / time (arms out between them), 2 warning (pointing)

        public void UpdateRef(PunchMatch m, float dt)
        {
            _time += dt;
            var events = m.Events;
            if (_eventsSeen > events.Count) _eventsSeen = 0;
            for (; _eventsSeen < events.Count; _eventsSeen++)
            {
                switch (events[_eventsSeen].Type)
                {
                    case PunchEventType.RefBreak: case PunchEventType.RefTime: case PunchEventType.HeadClash: case PunchEventType.RefStoppage:
                        _gestureKind = 1; _gesture = 1.1f; break;
                    case PunchEventType.Warning: case PunchEventType.PointDeducted: case PunchEventType.CornerWarned: case PunchEventType.Disqualified: case PunchEventType.RefWatching:
                        _gestureKind = 2; _gesture = 1.6f; break;
                }
            }
            if (m.Ref.TimeTicks > 0 || m.Fighters[0].State == FighterState.Clinch) { _gestureKind = 1; _gesture = MathF.Max(_gesture, 0.3f); }
            _gesture = MathF.Max(0f, _gesture - dt);

            PunchFighter a = m.Fighters[0], b = m.Fighters[1];
            V3 target = new V3(m.Ref.Position.X, 0f, m.Ref.Position.Y);
            V3 mid = new V3((a.Position.X + b.Position.X) * 0.5f, 0f, (a.Position.Y + b.Position.Y) * 0.5f);
            if (m.Phase == PunchPhase.BetweenRounds)
            {
                // Out of the way at the break: a neutral corner, watching the middle.
                float ring = m.Config.RingSize;
                target = new V3(ring - 40f, 0f, 40f);
                mid = new V3(ring * 0.5f, 0f, ring * 0.5f);
            }
            V3 face = (mid - target).Normalized;
            float moved = (target - Position).Length;
            if (!_started) { Position = target; Forward = face; }
            else
            {
                Position = V3.Lerp(Position, target, 1f - MathF.Exp(-dt * 10f));
                Forward = V3.Lerp(Forward, face, 1f - MathF.Exp(-dt * 6f)).Normalized;
            }
            // Standing: hands by his sides, a little forward; walking: a bob.
            WirePose want = WirePoses.GuardLow;
            want.Crouch = 2f; want.LeanFwd = 2f;
            want.GloveL = new V3(5f, -44f, 8f); want.GloveR = new V3(-5f, -44f, 8f);
            if (_gesture > 0f && _gestureKind == 1) { want.GloveL = new V3(26f, 2f, 42f); want.GloveR = new V3(-26f, 2f, 42f); want.LeanFwd = 7f; }
            else if (_gesture > 0f && _gestureKind == 2) { want.GloveR = new V3(-8f, 24f, 56f); want.Twist = -10f; }
            if (moved > 2f) want.Crouch += MathF.Abs(MathF.Sin(_time * 9f)) * 3f;
            StepFeet(dt);
            Pose = _started ? WirePose.Lerp(Pose, want, 1f - MathF.Exp(-dt * 12f)) : want;
            _started = true;
            Solve();
        }

        /// <summary>Between rounds: the stool to walk to and sit on, and which way to face from it. Null in the fight.</summary>
        public V3? Seat;
        public V3 SeatFacing = new V3(1f, 0f, 0f);

        /// <summary>The corner stool for a fighter: inside the ring by its own corner post, facing the ring's centre.</summary>
        public static V3 CornerSeat(int index, float ring, out V3 facing)
        {
            const float inset = 34f;
            V3 seat = index == 0 ? new V3(inset, 0f, inset) : new V3(ring - inset, 0f, ring - inset);
            facing = (new V3(ring * 0.5f, 0f, ring * 0.5f) - seat).Normalized;
            return seat;
        }

        /// <summary>True once it has walked to its stool and sat down.</summary>
        public bool Seated => Seat.HasValue && Pose.Sit > 0.9f;

        public V3 Right => new V3(Forward.Z, 0f, -Forward.X);

        /// <param name="tickFraction">How far the fight is between its last tick and the next (0-1), for smooth wind-ups.</param>
        public void Update(PunchMatch m, float dt, float tickFraction = 0f)
        {
            PunchFighter f = m.Fighters[Index], o = m.Fighters[1 - Index];
            _time += dt;
            Mirrored = f.Style.Southpaw;
            ReadEvents(m);
            if (f.Down) _getUp = -1f;
            else if (_wasDown && !m.IsOver) _getUp = 0f;
            _wasDown = f.Down;
            if (_getUp >= 0f) { _getUp += dt; if (_getUp >= GetUpSeconds) _getUp = -1f; }
            if (Seat.HasValue && !f.Down && _started) { _walkOut = true; _getUp = -1f; ToStool(f, m.Config, dt); return; }

            // Footwork: slide toward the sim's spot (a step back is instant in the sim, so it glides here).
            V3 target = new V3(f.Position.X, 0f, f.Position.Y);
            V3 between = new V3(o.Position.X - f.Position.X, 0f, o.Position.Y - f.Position.Y);
            V3 face = between.Normalized;
            // Drawn closer together than the sim has them (see Shown), about the point halfway between.
            float apart = between.Length;
            target = target + face * ((apart - Shown(apart)) * 0.5f);
            if (!_started) { Position = target; Forward = face; }
            else
            {
                V3 to = target - Position;
                float d = to.Length, step = d * (1f - MathF.Exp(-dt * 14f));
                // Off the stool he walks out (quickly: the round's on), and getting up he isn't slid across the ring on one knee.
                if (_walkOut && (d < 12f || f.State == FighterState.WindUp)) _walkOut = false;
                if (_getUp >= 0f && _getUp < GetUpSeconds * 0.6f) step = MathF.Min(step, 40f * dt);
                else if (_walkOut || _getUp >= 0f) step = MathF.Min(step, 400f * dt);
                Position = Position + to.Normalized * step;
                Forward = V3.Lerp(Forward, face, 1f - MathF.Exp(-dt * 10f)).Normalized;
            }

            _lungeTarget = 0f; _striking = false;
            if (_stick > 0f && !_snap) _stick -= dt;
            WirePose want = TargetPose(m, f, dt, tickFraction);
            float rate = _striking ? 90f : f.State == FighterState.WindUp ? 45f : _walkOut ? 9f : m.IsOver ? 6f : 26f;
            ArmLive = Tell > 0f || _stick > 0f ? 1f : MathF.Max(0f, ArmLive - dt * 5f);
            if (_snap || !_started)
            {
                // The frame it arrives: the glove is there, not on its way.
                Pose = want; _lunge = _lungeTarget; _snap = false;
            }
            else
            {
                Pose = WirePose.Lerp(Pose, want, 1f - MathF.Exp(-dt * rate));
                _lunge += (_lungeTarget - _lunge) * (1f - MathF.Exp(-dt * (_lungeTarget > _lunge ? 60f : 9f)));
            }
            _started = true;

            _hurt *= MathF.Exp(-dt * 4.5f);
            // The shove arrives over a few frames (so the glove is seen on him first), then springs back.
            _knock = V3.Lerp(_knock, _knockGoal, 1f - MathF.Exp(-dt * 28f));
            _knockGoal = _knockGoal * MathF.Exp(-dt * 7f);
            Flash *= MathF.Exp(-dt * 7f);
            GloveFlash *= MathF.Exp(-dt * 6f);
            StepFeet(dt);
            Solve();
        }

        /// <summary>Between rounds: walk to the stool, turn round and sit, then breathe (harder with less gas).</summary>
        private void ToStool(PunchFighter f, PunchConfig c, float dt)
        {
            Tell = 0f; ArmLive = 0f; // no wind-up glow left over from the round
            V3 seat = Seat.Value;
            V3 to = new V3(seat.X - Position.X, 0f, seat.Z - Position.Z);
            float d = to.Length;
            WirePose want;
            if (d > 6f)
            {
                // Walking: face the way it's going, guard dropped, a little bob per step.
                float step = MathF.Min(d, 150f * dt);
                Position = Position + to.Normalized * step;
                Forward = V3.Lerp(Forward, to.Normalized, 1f - MathF.Exp(-dt * 8f)).Normalized;
                want = WirePose.Lerp(WirePoses.GuardLow, WirePoses.Hurt, 0.25f);
                want.Crouch += MathF.Abs(MathF.Sin(_time * 9f)) * 4f;
            }
            else
            {
                Position = V3.Lerp(Position, seat, 1f - MathF.Exp(-dt * 6f));
                Forward = V3.Lerp(Forward, SeatFacing, 1f - MathF.Exp(-dt * 5f)).Normalized;
                want = WirePoses.Sit;
                float tired = 1f - Math.Clamp(f.Stamina / c.MaxStamina, 0f, 1f);
                float breath = MathF.Sin(_time * (2.2f + tired * 2.6f));
                want.LeanFwd += breath * (1.5f + tired * 5f);
                want.Head = want.Head + new V3(0f, breath * (0.8f + tired * 2.5f) - tired * 4f, 0f);
            }
            Pose = WirePose.Lerp(Pose, want, 1f - MathF.Exp(-dt * 7f));
            _hurt *= MathF.Exp(-dt * 4.5f);
            // The shove arrives over a few frames (so the glove is seen on him first), then springs back.
            _knock = V3.Lerp(_knock, _knockGoal, 1f - MathF.Exp(-dt * 28f));
            _knockGoal = _knockGoal * MathF.Exp(-dt * 7f);
            Flash *= MathF.Exp(-dt * 7f);
            StepFeet(dt);
            Solve();
        }

        /// <summary>Recomputes the joints from the current pose, position and facing.</summary>
        public void Solve()
        {
            WireSkeleton.Solve(Pose, Local);
            if (Mirrored)
            {
                // The same body in a mirror: across his middle, and his right is the pose's left.
                for (int i = 0; i < Local.Length; i++) Local[i] = new V3(-Local[i].X, Local[i].Y, Local[i].Z);
                for (int i = 0; i < 3; i++)
                {
                    (Local[(int)Joint.ShoulderL + i], Local[(int)Joint.ShoulderR + i]) = (Local[(int)Joint.ShoulderR + i], Local[(int)Joint.ShoulderL + i]);
                    (Local[(int)Joint.HipL + i], Local[(int)Joint.HipR + i]) = (Local[(int)Joint.HipR + i], Local[(int)Joint.HipL + i]);
                }
            }
            V3 r = Right;
            for (int i = 0; i < Local.Length; i++)
            {
                V3 l = Local[i];
                World[i] = Position + _knock + r * l.X + V3.Up * l.Y + Forward * (l.Z + _lunge);
            }
            PlantLegs();
        }

        // ------------------------------------------------------------ feet that step

        /// <summary>
        /// The feet stay where they were put on the canvas and step when the body has moved off them, one at a time: the
        /// fighters used to glide about with their feet fixed under them. 0 the lead foot, 1 the rear.
        /// </summary>
        private readonly V3[] _foot = new V3[2], _stepFrom = new V3[2];
        private readonly float[] _step = { -1f, -1f }; // 0-1 through a step; below 0: planted
        private bool _feetSet;
        private V3 _bodyWas;
        /// <summary>A foot this far from where it belongs steps; this far, whatever the other one's doing.</summary>
        private const float StepAt = 16f, StepNow = 42f;

        /// <summary>Is this foot on the canvas and still (0 the lead foot, 1 the rear)? For the checks.</summary>
        public bool Planted(int foot) => _feetSet && _step[foot] < 0f && FeetWeight >= 1f;
        public V3 Foot(int foot) => _foot[foot];

        /// <summary>How much the legs are the feet's business: none lying, kneeling or sitting, where the pose has them.</summary>
        private float FeetWeight => Math.Clamp(1f - MathF.Max(MathF.Abs(Pose.Pitch) / 12f, MathF.Max(Pose.Sit, Pose.Kneel) * 2.5f), 0f, 1f);

        private V3 FootHome(int foot)
        {
            V3 at = foot == 0 ? WireSkeleton.LeadFoot : WireSkeleton.RearFoot;
            // Reaching for a punch he steps in with the lead foot; the rear one stays and drives.
            return Position + Right * (Mirrored ? -at.X : at.X) + Forward * (at.Z + (foot == 0 ? _lunge : 0f));
        }

        private void StepFeet(float dt)
        {
            if (!_feetSet || FeetWeight <= 0f)
            {
                for (int i = 0; i < 2; i++) { _foot[i] = FootHome(i); _step[i] = -1f; }
                _feetSet = true; _bodyWas = Position;
                return;
            }
            V3 drift = dt > 1e-5f ? (Position - _bodyWas) * (1f / dt) : V3.Zero;
            _bodyWas = Position;
            for (int i = 0; i < 2; i++)
            {
                V3 home = FootHome(i) + drift * 0.05f; // a little ahead, the way he's going
                float off = V3.Distance(_foot[i], home);
                if (_step[i] < 0f && (off > StepNow || (off > StepAt && _step[1 - i] < 0f))) { _step[i] = 0f; _stepFrom[i] = _foot[i]; }
                if (_step[i] < 0f) continue;
                _step[i] += dt / (off > StepNow ? 0.08f : 0.13f);
                if (_step[i] >= 1f) { _foot[i] = new V3(home.X, 0f, home.Z); _step[i] = -1f; continue; }
                float e = Ease(_step[i]);
                V3 at = V3.Lerp(_stepFrom[i], home, e);
                _foot[i] = new V3(at.X, 6f * MathF.Sin(e * MathF.PI), at.Z);
            }
        }

        /// <summary>The legs, from the hips to wherever the feet are. One too far behind drags along the canvas: legs don't stretch.</summary>
        private void PlantLegs()
        {
            float w = FeetWeight;
            if (!_feetSet || w <= 0f) return;
            for (int i = 0; i < 2; i++)
            {
                int hip = (int)((i == 0) != Mirrored ? Joint.HipL : Joint.HipR);
                V3 root = World[hip], foot = V3.Lerp(World[hip + 2], _foot[i], w);
                const float leg = WireSkeleton.Thigh + WireSkeleton.Shin - 1f;
                float up = root.Y - foot.Y, reach = MathF.Sqrt(MathF.Max(0f, leg * leg - up * up));
                V3 flat = new V3(foot.X - root.X, 0f, foot.Z - root.Z);
                if (flat.Length > reach) { flat = flat.Normalized * reach; foot = new V3(root.X + flat.X, foot.Y, root.Z + flat.Z); }
                V3 pole = Forward + Right * (hip == (int)Joint.HipL ? -0.2f : 0.2f);
                WireSkeleton.TwoBone(root, foot, pole, WireSkeleton.Thigh, WireSkeleton.Shin, out World[hip + 1], out World[hip + 2]);
            }
        }

        private void ReadEvents(PunchMatch m)
        {
            var events = m.Events;
            if (_eventsSeen > events.Count) _eventsSeen = 0; // a new fight
            for (; _eventsSeen < events.Count; _eventsSeen++)
            {
                PunchEvent e = events[_eventsSeen];
                bool byOpponent = e.Fighter == 1 - Index;
                switch (e.Type)
                {
                    case PunchEventType.Landed when byOpponent:
                        // How hard it landed (0-1) sets how far he's moved by it.
                        _hitPower = Math.Clamp(e.Value / 4f, 0f, 1f);
                        _hurtZone = m.Config.Punch(e.Punch).Zone;
                        _hurt = _hurtZone == Zone.Head ? 1f : 0.7f;
                        _hurtSide = Real(e.Side); // in the pose's terms
                        _knockGoal = Forward * -((5f + 18f * _hitPower) * WireScene.Juice);
                        Flash = 1f;
                        FlashZone = m.Config.Punch(e.Punch).Zone;
                        break;
                    case PunchEventType.Landed when e.Fighter == Index && Other != null:
                    {
                        // It landed: the glove goes to where he actually is, and stays on him a moment.
                        bool head = m.Config.Punch(e.Punch).Zone == Zone.Head;
                        _stickLanded = true; _stickHead = head; _stickHand = m.Config.Punch(e.Punch).Hand;
                        _contact = OnHim();
                        _stick = 0.1f; _snap = true;
                        GloveFlash = MathF.Max(GloveFlash, 0.4f + 0.6f * Math.Clamp(e.Value / 4f, 0f, 1f));
                        break;
                    }
                    case PunchEventType.Blocked when byOpponent && Other != null:
                    case PunchEventType.Parried when byOpponent && Other != null:
                    {
                        // On the gloves: it stops at whichever of his is nearer.
                        V3 mine = World[(int)(Real(m.Config.Punch(e.Punch).Hand) == Side.Left ? Joint.GloveL : Joint.GloveR)];
                        V3 gl = Other.World[(int)Joint.GloveL], gr = Other.World[(int)Joint.GloveR];
                        _contact = (V3.Distance(mine, gl) < V3.Distance(mine, gr) ? gl : gr) + Other.Forward * 7f;
                        _stick = 0.07f; _snap = true; _stickLanded = false;
                        break;
                    }
                    case PunchEventType.Landed when e.Fighter == Index:
                        GloveFlash = MathF.Max(GloveFlash, 0.4f + 0.6f * Math.Clamp(e.Value / 4f, 0f, 1f));
                        break;
                    case PunchEventType.Parried when e.Fighter == Index:
                        GloveFlash = 1f;
                        break;
                    case PunchEventType.Blocked when e.Fighter == Index:
                        Flash = MathF.Max(Flash, 0.35f);
                        FlashZone = m.Config.Punch(e.Punch).Zone;
                        break;
                    case PunchEventType.Thrown when byOpponent:
                        // Slip away from the side the punch is coming to; body shots get the elbows.
                        _slipToLeft = Real(e.Side) == Side.Right;
                        _bodyShotComing = m.Config.Punch(e.Punch).Zone == Zone.Body;
                        break;
                    case PunchEventType.Knockdown when e.Fighter == Index:
                        _downTime = 0f;
                        _downFolded = e.Value > 0.5f; // to the body: he folds over it
                        break;
                }
            }
        }

        private static float Ease(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }

        private WirePose TargetPose(PunchMatch m, PunchFighter f, float dt, float tickFraction)
        {
            Tell = 0f;
            TellHaymaker = false;
            Stun = f.Stunned && !f.Down ? MathF.Min(1f, Stun + dt * 5f) : MathF.Max(0f, Stun - dt * 1.5f);
            if (f.Down)
            {
                _downTime += dt;
                if (!_downFolded) return WirePose.Lerp(WirePoses.Hurt, WirePoses.Down, Ease(_downTime / 0.45f));
                return _downTime < 0.4f ? WirePose.Lerp(WirePoses.Hurt, WirePoses.Kneel, Ease(_downTime / 0.4f))
                    : WirePose.Lerp(WirePoses.Kneel, WirePoses.Crumple, Ease((_downTime - 0.4f) / 0.5f));
            }
            if (m.IsOver && m.Result != null)
            {
                WirePose end = WirePoses.GuardLow;
                if (m.Result.Winner == Index)
                {
                    end = WirePoses.Won;
                    float beat = MathF.Sin(_time * 5f);
                    end.Crouch += 3f + 3f * beat;
                    end.Twist += 8f * MathF.Sin(_time * 1.6f);
                    end.GloveL = end.GloveL + V3.Up * (3f * beat); end.GloveR = end.GloveR + V3.Up * (3f * beat);
                }
                else if (m.Result.Winner >= 0)
                {
                    end = WirePoses.Lost;
                    end.LeanFwd += 1.5f * MathF.Sin(_time * 2.6f);
                }
                return end;
            }
            if (f.State == FighterState.Clinch) return WirePoses.Clinch;

            WirePose guard = WirePoses.Guard(f.Orders.Guard);
            WirePose pose;
            if (f.State == FighterState.WindUp && f.Punch != null)
            {
                float total = Math.Max(1, f.StateTotal);
                float p = Math.Clamp((total - f.StateTicks + tickFraction) / total, 0f, 1f);
                WirePose tell = WirePoses.Tell(f.Punch.Type), outPose = WirePoses.Out(f.Punch.Type);
                pose = p < 0.72f ? WirePose.Lerp(guard, tell, Ease(p / 0.72f)) : WirePose.Lerp(tell, outPose, Ease((p - 0.72f) / 0.28f));
                // Thrown at the man, not at the air in front of the shoulder.
                if (Other != null && p >= 0.72f) Aim(ref pose, f.Punch.Hand, Spot(f.Punch.Zone), Ease((p - 0.72f) / 0.28f));
                Tell = p;
                TellHand = Real(f.Punch.Hand);
                if (f.PunchIsHaymaker)
                {
                    // Loading up: the shoulder winds way back and he sits down on it.
                    TellHaymaker = true;
                    float load = Ease(MathF.Min(1f, p / 0.72f)) * (p < 0.72f ? 1f : 1f - Ease((p - 0.72f) / 0.28f));
                    pose.Twist += (f.Punch.Hand == Side.Right ? -16f : 16f) * load;
                    pose.Crouch += 7f * load;
                    pose.LeanSide += (f.Punch.Hand == Side.Right ? 6f : -6f) * load;
                }
            }
            else if (f.Showboating)
            {
                // Phase 12: hands dropped, chin out, leaning back and swaying: come on then.
                pose = WirePoses.Guard(Guard.Low);
                float t = _time * 6f + Index;
                pose.LeanFwd -= 9f;
                pose.LeanSide += 7f * MathF.Sin(t * 0.7f);
                pose.Twist += 12f * MathF.Sin(t);
                pose.Crouch -= 3f;
            }
            else if (f.State == FighterState.Recover && f.Punch != null)
            {
                float total = Math.Max(1, f.StateTotal);
                float q = Math.Clamp((total - f.StateTicks + tickFraction) / total, 0f, 1f);
                if (_stick > 0f && Other != null)
                {
                    pose = WirePoses.Out(f.Punch.Type);
                    Aim(ref pose, f.Punch.Hand, _contact, 1f);
                }
                else pose = WirePose.Lerp(WirePoses.Out(f.Punch.Type), guard, Ease(q));
            }
            else
            {
                // Breathing and bouncing on the toes.
                pose = guard;
                float t = _time * 1f + Index * 1.3f;
                HeadMove head = m.HeadOf(f);
                if (head == HeadMove.Weave)
                {
                    // Bobbing and weaving: dipping and rolling side to side on a rhythm.
                    pose.Crouch += 9f + 6f * MathF.Sin(t * 3.6f);
                    pose.LeanSide += 11f * MathF.Sin(t * 2.2f);
                    pose.LeanFwd += 5f;
                }
                else if (head == HeadMove.Still)
                {
                    // Planted and shelled up: low, tight, barely moving.
                    pose.Crouch += 4f + 0.8f * MathF.Sin(t * 5.2f);
                    pose.LeanFwd += 3f;
                }
                else
                {
                    pose.Crouch += 2.5f * MathF.Sin(t * 5.2f);
                    pose.LeanSide += 3f * MathF.Sin(t * 1.7f);
                }
            }

            // Defence: fades in when the fighter reacts, out after.
            bool defending = f.Defense != Defense.None && m.Tick >= f.DefenseFrom;
            if (defending) _shownDefense = f.Defense;
            _defenseWeight = defending ? MathF.Min(1f, _defenseWeight + dt * 18f) : MathF.Max(0f, _defenseWeight - dt * 5f);
            if (_defenseWeight > 0f && _shownDefense != Defense.None)
                pose = WirePose.Lerp(pose, WirePoses.Defense(_shownDefense, _bodyShotComing, _slipToLeft), Ease(_defenseWeight));

            // Stunned: knees going, the guard sagging, swaying like a ship.
            if (Stun > 0.01f)
            {
                WirePose wobble = WirePose.Lerp(pose, WirePoses.GuardLow, 0.5f);
                float t = _time;
                wobble.Crouch += 9f + 5f * MathF.Sin(t * 2.9f);
                wobble.LeanSide += 10f * MathF.Sin(t * 2.1f) + 4f * MathF.Sin(t * 5.3f);
                wobble.LeanFwd += 5f + 3f * MathF.Sin(t * 1.6f);
                wobble.Head = wobble.Head + new V3(4f * MathF.Sin(t * 3.3f), -3f, 2f * MathF.Sin(t * 2.4f));
                pose = WirePose.Lerp(pose, wobble, Stun);
            }

            // Rocked: the head snaps away from the side that was hit.
            if (_hurt > 0.01f)
            {
                WirePose hurt = WirePoses.Hurt;
                float big = (0.8f + 1.3f * _hitPower) * WireScene.Juice;
                if (_hurtZone == Zone.Head)
                {
                    // The head goes with the punch and the body rocks back after it.
                    hurt.Head = new V3((_hurtSide == Side.Left ? 10f : -10f) * big, 4f * big, -12f * big);
                    hurt.LeanFwd -= 9f * WireScene.Juice * _hitPower;
                    hurt.Twist += (_hurtSide == Side.Left ? -1f : 1f) * 14f * WireScene.Juice * _hitPower;
                }
                else
                {
                    // To the body: he folds over it.
                    hurt.Head = new V3(0f, -5f * big, 6f * big);
                    hurt.LeanFwd += (13f * _hitPower + 4f) * WireScene.Juice;
                    hurt.LeanSide += (_hurtSide == Side.Left ? 1f : -1f) * 7f * WireScene.Juice * _hitPower;
                    hurt.Crouch += 9f * WireScene.Juice * _hitPower;
                }
                pose = WirePose.Lerp(pose, hurt, MathF.Min(1f, _hurt * (0.65f + 0.35f * _hitPower)));
            }
            // Up off the canvas: onto a knee, a moment there, then up into whatever he's doing.
            if (_getUp >= 0f)
            {
                float t = _getUp / GetUpSeconds;
                WirePose down = _downFolded ? WirePoses.Crumple : WirePoses.Down;
                if (t < 0.45f) return WirePose.Lerp(down, WirePoses.Kneel, Ease(t / 0.45f));
                pose = WirePose.Lerp(WirePoses.Kneel, pose, Ease((t - 0.55f) / 0.45f));
            }
            return pose;
        }

        /// <summary>Getting up: seconds since he started (below 0: he isn't), and how he went down.</summary>
        private float _getUp = -1f;
        private bool _wasDown, _downFolded, _walkOut;
        private const float GetUpSeconds = 0.9f;
    }
}
