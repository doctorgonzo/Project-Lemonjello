using Coachbots.Api;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// What the new player decisions put on the arena (designer 2026-12-16; every look here is my call, flagged):
    /// - Mines: small owner-coloured discs; unarmed ones blink fast, armed ones pulse slowly. Enemy mines show only once
    ///   this client knows them (revealed). A trigger throws a burst and tread sparks, and the victim shows SLOWED briefly.
    /// - Friendly drones: drawn in their owner's colour with a "+" frame and a halo (neutral drones are a red "X"), a
    ///   summon burst when called and a fade over their last second.
    /// - The zone: a circle with a pulsing outline, filled with the holder's colour (neutral and CONTESTED when two sides
    ///   are inside). Before each jump a ring shrinks onto the centre with a countdown, and a dashed ghost marks where it
    ///   goes next when the sim says. Hold progress shows under each robot's HUD panel; a zone win gets a ZONE HELD banner.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        /// <summary>Seconds before a zone jump during which the move warning shows.</summary>
        private const float ZoneWarnSeconds = 1.5f;

        private readonly float[] _slowedUntil = new float[4];
        private float _zoneAppearedAt = -99f, _zoneMovedAt = -99f;
        private Vector2 _zoneFrom;
        private float _zoneFromRadius;

        private void ResetField()
        {
            for (int i = 0; i < _slowedUntil.Length; i++) _slowedUntil[i] = -99f;
            _zoneAppearedAt = _zoneMovedAt = -99f;
            ResetDecisionState();
        }

        // ------------------------------------------------------------ sides

        /// <summary>The robot this client plays for (offline the cyan robot, online your seat), or -1 for a watcher.</summary>
        private int ViewerRobot => Online ? _myRobot : _screen == NetScreen.None ? HumanRobot : -1;

        /// <summary>A robot's side: its team in 2v2, otherwise itself.</summary>
        private int SideOf(int robot) => robot < 0 || robot >= _match.Robots.Count ? -1 : _match.Robots[robot].Team;

        private string ZoneSideName(int side) => side < 0 ? "" : _match.Teams ? (side == 0 ? "CYAN TEAM" : "MAGENTA TEAM") : Name(side);

        private bool Friendly(int robot, int viewer) => viewer >= 0 && robot >= 0 && SideOf(robot) == SideOf(viewer);

        // ------------------------------------------------------------ events

        /// <summary>Effects and feed lines for the new events (called from ProcessEvents for every event).</summary>
        private void OnFieldEvent(SimEvent e)
        {
            Vector2 p = V(e.Position);
            switch (e.Type)
            {
                case SimEventType.MineDropped:
                    // Only the dropper's side sees it go down (no feed line: presses stay hidden).
                    if (Online || Friendly(e.Robot, ViewerRobot) || ViewerRobot < 0)
                        _fx.Add(new Fx(FxType.Ring, p, Now, 0.4f) { Color = e.Robot >= 0 && e.Robot < NeonPalette.Teams.Length ? NeonPalette.Teams[e.Robot] : NeonPalette.Text });
                    break;
                case SimEventType.MineTriggered:
                {
                    int victim = e.Robot;
                    _fx.Add(new Fx(FxType.Spark, p, Now, 0.35f) { Big = true });
                    _fx.Add(new Fx(FxType.Ring, p, Now, 0.6f) { Color = NeonPalette.Red });
                    _fx.Add(new Fx(FxType.Ring, p, Now, 0.9f) { Color = NeonPalette.Amber });
                    _particles.Burst(p, 30f, 34, NeonPalette.Amber);
                    _particles.HitSparks(p, Random.Range(0f, 360f), 14, 260f, NeonPalette.Spark);
                    if (victim >= 0 && victim < _match.Robots.Count)
                    {
                        Robot r = _match.Robots[victim];
                        foreach (PartId tread in new[] { PartId.TreadLeft, PartId.TreadRight })
                            if (r.Part(tread).Mounted) _particles.HitSparks(PartWorldPosition(r, tread), Random.Range(0f, 360f), 8, 220f, NeonPalette.Spark);
                        _slowedUntil[victim] = Now + MineSlowSeconds;
                        Popup card = _popups.Push(victim, "mine", 1.8f, Now, 3);
                        if (card != null)
                        {
                            card.Boxed = true;
                            card.Accent = NeonPalette.Red;
                            card.Lines.Clear();
                            card.Lines.Add(new PopupLine("MINE HIT", 12f, NeonPalette.Red));
                            card.Lines.Add(new PopupLine("TREADS DAMAGED  ·  SLOWED", 8.5f, NeonPalette.Amber));
                        }
                        string owner = e.OtherRobot >= 0 && e.OtherRobot != victim ? $" ({Name(e.OtherRobot)}'S)" : "";
                        AddFeed(e, $"{Name(victim)} HIT A MINE{owner}", NeonPalette.Red);
                    }
                    break;
                }
                case SimEventType.DroneCalled:
                {
                    Color c = e.Robot >= 0 && e.Robot < NeonPalette.Teams.Length ? NeonPalette.Teams[e.Robot] : NeonPalette.Bright;
                    _fx.Add(new Fx(FxType.Ring, p, Now, 0.6f) { Color = c });
                    _fx.Add(new Fx(FxType.Ring, p, Now, 1.0f) { Color = NeonPalette.Bright });
                    _particles.Burst(p, 26f, 30, c);
                    if (e.Robot >= 0) AddFeed(e, $"{Name(e.Robot)} CALLED A DRONE", c);
                    break;
                }
                case SimEventType.DroneExpired:
                    _fx.Add(new Fx(FxType.Ring, p, Now, 0.6f) { Color = e.Robot >= 0 && e.Robot < NeonPalette.Teams.Length ? NeonPalette.Teams[e.Robot] : NeonPalette.Text });
                    break;
                case SimEventType.ZoneAppeared:
                    _zoneAppearedAt = Now;
                    _fx.Add(new Fx(FxType.Ring, p, Now, 0.9f) { Color = NeonPalette.Bright });
                    break;
                case SimEventType.ZoneMoved:
                {
                    Zone z = _match.Zone;
                    _zoneMovedAt = Now;
                    _fx.Add(new Fx(FxType.Ring, p, Now, 0.7f) { Color = NeonPalette.Bright });
                    if (z != null) _particles.Burst(V(z.Center), z.Radius * 0.5f, 24, NeonPalette.WithAlpha(NeonPalette.Bright, 0.7f));
                    break;
                }
            }
        }

        /// <summary>The robot that called drone <paramref name="id"/>, or -1 for a hostile drone (or one that's gone).</summary>
        private int DroneOwnerById(int id)
        {
            foreach (Drone d in _match.Drones) if (d.Id == id) return d.Owner;
            return -1;
        }

        private float MineSlowSeconds => Mathf.Max(0.3f, _match.Config.MineSlowSeconds);

        // ------------------------------------------------------------ mines

        /// <summary>
        /// Online the server sends only the mines this player may see, so all of them are drawn. Offline the match holds
        /// every mine: your side's always show, the others only once revealed (my call, flagged: watchers see them all).
        /// </summary>
        private bool MineVisible(Mine m) => Online || ViewerRobot < 0 || m.KnownTo(SideOf(ViewerRobot));

        private void DrawMines()
        {
            float t = Time.unscaledTime;
            foreach (Mine m in _match.Mines)
            {
                if (!MineVisible(m)) continue;
                Vector2 c = V(m.Position);
                Color team = m.Owner >= 0 && m.Owner < NeonPalette.Teams.Length ? NeonPalette.Teams[m.Owner] : NeonPalette.Red;
                bool enemy = ViewerRobot >= 0 && m.Team != SideOf(ViewerRobot);
                if (!m.Armed)
                {
                    // Arming: a fast dim blink.
                    bool on = Mathf.Repeat(t * 6f, 1f) < 0.5f;
                    _canvas.Circle(c, 6f, 1.2f, NeonPalette.WithAlpha(team, on ? 0.8f : 0.2f), on ? 0.6f : 0f, 12);
                    if (on) _canvas.FillCircle(c, 2.5f, NeonPalette.WithAlpha(team, 0.8f), 8);
                    continue;
                }
                float pulse = 0.6f + 0.4f * Mathf.Sin(t * 3f + m.Position.X * 0.05f);
                _canvas.FillCircle(c, 4f, NeonPalette.WithAlpha(team, 0.35f + 0.4f * pulse), 10);
                _canvas.Circle(c, 7f, 1.4f, NeonPalette.WithAlpha(team, 0.9f), 0.6f * pulse, 14);
                for (int k = 0; k < 4; k++)
                {
                    Vector2 d = NeonCanvas.Dir(45f + k * 90f);
                    _canvas.Line(c + d * 7f, c + d * 10f, 1.2f, NeonPalette.WithAlpha(team, 0.8f), 0.3f);
                }
                // Someone else's mine you've spotted: a red warning ring so it reads as a hazard.
                if (enemy) _canvas.Circle(c, 13f, 1f, NeonPalette.WithAlpha(NeonPalette.Red, 0.35f + 0.35f * pulse), 0.4f, 18);
            }
        }

        /// <summary>A brief SLOWED effect on a robot that just hit a mine: amber drag chevrons and a jittering ring.</summary>
        private void DrawSlowed(Robot r)
        {
            if (!r.Alive || r.Index >= _slowedUntil.Length) return;
            // The sim's slow when it's known (offline, or mirrored); the mine hit's own timer otherwise.
            float left = Mathf.Max(r.SlowTicksLeft * _match.Config.Dt, _slowedUntil[r.Index] - Now);
            if (left <= 0f) return;
            float fade = Mathf.Clamp01(left / 0.4f);
            Vector2 pos = V(r.Position);
            Color c = NeonPalette.Amber;
            float jitter = Mathf.Sin(Time.unscaledTime * 40f) * 1.5f;
            _canvas.Circle(pos, 30f + jitter, 1.4f, NeonPalette.WithAlpha(c, 0.6f * fade), 0.6f, 28);
            Vector2 back = -NeonCanvas.Dir(r.Heading), side = new Vector2(-back.y, back.x);
            for (int k = 0; k < 3; k++)
            {
                Vector2 tip = pos + back * (34f + k * 8f);
                _canvas.Line(tip, tip + back * 5f + side * 6f, 1.6f, NeonPalette.WithAlpha(c, (0.8f - k * 0.2f) * fade), 0.5f);
                _canvas.Line(tip, tip + back * 5f - side * 6f, 1.6f, NeonPalette.WithAlpha(c, (0.8f - k * 0.2f) * fade), 0.5f);
            }
            _labels.Add("slow" + r.Index, "SLOWED", pos + new Vector2(0f, 70f), 8f, NeonPalette.WithAlpha(c, fade), TextAlign.Center, 0.5f, 4, pos);
        }

        // ------------------------------------------------------------ friendly drones

        /// <summary>Colour, fade and frame angle of a drone: neutral red X, or its owner's colour with a "+" frame.</summary>
        private void DroneLook(Drone d, out Color c, out float fade, out float frame, out bool friendly)
        {
            friendly = d.Owner >= 0 && d.Owner < NeonPalette.Teams.Length;
            c = friendly ? NeonPalette.Teams[d.Owner] : NeonPalette.Drone;
            fade = friendly ? Mathf.Clamp01(CalledDroneLeft(d) / 1f) : 1f;
            frame = friendly ? 0f : 45f;
        }

        /// <summary>The extras a friendly drone gets: a halo ring, its time left as an arc, and its owner's tag.</summary>
        private void DrawFriendlyDroneExtras(Drone d, Vector2 c, Color team)
        {
            float rad = _cfg.DroneRadius;
            float pulse = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 5f);
            _canvas.Circle(c, rad + 4f, 1.6f, NeonPalette.WithAlpha(team, 0.5f * pulse), 0.8f, 24);
            float left = CalledDroneLeft(d);
            float frac = Mathf.Clamp01(left / DroneLifetime);
            _canvas.Arc(c, rad + 14f, 90f, 90f + 360f * frac, 1.4f, NeonPalette.WithAlpha(team, 0.7f), 0.4f, 28);
            _labels.Add("fdrone" + d.Id, $"{Name(d.Owner)} DRONE {left:0}S", c + new Vector2(0f, rad + 24f), 7.5f, NeonPalette.WithAlpha(team, 0.85f), TextAlign.Center, 0.3f, 3, c);
        }

        // ------------------------------------------------------------ the zone

        /// <summary>Which side holds the zone (-1 nobody, -2 contested), from who is inside it right now.</summary>
        /// <remarks>Worked out from positions (the sim's rule: a living robot's centre inside), so a mirror needs nothing extra.</remarks>
        /// <summary>The side holding the zone as the sim decides it (also on online mirrors): -1 empty, -2 contested.</summary>
        private int ZoneSideInside(Zone z) => _match.ZoneContested ? -2 : _match.ZoneHolder;

        private float ZoneHoldTotal => Mathf.Max(0.1f, _match.Config.ZoneHoldToWin);

        /// <summary>Seconds of hold a side has banked toward a zone win.</summary>
        private float ZoneHoldOf(int side) => side < 0 ? 0f : _match.ZoneHold(side);

        private void DrawZone()
        {
            Zone z = _match.Zone;
            if (z == null) return;
            float t = Time.unscaledTime;
            Vector2 c = V(z.Center);
            float grow = Mathf.Clamp01((Now - _zoneAppearedAt) / 0.6f);
            float rad = z.Radius * (_zoneAppearedAt > -50f ? Mathf.SmoothStep(0f, 1f, grow) : 1f);
            int side = ZoneSideInside(z);
            bool contested = side == -2;
            Color tint = side >= 0 ? SideColor(side) : NeonPalette.Text; // neutral when empty or contested
            float pulse = 0.55f + 0.45f * Mathf.Sin(t * 3.2f);

            // The old spot fades out for a moment after a jump.
            float sinceMove = Now - _zoneMovedAt;
            if (sinceMove >= 0f && sinceMove < 0.6f)
                _canvas.Circle(_zoneFrom, _zoneFromRadius * (1f + sinceMove * 0.4f), 1.4f, NeonPalette.WithAlpha(NeonPalette.Bright, 0.5f * (1f - sinceMove / 0.6f)), 0.4f, 64);
            else { _zoneFrom = c; _zoneFromRadius = z.Radius; } // remember the spot until the next jump

            _canvas.FillCircle(c, rad, NeonPalette.WithAlpha(tint, side >= 0 ? 0.08f : 0.04f), 64);
            _canvas.Circle(c, rad, 2.2f, NeonPalette.WithAlpha(tint, 0.5f + 0.4f * pulse), 0.6f + 0.6f * pulse, 72);
            _canvas.Circle(c, rad - 6f, 1f, NeonPalette.WithAlpha(tint, 0.18f), 0f, 64);

            // Move warning: a ring shrinking onto the centre plus a countdown, and a ghost of the next spot if known.
            float toMove = _match.ZoneSecondsToMove;
            if (toMove > 0f && toMove <= ZoneWarnSeconds)
            {
                float k = toMove / ZoneWarnSeconds;
                bool blink = Mathf.Repeat(t * 5f, 1f) < 0.6f;
                _canvas.Circle(c, rad * k, 1.8f, NeonPalette.WithAlpha(NeonPalette.Amber, blink ? 0.9f : 0.4f), 0.8f, 56);
                _canvas.Text($"MOVING {toMove:0.0}", c + new Vector2(0f, -rad - 16f), 9f, NeonPalette.Amber, TextAlign.Center, 0.6f);
                // No ghost of the next spot: the sim keeps it secret until the jump (it isn't exposed).
                DrawDashedCircle(c, rad + 8f, NeonPalette.WithAlpha(NeonPalette.Amber, blink ? 0.5f : 0.2f));
            }

            // Centre label: who holds it, CONTESTED, or just ZONE.
            string label;
            Color lc;
            if (contested) { label = "CONTESTED"; lc = NeonPalette.WithAlpha(NeonPalette.Amber, 0.6f + 0.4f * pulse); }
            else if (side >= 0) { label = $"{ZoneSideName(side)} {ZoneHoldOf(side):0.0}/{ZoneHoldTotal:0}"; lc = tint; }
            else { label = "ZONE"; lc = NeonPalette.WithAlpha(NeonPalette.Text, 0.7f); }
            _labels.Add("zone", label, c + new Vector2(0f, rad + 8f), 9f, lc, TextAlign.Center, 0.5f, 5, c);
            if (Now - _zoneAppearedAt < 2.5f)
                _canvas.Text("ZONE ONLINE", c + new Vector2(0f, -5f), 14f, NeonPalette.WithAlpha(NeonPalette.Bright, Mathf.Clamp01(2.5f - (Now - _zoneAppearedAt))), TextAlign.Center, 1f);
        }

        private void DrawDashedCircle(Vector2 c, float r, Color color)
        {
            const int dashes = 24;
            for (int k = 0; k < dashes; k++)
            {
                float a0 = k * 360f / dashes;
                _canvas.Arc(c, r, a0, a0 + 360f / dashes * 0.55f, 1.4f, color, 0.4f, 4);
            }
        }

        /// <summary>A side's zone hold under (or in) a HUD panel: label and a 0-15 s bar, visible to everyone.</summary>
        private void DrawZoneHold(Robot r, Vector2 at, float width, float size)
        {
            if (_match.Zone == null && !ZoneEverHeld()) return;
            int side = SideOf(r.Index);
            float hold = ZoneHoldOf(side);
            float frac = Mathf.Clamp01(hold / ZoneHoldTotal);
            Color team = SideColor(side);
            Zone z = _match.Zone;
            int inside = z != null ? ZoneSideInside(z) : -1;
            bool holding = inside == side;
            Color c = frac <= 0f ? NeonPalette.TextDim : team;
            string state = holding ? "  HOLDING" : inside == -2 && hold > 0f ? "  CONTESTED" : "";
            _canvas.Text($"ZONE {hold:0.0}/{ZoneHoldTotal:0} S{state}", at + new Vector2(0f, 5f), size, c, TextAlign.Left, holding ? 0.5f : 0.2f);
            Vector2 bMin = at + new Vector2(0f, -3f), bMax = at + new Vector2(width, 1f);
            _canvas.Rect(bMin, bMax, 0.8f, NeonPalette.WithAlpha(c, 0.5f), 0f);
            if (frac > 0f) _canvas.FillRect(bMin, new Vector2(bMin.x + width * frac, bMax.y), NeonPalette.WithAlpha(team, holding ? 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 6f) : 0.8f));
        }

        private bool ZoneEverHeld()
        {
            for (int i = 0; i < _match.Robots.Count; i++)
                if (ZoneHoldOf(SideOf(i)) > 0f) return true;
            return false;
        }

        /// <summary>True when the finished match was won by holding the zone.</summary>
        private bool WonByZone => _match.IsOver && _match.Result != null && _match.Result.ByZone;

        /// <summary>The ZONE HELD ribbon on the end-of-round card.</summary>
        private void DrawZoneWinRibbon(Vector2 center, Color c)
        {
            if (!WonByZone) return;
            float pulse = 0.7f + 0.3f * Mathf.Sin(Time.unscaledTime * 4f);
            _canvas.Text("ZONE HELD", center + new Vector2(0f, 56f), 11f, NeonPalette.WithAlpha(c, pulse), TextAlign.Center, 0.9f);
        }
    }
}
