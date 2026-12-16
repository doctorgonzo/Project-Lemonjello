using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Sim
{
    public sealed class Projectile
    {
        public int Owner { get; internal set; }
        public WeaponType Weapon { get; internal set; }
        public Vec2 Position { get; internal set; }
        public Vec2 Velocity { get; internal set; }
        public float Damage { get; internal set; }
        public float ArmorWear { get; internal set; }
        public float RangeLeft { get; internal set; }
        public int FiredTick { get; internal set; }
    }

    public sealed class Pickup
    {
        public Vec2 Position { get; internal set; }
        public float Energy { get; internal set; }
    }

    /// <summary>Where every robot was at one moment, indexed by robot.</summary>
    public readonly struct TrackSample
    {
        public readonly int Tick;
        public readonly Vec2[] Pos;
        public readonly float[] Heading, Speed;
        public readonly bool[] Alive;

        public TrackSample(int tick, IReadOnlyList<Robot> robots)
        {
            Tick = tick;
            int n = robots.Count;
            Pos = new Vec2[n]; Heading = new float[n]; Speed = new float[n]; Alive = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Pos[i] = robots[i].Position; Heading[i] = robots[i].Heading; Speed[i] = robots[i].Speed; Alive[i] = robots[i].Alive;
            }
        }
    }

    public sealed class MatchResult
    {
        /// <summary>
        /// The winning team, or -1 for a draw. In a free-for-all every robot is its own team, so this is the
        /// winning robot's index; in 2v2 it is 0 (robots 0 and 2) or 1 (robots 1 and 3).
        /// </summary>
        public int Winner;
        public string Reason;
        public int Ticks;
        public float Seconds;

        /// <summary>Every zone win's Reason contains this ("Cyan held the zone for 15 s").</summary>
        public const string ZoneReasonTag = "held the zone";
        /// <summary>True if the round was won by holding the zone (works on a client's mirror too: it reads the reason).</summary>
        public bool ByZone => Reason != null && Reason.Contains(ZoneReasonTag);
    }

    /// <summary>
    /// One round between 2 to 4 bots, with optional hostile drones. Fully deterministic: the same config, seed and bot code
    /// always produce the same match. Call Step() once per tick, or RunToEnd().
    /// </summary>
    public sealed partial class Match
    {
        public ArenaConfig Config { get; }
        public int Seed { get; }
        public int Tick { get; private set; }
        public float Time => Tick * Config.Dt;
        public bool IsOver { get; private set; }
        public MatchResult Result { get; private set; }

        private readonly Robot[] _robots;
        private readonly List<Projectile> _projectiles = new List<Projectile>();
        private readonly List<Pickup> _pickups = new List<Pickup>();
        private readonly List<SimEvent> _events = new List<SimEvent>();
        private readonly CoverField _cover;
        private readonly DeterministicRandom _rng;
        /// <summary>Drones draw from their own random stream, so a match with no drones replays exactly as before.</summary>
        private readonly DeterministicRandom _droneRng;
        private readonly List<Drone> _drones = new List<Drone>();
        private int _nextPickupTick;

        public IReadOnlyList<Robot> Robots => _robots;
        public IReadOnlyList<Drone> Drones => _drones;
        /// <summary>True in a 2v2 match (ArenaConfig.TeamMode with 4 robots).</summary>
        public bool Teams { get; }
        public IReadOnlyList<Projectile> Projectiles => _projectiles;
        public IReadOnlyList<Pickup> Pickups => _pickups;
        public IReadOnlyList<SimEvent> Events => _events;
        /// <summary>
        /// The rectangles of the cover chunks still standing: what stops robots and shots right now. The same list
        /// object for the whole match; it gets shorter as chunks are shot away.
        /// </summary>
        public IReadOnlyList<ArenaRect> Cover => _cover.Live;
        /// <summary>
        /// Every cover chunk of the arena, standing or destroyed, in a fixed order (blocks in arena order; within a
        /// block row by row from low Y, each row from low X). Destroyed chunks stay in the list with Health 0.
        /// </summary>
        public IReadOnlyList<CoverChunk> CoverChunks => _cover.Chunks;
        /// <summary>How many chunks have been destroyed so far.</summary>
        public int CoverChunksDestroyed => _cover.Destroyed;
        /// <summary>Goes up each time a chunk is destroyed. Route maps compare it to know when to rebuild.</summary>
        internal int CoverVersion => _cover.Version;
        internal CoverField CoverField => _cover;
        /// <summary>Every robot's position, sampled every <see cref="TrackInterval"/> ticks. Used for match summaries.</summary>
        public IReadOnlyList<TrackSample> Track => _track;
        public const int TrackInterval = 30;
        private readonly List<TrackSample> _track = new List<TrackSample>();

        /// <param name="chassis0">Forces robot 0's chassis. Null: the bot picks (IChassisChoice), else Standard.</param>
        public Match(ArenaConfig config, int seed, IBot bot0, IBot bot1, string name0 = "Cyan", string name1 = "Magenta",
            ChassisType? chassis0 = null, ChassisType? chassis1 = null)
            : this(config, seed, new[] { bot0, bot1 }, new[] { name0, name1 }, new[] { chassis0, chassis1 })
        {
        }

        /// <summary>A match for 2 to 4 bots. Names and chassis may be null (defaults: colour names, the bot's own pick).</summary>
        public Match(ArenaConfig config, int seed, IReadOnlyList<IBot> bots, IReadOnlyList<string> names = null, IReadOnlyList<ChassisType?> chassis = null)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            if (bots == null || bots.Count < 2 || bots.Count > 4) throw new ArgumentException("A match needs 2 to 4 bots.", nameof(bots));
            Seed = seed;
            _rng = new DeterministicRandom(seed);
            _droneRng = new DeterministicRandom(unchecked(seed * 31 + 977));
            _zoneRng = new DeterministicRandom(unchecked(seed * 53 + 4211));
            _cover = new CoverField(config);

            int n = bots.Count;
            Teams = config.TeamMode && n == 4;
            _robots = new Robot[n];
            _zoneHoldTicks = new int[n];
            for (int i = 0; i < n; i++)
            {
                string name = names != null && i < names.Count && names[i] != null ? names[i] : DefaultName(i);
                ChassisType? forced = chassis != null && i < chassis.Count ? chassis[i] : null;
                _robots[i] = new Robot(i, name, bots[i], forced ?? ChassisOf(bots[i]), config, this) { Team = Teams ? i % 2 : i };
            }
            // Each robot plans on its own copy of the route map, varied a little by the seed (see NavGraph).
            foreach (Robot r in _robots)
                r.Nav = new Navigator(new NavVariety(config, seed * 7919 + 101 * (r.Index + 1)), r, this) { Spend = (r.Bot as GuardedBot)?.Spend };
            PlaceSpawns();

            for (int i = 0; i < config.DroneCount; i++)
            {
                var d = new Drone { Id = i };
                _drones.Add(d);
                SpawnDrone(d);
            }

            ScheduleNextPickup();

            foreach (Robot r in _robots)
            {
                try { r.Bot.OnStart(MakeBotInfo(r.Index)); }
                catch (BotBudgetExceededException e) { BudgetOverrun(r, "OnStart", e); }
                catch (Exception e) { BotError(r, "OnStart", e); }
            }
        }

        public static string DefaultName(int index) =>
            index == 0 ? "Cyan" : index == 1 ? "Magenta" : index == 2 ? "Lime" : index == 3 ? "White" : "Robot " + index;

        /// <summary>
        /// Robots 0 and 1 use the arena's spawns. With 4, each pair is split across the line between the spawns, so
        /// robots 0 and 2 (a team in 2v2) start on one side and 1 and 3 on the other, mirrored through the centre.
        /// With 3, the third starts off to the side of the centre. Spots are nudged clear of cover.
        /// </summary>
        private void PlaceSpawns()
        {
            ArenaConfig c = Config;
            Vec2 s0, s1;
            float h0, h1;
            if (c.CustomSpawns)
            {
                s0 = new Vec2(c.Spawn0X, c.Spawn0Y); h0 = c.Spawn0Heading;
                s1 = new Vec2(c.Spawn1X, c.Spawn1Y); h1 = c.Spawn1Heading;
            }
            else
            {
                s0 = new Vec2(c.SpawnInsetX, c.ArenaHeight * 0.5f); h0 = 0f;
                s1 = new Vec2(c.ArenaWidth - c.SpawnInsetX, c.ArenaHeight * 0.5f); h1 = 180f;
            }
            int n = _robots.Length;
            if (n == 2)
            {
                Place(0, s0, h0, false);
                Place(1, s1, h1, false);
                return;
            }

            Vec2 centre = new Vec2(c.ArenaWidth * 0.5f, c.ArenaHeight * 0.5f);
            Vec2 along = (s1 - s0).Length > 1f ? (s1 - s0).Normalized : new Vec2(1f, 0f);
            Vec2 side = new Vec2(-along.Y, along.X);
            if (n == 3)
            {
                Place(0, s0 - side * 120f, 0f, true);
                Place(1, s1 - side * 120f, 0f, true);
                Place(2, centre + side * (c.ArenaHeight * 0.33f), 0f, true);
                return;
            }
            float off = MathF.Min(250f, c.ArenaHeight * 0.28f);
            Place(0, s0 + side * off, 0f, true);
            Place(1, s1 - side * off, 0f, true);
            Place(2, s0 - side * off, 0f, true);
            Place(3, s1 + side * off, 0f, true);
        }

        private void Place(int i, Vec2 want, float heading, bool faceCentre)
        {
            Robot r = _robots[i];
            r.Position = faceCentre ? FreeSpotNear(want, i) : want;
            r.Heading = faceCentre ? ArenaMath.NormalizeAngle((new Vec2(Config.ArenaWidth * 0.5f, Config.ArenaHeight * 0.5f) - r.Position).Angle) : heading;
        }

        /// <summary>The nearest point to <paramref name="want"/> clear of walls, cover and the robots placed before this one.</summary>
        private Vec2 FreeSpotNear(Vec2 want, int placedBefore)
        {
            ArenaConfig c = Config;
            float m = c.CollisionRadius + 20f;
            bool Free(Vec2 p)
            {
                if (p.X < m || p.Y < m || p.X > c.ArenaWidth - m || p.Y > c.ArenaHeight - m) return false;
                if (_cover.Near(p, m)) return false;
                for (int j = 0; j < placedBefore; j++)
                    if (Vec2.Distance(p, _robots[j].Position) < c.CollisionRadius * 2f + 40f) return false;
                return true;
            }
            want = new Vec2(ArenaMath.Clamp(want.X, m, c.ArenaWidth - m), ArenaMath.Clamp(want.Y, m, c.ArenaHeight - m));
            if (Free(want)) return want;
            for (float rad = 20f; rad <= 500f; rad += 20f)
                for (int a = 0; a < 16; a++)
                {
                    Vec2 p = want + Vec2.FromAngle(a * 22.5f, rad);
                    if (Free(p)) return p;
                }
            return want;
        }

        /// <summary>The chassis a bot asks for, or Standard if it doesn't say (or its answer is broken).</summary>
        private static ChassisType ChassisOf(IBot bot)
        {
            if (!(bot is IChassisChoice choice)) return ChassisType.Standard;
            try
            {
                ChassisType t = choice.Chassis;
                return t >= ChassisType.Standard && t <= ChassisType.Sniper ? t : ChassisType.Standard;
            }
            catch (Exception) { return ChassisType.Standard; }
        }

        /// <summary>The robot's specs as its bot sees them: chassis multipliers already applied.</summary>
        public BotInfo MakeBotInfo(int robotIndex)
        {
            ArenaConfig c = Config;
            Robot r = _robots[robotIndex];
            return new BotInfo(robotIndex, c.ArenaWidth, c.ArenaHeight, _cover.Live, c.TickRate, c.MaxMatchSeconds,
                r.TopSpeed, r.Acceleration, r.TurnRate, c.TurretTurnRate, c.RadarSweepRate, r.BaseRadarRange, c.RadarArcDeg,
                ToSpecs(c.MainGun, r.MainGunEnergyCost, c.MainGun.ArmorWear), ToSpecs(c.MachineGun, r.MachineGunEnergyCost, r.MachineGunArmorWear), c.MaxEnergy, c.RepairRate, c.RepairEnergyPerHealth,
                c.RadarStillRangeMultiplier, c.RadarMovingRangeMultiplier, c.OpeningRadarSeconds, c.OpeningRadarMultiplier, c.RadarSeesThroughCover,
                c.SittingDuckRange, c.SittingDuckStillSpeed, c.SittingDuckGraceSeconds, c.SittingDuckDamageMultiplier,
                r.Loadout, c.AllLoadouts(), c.NavPlanCost, c.NavQueryCost, c.NavCheckCost,
                _robots.Length, r.Team, TeammatesOf(r), c.FriendlyFire, c.DroneCount, c.DroneRange, c.DroneSpeed, c.DroneHealth, c.CoverChunkHealth);
        }

        private int[] TeammatesOf(Robot r)
        {
            var list = new List<int>();
            foreach (Robot o in _robots) if (o != r && o.Team == r.Team) list.Add(o.Index);
            return list.ToArray();
        }

        /// <summary>True if <paramref name="a"/>'s shots and rams can hurt <paramref name="b"/>.</summary>
        private bool CanHurt(Robot a, Robot b) => a != b && (a.Team != b.Team || Config.FriendlyFire);

        private static WeaponSpecs ToSpecs(WeaponSpec w, float energyCost, float armorWear) =>
            new WeaponSpecs(w.Damage, w.ProjectileSpeed, w.FireInterval, armorWear, w.SpreadDeg, energyCost);

        public MatchResult RunToEnd()
        {
            while (!IsOver) Step();
            return Result;
        }

        /// <summary>Advances the match by one tick.</summary>
        /// <summary>
        /// The coach gives a robot live orders; they take effect at the start of the next tick. Refused (false)
        /// during the cooldown (ArenaConfig.OrderCooldownSeconds) or after the match. <paramref name="wait"/> is the
        /// seconds left on the cooldown.
        /// </summary>
        public bool GiveOrders(int robot, CoachOrders orders, out float wait)
        {
            Robot r = _robots[robot];
            wait = OrderCooldownLeft(robot);
            if (IsOver || orders == null || wait > 0f) return false;
            r.PendingOrders = orders;
            r.LastOrderTime = Time;
            return true;
        }

        /// <summary>
        /// An order button (designer 2026-12-16): sets one field of the robot's current orders (Robot.Orders), keeping the
        /// others, through the same path as <see cref="GiveOrders"/>, so it shares the order cooldown with typed orders and
        /// takes effect at the start of the next tick. Free: no AI call. False during the cooldown, after the match, or for
        /// an unknown button; <paramref name="wait"/> is the seconds left on the cooldown.
        /// </summary>
        public bool PressButton(int robot, OrderButton b, out float wait)
        {
            Robot r = _robots[robot];
            wait = 0f;
            if (!OrderButtons.IsValid(b)) return Refuse(r, "unknown button");
            if (OrderButtons.KindOf(b) != ButtonKind.Orders) return PressTactic(r, b, out wait);
            wait = OrderCooldownLeft(robot);
            if (GiveOrders(robot, OrderButtons.Apply(r.PendingOrders ?? r.Orders, b, r.Integrity), out wait)) return Accept(r);
            return Refuse(r, IsOver ? "the match is over" : $"next order in {wait:0.0} s");
        }

        // ------------------------------------------------------------ abilities and CPU coaches

        /// <summary>
        /// Picks the robot's one-shot ability. Only before the first tick: later calls are ignored (so is a value outside
        /// AbilityType). A CPU-coached robot with no ability picks its own when it is flagged (SetCpuCoached).
        /// </summary>
        public void SetAbility(int robot, AbilityType a)
        {
            if (Tick > 0 || !OrderButtons.IsValid(a)) return;
            _robots[robot].Ability = a;
        }

        /// <summary>
        /// Puts a robot under a CPU coach (no human coaching it) or takes it off. The CPU coach presses order buttons and
        /// fires the ability like a player (see <see cref="CpuCoach"/>); before the first tick, a robot with no ability
        /// gets one picked. Allowed before or during the match. Mirrors never step, so it does nothing there.
        /// </summary>
        public void SetCpuCoached(int robot, bool on)
        {
            Robot r = _robots[robot];
            if (!on) { r.Cpu = null; return; }
            if (r.Cpu != null) return;
            r.Cpu = new CpuCoach(Seed, robot);
            if (Tick == 0 && r.Ability == AbilityType.None) r.Ability = r.Cpu.PickAbility(r);
        }

        public bool IsCpuCoached(int robot) => _robots[robot].Cpu != null;
        public AbilityType AbilityOf(int robot) => _robots[robot].Ability;
        /// <summary>True once the robot's ability has been fired (or is about to fire at the next tick).</summary>
        public bool AbilityUsed(int robot) => _robots[robot].AbilityUsed || _robots[robot].AbilityPending;
        /// <summary>Seconds left of the robot's running ability effect, 0 if none.</summary>
        public float AbilityActiveLeft(int robot) => _robots[robot].AbilityTicksLeft * Config.Dt;

        /// <summary>
        /// Fires the robot's ability; it takes effect at the start of the next tick. False (with a reason) if it has none,
        /// already used it, is out, or the match is over.
        /// </summary>
        public bool UseAbility(int robot, out string reason)
        {
            Robot r = _robots[robot];
            reason = IsOver ? "the match is over" : r.Ability == AbilityType.None ? "no ability picked"
                : r.AbilityUsed || r.AbilityPending ? "ability already used" : !r.Alive ? "the robot is out" : null;
            if (reason != null) return false;
            r.AbilityPending = true;
            return true;
        }

        private void RunCpuCoaches()
        {
            foreach (Robot r in _robots) r.Cpu?.Tick(this);
        }

        private void ApplyPendingAbilities()
        {
            foreach (Robot r in _robots)
            {
                if (!r.AbilityPending) continue;
                r.AbilityPending = false;
                if (!r.Alive) continue;
                r.AbilityUsed = true;
                var used = new SimEvent { Type = SimEventType.AbilityUsed, Robot = r.Index, Value = (float)r.Ability, Position = r.Position };
                switch (r.Ability)
                {
                    case AbilityType.Overdrive:
                        r.AbilityTicksLeft = Math.Max(1, (int)MathF.Round(Config.OverdriveSeconds * Config.TickRate));
                        Emit(used);
                        break;
                    case AbilityType.Smoke:
                        r.AbilityTicksLeft = Math.Max(1, (int)MathF.Round(Config.SmokeSeconds * Config.TickRate));
                        Emit(used);
                        break;
                    case AbilityType.EmergencyRepair:
                    {
                        PartState p = MostDamagedPart(r);
                        used.Part = p.Id;
                        used.Value2 = p.MaxHealth - p.Health;
                        p.Health = p.MaxHealth;
                        p.Armor = p.MaxArmor;
                        Emit(used);
                        Emit(new SimEvent { Type = SimEventType.AbilityEnded, Robot = r.Index, Value = (float)r.Ability, Part = p.Id, Position = r.Position });
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Emergency repair's part: the mounted part with the lowest health fraction (a destroyed one counts as 0); ties go
        /// to the hulls, then treads, then guns, then radar. If every part has full health, the one with the most worn armor.
        /// </summary>
        internal static PartState MostDamagedPart(Robot r)
        {
            PartId[] order = { PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.MainGun, PartId.SecondMainGun, PartId.MachineGun, PartId.Radar };
            PartState best = null;
            foreach (PartId id in order)
            {
                PartState p = r.Part(id);
                if (!p.Mounted) continue;
                if (best == null || p.Fraction < best.Fraction) best = p;
            }
            if (best != null && best.Fraction >= 1f)
                foreach (PartId id in order)
                {
                    PartState p = r.Part(id);
                    if (!p.Mounted || p.MaxArmor <= 0f) continue;
                    if (p.Armor / p.MaxArmor < best.Armor / MathF.Max(best.MaxArmor, 1e-6f)) best = p;
                }
            return best ?? r.Part(PartId.FrontHull);
        }

        /// <summary>At the end of a tick: running effects count down; AbilityEnded when one runs out.</summary>
        private void StepAbilities()
        {
            foreach (Robot r in _robots)
            {
                if (r.AbilityTicksLeft <= 0) continue;
                r.AbilityTicksLeft--;
                if (r.AbilityTicksLeft == 0)
                    Emit(new SimEvent { Type = SimEventType.AbilityEnded, Robot = r.Index, Value = (float)r.Ability, Position = r.Position });
            }
        }

        /// <summary>Seconds until the coach may give this robot orders again (0 = now).</summary>
        public float OrderCooldownLeft(int robot) => MathF.Max(0f, _robots[robot].LastOrderTime + Config.OrderCooldownSeconds - Time);

        private int _ordersVersion;

        private void ApplyPendingOrders()
        {
            foreach (Robot r in _robots)
            {
                if (r.PendingOrders == null) continue;
                r.Orders = r.PendingOrders.Stamped(++_ordersVersion, Time);
                r.PendingOrders = null;
                Emit(new SimEvent { Type = SimEventType.OrdersGiven, Robot = r.Index, Text = r.Orders.ToString(), Text2 = r.Orders.Note });
            }
        }

        public void Step()
        {
            if (IsOver) return;
            float dt = Config.Dt;
            RunCpuCoaches();
            ApplyPendingOrders();
            ApplyPendingAbilities();
            ApplyPendingTactics();

            if (Tick % TrackInterval == 0) RecordTrack();
            foreach (Robot r in _robots) if (r.Alive) ScanRadar(r);

            // 1. Bots think.
            foreach (Robot r in _robots)
            {
                if (!r.Alive) continue;
                r.Sensors.Hits.Clear();
                r.Sensors.Hits.AddRange(r.HitsPending);
                r.HitsPending.Clear();
                r.Sensors.BumpedThisTick = r.BumpedPending;
                r.BumpedPending = false;
                r.Sensors.Refresh();
                r.Nav.Observe();
                r.Controls.PendingLogs.Clear();
                try { r.Bot.OnTick(r.Sensors, r.Controls); }
                catch (BotBudgetExceededException e) { BudgetOverrun(r, "OnTick", e); }
                catch (Exception e) { BotError(r, "OnTick", e); }
                FlushLogs(r);
            }

            // 2. Robots act. Repair first, so a robot that starts repairing this tick can't also fire.
            foreach (Robot r in _robots)
            {
                if (!r.Alive) continue;
                StepRepair(r, dt);
                Move(r, dt);
                Fire(r, dt);
                r.Controls.ResetTriggers();
            }
            ResolveRobotCollisions();
            UpdateSittingDucks(dt);
            StepMines();
            StepDrones(dt);

            // 3. Shots fly.
            StepProjectiles(dt);

            // 4. Pickups.
            StepPickups();
            StepAbilities();
            StepZone(dt);

            Tick++;
            CheckEnd();
        }

        // ---------------------------------------------------------------- movement

        private void Move(Robot r, float dt)
        {
            ArenaConfig c = Config;
            r.MainGunCooldown -= dt;
            r.MachineGunCooldown -= dt;
            r.SecondMainGunCooldown -= dt;

            r.TurretRelative = ArenaMath.NormalizeAngle(r.TurretRelative + r.Controls.TurretTurn * c.TurretTurnRate * dt);
            r.RadarRelative = ArenaMath.NormalizeAngle(r.RadarRelative + r.Controls.RadarTurn * c.RadarSweepRate * dt);

            if (!r.CanMove) { r.Speed = 0f; return; }

            r.GetMobility(c, out float speedMult, out float turnMult, out float pullDeg);
            if (r.Repairing != null) speedMult *= c.RepairSpeedMultiplier;
            float accel = r.Acceleration;
            if (r.Overdriven) { speedMult *= c.OverdriveSpeedMultiplier; accel *= c.OverdriveSpeedMultiplier; }
            float energy = EnergySpeed(r);
            speedMult *= energy; accel *= energy;
            if (r.Slowed) speedMult *= c.MineSlowMultiplier;
            float target = r.Controls.Throttle * r.TopSpeed * speedMult;
            float maxDelta = accel * dt;
            r.Speed += ArenaMath.Clamp(target - r.Speed, -maxDelta, maxDelta);

            float speedFraction = MathF.Abs(r.Speed) / r.TopSpeed;
            float turn = r.Controls.Turn * r.TurnRate * turnMult + pullDeg * speedFraction;
            r.Heading = ArenaMath.NormalizeAngle(r.Heading + turn * dt);
            r.Position += Vec2.FromAngle(r.Heading, r.Speed * dt);

            if (CollideWithWorld(r))
            {
                r.Speed = 0f;
                r.BumpedPending = true;
            }
        }

        /// <summary>Pushes a robot out of walls and cover. Returns true if it touched anything.</summary>
        private bool CollideWithWorld(Robot r)
        {
            ArenaConfig c = Config;
            float rad = c.CollisionRadius;
            bool hit = false;
            Vec2 p = r.Position;

            float cx = ArenaMath.Clamp(p.X, rad, c.ArenaWidth - rad);
            float cy = ArenaMath.Clamp(p.Y, rad, c.ArenaHeight - rad);
            if (cx != p.X || cy != p.Y) { p = new Vec2(cx, cy); hit = true; }

            // Standing cover, as merged rectangles. The rectangle the robot is deepest into pushes first, so where two
            // rectangles of a broken block meet along a flat face the robot slides along it without catching on the seam.
            ArenaRect[] solid = _cover.Solid;
            if (_pushed.Length < solid.Length) _pushed = new bool[solid.Length];
            for (int i = 0; i < solid.Length; i++) _pushed[i] = false;
            for (int pass = 0; pass < solid.Length; pass++)
            {
                int deepest = -1;
                float dist = rad;
                Vec2 closest = p, d = Vec2.Zero;
                for (int i = 0; i < solid.Length; i++)
                {
                    if (_pushed[i]) continue;
                    ArenaRect b = solid[i];
                    Vec2 near = new Vec2(ArenaMath.Clamp(p.X, b.MinX, b.MaxX), ArenaMath.Clamp(p.Y, b.MinY, b.MaxY));
                    Vec2 off = p - near;
                    float len = off.Length;
                    if (len < dist) { dist = len; deepest = i; closest = near; d = off; }
                }
                if (deepest < 0) break;
                _pushed[deepest] = true;
                ArenaRect box = solid[deepest];
                hit = true;
                if (dist > 1e-4f)
                {
                    p = closest + d / dist * rad;
                }
                else
                {
                    // Center is inside the box: push out along the shallowest side.
                    float left = p.X - box.MinX, right = box.MaxX - p.X, down = p.Y - box.MinY, up = box.MaxY - p.Y;
                    float m = MathF.Min(MathF.Min(left, right), MathF.Min(down, up));
                    if (m == left) p = new Vec2(box.MinX - rad, p.Y);
                    else if (m == right) p = new Vec2(box.MaxX + rad, p.Y);
                    else if (m == down) p = new Vec2(p.X, box.MinY - rad);
                    else p = new Vec2(p.X, box.MaxY + rad);
                }
            }
            r.Position = p;
            return hit;
        }

        private bool[] _pushed = new bool[8];

        private void ResolveRobotCollisions()
        {
            for (int i = 0; i < _robots.Length; i++)
                for (int j = i + 1; j < _robots.Length; j++)
                    ResolveRobotCollision(_robots[i], _robots[j]);
        }

        private void ResolveRobotCollision(Robot a, Robot b)
        {
            if (!a.Alive || !b.Alive) return;
            Vec2 d = b.Position - a.Position;
            float dist = d.Length;
            float min = Config.CollisionRadius * 2f;
            if (dist >= min) return;
            Vec2 n = dist > 1e-4f ? d / dist : new Vec2(1f, 0f);

            // Ramming: only unarmored parts take (small) health damage; armor is never touched.
            float closing = Vec2.Dot(a.Velocity - b.Velocity, n);
            if (closing >= Config.RamMinClosingSpeed && CanHurt(a, b))
            {
                float dmg = Config.RamDamageAtTopSpeed * closing / Config.TopSpeed;
                Vec2 contact = a.Position + n * (dist * 0.5f);
                RamHit(a, b, n.Angle, dmg, closing, contact);
                RamHit(b, a, (-n).Angle, dmg, closing, contact);
            }

            float push = (min - dist) * 0.5f;
            a.Position -= n * push;
            b.Position += n * push;
            a.Speed = 0f; b.Speed = 0f;
            a.BumpedPending = true; b.BumpedPending = true;
            CollideWithWorld(a);
            CollideWithWorld(b);
        }

        /// <param name="towardOther">Absolute angle from the victim toward the robot it collided with.</param>
        private void RamHit(Robot victim, Robot other, float towardOther, float damage, float closing, Vec2 contact)
        {
            float rel = ArenaMath.AngleDelta(victim.Heading, towardOther);
            PartId part;
            if (MathF.Abs(rel) <= 45f) part = PartId.FrontHull;
            else if (MathF.Abs(rel) >= 135f) part = PartId.RearHull;
            else part = rel > 0f ? PartId.TreadLeft : PartId.TreadRight;
            part = ExposedPart(victim, part, MathF.Cos(rel * ArenaMath.DegToRad));

            PartState state = victim.Part(part);
            float dealt = state.Armor <= 0f ? MathF.Min(damage * DamageTakenMultiplier(victim), state.Health) : 0f;
            ApplyDamage(victim, other.Index, part, WeaponType.Ram, dealt, 0f, contact);
            victim.HitsPending.Add(new HitReport(part, WeaponType.Ram, dealt, false, towardOther));
        }

        /// <summary>
        /// A robot that stays nearly stopped within range of a living enemy for longer than the grace
        /// period takes extra damage until it moves again. Pushing nose-to-nose counts as stopped.
        /// </summary>
        private void UpdateSittingDucks(float dt)
        {
            ArenaConfig c = Config;
            foreach (Robot r in _robots)
            {
                Robot foe = NearestEnemy(r);
                bool close = r.Alive && foe != null && Vec2.Distance(r.Position, foe.Position) <= c.SittingDuckRange;
                bool still = MathF.Abs(r.Speed) < c.SittingDuckStillSpeed;
                r.StillUpCloseSeconds = close && still ? r.StillUpCloseSeconds + dt : 0f;
                bool duck = r.StillUpCloseSeconds >= c.SittingDuckGraceSeconds;
                if (duck && !r.SittingDuck)
                    Emit(new SimEvent { Type = SimEventType.SittingDuck, Robot = r.Index, OtherRobot = foe?.Index ?? -1, Value = c.SittingDuckDamageMultiplier, Position = r.Position });
                r.SittingDuck = duck;
            }
        }

        /// <summary>The closest living robot on another team, or null.</summary>
        private Robot NearestEnemy(Robot r)
        {
            Robot best = null;
            float bestD = float.MaxValue;
            foreach (Robot o in _robots)
            {
                if (o == r || !o.Alive || o.Team == r.Team) continue;
                float d = Vec2.Distance(r.Position, o.Position);
                if (d < bestD) { bestD = d; best = o; }
            }
            return best;
        }

        private float DamageTakenMultiplier(Robot r) => (r.SittingDuck ? Config.SittingDuckDamageMultiplier : 1f) * EnergyDamageTaken(r);

        /// <summary>If the struck part is already destroyed, the shot or ram reaches the part behind it.</summary>
        private static PartId ExposedPart(Robot r, PartId part, float localX)
        {
            if ((part == PartId.TreadLeft || part == PartId.TreadRight) && r.Part(part).Destroyed)
                part = localX >= 0f ? PartId.FrontHull : PartId.RearHull;
            if (part == PartId.FrontHull && r.Part(PartId.FrontHull).Destroyed) part = PartId.RearHull;
            else if (part == PartId.RearHull && r.Part(PartId.RearHull).Destroyed) part = PartId.FrontHull;
            return part;
        }

        /// <summary>Removes health from a part and emits the hit, critical, destroyed and robot-out events.</summary>
        private void ApplyDamage(Robot target, int attacker, PartId part, WeaponType weapon, float dealt, float effectiveArmor, Vec2 at)
        {
            PartState state = target.Part(part);
            bool wasCritical = state.Fraction < Config.CriticalFraction;
            state.Health -= dealt;
            if (state.Health < 1e-4f) state.Health = 0f;

            Emit(new SimEvent { Type = SimEventType.Hit, Robot = target.Index, OtherRobot = attacker, Part = part, Weapon = weapon, Value = dealt, Value2 = effectiveArmor, Position = at });

            if (dealt <= 0f) return;
            if (state.Destroyed)
            {
                Emit(new SimEvent { Type = SimEventType.PartDestroyed, Robot = target.Index, OtherRobot = attacker, Part = part, Position = at });
                if (target.Repairing == part) target.Repairing = null;
                if (!target.Alive)
                    Emit(new SimEvent { Type = SimEventType.RobotOut, Robot = target.Index, OtherRobot = attacker, Position = target.Position });
            }
            else if (!wasCritical && state.Fraction < Config.CriticalFraction)
            {
                Emit(new SimEvent { Type = SimEventType.PartCritical, Robot = target.Index, Part = part, Position = at });
            }
        }

        // ---------------------------------------------------------------- weapons

        private void Fire(Robot r, float dt)
        {
            ArenaConfig c = Config;
            // Twin barrels (Titan) sit side by side on the turret; a single main gun fires from the center.
            float barrel = r.Loadout.HasSecondMainGun ? TwinBarrelOffset : 0f;
            if (r.Controls.FireMainGun && r.MainGunCanFire(c))
            {
                r.Energy -= r.MainGunEnergyCost;
                Shoot(r, WeaponType.MainGun, c.MainGun, r.Part(PartId.MainGun), barrel);
                r.MainGunCooldown = WeaponInterval(c.MainGun, r.Part(PartId.MainGun)) / FireRate(r);
            }
            if (r.Controls.FireSecondMainGun && r.SecondMainGunCanFire(c))
            {
                r.Energy -= r.MainGunEnergyCost;
                Shoot(r, WeaponType.MainGun, c.MainGun, r.Part(PartId.SecondMainGun), -barrel);
                r.SecondMainGunCooldown = WeaponInterval(c.MainGun, r.Part(PartId.SecondMainGun)) / FireRate(r);
            }
            if (r.Controls.FireMachineGun && r.MachineGunCanFire(c))
            {
                r.Energy -= r.MachineGunEnergyCost;
                Shoot(r, WeaponType.MachineGun, c.MachineGun, r.Part(PartId.MachineGun), 0f, r.MachineGunArmorWear);
                r.MachineGunCooldown = WeaponInterval(c.MachineGun, r.Part(PartId.MachineGun)) / FireRate(r);
            }
        }

        /// <summary>Fire-rate multiplier: Overdrive's while it runs, else 1.</summary>
        private float FireRate(Robot r) => (r.Overdriven ? Config.OverdriveFireRateMultiplier : 1f) * EnergyFireRate(r);

        /// <summary>Sideways distance of each of Titan's twin barrels from the turret's center line.</summary>
        public const float TwinBarrelOffset = 4.5f;

        private static float WeaponInterval(WeaponSpec w, PartState gun) =>
            w.FireInterval * ArenaMath.Lerp(w.DamagedIntervalMultiplier, 1f, gun.Fraction);

        /// <param name="lateral">Sideways offset of the barrel, positive to the turret's left.</param>
        private void Shoot(Robot r, WeaponType type, WeaponSpec w, PartState gun, float lateral, float armorWear = -1f)
        {
            float spread = w.SpreadDeg + w.DamagedExtraSpreadDeg * (1f - gun.Fraction);
            float angle = r.TurretHeading + _rng.NextSigned() * spread;
            Vec2 dir = Vec2.FromAngle(angle);
            Vec2 muzzle = r.Position + dir * Config.MuzzleDistance;
            if (lateral != 0f) muzzle += Vec2.FromAngle(r.TurretHeading + 90f, lateral);
            _projectiles.Add(new Projectile
            {
                Owner = r.Index,
                Weapon = type,
                Position = muzzle,
                Velocity = dir * w.ProjectileSpeed,
                Damage = w.Damage,
                ArmorWear = armorWear >= 0f ? armorWear : w.ArmorWear,
                RangeLeft = w.MaxRange,
                FiredTick = Tick,
            });
            // Part tells which gun fired (MainGun or SecondMainGun for main-gun shots).
            Emit(new SimEvent { Type = SimEventType.Fired, Robot = r.Index, Weapon = type, Part = gun.Id, Position = r.Position, Value = angle });
        }

        private void StepProjectiles(float dt)
        {
            for (int i = _projectiles.Count - 1; i >= 0; i--)
            {
                Projectile p = _projectiles[i];
                Vec2 start = p.Position;
                Vec2 delta = p.Velocity * dt;

                float bestT = 1f;
                int hitRobot = -1, hitDrone = -1;
                bool hitSomething = false;
                Vec2 localNormal = Vec2.Zero, localPoint = Vec2.Zero, localDir = Vec2.Zero;

                int hitChunk = _cover.FirstHit(start, delta, ref bestT);
                if (hitChunk >= 0) hitSomething = true;

                Robot shooter = p.Owner >= 0 ? _robots[p.Owner] : null;
                foreach (Robot r in _robots)
                {
                    if (!r.Alive || (shooter != null && !CanHurt(shooter, r))) continue;
                    // A called drone's shots (owned by its robot) never hurt that robot's team, friendly fire or not.
                    if (shooter != null && p.Weapon == WeaponType.DroneGun && r.Team == shooter.Team) continue;
                    Vec2 ls = (start - r.Position).Rotated(-r.Heading);
                    Vec2 ld = delta.Rotated(-r.Heading);
                    float hx = Config.RobotLength * 0.5f, hy = Config.RobotWidth * 0.5f;
                    if (Geometry.SegmentVsBox(ls, ld, -hx, -hy, hx, hy, out float t, out Vec2 n) && t <= bestT)
                    {
                        bestT = t; hitSomething = true; hitRobot = r.Index; hitChunk = -1;
                        localNormal = n; localPoint = ls + ld * t; localDir = ld.Normalized;
                    }
                }

                // Robots' shots also hit drones (drones never hit each other).
                if (shooter != null)
                {
                    for (int d = 0; d < _drones.Count; d++)
                    {
                        if (!_drones[d].Alive) continue;
                        if (_drones[d].Team >= 0 && _drones[d].Team == shooter.Team) continue; // own team's called drone: shots pass through
                        if (SegmentVsCircle(start, delta, _drones[d].Position, Config.DroneRadius, out float t) && t <= bestT)
                        {
                            bestT = t; hitSomething = true; hitRobot = -1; hitDrone = d; hitChunk = -1;
                        }
                    }
                }

                if (hitSomething)
                {
                    if (hitRobot >= 0) ApplyHit(_robots[hitRobot], p, start + delta * bestT, localPoint, localNormal, localDir);
                    else if (hitDrone >= 0) HitDrone(_drones[hitDrone], p, start + delta * bestT);
                    else if (hitChunk >= 0) HitCover(hitChunk, p, start + delta * bestT);
                    _projectiles.RemoveAt(i);
                    continue;
                }

                p.Position = start + delta;
                p.RangeLeft -= delta.Length;
                Vec2 q = p.Position;
                if (p.RangeLeft <= 0f || q.X < 0f || q.Y < 0f || q.X > Config.ArenaWidth || q.Y > Config.ArenaHeight)
                    _projectiles.RemoveAt(i);
            }
        }

        /// <summary>
        /// Cover takes every weapon's full damage, no armor (designer 2026-12-16). The shot stops there either way;
        /// the chunk that runs out of health disappears.
        /// </summary>
        private void HitCover(int chunk, Projectile p, Vec2 at)
        {
            float dealt = _cover.Damage(chunk, p.Damage, out bool destroyed);
            Emit(new SimEvent { Type = SimEventType.CoverHit, Robot = p.Owner, Weapon = p.Weapon, Value = dealt, Value2 = chunk, Position = at });
            if (destroyed)
                Emit(new SimEvent { Type = SimEventType.CoverDestroyed, Robot = p.Owner, Weapon = p.Weapon, Value2 = chunk, Position = _cover.Chunks[chunk].Rect.Center });
        }

        private void ApplyHit(Robot target, Projectile p, Vec2 worldPoint, Vec2 localPoint, Vec2 localNormal, Vec2 localDir)
        {
            ArenaConfig c = Config;
            PartId part = PickPart(target, localPoint, localNormal);
            PartState state = target.Part(part);

            float cos = MathF.Max(0f, Vec2.Dot(-localDir, localNormal));
            HitOutcome o = DamageModel.Resolve(p.Damage, state.Armor, p.ArmorWear, cos, c.RicochetAngleDeg);
            float fromDir = ArenaMath.NormalizeAngle((-p.Velocity).Angle);

            if (o.Ricochet)
            {
                Emit(new SimEvent { Type = SimEventType.Ricochet, Robot = target.Index, OtherRobot = p.Owner, Part = part, Weapon = p.Weapon, Position = worldPoint });
                target.HitsPending.Add(new HitReport(part, p.Weapon, 0f, true, fromDir));
                return;
            }

            float dealt = MathF.Min(o.Damage * DamageTakenMultiplier(target), state.Health);
            state.Armor = o.ArmorAfter;
            ApplyDamage(target, p.Owner, part, p.Weapon, dealt, o.EffectiveArmor, worldPoint);
            target.HitsPending.Add(new HitReport(part, p.Weapon, dealt, false, fromDir));
        }

        /// <summary>Which part a shot strikes, from where it hit the robot's box. See DESIGN.md.</summary>
        private PartId PickPart(Robot r, Vec2 localPoint, Vec2 localNormal)
        {
            ArenaConfig c = Config;
            float treadInner = c.RobotWidth * 0.5f - c.TreadWidth;
            PartId part;

            if (localNormal.Y != 0f)
                part = localNormal.Y > 0f ? PartId.TreadLeft : PartId.TreadRight;
            else if (MathF.Abs(localPoint.Y) > treadInner)
                part = localPoint.Y > 0f ? PartId.TreadLeft : PartId.TreadRight;
            else
                part = localNormal.X > 0f ? PartId.FrontHull : PartId.RearHull;

            // A destroyed tread exposes the hull behind it; a destroyed hull section passes the shot to the other.
            part = ExposedPart(r, part, localPoint.X);

            // Mounted parts: some hull hits strike a gun or the radar instead.
            if (part == PartId.FrontHull && _rng.NextFloat() < c.FrontHullToGunChance)
            {
                // Pick one of the guns this chassis mounts; if that one is gone, try the other.
                PartId first = r.Loadout.HasMainGun ? PartId.MainGun : PartId.MachineGun;
                PartId second = r.Loadout.HasSecondMainGun ? PartId.SecondMainGun : r.Loadout.HasMainGun && r.Loadout.HasMachineGun ? PartId.MachineGun : first;
                bool pickFirst = _rng.NextFloat() < 0.5f;
                PartId gun = pickFirst ? first : second;
                PartId other = pickFirst ? second : first;
                if (!r.Part(gun).Destroyed) part = gun;
                else if (!r.Part(other).Destroyed) part = other;
            }
            else if (part == PartId.RearHull && _rng.NextFloat() < c.RearHullToRadarChance && !r.Part(PartId.Radar).Destroyed)
            {
                part = PartId.Radar;
            }
            return part;
        }

        // ---------------------------------------------------------------- radar

        private void ScanRadar(Robot r)
        {
            r.ContactsThisTick.Clear();
            r.PickupsThisTick.Clear();
            r.AlliesThisTick.Clear();
            r.DronesThisTick.Clear();
            // Teammates are always known, radar or not.
            foreach (Robot o in _robots)
            {
                if (o == r || !o.Alive || o.Team != r.Team) continue;
                Vec2 d = o.Position - r.Position;
                r.AlliesThisTick.Add(new RadarContact(o.Index, o.Position, o.Velocity, o.Heading, o.TurretHeading, d.Length, d.Angle, o.Chassis));
            }
            if (Config.PickupsAlwaysVisible)
                foreach (Pickup p in _pickups) r.PickupsThisTick.Add(new PickupInfo(p.Position, p.Energy));
            // Own team's called drones and mines are always known; enemy mines once revealed to this team.
            foreach (Drone d in _drones)
            {
                if (!d.Alive || d.Team < 0 || d.Team != r.Team) continue;
                Vec2 dd = d.Position - r.Position;
                r.DronesThisTick.Add(new DroneContact(d.Id, d.Position, d.Velocity, dd.Length, dd.Angle, d.Fraction, true, d.Owner));
            }
            r.MinesThisTick.Clear();
            foreach (Mine k in _mines)
                if (k.KnownTo(r.Team)) r.MinesThisTick.Add(new MineInfo(k.Position, k.Team == r.Team, k.Armed, k.Owner));

            float range = r.CurrentRadarRange(Config);
            if (range <= 0f) return;
            foreach (Robot o in _robots)
            {
                if (o.Index == r.Index || !o.Alive || o.Team == r.Team || o.Smoked) continue;
                if (!InRadarCone(r, o.Position, range, out float dist, out float bearing)) continue;
                r.ContactsThisTick.Add(new RadarContact(o.Index, o.Position, o.Velocity, o.Heading, o.TurretHeading, dist, bearing, o.Chassis));
            }
            foreach (Drone d in _drones)
            {
                if (!d.Alive || (d.Team >= 0 && d.Team == r.Team) || !InRadarCone(r, d.Position, range, out float dist, out float bearing)) continue;
                r.DronesThisTick.Add(new DroneContact(d.Id, d.Position, d.Velocity, dist, bearing, d.Fraction, false, d.Owner));
            }
            if (!Config.PickupsAlwaysVisible)
            {
                foreach (Pickup p in _pickups)
                    if (InRadarCone(r, p.Position, range, out _, out _))
                        r.PickupsThisTick.Add(new PickupInfo(p.Position, p.Energy));
            }
        }

        public bool InRadarCone(Robot r, Vec2 point, float range, out float dist, out float bearing)
        {
            Vec2 d = point - r.Position;
            dist = d.Length;
            bearing = d.Angle;
            if (dist > range) return false;
            if (MathF.Abs(ArenaMath.AngleDelta(r.RadarHeading, bearing)) > Config.RadarArcDeg * 0.5f) return false;
            return Config.RadarSeesThroughCover || !BlockedByCover(r.Position, point);
        }

        /// <summary>True if cover that is still standing sits on the straight line between two points.</summary>
        public bool BlockedByCover(Vec2 from, Vec2 to) => _cover.Blocks(from, to);

        // ---------------------------------------------------------------- pickups and repair

        private void ScheduleNextPickup()
        {
            float seconds = _rng.Range(Config.PickupMinInterval, Config.PickupMaxInterval);
            _nextPickupTick = Tick + Math.Max(1, (int)MathF.Round(seconds * Config.TickRate));
        }

        private void StepPickups()
        {
            ArenaConfig c = Config;
            if (Tick >= _nextPickupTick)
            {
                if (_pickups.Count < c.MaxPickups && TryFindPickupSpot(out Vec2 spot))
                {
                    _pickups.Add(new Pickup { Position = spot, Energy = c.PickupEnergy });
                    Emit(new SimEvent { Type = SimEventType.PickupSpawned, Position = spot, Value = c.PickupEnergy });
                }
                ScheduleNextPickup();
            }

            float reach = c.CollisionRadius + c.PickupRadius;
            for (int i = _pickups.Count - 1; i >= 0; i--)
            {
                foreach (Robot r in _robots)
                {
                    if (!r.Alive || Vec2.Distance(r.Position, _pickups[i].Position) > reach) continue;
                    float gained = MathF.Min(_pickups[i].Energy, c.MaxEnergy - r.Energy);
                    r.Energy += gained;
                    Emit(new SimEvent { Type = SimEventType.PickupCollected, Robot = r.Index, Value = gained, Position = _pickups[i].Position });
                    _pickups.RemoveAt(i);
                    break;
                }
            }
        }

        private bool TryFindPickupSpot(out Vec2 spot)
        {
            ArenaConfig c = Config;
            float m = c.PickupMargin;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                Vec2 p = new Vec2(_rng.Range(m, c.ArenaWidth - m), _rng.Range(m, c.ArenaHeight - m));
                if (!_cover.Near(p, m)) { spot = p; return true; }
            }
            spot = Vec2.Zero;
            return false;
        }

        private void StepRepair(Robot r, float dt)
        {
            ArenaConfig c = Config;
            PartId? want = r.Controls.Repair;
            if (want == null || (int)want.Value < 0 || (int)want.Value >= Robot.PartCount)
            {
                r.Repairing = null;
                return;
            }

            PartState part = r.Part(want.Value);
            bool canRepair = part.Damaged && r.Energy > 0f;
            if (!canRepair)
            {
                if (r.Repairing == want && !part.Destroyed && !part.Damaged)
                    Emit(new SimEvent { Type = SimEventType.RepairFinished, Robot = r.Index, Part = want.Value });
                r.Repairing = null;
                return;
            }

            if (r.Repairing != want)
                Emit(new SimEvent { Type = SimEventType.RepairStarted, Robot = r.Index, Part = want.Value });
            r.Repairing = want;

            float amount = MathF.Min(c.RepairRate * dt, part.MaxHealth - part.Health);
            if (c.RepairEnergyPerHealth > 0f) amount = MathF.Min(amount, r.Energy / c.RepairEnergyPerHealth);
            part.Health += amount;
            r.Energy -= amount * c.RepairEnergyPerHealth;
            if (part.Health >= part.MaxHealth - 1e-4f) part.Health = part.MaxHealth;
        }

        // ---------------------------------------------------------------- match end

        private void CheckEnd()
        {
            if (_zoneWinner >= 0)
            {
                string zr = $"{TeamLabel(_zoneWinner)} {MatchResult.ZoneReasonTag} for {Config.ZoneHoldToWin:0} s";
                IsOver = true;
                Result = new MatchResult { Winner = _zoneWinner, Reason = zr, Ticks = Tick, Seconds = Time };
                Emit(new SimEvent { Type = SimEventType.MatchEnded, Robot = _zoneWinner, Text = zr });
                return;
            }
            var aliveTeams = new List<int>();
            foreach (Robot r in _robots) if (r.Alive && !aliveTeams.Contains(r.Team)) aliveTeams.Add(r.Team);
            if (aliveTeams.Count >= 2 && Tick < Config.MaxTicks) return;

            int winner;
            string reason;
            if (_robots.Length == 2)
            {
                bool a = _robots[0].Alive, b = _robots[1].Alive;
                if (!a && !b) { winner = -1; reason = "both robots out"; }
                else if (!a) { winner = 1; reason = $"{_robots[0].Name} is out"; }
                else if (!b) { winner = 0; reason = $"{_robots[1].Name} is out"; }
                else
                {
                    float ia = _robots[0].Integrity, ib = _robots[1].Integrity;
                    if (MathF.Abs(ia - ib) < 0.005f) { winner = -1; reason = "time up, integrity tied"; }
                    else { winner = ia > ib ? 0 : 1; reason = $"time up, integrity {ia:P0} vs {ib:P0}"; }
                }
            }
            else if (aliveTeams.Count == 0) { winner = -1; reason = "all robots out"; }
            else if (aliveTeams.Count == 1) { winner = aliveTeams[0]; reason = $"{TeamLabel(winner)} {(Teams ? "are" : "is")} the last standing"; }
            else
            {
                // Time up: the best team integrity among teams still standing (a team's average; knocked-out members count 0).
                float best = -1f, second = -1f;
                winner = -1;
                foreach (int t in aliveTeams)
                {
                    float sum = 0f; int members = 0;
                    foreach (Robot r in _robots) if (r.Team == t) { sum += r.Alive ? r.Integrity : 0f; members++; }
                    float score = sum / Math.Max(1, members);
                    if (score > best) { second = best; best = score; winner = t; }
                    else if (score > second) second = score;
                }
                if (best - second < 0.005f) { winner = -1; reason = "time up, integrity tied"; }
                else reason = $"time up, {TeamLabel(winner)} {(Teams ? "have" : "has")} the most integrity ({best:P0})";
            }

            IsOver = true;
            Result = new MatchResult { Winner = winner, Reason = reason, Ticks = Tick, Seconds = Time };
            Emit(new SimEvent { Type = SimEventType.MatchEnded, Robot = winner, Text = reason });
        }

        /// <summary>A team's name for messages: the robot's name, or both members' names in 2v2.</summary>
        public string TeamLabel(int team)
        {
            if (!Teams) return team >= 0 && team < _robots.Length ? _robots[team].Name : "?";
            var names = new List<string>();
            foreach (Robot r in _robots) if (r.Team == team) names.Add(r.Name);
            return string.Join(" and ", names);
        }

        // ---------------------------------------------------------------- drones

        /// <summary>Puts a drone at a random spot well away from every living robot, at full health.</summary>
        private void SpawnDrone(Drone d)
        {
            ArenaConfig c = Config;
            float m = 60f;
            Vec2 best = new Vec2(c.ArenaWidth * 0.5f, c.ArenaHeight * 0.5f);
            float bestClear = -1f;
            for (int attempt = 0; attempt < 30; attempt++)
            {
                Vec2 p = new Vec2(_droneRng.Range(m, c.ArenaWidth - m), _droneRng.Range(m, c.ArenaHeight - m));
                float clear = float.MaxValue;
                foreach (Robot r in _robots) if (r.Alive) clear = MathF.Min(clear, Vec2.Distance(p, r.Position));
                foreach (Drone o in _drones) if (o != d && o.Alive) clear = MathF.Min(clear, Vec2.Distance(p, o.Position) * 4f);
                if (clear > bestClear) { bestClear = clear; best = p; }
                if (clear >= c.DroneSpawnClearance) break;
            }
            d.Position = best;
            d.Velocity = Vec2.Zero;
            d.MaxHealth = c.DroneHealth;
            d.Health = c.DroneHealth;
            d.Cooldown = c.DroneGun.FireInterval * (1f + _droneRng.NextFloat());
            d.Target = -1;
            d.RespawnTick = 0;
            Emit(new SimEvent { Type = SimEventType.DroneSpawned, Value = d.Id, Position = d.Position });
        }

        /// <summary>Drones drift toward the nearest robot, keep apart from each other and shoot whatever robot is in range.</summary>
        private void StepDrones(float dt)
        {
            ArenaConfig c = Config;
            // Called drones leave when their time is up; a shot-down one is gone for good.
            for (int i = _drones.Count - 1; i >= 0; i--)
            {
                Drone d = _drones[i];
                if (!d.Called) continue;
                if (!d.Alive) { _drones.RemoveAt(i); continue; }
                if (Tick < d.ExpireTick) continue;
                Emit(new SimEvent { Type = SimEventType.DroneExpired, Robot = d.Owner, Value = d.Id, Position = d.Position });
                _drones.RemoveAt(i);
            }
            foreach (Drone d in _drones)
            {
                if (!d.Alive)
                {
                    if (d.RespawnTick > 0 && Tick >= d.RespawnTick) SpawnDrone(d);
                    continue;
                }

                // A hostile drone goes for the nearest robot; a called drone for the nearest enemy robot or enemy drone.
                Vec2 targetPos = Vec2.Zero;
                int targetRobot = -1;
                bool hasTarget = false;
                float nearD = float.MaxValue;
                foreach (Robot r in _robots)
                {
                    if (!r.Alive || r.Smoked) continue; // drones can't see a robot in smoke
                    if (d.Called && r.Team == d.Team) continue;
                    float dist = Vec2.Distance(d.Position, r.Position);
                    if (dist < nearD) { nearD = dist; targetPos = r.Position; targetRobot = r.Index; hasTarget = true; }
                }
                if (d.Called)
                    foreach (Drone o in _drones)
                    {
                        if (o == d || !o.Alive || o.Team == d.Team) continue;
                        float dist = Vec2.Distance(d.Position, o.Position);
                        if (dist < nearD) { nearD = dist; targetPos = o.Position; targetRobot = -1; hasTarget = true; }
                    }
                float speed = d.Called ? c.CalledDroneSpeed : c.DroneSpeed;

                Vec2 vel = Vec2.Zero;
                d.Target = -1;
                bool shoot = false;
                if (hasTarget)
                {
                    Vec2 to = targetPos - d.Position;
                    if (nearD > c.DroneHoldDistance && nearD > 1e-3f) vel = to / nearD * speed;
                    d.GunHeading = to.Angle;
                    if (nearD <= c.DroneRange) { d.Target = targetRobot; shoot = true; }
                }
                else if (d.Called)
                {
                    // Nothing to fight: keep near its robot.
                    Vec2 to = _robots[d.Owner].Position - d.Position;
                    float dist = to.Length;
                    if (dist > 120f) vel = to / dist * speed;
                }
                foreach (Drone o in _drones)
                {
                    if (o == d || !o.Alive) continue;
                    Vec2 away = d.Position - o.Position;
                    float dist = away.Length;
                    if (dist < 60f && dist > 1e-3f) vel += away / dist * speed;
                }
                if (vel.Length > speed) vel = vel.Normalized * speed;
                d.Velocity = vel;
                Vec2 p = d.Position + vel * dt;
                float rad = c.DroneRadius;
                d.Position = new Vec2(ArenaMath.Clamp(p.X, rad, c.ArenaWidth - rad), ArenaMath.Clamp(p.Y, rad, c.ArenaHeight - rad));

                d.Cooldown -= dt;
                if (shoot && d.Cooldown <= 0f)
                {
                    WeaponSpec w = c.DroneGun;
                    float angle = d.GunHeading + _droneRng.NextSigned() * w.SpreadDeg;
                    Vec2 dir = Vec2.FromAngle(angle);
                    _projectiles.Add(new Projectile
                    {
                        // A called drone's shots count as its robot's (they never hurt that robot's team).
                        Owner = d.Called ? d.Owner : -1,
                        Weapon = WeaponType.DroneGun,
                        Position = d.Position + dir * (rad + 4f),
                        Velocity = dir * w.ProjectileSpeed,
                        Damage = w.Damage,
                        ArmorWear = w.ArmorWear,
                        RangeLeft = w.MaxRange,
                        FiredTick = Tick,
                    });
                    d.Cooldown = w.FireInterval;
                    Emit(new SimEvent { Type = SimEventType.DroneFired, Value = d.Id, Value2 = angle, OtherRobot = d.Target, Position = d.Position, Weapon = WeaponType.DroneGun });
                }
            }
        }

        private void HitDrone(Drone d, Projectile p, Vec2 at)
        {
            float dealt = MathF.Min(p.Damage, d.Health);
            d.Health -= dealt;
            if (d.Health < 1e-4f) d.Health = 0f;
            Emit(new SimEvent { Type = SimEventType.DroneHit, Robot = p.Owner, Weapon = p.Weapon, Value = dealt, Value2 = d.Id, Position = at });
            if (d.Alive) return;

            Emit(new SimEvent { Type = SimEventType.DroneDestroyed, Robot = p.Owner, Value = d.Id, Position = d.Position });
            d.Target = -1;
            if (d.Called) return; // no respawn, no energy drop
            d.RespawnTick = Tick + Math.Max(1, (int)MathF.Round(Config.DroneRespawnSeconds * Config.TickRate));
            d.Target = -1;
            if (Config.DroneEnergyDrop > 0f)
            {
                _pickups.Add(new Pickup { Position = d.Position, Energy = Config.DroneEnergyDrop });
                Emit(new SimEvent { Type = SimEventType.PickupSpawned, Position = d.Position, Value = Config.DroneEnergyDrop });
            }
        }

        /// <summary>First crossing of the segment start..start+delta into a circle, as a fraction of delta.</summary>
        private static bool SegmentVsCircle(Vec2 start, Vec2 delta, Vec2 centre, float radius, out float t)
        {
            t = 0f;
            Vec2 f = start - centre;
            float a = Vec2.Dot(delta, delta);
            float cc = Vec2.Dot(f, f) - radius * radius;
            if (cc <= 0f) return true;
            if (a < 1e-8f) return false;
            float b = 2f * Vec2.Dot(f, delta);
            float disc = b * b - 4f * a * cc;
            if (disc < 0f) return false;
            t = (-b - MathF.Sqrt(disc)) / (2f * a);
            return t >= 0f && t <= 1f;
        }

        // ---------------------------------------------------------------- helpers

        private void RecordTrack() => _track.Add(new TrackSample(Tick, _robots));

        private void Emit(SimEvent e)
        {
            e.Tick = Tick;
            _events.Add(e);
        }

        /// <summary>The bot ran out of operations this call. Its thinking for the tick is cut short, but it keeps running.</summary>
        private void BudgetOverrun(Robot r, string where, BotBudgetExceededException e)
        {
            r.BudgetOverruns++;
            Emit(new SimEvent { Type = SimEventType.BotError, Robot = r.Index, Value = 1f, Text = $"{where}: over budget ({e.Message}), call cut short" });
        }

        private void BotError(Robot r, string where, Exception e)
        {
            r.Faulted = true;
            Emit(new SimEvent { Type = SimEventType.BotError, Robot = r.Index, Text = $"{where}: {e.GetType().Name}: {e.Message}" });
        }

        private void FlushLogs(Robot r)
        {
            int n = Math.Min(r.Controls.PendingLogs.Count, Config.MaxLogLinesPerTick);
            for (int i = 0; i < n; i++)
            {
                string s = r.Controls.PendingLogs[i];
                if (s.Length > 200) s = s.Substring(0, 200);
                Emit(new SimEvent { Type = SimEventType.BotLog, Robot = r.Index, Text = s });
            }
        }

        /// <summary>A fingerprint of the match state. Two runs with the same inputs must give the same value.</summary>
        // ------------------------------------------------------------ network mirror
        // A multiplayer client never steps its match: MatchMirror copies the server's state in through these.

        internal List<Projectile> MirrorProjectiles => _projectiles;
        internal List<Pickup> MirrorPickups => _pickups;
        internal List<Drone> MirrorDrones => _drones;
        internal List<SimEvent> MirrorEvents => _events;
        internal void MirrorSetTick(int tick) => Tick = tick;
        internal void MirrorEnd(MatchResult result) { Result = result; IsOver = true; }
        /// <summary>Copies in the health of every cover chunk, in CoverChunks order.</summary>
        internal void MirrorSetCover(float[] health) => _cover.SetHealth(health);
        /// <summary>Copies in a robot's ability state. An unknown (None) ability keeps what the mirror already knows.</summary>
        internal void MirrorSetAbility(int robot, AbilityType a, bool used, int ticksLeft)
        {
            Robot r = _robots[robot];
            if (a != AbilityType.None) r.Ability = a;
            r.AbilityUsed = used;
            r.AbilityTicksLeft = ticksLeft;
        }
        /// <summary>Copies in a robot's orders in force and when they were given (the owner's own, from the server).</summary>
        internal void MirrorSetOrders(int robot, CoachOrders orders, float lastOrderTime)
        {
            _robots[robot].Orders = orders ?? CoachOrders.None;
            _robots[robot].LastOrderTime = lastOrderTime;
        }

        public ulong StateHash()
        {
            ulong h = 1469598103934665603UL;
            void Mix(float f) { h ^= (uint)BitConverter.SingleToInt32Bits(f); h *= 1099511628211UL; }
            foreach (Robot r in _robots)
            {
                Mix(r.Position.X); Mix(r.Position.Y); Mix(r.Heading); Mix(r.Speed); Mix(r.Energy);
                Mix(r.TurretRelative); Mix(r.RadarRelative);
                foreach (PartState p in r.Parts) { Mix(p.Health); Mix(p.Armor); }
                Mix((int)r.Ability); Mix(r.AbilityUsed ? 1 : 0); Mix(r.AbilityTicksLeft);
                Mix((int)r.EnergyMode); Mix(r.LastEnergyTime); Mix(r.LastRepairOrderTime); Mix(r.MinesLeft); Mix(r.DroneCalled ? 1 : 0); Mix(r.SlowTicksLeft);
            }
            foreach (Drone d in _drones) { Mix(d.Position.X); Mix(d.Position.Y); Mix(d.Health); Mix(d.Owner); Mix(d.ExpireTick); }
            foreach (Mine k in _mines) { Mix(k.Id); Mix(k.Position.X); Mix(k.Position.Y); Mix(k.Armed ? 1 : 0); Mix(k.RevealedTo); }
            if (_zone != null) { Mix(_zone.Center.X); Mix(_zone.Center.Y); Mix(_zone.NextMoveTick); }
            foreach (int t in _zoneHoldTicks) Mix(t);
            Mix(_zoneHolder);
            foreach (CoverChunk k in _cover.Chunks) Mix(k.Health);
            Mix(Tick); Mix(_events.Count); Mix(_projectiles.Count); Mix(_pickups.Count);
            return h;
        }
    }
}
