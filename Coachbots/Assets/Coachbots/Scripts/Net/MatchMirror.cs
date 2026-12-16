using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Sim;

namespace Coachbots.Net
{
    /// <summary>
    /// A client's copy of a server match. It holds a real <see cref="Sim.Match"/> (so everything that draws a local match
    /// draws this one unchanged), but never steps it: frames from the server are copied in. Between two frames
    /// (3 ticks apart) positions and angles are interpolated tick by tick, and each event is added on its own tick.
    /// </summary>
    public sealed class MatchMirror
    {
        private sealed class IdleBot : IBot
        {
            public void OnStart(BotInfo info) { }
            public void OnTick(ISensors sensors, IControls controls) { }
        }

        private readonly List<Frame> _frames = new List<Frame>();
        private MatchEndInfo _end;
        private int _eventFrame = -1, _eventIndex; // next streamed event to add: frame and index within it

        public Match Match { get; }
        public MatchStartInfo Start { get; }
        /// <summary>True once the first frame has been copied in; before that the match has nothing to show.</summary>
        public bool HasState { get; private set; }
        /// <summary>Tick of the newest frame received, or -1.</summary>
        public int LatestTick => _frames.Count > 0 ? _frames[_frames.Count - 1].Tick : -1;
        /// <summary>Ticks received but not yet shown.</summary>
        public int Buffered => HasState ? LatestTick - Match.Tick : 0;
        public bool EndReceived => _end != null;

        public MatchMirror(MatchStartInfo start)
        {
            Start = start;
            MatchSettings s = start.Settings;
            int n = start.Names.Length;
            var bots = new IBot[n];
            var chassis = new ChassisType?[n];
            for (int i = 0; i < n; i++) { bots[i] = new IdleBot(); chassis[i] = start.Chassis[i]; }
            Match = new Match(MatchSetup.Config(s), s.Seed, bots, start.Names, chassis);
            Match.MirrorEvents.Clear();
            Match.MirrorProjectiles.Clear();
            Match.MirrorPickups.Clear();
            Match.MirrorDrones.Clear();
        }

        public void Push(Frame f)
        {
            if (f.Tick <= LatestTick) return;
            _frames.Add(f);
            if (!HasState)
            {
                // First frame (tick 0, or wherever a late watcher joined): show it as it is.
                _eventFrame = 0; _eventIndex = 0;
                ApplyExact(f);
                AddEventsUpTo(f.Tick);
                HasState = true;
                CheckEnd();
            }
        }

        public void PushEnd(MatchEndInfo end)
        {
            _end = end;
            CheckEnd();
        }

        /// <summary>Moves the copy on by one tick. False when the next frame hasn't arrived yet (or the match is over).</summary>
        public bool Advance()
        {
            if (!HasState || Match.IsOver || LatestTick <= Match.Tick) return false;
            int t = Match.Tick + 1;
            // Drop frames before the one at or below the current tick; keep that one as the interpolation start.
            int a = 0;
            while (a + 1 < _frames.Count && _frames[a + 1].Tick <= Match.Tick) a++;
            if (a > 0) { _frames.RemoveRange(0, a); _eventFrame -= a; if (_eventFrame < 0) { _eventFrame = 0; _eventIndex = 0; } }
            Frame from = _frames[0];
            int b = 1;
            while (_frames[b].Tick < t) b++;
            Frame to = _frames[b];
            if (to.Tick == t) ApplyExact(to);
            else ApplyBetween(from, to, (t - from.Tick) / (float)(to.Tick - from.Tick), t - from.Tick);
            Match.MirrorSetTick(t);
            AddEventsUpTo(t);
            CheckEnd();
            return true;
        }

        private void CheckEnd()
        {
            if (_end == null || Match.IsOver || !HasState || Match.Tick < LatestTick) return;
            Match.MirrorEnd(new MatchResult { Winner = _end.Winner, Reason = _end.Reason, Ticks = _end.Ticks, Seconds = _end.Ticks * Match.Config.Dt });
        }

        private void AddEventsUpTo(int tick)
        {
            while (_eventFrame >= 0 && _eventFrame < _frames.Count)
            {
                SimEvent[] ev = _frames[_eventFrame].Events;
                while (_eventIndex < ev.Length && ev[_eventIndex].Tick <= tick) Match.MirrorEvents.Add(ev[_eventIndex++]);
                if (_eventIndex < ev.Length) return;
                if (_frames[_eventFrame].Tick > tick) return;
                _eventFrame++; _eventIndex = 0;
            }
        }

