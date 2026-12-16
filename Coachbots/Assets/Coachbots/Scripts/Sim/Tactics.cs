using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// A mine a coach dropped behind its robot (designer 2026-12-16). It arms 1 s after it is dropped; an armed mine goes
    /// off when an enemy robot's centre comes within ArenaConfig.MineTriggerRadius: heavy damage to the tread on that side
    /// and a 3 s slow. Drones and shots never set it off. Enemies don't know about it until one of their robots comes within
    /// ArenaConfig.MineRevealRange (from then on that team knows it, see <see cref="RevealedTo"/>).
    /// On a client's mirror, Match.Mines holds only the mines that client may know: its own team's, and enemy mines revealed
    /// to its team (watchers: mines revealed to anyone).
    /// </summary>
    public sealed class Mine
    {
        public int Id { get; internal set; }
        /// <summary>The robot whose coach dropped it.</summary>
        public int Owner { get; internal set; }
        /// <summary>Its owner's team. Mines never hurt their own team.</summary>
        public int Team { get; internal set; }
        public Vec2 Position { get; internal set; }
        /// <summary>True once armed (ArenaConfig.MineArmSeconds after the drop).</summary>
        public bool Armed { get; internal set; }
        /// <summary>Bit t set: team t knows where this mine is (an enemy of it came close).</summary>
        public int RevealedTo { get; internal set; }
        /// <summary>True once any enemy team knows about it.</summary>
        public bool Revealed => RevealedTo != 0;
        /// <summary>True if team <paramref name="team"/> knows about it: its own team always does.</summary>
        public bool KnownTo(int team) => team == Team || (team >= 0 && team < 31 && (RevealedTo & (1 << team)) != 0);
        internal int ArmTick;
    }

    /// <summary>
    /// The moving zone (designer 2026-12-16): appears at ArenaConfig.ZoneAppearFraction of the match timer at a random open
    /// spot (from the seed, clear of cover, reachable) and jumps to a new one every ArenaConfig.ZoneMoveSeconds. A team
    /// alone in it gains energy and slow repair and hold time; ArenaConfig.ZoneHoldToWin seconds in total wins the round.
    /// </summary>
    public sealed class Zone
    {
        public Vec2 Center { get; internal set; }
        public float Radius { get; internal set; }
        /// <summary>The tick it jumps to its next spot.</summary>
        public int NextMoveTick { get; internal set; }
        /// <summary>How many spots it has had so far (1 after it appears).</summary>
        public int Spots { get; internal set; }
        public bool Contains(Vec2 p) => Vec2.Distance(p, Center) <= Radius;
    }

    public sealed partial class Match
    {
        private readonly List<Mine> _mines = new List<Mine>();
        private int _nextMineId;
        /// <summary>The zone draws from its own random stream, so it never changes anything else in the match.</summary>
        private readonly DeterministicRandom _zoneRng;
        private Zone _zone;
        private int[] _zoneHoldTicks;
        private int _zoneHolder = -1;
        private bool _zoneContested;
        private int _zoneWinner = -1;

        /// <summary>
        /// The mines on the field. On the server or offline: all of them. On a client's mirror: only those this client may
        /// know (its own team's, and enemy mines revealed to it).
        /// </summary>
        public IReadOnlyList<Mine> Mines => _mines;
        /// <summary>The zone, or null before it appears (or when ArenaConfig.ZoneEnabled is off).</summary>
        public Zone Zone => _zone;
        /// <summary>The tick the zone appears.</summary>
        public int ZoneAppearTick => (int)MathF.Round(Config.MaxTicks * Config.ZoneAppearFraction);
        /// <summary>Seconds until the zone jumps to its next spot (0 before it appears).</summary>
        public float ZoneSecondsToMove => _zone == null ? 0f : MathF.Max(0f, (_zone.NextMoveTick - Tick) * Config.Dt);
        /// <summary>Seconds team <paramref name="team"/> has held the zone so far (0..ZoneHoldToWin). A team is a robot index in a free-for-all.</summary>
        public float ZoneHold(int team) => team >= 0 && team < _zoneHoldTicks.Length ? _zoneHoldTicks[team] * Config.Dt : 0f;
        /// <summary>The team holding the zone alone right now, or -1 (empty, contested, or no zone).</summary>
        public int ZoneHolder => _zoneHolder;
        /// <summary>True while robots of two or more teams stand in the zone.</summary>
        public bool ZoneContested => _zoneContested;

        /// <summary>Mines this robot's coach can still drop (one about to drop counts as dropped). -1 on a client's mirror for a robot not on its team (hidden).</summary>
        public int MinesLeft(int robot)
        {
            Robot r = _robots[robot];
            return r.MinesLeft < 0 ? -1 : r.MinesLeft - (r.MinePending ? 1 : 0);
        }
        /// <summary>True once this robot's coach has called its drone this round (or is about to, at the next tick).</summary>
        public bool DroneCalled(int robot) => _robots[robot].DroneCalled || _robots[robot].DronePending;
        /// <summary>Seconds until this robot's energy routing may be switched again (0 = now).</summary>
        public float EnergyCooldownLeft(int robot) => MathF.Max(0f, _robots[robot].LastEnergyTime + Config.EnergyCooldownSeconds - Time);
        /// <summary>Seconds until this robot's repair priority may be set again (0 = now).</summary>
        public float RepairCooldownLeft(int robot) => MathF.Max(0f, _robots[robot].LastRepairOrderTime + Config.RepairOrderCooldownSeconds - Time);
        /// <summary>
        /// Why the last refused PressButton for this robot was refused ("next energy switch in 3.2 s", "no mines left",
        /// "not enough energy (30 needed)", "drone already called", ...), or "" after an accepted press.
        /// </summary>
        public string LastRefusal(int robot) => _robots[robot].LastRefusal ?? "";

        private bool Refuse(Robot r, string why) { r.LastRefusal = why; return false; }
        private bool Accept(Robot r) { r.LastRefusal = ""; return true; }

        /// <summary>The press behind PressButton for the buttons that aren't plain order fields.</summary>
        private bool PressTactic(Robot r, OrderButton b, out float wait)
        {
            wait = 0f;
            if (IsOver) return Refuse(r, "the match is over");
            switch (OrderButtons.KindOf(b))
            {
                case ButtonKind.Energy:
                    wait = EnergyCooldownLeft(r.Index);
                    if (wait > 0f) return Refuse(r, $"next energy switch in {wait:0.0} s");
                    r.PendingEnergy = OrderButtons.EnergyOf(b);
                    r.LastEnergyTime = Time;
                    return Accept(r);
                case ButtonKind.Repair:
                    wait = RepairCooldownLeft(r.Index);
                    if (wait > 0f) return Refuse(r, $"next repair order in {wait:0.0} s");
                    r.PendingOrders = OrderButtons.Apply(r.PendingOrders ?? r.Orders, b, r.Integrity);
                    r.LastRepairOrderTime = Time;
                    return Accept(r);
                case ButtonKind.Mine:
                    if (!r.Alive) return Refuse(r, "the robot is out");
                    if (r.MinePending) return Refuse(r, "a mine is already dropping");
                    if (r.MinesLeft <= 0) return Refuse(r, "no mines left");
                    r.MinePending = true;
                    return Accept(r);
                case ButtonKind.Drone:
                    if (!r.Alive) return Refuse(r, "the robot is out");
                    if (r.DroneCalled || r.DronePending) return Refuse(r, "drone already called");
                    if (r.Energy < Config.CallDroneEnergy) return Refuse(r, $"not enough energy ({Config.CallDroneEnergy:0} needed)");
                    r.DronePending = true;
                    return Accept(r);
                default:
                    return Refuse(r, "unknown button");
            }
        }

        /// <summary>At the start of a tick, after orders: energy switches, mine drops and drone calls take effect.</summary>
        private void ApplyPendingTactics()
        {
            foreach (Robot r in _robots)
            {
                if (r.PendingEnergy != null)
                {
                    EnergyMode m = r.PendingEnergy.Value;
                    r.PendingEnergy = null;
                    if (r.EnergyMode != m)
                    {
                        r.EnergyMode = m;
                        Emit(new SimEvent { Type = SimEventType.EnergyModeChanged, Robot = r.Index, Value = (float)m, Position = r.Position });
                    }
                }
                if (r.MinePending)
                {
                    r.MinePending = false;
                    if (r.Alive && r.MinesLeft > 0) DropMine(r);
                }
                if (r.DronePending)
                {
                    r.DronePending = false;
                    if (r.Alive && !r.DroneCalled && r.Energy >= Config.CallDroneEnergy) CallDrone(r);
                }
            }
        }

        private void DropMine(Robot r)
        {
            ArenaConfig c = Config;
            Vec2 p = r.Position - Vec2.FromAngle(r.Heading, c.MineDropDistance);
            const float edge = 10f;
            if (p.X < edge || p.Y < edge || p.X > c.ArenaWidth - edge || p.Y > c.ArenaHeight - edge || _cover.Near(p, 6f)) p = r.Position;
            var k = new Mine
            {
                Id = _nextMineId++, Owner = r.Index, Team = r.Team, Position = p,
                ArmTick = Tick + Math.Max(0, (int)MathF.Round(c.MineArmSeconds * c.TickRate)),
            };
            _mines.Add(k);
            r.MinesLeft--;
            Emit(new SimEvent { Type = SimEventType.MineDropped, Robot = r.Index, Value = k.Id, Position = p });
        }

        private void CallDrone(Robot r)
        {
            ArenaConfig c = Config;
            r.Energy -= c.CallDroneEnergy;
            r.DroneCalled = true;
            float rad = c.DroneRadius;
            Vec2 p = r.Position + Vec2.FromAngle(r.Heading + 90f, 50f);
            p = new Vec2(ArenaMath.Clamp(p.X, rad, c.ArenaWidth - rad), ArenaMath.Clamp(p.Y, rad, c.ArenaHeight - rad));
            var d = new Drone
            {
                Id = CalledDroneIdBase + r.Index, Owner = r.Index, Team = r.Team, Position = p, Velocity = Vec2.Zero,
                MaxHealth = c.DroneHealth, Health = c.DroneHealth, Cooldown = c.DroneGun.FireInterval, Target = -1, GunHeading = r.TurretHeading,
                ExpireTick = Tick + Math.Max(1, (int)MathF.Round(c.CalledDroneSeconds * c.TickRate)),
            };
            _drones.Add(d);
            Emit(new SimEvent { Type = SimEventType.DroneCalled, Robot = r.Index, Value = d.Id, Position = p });
        }

        /// <summary>A called drone's id is this plus its owner's index (hostile drones count up from 0).</summary>
        public const int CalledDroneIdBase = 100;

        /// <summary>After robots move: mines arm, become known to enemies who come close, and go off under enemy robots. Slows count down.</summary>
        private void StepMines()
        {
            ArenaConfig c = Config;
            foreach (Robot r in _robots) if (r.SlowTicksLeft > 0) r.SlowTicksLeft--;
            for (int i = 0; i < _mines.Count; i++)
            {
                Mine k = _mines[i];
                if (!k.Armed && Tick >= k.ArmTick) k.Armed = true;
                foreach (Robot o in _robots)
                    if (o.Alive && o.Team != k.Team && Vec2.Distance(o.Position, k.Position) <= c.MineRevealRange) k.RevealedTo |= 1 << o.Team;
                if (!k.Armed) continue;
                Robot victim = null;
                foreach (Robot o in _robots)
                    if (o.Alive && o.Team != k.Team && Vec2.Distance(o.Position, k.Position) <= c.MineTriggerRadius) { victim = o; break; }
                if (victim == null) continue;
                TriggerMine(k, victim);
                _mines.RemoveAt(i);
                i--;
            }
        }

        private void TriggerMine(Mine k, Robot v)
        {
            Vec2 local = (k.Position - v.Position).Rotated(-v.Heading);
            PartId part = local.Y >= 0f ? PartId.TreadLeft : PartId.TreadRight;
            part = ExposedPart(v, part, local.X);
            PartState st = v.Part(part);
            float dealt = MathF.Min(Config.MineTreadDamage * DamageTakenMultiplier(v), st.Health);
            float toward = ArenaMath.NormalizeAngle((k.Position - v.Position).Angle);
            ApplyDamage(v, k.Owner, part, WeaponType.Mine, dealt, 0f, k.Position);
            v.HitsPending.Add(new HitReport(part, WeaponType.Mine, dealt, false, toward));
            v.SlowTicksLeft = Math.Max(1, (int)MathF.Round(Config.MineSlowSeconds * Config.TickRate));
            Emit(new SimEvent { Type = SimEventType.MineTriggered, Robot = v.Index, OtherRobot = k.Owner, Value = k.Id, Value2 = k.Owner, Part = part, Position = k.Position });
        }

        // ------------------------------------------------------------ energy routing

        /// <summary>Top speed and acceleration multiplier from energy routing.</summary>
        internal float EnergySpeed(Robot r) =>
            r.EnergyMode == EnergyMode.Engine ? Config.EnergyFavouredMultiplier : r.EnergyMode == EnergyMode.Even ? 1f : Config.EnergyWeakMultiplier;

        /// <summary>Fire-rate multiplier from energy routing (reloads are divided by it).</summary>
        internal float EnergyFireRate(Robot r) =>
            r.EnergyMode == EnergyMode.Guns ? Config.EnergyFavouredMultiplier : r.EnergyMode == EnergyMode.Even ? 1f : Config.EnergyWeakMultiplier;

        /// <summary>Damage-taken multiplier from energy routing.</summary>
        internal float EnergyDamageTaken(Robot r) =>
            r.EnergyMode == EnergyMode.Armor ? Config.EnergyArmorDamageTaken : r.EnergyMode == EnergyMode.Even ? 1f : Config.EnergyWeakDamageTaken;

        // ------------------------------------------------------------ the zone

        /// <summary>At the end of a tick: the zone appears or jumps, then whoever stands in it alone gains.</summary>
        private void StepZone(float dt)
        {
            ArenaConfig c = Config;
            if (!c.ZoneEnabled) return;
            if (_zone == null)
            {
                if (Tick < ZoneAppearTick) return;
                _zone = new Zone { Radius = c.ZoneRadius, Center = PickZoneSpot(null) };
                _zone.Spots = 1;
                _zone.NextMoveTick = Tick + ZoneMoveTicks;
                Emit(new SimEvent { Type = SimEventType.ZoneAppeared, Position = _zone.Center, Value = _zone.Radius });
            }
            else if (Tick >= _zone.NextMoveTick)
            {
                _zone.Center = PickZoneSpot(_zone.Center);
                _zone.Spots++;
                _zone.NextMoveTick = Tick + ZoneMoveTicks;
                Emit(new SimEvent { Type = SimEventType.ZoneMoved, Position = _zone.Center, Value = _zone.Radius });
            }

            int holder = -1;
            bool contested = false;
            foreach (Robot r in _robots)
            {
                if (!r.Alive || !_zone.Contains(r.Position)) continue;
                if (holder < 0) holder = r.Team;
                else if (r.Team != holder) contested = true;
            }
            if (contested) holder = -1;
            _zoneHolder = holder;
            _zoneContested = contested;
            if (holder < 0) return;

            _zoneHoldTicks[holder]++;
            foreach (Robot r in _robots)
            {
                if (!r.Alive || r.Team != holder || !_zone.Contains(r.Position)) continue;
                r.Energy = MathF.Min(c.MaxEnergy, r.Energy + c.ZoneEnergyPerSecond * dt);
                PartState p = MostDamagedRepairable(r);
                if (p != null) p.Health = MathF.Min(p.MaxHealth, p.Health + c.ZoneRepairPerSecond * dt);
            }
            if (_zoneHoldTicks[holder] >= ZoneHoldTicksToWin && _zoneWinner < 0) _zoneWinner = holder;
        }

        private int ZoneMoveTicks => Math.Max(1, (int)MathF.Round(Config.ZoneMoveSeconds * Config.TickRate));
        private int ZoneHoldTicksToWin => Math.Max(1, (int)MathF.Round(Config.ZoneHoldToWin * Config.TickRate));

        /// <summary>The damaged, not destroyed, part with the lowest health fraction (hulls first on ties), or null.</summary>
        private static PartState MostDamagedRepairable(Robot r)
        {
            PartState best = null;
            foreach (PartId id in RepairOrder)
            {
                PartState p = r.Part(id);
                if (!p.Damaged) continue;
                if (best == null || p.Fraction < best.Fraction) best = p;
            }
            return best;
        }

        private static readonly PartId[] RepairOrder = { PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun, PartId.SecondMainGun, PartId.MachineGun, PartId.Radar };

        /// <summary>
        /// A random spot for the zone (from the zone's own random stream): the whole circle clear of standing cover, at
        /// least a robot's width from the walls, and reachable by robots. When moving, a spot 1.5 to 3 radii from the
        /// old one is preferred: a real move, but near enough that a robot holding it can follow in a couple of seconds.
        /// </summary>
        internal Vec2 PickZoneSpot(Vec2? avoid)
        {
            ArenaConfig c = Config;
            float rad = c.ZoneRadius, m = rad + c.CollisionRadius;
            bool[] reach = ReachableCells(out int cols, out int rows, out float cell);
            bool Reachable(Vec2 p)
            {
                int cx = Math.Min(cols - 1, Math.Max(0, (int)(p.X / cell))), cy = Math.Min(rows - 1, Math.Max(0, (int)(p.Y / cell)));
                return reach[cy * cols + cx];
            }
            Vec2 fallback = default;
            bool haveFallback = false;
            if (c.ArenaWidth > 2f * m && c.ArenaHeight > 2f * m)
                for (int attempt = 0; attempt < 80; attempt++)
                {
                    Vec2 p = new Vec2(_zoneRng.Range(m, c.ArenaWidth - m), _zoneRng.Range(m, c.ArenaHeight - m));
                    if (_cover.Near(p, rad) || !Reachable(p)) continue;
                    if (!haveFallback) { fallback = p; haveFallback = true; }
                    if (avoid != null) { float jump = Vec2.Distance(p, avoid.Value); if (jump < rad * 1.5f || jump > rad * 3f) continue; }
                    return p;
                }
            if (haveFallback) return fallback;
            // Crowded arena: the first reachable cell centre clear of cover by the radius, then by half of it.
            foreach (float clear in new[] { rad, rad * 0.5f, 0f })
                for (int i = 0; i < reach.Length; i++)
                {
                    if (!reach[i]) continue;
                    Vec2 p = new Vec2((i % cols + 0.5f) * cell, (i / cols + 0.5f) * cell);
                    if (clear <= 0f || !_cover.Near(p, clear)) return p;
                }
            return avoid ?? new Vec2(c.ArenaWidth * 0.5f, c.ArenaHeight * 0.5f);
        }

        /// <summary>A grid over the arena (cells of 30 units): true for cells a robot can drive to from where the living robots are.</summary>
        internal bool[] ReachableCells(out int cols, out int rows, out float cell)
        {
            ArenaConfig c = Config;
            cell = 30f;
            cols = Math.Max(1, (int)MathF.Ceiling(c.ArenaWidth / cell));
            rows = Math.Max(1, (int)MathF.Ceiling(c.ArenaHeight / cell));
            int n = cols * rows;
            var free = new bool[n];
            float rad = c.CollisionRadius;
            for (int i = 0; i < n; i++)
            {
                Vec2 p = new Vec2((i % cols + 0.5f) * cell, (i / cols + 0.5f) * cell);
                free[i] = p.X >= rad && p.Y >= rad && p.X <= c.ArenaWidth - rad && p.Y <= c.ArenaHeight - rad && !_cover.Near(p, rad);
            }
            var reach = new bool[n];
            var queue = new Queue<int>();
            foreach (Robot r in _robots)
            {
                if (!r.Alive) continue;
                int cx = Math.Min(cols - 1, Math.Max(0, (int)(r.Position.X / cell))), cy = Math.Min(rows - 1, Math.Max(0, (int)(r.Position.Y / cell)));
                // The robot's own cell, or the nearest free one around it.
                int start = -1;
                for (int ring = 0; ring <= 3 && start < 0; ring++)
                    for (int dy = -ring; dy <= ring && start < 0; dy++)
                        for (int dx = -ring; dx <= ring && start < 0; dx++)
                        {
                            int x = cx + dx, y = cy + dy;
                            if (x >= 0 && y >= 0 && x < cols && y < rows && free[y * cols + x]) start = y * cols + x;
                        }
                if (start >= 0 && !reach[start]) { reach[start] = true; queue.Enqueue(start); }
            }
            if (queue.Count == 0) return free;
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % cols, y = i / cols;
                if (x > 0) Visit(i - 1);
                if (x < cols - 1) Visit(i + 1);
                if (y > 0) Visit(i - cols);
                if (y < rows - 1) Visit(i + cols);
            }
            return reach;

            void Visit(int j)
            {
                if (!free[j] || reach[j]) return;
                reach[j] = true;
                queue.Enqueue(j);
            }
        }

        /// <summary>The zone as a robot's sensors report it.</summary>
        internal ZoneInfo ZoneInfoFor(Robot r)
        {
            float own = ZoneHold(r.Team), enemy = 0f;
            for (int t = 0; t < _zoneHoldTicks.Length; t++) if (t != r.Team) enemy = MathF.Max(enemy, ZoneHold(t));
            float appearsAt = ZoneAppearTick * Config.Dt;
            if (_zone == null) return new ZoneInfo(false, Vec2.Zero, Config.ZoneRadius, 0f, appearsAt, own, enemy, Config.ZoneHoldToWin, false, false);
            return new ZoneInfo(true, _zone.Center, _zone.Radius, ZoneSecondsToMove, appearsAt, own, enemy, Config.ZoneHoldToWin, _zoneHolder == r.Team, _zoneContested);
        }

        // ------------------------------------------------------------ network mirror

        internal List<Mine> MirrorMines => _mines;
        internal void MirrorSetTactics(int robot, EnergyMode mode, int minesLeft, bool droneCalled, int slowTicks)
        {
            Robot r = _robots[robot];
            r.EnergyMode = mode; r.MinesLeft = minesLeft; r.DroneCalled = droneCalled; r.SlowTicksLeft = slowTicks;
        }
        internal void MirrorSetCooldowns(int robot, float lastEnergyTime, float lastRepairOrderTime)
        {
            _robots[robot].LastEnergyTime = lastEnergyTime;
            _robots[robot].LastRepairOrderTime = lastRepairOrderTime;
        }
        /// <summary>Copies in the zone (null before it appears) and the hold times, indexed by team.</summary>
        internal void MirrorSetZone(Zone z, int holder, bool contested, int[] holdTicks)
        {
            _zone = z;
            _zoneHolder = holder;
            _zoneContested = contested;
            for (int i = 0; i < _zoneHoldTicks.Length; i++) _zoneHoldTicks[i] = holdTicks != null && i < holdTicks.Length ? holdTicks[i] : 0;
        }
        /// <summary>Hold ticks by team (for frames).</summary>
        internal int[] ZoneHoldTicks => _zoneHoldTicks;
    }
}
