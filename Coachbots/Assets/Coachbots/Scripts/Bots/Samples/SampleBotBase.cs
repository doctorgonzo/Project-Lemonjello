using Coachbots.Api;

namespace Coachbots.Bots.Samples
{
    /// <summary>
    /// Shared tracking and repair logic for the sample bots: remembers where the enemy was,
    /// keeps the radar on it, falls back to sweeping, repairs the worst damaged part, and shoots away cover
    /// that has blocked its shot at an enemy for a while (BlastCover).
    /// </summary>
    public abstract class SampleBotBase : IBot
    {
        protected BotInfo Info;
        protected bool HasTarget;
        protected Vec2 TargetPos;
        protected Vec2 TargetVel;
        protected float TargetHeading;
        protected float LastSeenTime = -999f;
        /// <summary>Robot index of the enemy being tracked, or -1. With several enemies it sticks to one while it can see it.</summary>
        protected int TargetIndex = -1;

        public virtual void OnStart(BotInfo info) { Info = info; }

        /// <summary>Pickups seen on radar and not yet known to be gone.</summary>
        protected readonly System.Collections.Generic.List<Vec2> KnownPickups = new System.Collections.Generic.List<Vec2>();

        public void OnTick(ISensors s, IControls c)
        {
            Track(s, c);
            NoteLooked(s);
            RememberPickups(s);
            _orders = s.Orders;
            Think(s, c);
            FollowOrders(s, c);
            BlastCover(s, c);
            ShootDrones(s, c);
            BreakAway(s, c);
            Unstick(s, c);
        }

        // ------------------------------------------------------------ coach orders

        /// <summary>The range this bot normally fights at. Range orders scale the bot's distances by ordered / MainRange.</summary>
        protected virtual float MainRange => 400f;

        /// <summary>
        /// One of this bot's distances, adjusted for the coach's orders: an ordered range scales it (so the bot's
        /// own spacing keeps its shape), Aggressive shrinks it, Cautious stretches it.
        /// </summary>
        protected float Range(float own)
        {
            CoachOrders o = _orders;
            if (o == null) return own;
            if (o.PreferredRange > 0f) return own * (o.PreferredRange / MainRange);
            if (o.Stance == Stance.Aggressive) return own * 0.6f;
            if (o.Stance == Stance.Cautious) return own * 1.35f;
            return own;
        }

        /// <summary>
        /// Which way to circle, as the sign used in "bearing to enemy + side * 90": +1 circles clockwise around the
        /// enemy, -1 counter-clockwise. The coach's flank order wins over the bot's own choice (left = counter-clockwise).
        /// </summary>
        protected int Side(int own)
        {
            if (_orders?.Flank == FlankSide.Left) return -1;
            if (_orders?.Flank == FlankSide.Right) return 1;
            return own >= 0 ? 1 : -1;
        }

        /// <summary>Whether to go for a pickup, given the energy level the bot would normally go at. Coach orders can force or forbid it.</summary>
        protected bool WantPickup(ISensors s, float ownEnergyThreshold)
        {
            if (_orders?.Pickups == PickupPolicy.Ignore) return false;
            if (_orders?.Pickups == PickupPolicy.Chase) return s.Energy < Info.MaxEnergy * 0.85f;
            return s.Energy < ownEnergyThreshold;
        }

        private CoachOrders _orders;
        private int _ordersSeen;
        private bool _retreating;
        private Vec2 _coverSpot;
        private bool _hasCoverSpot;
        private float _coverUntil = -1f;