        // ------------------------------------------------------------------ copying state in

        private void ApplyExact(Frame f)
        {
            Match.MirrorSetTick(f.Tick);
            for (int i = 0; i < f.Robots.Length && i < Match.Robots.Count; i++) SetRobot(Match.Robots[i], f.Robots[i], f.Robots[i], 0f);
            SetProjectiles(f, 0);
            SetPickups(f);
            SetDrones(f, f, 0f);
        }

        private void ApplyBetween(Frame a, Frame b, float alpha, int ticksAfterA)
        {
            for (int i = 0; i < a.Robots.Length && i < Match.Robots.Count; i++) SetRobot(Match.Robots[i], a.Robots[i], b.Robots[i], alpha);
            SetProjectiles(a, ticksAfterA);
            SetPickups(a);
            SetDrones(a, b, alpha);
        }

        private static float LerpAngle(float a, float b, float t) => ArenaMath.NormalizeAngle(a + ArenaMath.NormalizeAngle(b - a) * t);

        private static Vec2 Lerp(Vec2 a, Vec2 b, float t) => new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        private static void SetRobot(Robot r, RobotState a, RobotState b, float t)
        {
            // Smooth values blend; everything that changes in steps (parts, flags) holds until the next frame.
            r.Position = Lerp(a.Position, b.Position, t);
            r.Heading = LerpAngle(a.Heading, b.Heading, t);
            r.Speed = a.Speed + (b.Speed - a.Speed) * t;
            r.TurretRelative = ArenaMath.NormalizeAngle(LerpAngle(a.Turret, b.Turret, t) - r.Heading);
            r.RadarRelative = ArenaMath.NormalizeAngle(LerpAngle(a.Radar, b.Radar, t) - r.Heading);
            r.Energy = a.Energy + (b.Energy - a.Energy) * t;
            r.StillUpCloseSeconds = a.StillUpClose + (b.StillUpClose - a.StillUpClose) * t;
            RobotState d = t >= 1f ? b : a;
            r.SittingDuck = d.SittingDuck;
            r.Repairing = d.Repairing >= 0 ? (PartId?)d.Repairing : null;
            for (int p = 0; p < Robot.PartCount && p < r.Parts.Count; p++)
            {
                r.Parts[p].Health = d.PartHealth[p];
                r.Parts[p].Armor = d.PartArmor[p];
            }
        }

        private void SetProjectiles(Frame f, int ticksAhead)
        {
            List<Projectile> list = Match.MirrorProjectiles;
            float dt = Match.Config.Dt * ticksAhead;
            Resize(list, f.Projectiles.Length, () => new Projectile());
            for (int i = 0; i < f.Projectiles.Length; i++)
            {
                ProjectileState s = f.Projectiles[i];
                Projectile p = list[i];
                p.Owner = s.Owner; p.Weapon = s.Weapon; p.Velocity = s.Velocity;
                p.Position = new Vec2(s.Position.X + s.Velocity.X * dt, s.Position.Y + s.Velocity.Y * dt);
            }
        }

        private void SetPickups(Frame f)
        {
            List<Pickup> list = Match.MirrorPickups;
            Resize(list, f.Pickups.Length, () => new Pickup());
            for (int i = 0; i < f.Pickups.Length; i++) { list[i].Position = f.Pickups[i].Position; list[i].Energy = f.Pickups[i].Energy; }
        }

        private void SetDrones(Frame a, Frame b, float t)
        {
            List<Drone> list = Match.MirrorDrones;
            Resize(list, a.Drones.Length, () => new Drone());
            for (int i = 0; i < a.Drones.Length; i++)
            {
                DroneState s = a.Drones[i], e = s;
                foreach (DroneState o in b.Drones) if (o.Id == s.Id) { e = o; break; }
                Drone d = list[i];
                DroneState h = t >= 1f ? e : s;
                d.Id = s.Id;
                d.Position = Lerp(s.Position, e.Position, t);
                d.Velocity = Lerp(s.Velocity, e.Velocity, t);
                d.GunHeading = LerpAngle(s.GunHeading, e.GunHeading, t);
                d.Health = h.Health; d.MaxHealth = h.MaxHealth; d.Target = h.Target;
            }
        }

        private static void Resize<T>(List<T> list, int n, Func<T> make)
        {
            while (list.Count > n) list.RemoveAt(list.Count - 1);
            while (list.Count < n) list.Add(make());
        }
    }
}
