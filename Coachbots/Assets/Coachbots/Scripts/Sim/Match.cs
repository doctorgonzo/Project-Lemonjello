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

    /// <summary>Where both robots were at one moment.</summary>
    public readonly struct TrackSample
    {
        public readonly int Tick;
        public readonly Vec2 Pos0, Pos1;
        public readonly float Heading0, Heading1, Speed0, Speed1;
        public readonly bool Alive0, Alive1;

        public TrackSample(int tick, Vec2 pos0, float heading0, float speed0, bool alive0, Vec2 pos1, float heading1, float speed1, bool alive1)
        {
            Tick = tick; Pos0 = pos0; Heading0 = heading0; Speed0 = speed0; Alive0 = alive0;
            Pos1 = pos1; Heading1 = heading1; Speed1 = speed1; Alive1 = alive1;
        }
    }

    public sealed class MatchResult
    {
        /// <summary>Winning robot index, or -1 for a draw.</summary>
        public int Winner;
        public string Reason;
        public int Ticks;
        public float Seconds;
    }

    /// <summary>
    /// One round between two bots. Fully deterministic: the same config, seed and bot code
    /// always produce the same match. Call Step() once per tick, or RunToEnd().
    /// </summary>
    public sealed class Match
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
        private readonly ArenaRect[] _cover;
        private readonly DeterministicRandom _rng;
        private int _nextPickupTick;

        public IReadOnlyList<Robot> Robots => _robots;
        public IReadOnlyList<Projectile> Projectiles => _projectiles;
        public IReadOnlyList<Pickup> Pickups => _pickups;
        public IReadOnlyList<SimEvent> Events => _events;
        public IReadOnlyList<ArenaRect> Cover => _cover;
        /// <summary>Both robots' positions, sampled every <see cref="TrackInterval"/> ticks. Used for match summaries.</summary>
        public IReadOnlyList<TrackSample> Track => _track;
        public const int TrackInterval = 30;
        private readonly List<TrackSample> _track = new List<TrackSample>();

        /// <param name="chassis0">Forces robot 0's chassis. Null: the bot picks (IChassisChoice), else Standard.</param>
        public Match(ArenaConfig config, int seed, IBot bot0, IBot bot1, string name0 = "Cyan", string name1 = "Magenta",
            ChassisType? chassis0 = null, ChassisType? chassis1 = null)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            Seed = seed;
            _rng = new DeterministicRandom(seed);
            _cover = new ArenaRect[config.Cover.Count];
            for (int i = 0; i < _cover.Length; i++) _cover[i] = config.Cover[i].ToRect();

            _robots = new[]
            {
                new Robot(0, name0, bot0, chassis0 ?? ChassisOf(bot0), config, this),
                new Robot(1, name1, bot1, chassis1 ?? ChassisOf(bot1), config, this),
            };
            // Each robot plans on its own copy of the route map, varied a little by the seed (see NavGraph).
            foreach (Robot r in _robots)
                r.Nav = new Navigator(new NavGraph(config, _cover, seed * 7919 + 101 * (r.Index + 1)), r, this) { Spend = (r.Bot as GuardedBot)?.Spend };
            if (config.CustomSpawns)
            {
                _robots[0].Position = new Vec2(config.Spawn0X, config.Spawn0Y);
                _robots[0].Heading = config.Spawn0Heading;
                _robots[1].Position = new Vec2(config.Spawn1X, config.Spawn1Y);
                _robots[1].Heading = config.Spawn1Heading;
            }
            else
            {
                _robots[0].Position = new Vec2(config.SpawnInsetX, config.ArenaHeight * 0.5f);
                _robots[0].Heading = 0f;
                _robots[1].Position = new Vec2(config.ArenaWidth - config.SpawnInsetX, config.ArenaHeight * 0.5f);
                _robots[1].Heading = 180f;
            }

            ScheduleNextPickup();

            foreach (Robot r in _robots)
            {
                try { r.Bot.OnStart(MakeBotInfo(r.Index)); }
                catch (BotBudgetExceededException e) { BudgetOverrun(r, "OnStart", e); }
                catch (Exception e) { BotError(r, "OnStart", e); }
            }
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
            return new BotInfo(robotIndex, c.ArenaWidth, c.ArenaHeight, _cover, c.TickRate, c.MaxMatchSeconds,
                r.TopSpeed, r.Acceleration, r.TurnRate, c.TurretTurnRate, c.RadarSweepRate, r.BaseRadarRange, c.RadarArcDeg,
                ToSpecs(c.MainGun, r.MainGunEnergyCost, c.MainGun.ArmorWear), ToSpecs(c.MachineGun, r.MachineGunEnergyCost, r.MachineGunArmorWear), c.MaxEnergy, c.RepairRate, c.RepairEnergyPerHealth,
                c.RadarStillRangeMultiplier, c.RadarMovingRangeMultiplier, c.OpeningRadarSeconds, c.OpeningRadarMultiplier, c.RadarSeesThroughCover,
                c.SittingDuckRange, c.SittingDuckStillSpeed, c.SittingDuckGraceSeconds, c.SittingDuckDamageMultiplier,
                r.Loadout, c.AllLoadouts(), c.NavPlanCost, c.NavQueryCost, c.NavCheckCost);
        }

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
            ApplyPendingOrders();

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
            ResolveRobotCollision();
            UpdateSittingDucks(dt);

            // 3. Shots fly.
            StepProjectiles(dt);

            // 4. Pickups.
            StepPickups();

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
            float target = r.Controls.Throttle * r.TopSpeed * speedMult;
            float maxDelta = r.Acceleration * dt;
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

            foreach (ArenaRect box in _cover)
            {
                Vec2 closest = new Vec2(ArenaMath.Clamp(p.X, box.MinX, box.MaxX), ArenaMath.Clamp(p.Y, box.MinY, box.MaxY));
                Vec2 d = p - closest;
                float dist = d.Length;
                if (dist >= rad) continue;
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

        private void ResolveRobotCollision()
        {
            Robot a = _robots[0], b = _robots[1];
            if (!a.Alive || !b.Alive) return;
            Vec2 d = b.Position - a.Position;
            float dist = d.Length;
            float min = Config.CollisionRadius * 2f;
            if (dist >= min) return;
            Vec2 n = dist > 1e-4f ? d / dist : new Vec2(1f, 0f);

            // Ramming: only unarmored parts take (small) health damage; armor is never touched.
            float closing = Vec2.Dot(a.Velocity - b.Velocity, n);
            if (closing >= Config.RamMinClosingSpeed)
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
                Robot foe = _robots[1 - r.Index];
                bool close = r.Alive && foe.Alive && Vec2.Distance(r.Position, foe.Position) <= c.SittingDuckRange;
                bool still = MathF.Abs(r.Speed) < c.SittingDuckStillSpeed;
                r.StillUpCloseSeconds = close && still ? r.StillUpCloseSeconds + dt : 0f;
                bool duck = r.StillUpCloseSeconds >= c.SittingDuckGraceSeconds;
                if (duck && !r.SittingDuck)
                    Emit(new SimEvent { Type = SimEventType.SittingDuck, Robot = r.Index, OtherRobot = foe.Index, Value = c.SittingDuckDamageMultiplier, Position = r.Position });
                r.SittingDuck = duck;
            }
        }

        private float DamageTakenMultiplier(Robot r) => r.SittingDuck ? Config.SittingDuckDamageMultiplier : 1f;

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
                r.MainGunCooldown = WeaponInterval(c.MainGun, r.Part(PartId.MainGun));
            }
            if (r.Controls.FireSecondMainGun && r.SecondMainGunCanFire(c))
            {
                r.Energy -= r.MainGunEnergyCost;
                Shoot(r, WeaponType.MainGun, c.MainGun, r.Part(PartId.SecondMainGun), -barrel);
                r.SecondMainGunCooldown = WeaponInterval(c.MainGun, r.Part(PartId.SecondMainGun));
            }
            if (r.Controls.FireMachineGun && r.MachineGunCanFire(c))
            {
                r.Energy -= r.MachineGunEnergyCost;
                Shoot(r, WeaponType.MachineGun, c.MachineGun, r.Part(PartId.MachineGun), 0f, r.MachineGunArmorWear);
                r.MachineGunCooldown = WeaponInterval(c.MachineGun, r.Part(PartId.MachineGun));
            }
        }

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
                int hitRobot = -1;
                bool hitSomething = false;
                Vec2 localNormal = Vec2.Zero, localPoint = Vec2.Zero, localDir = Vec2.Zero;

                foreach (ArenaRect box in _cover)
                {
                    if (Geometry.SegmentVsBox(start, delta, box.MinX, box.MinY, box.MaxX, box.MaxY, out float t, out _) && t <= bestT)
                    {
                        bestT = t; hitSomething = true; hitRobot = -1;
                    }
                }

                foreach (Robot r in _robots)
                {
                    if (r.Index == p.Owner || !r.Alive) continue;
                    Vec2 ls = (start - r.Position).Rotated(-r.Heading);
                    Vec2 ld = delta.Rotated(-r.Heading);
                    float hx = Config.RobotLength * 0.5f, hy = Config.RobotWidth * 0.5f;
                    if (Geometry.SegmentVsBox(ls, ld, -hx, -hy, hx, hy, out float t, out Vec2 n) && t <= bestT)
                    {
                        bestT = t; hitSomething = true; hitRobot = r.Index;
                        localNormal = n; localPoint = ls + ld * t; localDir = ld.Normalized;
                    }
                }

                if (hitSomething)
                {
                    if (hitRobot >= 0) ApplyHit(_robots[hitRobot], p, start + delta * bestT, localPoint, localNormal, localDir);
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
            if (Config.PickupsAlwaysVisible)
                foreach (Pickup p in _pickups) r.PickupsThisTick.Add(new PickupInfo(p.Position, p.Energy));

            float range = r.CurrentRadarRange(Config);
            if (range <= 0f) return;
            foreach (Robot o in _robots)
            {
                if (o.Index == r.Index || !o.Alive) continue;
                if (!InRadarCone(r, o.Position, range, out float dist, out float bearing)) continue;
                r.ContactsThisTick.Add(new RadarContact(o.Index, o.Position, o.Velocity, o.Heading, o.TurretHeading, dist, bearing, o.Chassis));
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

        /// <summary>True if any cover block sits on the straight line between two points.</summary>
        public bool BlockedByCover(Vec2 from, Vec2 to)
        {
            Vec2 delta = to - from;
            foreach (ArenaRect box in _cover)
                if (Geometry.SegmentVsBox(from, delta, box.MinX, box.MinY, box.MaxX, box.MaxY, out float t, out _) && t < 1f) return true;
            return false;
        }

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
                bool ok = true;
                foreach (ArenaRect box in _cover)
                {
                    if (p.X > box.MinX - m && p.X < box.MaxX + m && p.Y > box.MinY - m && p.Y < box.MaxY + m) { ok = false; break; }
                }
                if (ok) { spot = p; return true; }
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
            bool a = _robots[0].Alive, b = _robots[1].Alive;
            if (a && b && Tick < Config.MaxTicks) return;

            int winner;
            string reason;
            if (!a && !b) { winner = -1; reason = "both robots out"; }
            else if (!a) { winner = 1; reason = $"{_robots[0].Name} is out"; }
            else if (!b) { winner = 0; reason = $"{_robots[1].Name} is out"; }
            else
            {
                float ia = _robots[0].Integrity, ib = _robots[1].Integrity;
                if (MathF.Abs(ia - ib) < 0.005f) { winner = -1; reason = "time up, integrity tied"; }
                else { winner = ia > ib ? 0 : 1; reason = $"time up, integrity {ia:P0} vs {ib:P0}"; }
            }

            IsOver = true;
            Result = new MatchResult { Winner = winner, Reason = reason, Ticks = Tick, Seconds = Time };
            Emit(new SimEvent { Type = SimEventType.MatchEnded, Robot = winner, Text = reason });
        }

        // ---------------------------------------------------------------- helpers

        private void RecordTrack()
        {
            Robot a = _robots[0], b = _robots[1];
            _track.Add(new TrackSample(Tick, a.Position, a.Heading, a.Speed, a.Alive, b.Position, b.Heading, b.Speed, b.Alive));
        }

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
        public ulong StateHash()
        {
            ulong h = 1469598103934665603UL;
            void Mix(float f) { h ^= (uint)BitConverter.SingleToInt32Bits(f); h *= 1099511628211UL; }
            foreach (Robot r in _robots)
            {
                Mix(r.Position.X); Mix(r.Position.Y); Mix(r.Heading); Mix(r.Speed); Mix(r.Energy);
                Mix(r.TurretRelative); Mix(r.RadarRelative);
                foreach (PartState p in r.Parts) { Mix(p.Health); Mix(p.Armor); }
            }
            Mix(Tick); Mix(_events.Count); Mix(_projectiles.Count); Mix(_pickups.Count);
            return h;
        }
    }
}
