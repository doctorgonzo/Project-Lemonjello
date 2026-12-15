using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Shared tracking and repair logic for the sample bots: remembers where the enemy was,
    /// keeps the radar on it, falls back to sweeping, and repairs the worst damaged part.
    /// </summary>
    public abstract class SampleBotBase : IBot
    {
        protected BotInfo Info;
        protected bool HasTarget;
        protected Vec2 TargetPos;
        protected Vec2 TargetVel;
        protected float LastSeenTime = -999f;

        public virtual void OnStart(BotInfo info) { Info = info; }

        /// <summary>Pickups seen on radar and not yet known to be gone.</summary>
        protected readonly System.Collections.Generic.List<Vec2> KnownPickups = new System.Collections.Generic.List<Vec2>();

        public void OnTick(ISensors s, IControls c)
        {
            Track(s, c);
            RememberPickups(s);
            Think(s, c);
            BreakAway(s, c);
            Unstick(s, c);
        }

        private float _breakUntil = -1f;
        private int _breakSide = 1;

        /// <summary>
        /// Sitting-duck rule: a robot stopped within range of the enemy takes extra damage after a short
        /// grace period. Well before that, slide sideways and back out of the clinch, then let Think resume.
        /// </summary>
        private void BreakAway(ISensors s, IControls c)
        {
            if (!s.CanMove) return;
            if (s.Time < _breakUntil || s.StillUpCloseSeconds > Info.SittingDuckGraceSeconds * 0.4f)
            {
                if (s.Time >= _breakUntil) { _breakUntil = s.Time + 0.9f; _breakSide = -_breakSide; }
                float away = HasTarget ? ArenaMath.AngleTo(TargetPos, s.Position) : s.Heading + 180f;
                float desired = Navigate(s, away + _breakSide * 60f);
                // Reverse out if the escape direction is behind us, otherwise drive out forward.
                bool behind = System.MathF.Abs(ArenaMath.AngleDelta(s.Heading, desired)) > 100f;
                if (behind)
                {
                    Steer(s, c, desired + 180f);
                    c.Throttle = -1f;
                }
                else
                {
                    Steer(s, c, desired);
                    c.Throttle = 1f;
                }
            }
        }

        // ------------------------------------------------------------ cover awareness

        /// <summary>True if a straight line from a to b passes through no cover (boxes grown by <paramref name="inflate"/>).</summary>
        protected bool ClearLine(Vec2 a, Vec2 b, float inflate = 4f)
        {
            foreach (ArenaRect r in Info.Cover)
                if (SegmentHitsBox(a, b, r.MinX - inflate, r.MinY - inflate, r.MaxX + inflate, r.MaxY + inflate)) return false;
            return true;
        }

        protected bool InCover(Vec2 p, float inflate)
        {
            foreach (ArenaRect r in Info.Cover)
                if (p.X > r.MinX - inflate && p.X < r.MaxX + inflate && p.Y > r.MinY - inflate && p.Y < r.MaxY + inflate) return true;
            return false;
        }

        private static bool SegmentHitsBox(Vec2 a, Vec2 b, float minX, float minY, float maxX, float maxY)
        {
            float t0 = 0f, t1 = 1f;
            float dx = b.X - a.X, dy = b.Y - a.Y;
            if (!Slab(a.X, dx, minX, maxX, ref t0, ref t1)) return false;
            if (!Slab(a.Y, dy, minY, maxY, ref t0, ref t1)) return false;
            return true;
        }

        private static bool Slab(float start, float d, float min, float max, ref float t0, ref float t1)
        {
            if (System.MathF.Abs(d) < 1e-6f) return start >= min && start <= max;
            float ta = (min - start) / d, tb = (max - start) / d;
            if (ta > tb) { float tmp = ta; ta = tb; tb = tmp; }
            t0 = System.MathF.Max(t0, ta);
            t1 = System.MathF.Min(t1, tb);
            return t0 <= t1;
        }

        private int _navSide = 1;

        /// <summary>
        /// Bends a desired heading so the robot drives around cover and away from the arena edge.
        /// Probes ahead; if the way is blocked, tries angles either side (sticking with the side that worked last).
        /// </summary>
        protected float Navigate(ISensors s, float desired)
        {
            desired = AvoidWalls(s, desired);
            const float look = 150f, inflate = 40f;
            if (ClearLine(s.Position, s.Position + Vec2.FromAngle(desired, look), inflate)) return desired;
            for (float step = 20f; step <= 140f; step += 20f)
            {
                for (int k = 0; k < 2; k++)
                {
                    int side = k == 0 ? _navSide : -_navSide;
                    float a = desired + side * step;
                    if (ClearLine(s.Position, s.Position + Vec2.FromAngle(a, look), inflate)) { _navSide = side; return a; }
                }
            }
            return desired + _navSide * 150f;
        }

        private Vec2 _spot;
        private float _spotUntil = -1f;

        /// <summary>
        /// A nearby spot with a clear shot at the target, roughly at the preferred range. Cached briefly so the
        /// robot commits to a flank instead of dithering.
        /// </summary>
        protected bool FindFiringSpot(ISensors s, Vec2 target, float preferredRange, out Vec2 spot)
        {
            if (s.Time < _spotUntil && ClearLine(_spot, target) && Vec2.Distance(s.Position, _spot) > 20f) { spot = _spot; return true; }
            float best = float.MaxValue;
            spot = s.Position;
            float[] radii = { 140f, 260f, 400f, 560f };
            foreach (float r in radii)
            {
                for (int i = 0; i < 16; i++)
                {
                    Vec2 p = s.Position + Vec2.FromAngle(i * 22.5f, r);
                    if (p.X < 60f || p.Y < 60f || p.X > Info.ArenaWidth - 60f || p.Y > Info.ArenaHeight - 60f) continue;
                    if (InCover(p, 45f) || !ClearLine(p, target)) continue;
                    float score = r + 0.4f * System.MathF.Abs(Vec2.Distance(p, target) - preferredRange);
                    if (score < best) { best = score; spot = p; }
                }
            }
            if (best == float.MaxValue) return false;
            _spot = spot;
            _spotUntil = s.Time + 1.5f;
            return true;
        }

        private int _stuckTicks;
        private float _unstickUntil = -1f;

        /// <summary>If the robot is pushing but not moving (wedged on cover), back off and turn for a moment.</summary>
        private void Unstick(ISensors s, IControls c)
        {
            if (s.Time < _unstickUntil)
            {
                c.Throttle = -1f;
                c.Turn = _navSide;
                return;
            }
            if (s.CanMove && c.Throttle > 0.5f && System.MathF.Abs(s.Speed) < 8f) _stuckTicks++;
            else _stuckTicks = 0;
            if (_stuckTicks > Info.TickRate / 2)
            {
                _stuckTicks = 0;
                _unstickUntil = s.Time + 0.6f;
                _navSide = -_navSide;
            }
        }

        private void RememberPickups(ISensors s)
        {
            // Forget pickups the radar is looking at that aren't there any more.
            for (int i = KnownPickups.Count - 1; i >= 0; i--)
            {
                Vec2 k = KnownPickups[i];
                if (!InRadar(s, k)) continue;
                bool stillThere = false;
                foreach (PickupInfo p in s.Pickups) if (Vec2.Distance(p.Position, k) < 2f) stillThere = true;
                if (!stillThere) KnownPickups.RemoveAt(i);
            }
            foreach (PickupInfo p in s.Pickups)
            {
                bool known = false;
                foreach (Vec2 k in KnownPickups) if (Vec2.Distance(p.Position, k) < 2f) known = true;
                if (!known) KnownPickups.Add(p.Position);
            }
        }

        private bool InRadar(ISensors s, Vec2 point)
        {
            float dist = Vec2.Distance(s.Position, point);
            if (dist > s.RadarRange) return false;
            return System.MathF.Abs(ArenaMath.AngleDelta(s.RadarHeading, ArenaMath.AngleTo(s.Position, point))) <= Info.RadarArc * 0.5f;
        }

        protected abstract void Think(ISensors s, IControls c);

        protected float SecondsSinceSeen(ISensors s) => s.Time - LastSeenTime;
        protected float PerTick(float ratePerSecond) => ratePerSecond / Info.TickRate;

        /// <summary>Where the target probably is now, extrapolated from the last sighting.</summary>
        protected Vec2 PredictedTarget(ISensors s) => TargetPos + TargetVel * SecondsSinceSeen(s);

        private void Track(ISensors s, IControls c)
        {
            if (s.Contacts.Count > 0)
            {
                RadarContact t = s.Contacts[0];
                HasTarget = true; TargetPos = t.Position; TargetVel = t.Velocity; LastSeenTime = s.Time;
            }
            else if (s.HitsTaken.Count > 0 && SecondsSinceSeen(s) > 1f)
            {
                // Can't see the shooter: guess it's 400 units back along the shot.
                HasTarget = true;
                TargetPos = s.Position + Vec2.FromAngle(s.HitsTaken[0].FromDirection, 400f);
                TargetVel = Vec2.Zero;
                LastSeenTime = s.Time - 0.5f;
            }

            if (HasTarget && SecondsSinceSeen(s) < 1.5f)
            {
                // Keep the radar on the target, wobbling slightly so the cone keeps finding it.
                float bearing = ArenaMath.AngleTo(s.Position, PredictedTarget(s));
                float wobble = (s.Tick % 30 < 15) ? 8f : -8f;
                c.RadarTurn = ArenaMath.TurnToward(s.RadarHeading, bearing + wobble, PerTick(Info.RadarSweepRate));
            }
            else
            {
                c.RadarTurn = 1f;
            }
        }

        /// <summary>Repairs the most damaged part below the threshold, if there's energy to spare.</summary>
        protected void ManageRepairs(ISensors s, IControls c, float threshold, float minEnergy, params PartId[] priority)
        {
            if (s.Energy < minEnergy) { c.Repair = null; return; }

            // Repairing blocks firing, so mid-fight only repair parts that are critical.
            bool inFight = HasTarget && SecondsSinceSeen(s) < 1.5f;
            float limit = inFight ? 0.3f : threshold;
            if (s.Repairing != null)
            {
                PartStatus cur = s.GetPart(s.Repairing.Value);
                bool keepGoing = inFight ? cur.Fraction < 0.45f : cur.Fraction < 0.95f;
                if (keepGoing) return;
            }

            PartId? best = null;
            foreach (PartId id in priority)
            {
                PartStatus p = s.GetPart(id);
                if (p.Damaged && p.Fraction < limit) { best = id; break; }
            }
            c.Repair = best;
        }

        /// <summary>Steers the hull toward an angle and returns how far off it was.</summary>
        protected float Steer(ISensors s, IControls c, float angle)
        {
            c.Turn = ArenaMath.TurnToward(s.Heading, angle, PerTick(Info.TurnRate));
            return ArenaMath.AngleDelta(s.Heading, angle);
        }

        /// <summary>Turns the turret toward an angle and returns how far off it is.</summary>
        protected float Aim(ISensors s, IControls c, float angle)
        {
            // The turret rides on the hull, so subtract the hull's own turn this tick.
            float hullTurn = c.Turn * PerTick(Info.TurnRate);
            float delta = ArenaMath.AngleDelta(s.TurretHeading, angle) - hullTurn;
            c.TurretTurn = ArenaMath.Clamp(delta / PerTick(Info.TurretTurnRate), -1f, 1f);
            return ArenaMath.AngleDelta(s.TurretHeading, angle);
        }

        /// <summary>The nearest pickup we know about, if any.</summary>
        protected bool NearestPickup(ISensors s, out Vec2 pos)
        {
            pos = Vec2.Zero;
            float best = float.MaxValue;
            foreach (Vec2 p in KnownPickups)
            {
                float d = Vec2.Distance(s.Position, p);
                if (d < best) { best = d; pos = p; }
            }
            return best < float.MaxValue;
        }

        private int _searchLeg;
        private float _searchPhaseStart = -1f;
        private bool _searchDriving;

        /// <summary>
        /// Hunts for an enemy that isn't on radar: drive a leg (short radar while moving),
        /// then stop for a full sweep (long radar), then the next leg.
        /// </summary>
        protected void Search(ISensors s, IControls c)
        {
            float sweepSeconds = 360f / Info.RadarSweepRate;
            if (_searchPhaseStart < 0f) { _searchPhaseStart = s.Time; _searchDriving = true; }
            float phaseLength = _searchDriving ? 1.6f : sweepSeconds + 0.2f;
            if (s.Time - _searchPhaseStart > phaseLength)
            {
                _searchDriving = !_searchDriving;
                _searchPhaseStart = s.Time;
                if (_searchDriving) _searchLeg++;
            }

            c.RadarTurn = 1f;
            if (!_searchDriving) { c.Throttle = 0f; c.Turn = 0f; return; }

            // Legs zig-zag across the arena toward the far side, then come back.
            float w = Info.ArenaWidth, h = Info.ArenaHeight;
            float fx = (_searchLeg % 6) / 5f;
            if (Info.RobotIndex == 1) fx = 1f - fx;
            Vec2 goal = new Vec2(w * (0.2f + 0.6f * fx), (_searchLeg % 2 == 0) ? h * 0.3f : h * 0.7f);
            Steer(s, c, Navigate(s, ArenaMath.AngleTo(s.Position, goal)));
            c.Throttle = 1f;
        }

        /// <summary>Bends a desired heading away from nearby walls.</summary>
        protected float AvoidWalls(ISensors s, float desired)
        {
            const float margin = 110f;
            Vec2 p = s.Position;
            bool near = p.X < margin || p.Y < margin || p.X > Info.ArenaWidth - margin || p.Y > Info.ArenaHeight - margin;
            if (!near) return desired;
            float toCenter = ArenaMath.AngleTo(p, new Vec2(Info.ArenaWidth * 0.5f, Info.ArenaHeight * 0.5f));
            return ArenaMath.NormalizeAngle(desired + ArenaMath.AngleDelta(desired, toCenter) * 0.7f);
        }
    }
}