        /// <summary>
        /// After Think: orders that override where the robot drives. Retreat first (integrity below the ordered
        /// level: get to cover and repair), then ducking into cover while the main gun reloads, then working
        /// round to the ordered enemy part. Aiming and firing stay as Think set them.
        /// </summary>
        private void FollowOrders(ISensors s, IControls c)
        {
            _orders = s.Orders;
            _hiding = false;
            if (s.Orders.Version != _ordersSeen)
            {
                _ordersSeen = s.Orders.Version;
                _hasCoverSpot = false; _retreating = false;
                if (!string.IsNullOrEmpty(s.Orders.Note)) c.Log("Coach: " + s.Orders.Note + " -> " + s.Orders);
            }
            if (!s.CanMove) return;
            bool zone = WantZone(s);
            if (!HasTarget) { if (zone) HoldZone(s, c); else ChasePickup(s, c); return; }
            CoachOrders o = s.Orders;
            Vec2 enemy = PredictedTarget(s);
            // The enemy close to winning on the zone: get in there before anything else, retreat included.
            if (zone && s.Zone.EnemyHold >= s.Zone.HoldToWin * 0.6f) { HoldZone(s, c); return; }

            // Retreat and repair, with a little hysteresis so it doesn't flicker at the threshold.
            // Destroyed parts can't be repaired, so once nothing left is worth repairing the retreat ends either way.
            float retreatAt = o.RetreatBelow > 0f ? o.RetreatBelow : (o.Stance == Stance.Cautious ? 0.5f : 0f);
            bool worthRepairing = SomethingToRepair(s);
            if (retreatAt > 0f)
            {
                if (s.Integrity < retreatAt && worthRepairing && s.Energy >= 5f) _retreating = true;
                else if (s.Integrity > retreatAt + 0.12f || s.Energy < 5f || !worthRepairing) _retreating = false;
            }
            else _retreating = false;
            if (_retreating)
            {
                // Out of sight in cover it is safe to repair anything, not just critical parts.
                if (TakeCover(s, c, enemy)) ManageRepairs(s, c, 0.95f, 3f, true, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun, PartId.SecondMainGun, PartId.MachineGun, PartId.Radar);
                return;
            }

            // The zone (ordered, or the bot's own call): stand in it and fight from there.
            if (zone) { HoldZone(s, c); return; }

            // A "chase pickups" order beats the urge to fight: drive for the pickup (the turret keeps aiming and firing).
            if (ChasePickup(s, c)) return;

            // Hug cover: duck out of sight while the main gun reloads.
            bool reloading = Info.Loadout.HasMainGun && s.MainGunCooldown > 0.3f;
            if (o.Cover == CoverUse.HugCover && reloading && SecondsSinceSeen(s) < 2f)
            {
                TakeCover(s, c, enemy);
                return;
            }

            // Go after a part: get behind it for the rear hull, beside it for a tread, in front for the guns/front hull.
            if (o.TargetPart != null && SecondsSinceSeen(s) < 1.5f)
            {
                float rel;
                switch (o.TargetPart.Value)
                {
                    case PartId.RearHull: rel = 180f; break;
                    case PartId.TreadLeft: rel = 90f; break;
                    case PartId.TreadRight: rel = -90f; break;
                    default: rel = 0f; break;
                }
                float range = Range(MainRange) * 0.8f;
                float around = ArenaMath.AngleDelta(ArenaMath.AngleTo(enemy, s.Position), TargetHeading + rel); // >0: need to go counter-clockwise
                float steerTo;
                if (System.MathF.Abs(around) > 35f)
                {
                    // Circle round at range, the short way, instead of cutting across the enemy's guns.
                    steerTo = Orbit(s, enemy, range, around > 0f ? -1 : 1);
                }
                else
                {
                    Vec2 spot = enemy + Vec2.FromAngle(TargetHeading + rel, range);
                    if (Vec2.Distance(s.Position, spot) < 60f) return;
                    steerTo = GoTo(s, spot);
                }
                float toff = Steer(s, c, steerTo);
                c.Throttle = System.MathF.Abs(toff) < 70f ? 1f : 0.4f;
                return;
            }

            KeepRangeAndFlank(s, c, enemy);
        }

        /// <summary>
        /// Range, stance and flank orders: hold the ordered distance (backing off or closing in when the fight drifts
        /// outside it) and, with a flank order, circle the ordered way at that distance.
        /// </summary>
        private void KeepRangeAndFlank(ISensors s, IControls c, Vec2 enemy)
        {
            CoachOrders o = s.Orders;
            bool flank = o.Flank != FlankSide.BotDecides;
            bool ranged = o.PreferredRange > 0f || o.Stance == Stance.Aggressive || o.Stance == Stance.Cautious;
            if ((!flank && !ranged) || SecondsSinceSeen(s) > 1.5f) return;

            float want = Range(MainRange);
            float dist = Vec2.Distance(s.Position, enemy);
            float err = ArenaMath.Clamp((dist - want) / (want * 0.5f), -1f, 1f); // <0 too close, >0 too far
            bool inBand = dist > want * 0.75f && dist < want * 1.35f;
            if (!flank && inBand) return;

            float bearing = ArenaMath.AngleTo(s.Position, enemy);
            float heading;
            if (flank) heading = Orbit(s, enemy, want, Side(1));
            else if (err < 0f) heading = Navigate(s, bearing + 180f + Side(1) * 25f);
            else heading = GoTo(s, enemy);

            // Backing off with the enemy ahead: reverse out rather than turning tail.
            if (!flank && err < 0f && System.MathF.Abs(ArenaMath.AngleDelta(s.Heading, heading)) > 110f)
            {
                Steer(s, c, heading + 180f);
                c.Throttle = -1f;
                return;
            }
            float off = Steer(s, c, heading);
            c.Throttle = System.MathF.Abs(off) < 75f ? 1f : 0.35f;
        }

        /// <summary>
        /// Heading to circle <paramref name="center"/> at <paramref name="radius"/>: routes (around cover) to a point
        /// 40 degrees further round the circle. <paramref name="dir"/> +1 = clockwise, -1 = counter-clockwise.
        /// </summary>
        protected float Orbit(ISensors s, Vec2 center, float radius, int dir)
        {
            float cur = ArenaMath.AngleTo(center, s.Position);
            float dist = Vec2.Distance(s.Position, center);
            // Spiral toward the radius: the target point sits on the circle, so being off it bends the route in or out.
            Vec2 next = center + Vec2.FromAngle(cur - dir * 40f, radius);
            next = new Vec2(ArenaMath.Clamp(next.X, 50f, Info.ArenaWidth - 50f), ArenaMath.Clamp(next.Y, 50f, Info.ArenaHeight - 50f));
            if (dist < radius * 0.5f) next = center + Vec2.FromAngle(cur - dir * 25f, radius); // well inside: head out first
            return GoTo(s, next);
        }

        /// <summary>
        /// Whether to go for the zone: always under a CONTEST order, never under IGNORE; on the bot's own call, while its
        /// integrity is at least 40% (not losing badly) or once the enemy has held it for half the time that wins.
        /// </summary>
        protected bool WantZone(ISensors s)
        {
            ZoneInfo z = s.Zone;
            if (!z.Active) return false;
            if (s.Orders.Zone == ZonePolicy.Contest) return true;
            if (s.Orders.Zone == ZonePolicy.Ignore) return false;
            return s.Integrity >= 0.4f || z.EnemyHold >= z.HoldToWin * 0.5f;
        }

        /// <summary>
        /// Drives into the zone (by the shortest route), then circles slowly inside it so it never sits still. The
        /// zone's spots are always clear of cover, so inside it no route planning is needed. Aiming stays with Think.
        /// </summary>
        protected void HoldZone(ISensors s, IControls c)
        {
            ZoneInfo z = s.Zone;
            float dist = Vec2.Distance(s.Position, z.Center);
            if (dist > z.Radius * 0.6f)
            {
                float off = Steer(s, c, GoTo(s, z.Center, false));
                c.Throttle = System.MathF.Abs(off) < 75f ? 1f : 0.4f;
                return;
            }
            float around = ArenaMath.AngleTo(z.Center, s.Position);
            Vec2 next = z.Center + Vec2.FromAngle(around - Side(1) * 50f, z.Radius * 0.45f);
            float o2 = Steer(s, c, ArenaMath.AngleTo(s.Position, next));
            c.Throttle = System.MathF.Abs(o2) < 80f ? 0.7f : 0.3f;
        }

        /// <summary>With a "chase pickups" order and room for energy, drives to the nearest known pickup. True if it did.</summary>
        private bool ChasePickup(ISensors s, IControls c)
        {
            if (s.Orders.Pickups != PickupPolicy.Chase || s.Energy >= Info.MaxEnergy * 0.85f) return false;
            if (!NearestPickup(s, out Vec2 pickup)) return false;
            float off = Steer(s, c, GoTo(s, pickup));
            c.Throttle = System.MathF.Abs(off) < 75f ? 1f : 0.4f;
            return true;
        }

        /// <summary>Drives to the nearest spot hidden from the enemy; true once there (then holds still).</summary>
        private bool TakeCover(ISensors s, IControls c, Vec2 enemy)
        {
            _hiding = true;
            if (!_hasCoverSpot || s.Time > _coverUntil || ClearLine(_coverSpot, enemy, 10f))
            {
                _hasCoverSpot = s.Nav.FindCover(enemy, out _coverSpot);
                _coverUntil = s.Time + 1.2f;
            }
            if (!_hasCoverSpot)
            {
                // Nowhere to hide: back away from the enemy.
                Steer(s, c, Navigate(s, ArenaMath.AngleTo(enemy, s.Position)));
                c.Throttle = 1f;
                return false;
            }
            if (Vec2.Distance(s.Position, _coverSpot) < 25f)
            {
                c.Throttle = 0f;
                Steer(s, c, ArenaMath.AngleTo(s.Position, enemy));
                return true;
            }
            float off = Steer(s, c, GoTo(s, _coverSpot));
            c.Throttle = System.MathF.Abs(off) < 80f ? 1f : 0.3f;
            return false;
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

        // ------------------------------------------------------------ shooting cover away

        /// <summary>
        /// How many seconds cover must block the shot at an enemy on radar, without a break, before this bot starts
        /// shooting that cover away. Negative = never shoot cover on purpose. A BlastCover order makes it 0.
        /// </summary>
        protected virtual float BlastCoverAfter => 1f;

        /// <summary>
        /// The machine gun is free, so it does most of the work on cover. Main-gun shots are added only with at
        /// least this fraction of full energy, and never while a repair is wanted.
        /// </summary>
        protected virtual float BlastCoverMainGunEnergy => 0.6f;

        /// <summary>A sighting this recent (seconds) counts as having the enemy on radar.</summary>
        private const float BlastCoverContact = 0.4f;

        private float _blockedSince = -1f;
        private bool _hiding;

        /// <summary>
        /// After Think and the coach's orders: if the enemy is on radar but cover has blocked the shot for
        /// BlastCoverAfter seconds, turn the turret on the cover chunk in the way and shoot it (a chunk has
        /// Info.CoverChunkHealth health and takes each shot's full damage). Driving is left alone. It stops the
        /// moment the line is clear or the enemy drops off radar, and Think's own aim at the enemy takes over again.
        /// A bot that is itself hiding on the coach's orders isn't waiting for a shot, so it doesn't count.
        /// </summary>
        private void BlastCover(ISensors s, IControls c)
        {
            bool onRadar = HasTarget && SecondsSinceSeen(s) < BlastCoverContact;
            Vec2 enemy = PredictedTarget(s);
            ArenaRect chunk = default;
            Vec2 hit = enemy;
            bool blocked = onRadar && !_hiding && FirstCoverOnLine(s.Position, enemy, out chunk, out hit);
            if (!blocked) { _blockedSince = -1f; return; }
            if (_blockedSince < 0f) _blockedSince = s.Time;
            // The coach's BLAST COVER order wins over the bot's own patience (even a bot that never blasts on its own).
            float after = s.Orders.Cover == CoverUse.BlastCover ? 0f : BlastCoverAfter;
            if (after < 0f || s.Time - _blockedSince < after) return;

            // Aim where the line to the enemy meets the chunk, pulled a little into the chunk so shots don't slip past its edge.
            const float inset = 10f;
            Vec2 at = new Vec2(ArenaMath.Clamp(hit.X, chunk.MinX + inset, chunk.MaxX - inset),
                               ArenaMath.Clamp(hit.Y, chunk.MinY + inset, chunk.MaxY - inset));
            float off = System.MathF.Abs(Aim(s, c, ArenaMath.AngleTo(s.Position, at)));
            if (off < 6f) c.FireMachineGun = true;
            bool energyToSpare = s.Energy >= Info.MaxEnergy * BlastCoverMainGunEnergy && c.Repair == null && s.Repairing == null;
            if (energyToSpare && off < 3f) { c.FireMainGun = true; c.FireSecondMainGun = true; }
        }

        /// <summary>
        /// The first cover chunk a straight line from a to b runs into (boxes grown by <paramref name="inflate"/>,
        /// as in ClearLine) and the point where it meets it. False if the line is clear.
        /// </summary>
        protected bool FirstCoverOnLine(Vec2 a, Vec2 b, out ArenaRect chunk, out Vec2 hit, float inflate = 4f)
        {
            chunk = default;
            float first = float.MaxValue;
            foreach (ArenaRect r in Info.Cover)
            {
                if (!SegmentHitsBox(a, b, r.MinX - inflate, r.MinY - inflate, r.MaxX + inflate, r.MaxY + inflate, out float t)) continue;
                if (t < first) { first = t; chunk = r; }
            }
            hit = first < float.MaxValue ? a + (b - a) * first : b;
            return first < float.MaxValue;
        }

        // ------------------------------------------------------------ cover awareness

        /// <summary>
        /// True if a straight line from a to b passes through no cover (boxes grown by <paramref name="inflate"/>).
        /// Info.Cover is read afresh on every call: it lists the cover chunks standing right now, and shots destroy them.
        /// </summary>
        protected bool ClearLine(Vec2 a, Vec2 b, float inflate = 4f)
        {
            foreach (ArenaRect r in Info.Cover)
                if (SegmentHitsBox(a, b, r.MinX - inflate, r.MinY - inflate, r.MaxX + inflate, r.MaxY + inflate, out _)) return false;
            return true;
        }

        protected bool InCover(Vec2 p, float inflate)
        {
            foreach (ArenaRect r in Info.Cover)
                if (p.X > r.MinX - inflate && p.X < r.MaxX + inflate && p.Y > r.MinY - inflate && p.Y < r.MaxY + inflate) return true;
            return false;
        }

        /// <summary>True if the segment a-b touches the box. <paramref name="enter"/> is how far along it (0 = a, 1 = b) it first does.</summary>
        private static bool SegmentHitsBox(Vec2 a, Vec2 b, float minX, float minY, float maxX, float maxY, out float enter)
        {
            float t0 = 0f, t1 = 1f;
            float dx = b.X - a.X, dy = b.Y - a.Y;
            enter = 0f;
            if (!Slab(a.X, dx, minX, maxX, ref t0, ref t1)) return false;
            if (!Slab(a.Y, dy, minY, maxY, ref t0, ref t1)) return false;
            enter = t0;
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

        private NavPath _path;
        private Vec2 _pathGoal;
        private float _pathTime = -10f;
        private bool _pathAvoid;

        /// <summary>
        /// Heading to drive to reach <paramref name="goal"/> by the shortest route around cover, using the
        /// arena's navigation service. The route is re-planned when the goal moves, or every half second,
        /// so the cost (BotInfo.NavPlanCost) is paid a couple of times a second, not every tick.
        /// </summary>
        protected float GoTo(ISensors s, Vec2 goal, bool avoidEnemy = true)
        {
            bool stale = _path == null || !_path.Found || s.Time - _pathTime > 0.5f
                || Vec2.Distance(goal, _pathGoal) > 40f || avoidEnemy != _pathAvoid;
            if (stale)
            {
                _path = s.Nav.PathTo(goal, avoidEnemy);
                _pathGoal = goal; _pathTime = s.Time; _pathAvoid = avoidEnemy;
            }
            return _path.Found ? _path.HeadingFrom(s.Position) : ArenaMath.AngleTo(s.Position, goal);
        }

        /// <summary>
        /// Bends a desired heading (an orbit, a dodge, a retreat) so the robot doesn't drive into cover or the
        /// arena edge: if the way ahead is blocked, it routes to a point a little way along that heading instead.
        /// </summary>
        protected float Navigate(ISensors s, float desired)
        {
            desired = AvoidWalls(s, desired);
            const float look = 150f, inflate = 40f;
            Vec2 ahead = s.Position + Vec2.FromAngle(desired, look);
            if (ClearLine(s.Position, ahead, inflate)) return desired;
            return GoTo(s, ahead);
        }

        private Vec2 _spot;
        private float _spotUntil = -1f;

        /// <summary>
        /// A reachable spot with a clear shot at the target, roughly at the preferred range, from the arena's
        /// navigation service. Cached briefly so the robot commits to a flank instead of dithering.
        /// </summary>
        protected bool FindFiringSpot(ISensors s, Vec2 target, float preferredRange, out Vec2 spot)
        {
            if (s.Time < _spotUntil && ClearLine(_spot, target) && Vec2.Distance(s.Position, _spot) > 20f) { spot = _spot; return true; }
            if (!s.Nav.FindFiringSpot(target, preferredRange, out spot)) return false;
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
                // Keep the enemy already tracked if it's in view, otherwise switch to the nearest one.
                int pick = 0;
                for (int i = 0; i < s.Contacts.Count; i++)
                {
                    if (s.Contacts[i].RobotIndex == TargetIndex) { pick = i; break; }
                    if (s.Contacts[i].Distance < s.Contacts[pick].Distance) pick = i;
                }
                RadarContact t = s.Contacts[pick];
                HasTarget = true; TargetIndex = t.RobotIndex; TargetPos = t.Position; TargetVel = t.Velocity; TargetHeading = t.Heading; LastSeenTime = s.Time;
            }
            else if (s.HitsTaken.Count > 0 && SecondsSinceSeen(s) > 1f && s.HitsTaken[0].Weapon != WeaponType.DroneGun && s.HitsTaken[0].Weapon != WeaponType.Mine)
            {
                // Can't see the shooter: guess it's 400 units back along the shot, and look there. The guess is dated
                // 0.7 s back so it steers the robot and its radar but never counts as a fresh sighting worth a shot.
                HasTarget = true;
                TargetPos = s.Position + Vec2.FromAngle(s.HitsTaken[0].FromDirection, 400f);
                TargetVel = Vec2.Zero;
                LastSeenTime = s.Time - 0.7f;
            }

            // A "chase pickups" order with none known: sweep the radar to find one instead of watching the enemy.
            bool lookForPickups = s.Orders.Pickups == PickupPolicy.Chase && KnownPickups.Count == 0 && s.Energy < Info.MaxEnergy * 0.85f;
            if (lookForPickups)
            {
                c.RadarTurn = 1f;
            }
            else if (HasTarget && SecondsSinceSeen(s) < 1.5f)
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

        private float _droneHitAt = -99f, _droneHitFrom, _glanceUntil = -99f;
        // Drones seen recently: id -> (position, velocity, time seen, health). Radar usually points at the enemy,
        // so a drone seen a moment ago is remembered for a couple of seconds instead of forgotten.
        private readonly System.Collections.Generic.Dictionary<int, (Vec2 pos, Vec2 vel, float seen, float health)> _drones =
            new System.Collections.Generic.Dictionary<int, (Vec2, Vec2, float, float)>();
        private readonly System.Collections.Generic.List<int> _dropDrones = new System.Collections.Generic.List<int>();

        /// <summary>
        /// Drones: turn the turret on the nearest drone and shoot it down (for the energy it drops) whenever no enemy
        /// robot is in sight, the drone is nearer than the enemy, the enemy is far off, or a drone has just hit us.
        /// Main guns only on chassis without a machine gun, or to finish a drone that is close and already hurt.
        /// </summary>
        private void ShootDrones(ISensors s, IControls c)
        {
            foreach (HitReport h in s.HitsTaken)
                if (h.Weapon == WeaponType.DroneGun) { _droneHitAt = s.Time; _droneHitFrom = h.FromDirection; }
            foreach (DroneContact k in s.Drones) if (!k.Friendly) _drones[k.Id] = (k.Position, k.Velocity, s.Time, k.Health);
            _dropDrones.Clear();
            foreach (var kv in _drones) if (s.Time - kv.Value.seen > 2.5f) _dropDrones.Add(kv.Key);
            foreach (int id in _dropDrones) _drones.Remove(id);

            // Nearest remembered drone, moved on by its last known velocity.
            bool found = false;
            Vec2 dPos = Vec2.Zero, dVel = Vec2.Zero;
            float dDist = float.MaxValue, dHealth = 1f;
            foreach (var kv in _drones)
            {
                Vec2 p = kv.Value.pos + kv.Value.vel * (s.Time - kv.Value.seen);
                float dist = Vec2.Distance(s.Position, p);
                if (dist < dDist) { found = true; dDist = dist; dPos = p; dVel = kv.Value.vel; dHealth = kv.Value.health; }
            }

            // A drone is shooting us and we can't see it: glance the radar toward where the shots came from.
            if (!found && s.Time - _droneHitAt < 0.3f) _glanceUntil = s.Time + 0.5f;
            if (s.Time < _glanceUntil && !found)
                c.RadarTurn = ArenaMath.TurnToward(s.RadarHeading, _droneHitFrom, PerTick(Info.RadarSweepRate));
            if (!found) return;
            var d = new DroneContact(-1, dPos, dVel, dDist, ArenaMath.AngleTo(s.Position, dPos), dHealth);
            if (d.Distance > Info.DroneRange + 200f) return;
            bool enemySeen = HasTarget && SecondsSinceSeen(s) < 1.5f;
            float enemyDist = enemySeen ? Vec2.Distance(s.Position, TargetPos) : float.MaxValue;
            bool underFire = s.Time - _droneHitAt < 1f && d.Distance <= Info.DroneRange + 30f;
            bool worthIt = !enemySeen || d.Distance < enemyDist || enemyDist > 500f || underFire;
            if (!worthIt) return;

            bool mg = Info.Loadout.HasMachineGun;
            float shotSpeed = mg ? Info.MachineGun.ProjectileSpeed : Info.MainGun.ProjectileSpeed;
            Vec2 aim = d.Position + d.Velocity * (d.Distance / shotSpeed);
            float bearing = ArenaMath.AngleTo(s.Position, aim);
            c.TurretTurn = ArenaMath.TurnToward(s.TurretHeading, bearing, PerTick(Info.TurretTurnRate));
            if (System.MathF.Abs(ArenaMath.AngleDelta(s.TurretHeading, bearing)) > 6f) return;
            if (mg) c.FireMachineGun = true;
            if (!mg || (d.Distance < 260f && d.Health < 0.6f)) { c.FireMainGun = true; c.FireSecondMainGun = true; }
        }

        /// <summary>Repairs the most damaged part below the threshold, if there's energy to spare.</summary>
        protected void ManageRepairs(ISensors s, IControls c, float threshold, float minEnergy, params PartId[] priority) =>
            ManageRepairs(s, c, threshold, minEnergy, false, priority);

        /// <summary>True if some part (not destroyed) is below 95% health, so a retreat to repair has a point.</summary>
        protected static bool SomethingToRepair(ISensors s)
        {
            foreach (PartStatus p in s.Parts)
                if (p.MaxHealth > 0f && p.Health > 0f && p.Health < p.MaxHealth * 0.95f) return true;
            return false;
        }

        /// <param name="hidden">True when in cover on a retreat: repair as if out of the fight.</param>
        protected void ManageRepairs(ISensors s, IControls c, float threshold, float minEnergy, bool hidden, params PartId[] priority)
        {
            if (s.Energy < minEnergy) { c.Repair = null; return; }

            // Repairing blocks firing, so mid-fight only repair parts that are critical.
            bool inFight = !hidden && HasTarget && SecondsSinceSeen(s) < 1.5f;
            float limit = inFight ? 0.3f : threshold;
            // The coach's REPAIR order: its group goes first, and takes over from a repair of another group.
            RepairPriority first = s.Orders.RepairFirst;
            PartId? ordered = first == RepairPriority.BotDecides ? null : WorstInGroup(s, first, limit);
            if (s.Repairing != null)
            {
                PartStatus cur = s.GetPart(s.Repairing.Value);
                bool keepGoing = inFight ? cur.Fraction < 0.45f : cur.Fraction < 0.95f;
                if (keepGoing && (ordered == null || InGroup(s.Repairing.Value, first))) return;
            }

            PartId? best = ordered;
            if (best == null)
            foreach (PartId id in priority)
            {
                PartStatus p = s.GetPart(id);
                if (p.Damaged && p.Fraction < limit) { best = id; break; }
            }
            c.Repair = best;
        }

        /// <summary>True if the part belongs to the group a REPAIR order names.</summary>
        protected static bool InGroup(PartId p, RepairPriority group)
        {
            switch (group)
            {
                case RepairPriority.Treads: return p == PartId.TreadLeft || p == PartId.TreadRight;
                case RepairPriority.Hull: return p == PartId.FrontHull || p == PartId.RearHull;
                case RepairPriority.Guns: return p == PartId.MainGun || p == PartId.SecondMainGun || p == PartId.MachineGun;
                default: return false;
            }
        }

        /// <summary>The group's most damaged part that is worth repairing (damaged, below <paramref name="limit"/>), or null.</summary>
        protected static PartId? WorstInGroup(ISensors s, RepairPriority group, float limit)
        {
            PartId? best = null;
            float worst = limit;
            for (int i = 0; i < s.Parts.Count; i++)
            {
                PartId id = (PartId)i;
                if (!InGroup(id, group)) continue;
                PartStatus p = s.GetPart(id);
                if (p.Damaged && p.Fraction < worst) { worst = p.Fraction; best = id; }
            }
            return best;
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

        // ------------------------------------------------------------ hunting an enemy that isn't on radar

        private const int LookCols = 8, LookRows = 5;
        /// <summary>When the radar last swept each cell of a coarse grid over the arena (-999 = never).</summary>
        private float[] _lookedAt;
        private Vec2 _huntGoal;
        private bool _hasHuntGoal, _checkedLastSeen;
        private float _huntGoalSince, _sweepUntil = -1f, _progressAt, _progressDist;
        private float _lastSeenChecked = -999f;

        /// <summary>Marks the grid cells the radar cone covers this tick (behind cover doesn't count when cover blocks radar).</summary>
        private void NoteLooked(ISensors s)
        {
            if (_lookedAt == null) { _lookedAt = new float[LookCols * LookRows]; for (int i = 0; i < _lookedAt.Length; i++) _lookedAt[i] = -999f; }
            float half = Info.RadarArc * 0.5f;
            for (int i = 0; i < _lookedAt.Length; i++)
            {
                Vec2 cell = LookCell(i);
                float d = Vec2.Distance(s.Position, cell);
                if (d > s.RadarRange) continue;
                if (d > 90f && System.MathF.Abs(ArenaMath.AngleDelta(s.RadarHeading, ArenaMath.AngleTo(s.Position, cell))) > half) continue;
                if (!Info.RadarSeesThroughCover && !ClearLine(s.Position, cell, 0f)) continue;
                _lookedAt[i] = s.Time;
            }
        }

        private Vec2 LookCell(int i) =>
            new Vec2(Info.ArenaWidth * ((i % LookCols) + 0.5f) / LookCols, Info.ArenaHeight * ((i / LookCols) + 0.5f) / LookRows);

        /// <summary>
        /// Hunts for an enemy that isn't on radar, always on the move with the radar spinning (moving radar is nearly
        /// full range, and parking behind cover sees nothing): first to where it was last seen, then to whichever part
        /// of the arena the radar has swept least recently, weighed against how far it is. A short stop to sweep on
        /// arrival, and a new goal when the old one is reached or the robot stops making progress.
        /// </summary>
        protected void Search(ISensors s, IControls c)
        {
            c.RadarTurn = 1f;
            if (s.Time < _sweepUntil) { c.Throttle = 0f; c.Turn = 0f; return; }

            // A new sighting since the last hunt: its last-known spot is worth checking again.
            if (HasTarget && LastSeenTime > _lastSeenChecked + 0.01f) { _checkedLastSeen = false; _hasHuntGoal = false; }

            bool reached = _hasHuntGoal && Vec2.Distance(s.Position, _huntGoal) < 70f;
            if (_hasHuntGoal && s.Time >= _progressAt)
            {
                // Every 1.5 s the robot must have got 40 units closer, or the goal is given up as blocked.
                float d = Vec2.Distance(s.Position, _huntGoal);
                bool stuck = d > _progressDist - 40f;
                _progressDist = d; _progressAt = s.Time + 1.5f;
                if (stuck && s.Time - _huntGoalSince > 1.5f) { MarkLooked(_huntGoal, s.Time); _hasHuntGoal = false; }
            }
            if (reached)
            {
                MarkLooked(_huntGoal, s.Time);
                _hasHuntGoal = false;
                _sweepUntil = s.Time + 360f / Info.RadarSweepRate * 0.75f; // most of a sweep with long still-radar
                c.Throttle = 0f; c.Turn = 0f;
                return;
            }
            if (!_hasHuntGoal) PickHuntGoal(s);

            Steer(s, c, GoTo(s, _huntGoal));
            c.Throttle = 1f;
        }

        private void PickHuntGoal(ISensors s)
        {
            _hasHuntGoal = true; _huntGoalSince = s.Time; _progressAt = s.Time + 1.5f;
            if (HasTarget && !_checkedLastSeen && SecondsSinceSeen(s) < 20f)
            {
                // Where it was, plus a little of where it was heading.
                _checkedLastSeen = true; _lastSeenChecked = LastSeenTime;
                Vec2 guess = TargetPos + TargetVel * System.MathF.Min(SecondsSinceSeen(s), 2f);
                _huntGoal = new Vec2(ArenaMath.Clamp(guess.X, 60f, Info.ArenaWidth - 60f), ArenaMath.Clamp(guess.Y, 60f, Info.ArenaHeight - 60f));
                _progressDist = Vec2.Distance(s.Position, _huntGoal);
                if (_progressDist > 90f) return;
            }

            if (_lookedAt == null) NoteLooked(s);
            int best = -1; float bestScore = float.MinValue;
            for (int i = 0; i < _lookedAt.Length; i++)
            {
                Vec2 cell = LookCell(i);
                float d = Vec2.Distance(s.Position, cell);
                if (d < 150f || InCover(cell, 40f)) continue;
                // Seconds since swept (capped: everything unseen for 30 s is as stale as never seen), less travel time,
                // plus a nudge toward cells behind cover from here, where an enemy the radar can't see would be.
                float stale = System.MathF.Min(s.Time - _lookedAt[i], 30f);
                float score = stale - d / 120f;
                if (!Info.RadarSeesThroughCover && !ClearLine(s.Position, cell, 0f)) score += 4f;
                score += ((i * 7 + Info.RobotIndex * 3) % 5) * 0.01f; // fixed tie-break, so robots spread out
                if (score > bestScore) { bestScore = score; best = i; }
            }
            _huntGoal = best >= 0 ? LookCell(best) : new Vec2(Info.ArenaWidth * 0.5f, Info.ArenaHeight * 0.5f);
            _progressDist = Vec2.Distance(s.Position, _huntGoal);
        }

        private void MarkLooked(Vec2 p, float time)
        {
            if (_lookedAt == null) return;
            int col = (int)ArenaMath.Clamp(p.X / Info.ArenaWidth * LookCols, 0f, LookCols - 1);
            int row = (int)ArenaMath.Clamp(p.Y / Info.ArenaHeight * LookRows, 0f, LookRows - 1);
            _lookedAt[row * LookCols + col] = time;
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
