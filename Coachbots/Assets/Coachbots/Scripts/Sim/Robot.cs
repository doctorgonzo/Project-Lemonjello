using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Sim
{
    public sealed class PartState
    {
        public PartId Id { get; }
        public float Health { get; internal set; }
        public float MaxHealth { get; }
        public float Armor { get; internal set; }
        public float MaxArmor { get; }

        /// <param name="mounted">False for a slot this chassis doesn't have: no health, no armor.</param>
        internal PartState(PartId id, PartSpec spec, bool mounted, float armorMultiplier)
        {
            Id = id;
            MaxHealth = mounted ? spec.Health : 0f;
            MaxArmor = mounted ? spec.Armor * armorMultiplier : 0f;
            Health = MaxHealth; Armor = MaxArmor;
        }

        /// <summary>True when destroyed, or not mounted at all.</summary>
        public bool Destroyed => Health <= 0f;
        public bool Mounted => MaxHealth > 0f;
        public float Fraction => MaxHealth > 0f ? Health / MaxHealth : 0f;
        public bool Damaged => !Destroyed && Health < MaxHealth;
        public PartStatus ToStatus() => new PartStatus(Id, Health, MaxHealth, Armor, MaxArmor);
    }

    /// <summary>One robot's full state. The viewer reads this; only the match changes it.</summary>
    public sealed class Robot
    {
        public const int PartCount = 8;

        public int Index { get; }
        /// <summary>Its team: the robot index in a free-for-all; 0 or 1 in 2v2.</summary>
        public int Team { get; internal set; }
        public string Name { get; }
        internal IBot Bot { get; }
        /// <summary>This robot's handle on the navigation service. Set by the match after construction.</summary>
        internal Navigator Nav { get; set; }
        /// <summary>The coach's live orders in force (ISensors.Orders).</summary>
        public CoachOrders Orders { get; internal set; } = CoachOrders.None;
        /// <summary>Orders waiting to take effect at the start of the next tick.</summary>
        internal CoachOrders PendingOrders;
        /// <summary>Match time the last orders were given, or -infinity.</summary>
        public float LastOrderTime { get; internal set; } = float.NegativeInfinity;
        public ChassisType Chassis { get; }
        /// <summary>This robot's chassis as bots see it.</summary>
        public Loadout Loadout { get; }
        internal readonly LoadoutSpec Spec;
        /// <summary>Top speed with healthy treads, chassis included.</summary>
        public float TopSpeed { get; }
        public float Acceleration { get; }
        /// <summary>Hull turn rate with healthy treads, chassis included.</summary>
        public float TurnRate { get; }
        /// <summary>Radar range before damage and motion multipliers, chassis included.</summary>
        public float BaseRadarRange { get; }
        public float MainGunEnergyCost { get; }
        public float MachineGunEnergyCost { get; }
        public float MachineGunArmorWear { get; }

        public Vec2 Position { get; internal set; }
        public float Heading { get; internal set; }
        /// <summary>Signed speed along the heading.</summary>
        public float Speed { get; internal set; }
        public Vec2 Velocity => Vec2.FromAngle(Heading, Speed);
        internal float TurretRelative;
        internal float RadarRelative;
        public float TurretHeading => ArenaMath.NormalizeAngle(Heading + TurretRelative);
        public float RadarHeading => ArenaMath.NormalizeAngle(Heading + RadarRelative);

        public float Energy { get; internal set; }
        public float MainGunCooldown { get; internal set; }
        public float MachineGunCooldown { get; internal set; }
        public float SecondMainGunCooldown { get; internal set; }
        public PartId? Repairing { get; internal set; }

        private readonly PartState[] _parts = new PartState[PartCount];
        public IReadOnlyList<PartState> Parts => _parts;
        public PartState Part(PartId id) => _parts[(int)id];

        public bool Alive => !(Part(PartId.FrontHull).Destroyed && Part(PartId.RearHull).Destroyed);
        public bool CanMove => !(Part(PartId.TreadLeft).Destroyed && Part(PartId.TreadRight).Destroyed);

        internal readonly BotControls Controls = new BotControls();
        internal readonly BotSensors Sensors;
        internal readonly List<RadarContact> ContactsThisTick = new List<RadarContact>();
        internal readonly List<RadarContact> AlliesThisTick = new List<RadarContact>();
        internal readonly List<DroneContact> DronesThisTick = new List<DroneContact>();
        internal readonly List<PickupInfo> PickupsThisTick = new List<PickupInfo>();
        internal readonly List<HitReport> HitsPending = new List<HitReport>();
        internal bool BumpedPending;
        internal bool Faulted;
        /// <summary>Seconds this robot has sat still within sitting-duck range of the enemy.</summary>
        public float StillUpCloseSeconds { get; internal set; }
        /// <summary>True while it takes extra damage for sitting still up close.</summary>
        public bool SittingDuck { get; internal set; }
        /// <summary>Calls cut short for running past the operation budget.</summary>
        public int BudgetOverruns { get; internal set; }

        /// <summary>The one-shot ability picked for this match (Match.SetAbility). On a client's mirror, an opponent's shows None until fired.</summary>
        public AbilityType Ability { get; internal set; }
        /// <summary>True once the ability has been fired this match.</summary>
        public bool AbilityUsed { get; internal set; }
        /// <summary>Fired by the coach; takes effect at the start of the next tick.</summary>
        internal bool AbilityPending;
        /// <summary>Ticks left of the ability's running effect (Overdrive, Smoke), 0 when none.</summary>
        public int AbilityTicksLeft { get; internal set; }
        /// <summary>True while Overdrive runs: faster driving and reloads.</summary>
        public bool Overdriven => AbilityTicksLeft > 0 && Ability == AbilityType.Overdrive;
        /// <summary>True while Smoke runs: enemy robots and drones can't see this robot.</summary>
        public bool Smoked => AbilityTicksLeft > 0 && Ability == AbilityType.Smoke;
        /// <summary>Set when a CPU coach (no human) presses this robot's order buttons and fires its ability.</summary>
        internal CpuCoach Cpu;

        // ---- player decisions (designer 2026-12-16)
        /// <summary>Where the coach routes power (ENERGY buttons). On a client's mirror, an opponent's reads Even (hidden).</summary>
        public EnergyMode EnergyMode { get; internal set; }
        /// <summary>A switch waiting for the start of the next tick.</summary>
        internal EnergyMode? PendingEnergy;
        /// <summary>Match time of the last energy switch (its own 8 s cooldown runs from here), or -infinity.</summary>
        public float LastEnergyTime { get; internal set; } = float.NegativeInfinity;
        /// <summary>Match time of the last repair-priority press (own cooldown), or -infinity.</summary>
        public float LastRepairOrderTime { get; internal set; } = float.NegativeInfinity;
        /// <summary>Mines the coach can still drop this round (not counting one about to drop). On a client's mirror, an opponent's reads -1 (unknown).</summary>
        public int MinesLeft { get; internal set; }
        internal bool MinePending;
        /// <summary>True once the coach has called this robot's drone this round.</summary>
        public bool DroneCalled { get; internal set; }
        internal bool DronePending;
        /// <summary>Ticks left of a mine's slow (half top speed), 0 when not slowed.</summary>
        public int SlowTicksLeft { get; internal set; }
        public bool Slowed => SlowTicksLeft > 0;
        /// <summary>Why the last press for this robot was refused (Match.LastRefusal).</summary>
        internal string LastRefusal = "";
        internal readonly List<MineInfo> MinesThisTick = new List<MineInfo>();
        private readonly Match _match;

        internal Robot(int index, string name, IBot bot, ChassisType chassis, ArenaConfig config, Match match)
        {
            Index = index; Team = index; Name = name; Bot = bot; _match = match;
            Chassis = chassis;
            Spec = config.LoadoutFor(chassis);
            Loadout = Spec.ToLoadout(chassis);
            TopSpeed = config.TopSpeed * Spec.SpeedMultiplier;
            TurnRate = config.TurnRate * Spec.TurnMultiplier;
            Acceleration = config.Acceleration * Spec.AccelerationMultiplier;
            BaseRadarRange = config.RadarRange * Spec.RadarRangeMultiplier;
            MainGunEnergyCost = config.MainGun.EnergyCost * Spec.MainGunEnergyMultiplier;
            MachineGunEnergyCost = config.MachineGun.EnergyCost * Spec.MachineGunEnergyMultiplier;
            MachineGunArmorWear = config.MachineGun.ArmorWear * Spec.MachineGunArmorWearMultiplier;
            for (int i = 0; i < PartCount; i++)
                _parts[i] = new PartState((PartId)i, config.SpecFor((PartId)i), Loadout.Mounts((PartId)i), Spec.ArmorMultiplier);
            Energy = config.StartEnergy;
            MinesLeft = config.MinesPerRound;
            Sensors = new BotSensors(this, match);
        }

        /// <summary>Overall health as a fraction, hulls counted double. Used for timeouts and the HUD.</summary>
        public float Integrity
        {
            get
            {
                float h = 0f, max = 0f;
                for (int i = 0; i < PartCount; i++)
                {
                    float w = (i == (int)PartId.FrontHull || i == (int)PartId.RearHull) ? 2f : 1f;
                    h += _parts[i].Health * w;
                    max += _parts[i].MaxHealth * w;
                }
                return max > 0f ? h / max : 0f;
            }
        }

        /// <summary>Speed and turn multipliers and sideways pull from tread and rear-hull damage.</summary>
        internal void GetMobility(ArenaConfig c, out float speedMult, out float turnMult, out float pullDeg)
        {
            PartState l = Part(PartId.TreadLeft), r = Part(PartId.TreadRight);
            if (l.Destroyed && r.Destroyed) { speedMult = 0f; turnMult = 0f; pullDeg = 0f; return; }

            float ml = l.Destroyed ? 1f : ArenaMath.Lerp(c.DamagedTreadMinMultiplier, 1f, l.Fraction);
            float mr = r.Destroyed ? 1f : ArenaMath.Lerp(c.DamagedTreadMinMultiplier, 1f, r.Fraction);

            if (l.Destroyed)
            {
                speedMult = c.OneTreadLostSpeedMultiplier * mr; turnMult = mr; pullDeg = c.TreadLostPullDeg;
            }
            else if (r.Destroyed)
            {
                speedMult = c.OneTreadLostSpeedMultiplier * ml; turnMult = ml; pullDeg = -c.TreadLostPullDeg;
            }
            else
            {
                speedMult = (ml + mr) * 0.5f; turnMult = speedMult;
                // Positive pull turns counter-clockwise (left). A weaker left tread pulls left.
                pullDeg = (r.Fraction - l.Fraction) * c.DamagedTreadPullMaxDeg;
            }

            if (Part(PartId.RearHull).Destroyed)
            {
                speedMult *= c.RearHullLostSpeedMultiplier;
                turnMult *= c.RearHullLostTurnMultiplier;
            }
        }

        /// <summary>Radar range right now, after damage, movement and the opening boost.</summary>
        public float CurrentRadarRange(ArenaConfig c)
        {
            PartState radar = Part(PartId.Radar);
            if (radar.Destroyed) return 0f;
            float damage = ArenaMath.Lerp(c.RadarMinRangeMultiplier, 1f, radar.Fraction);
            float moving = c.RadarMovingSpeedFraction > 0f
                ? ArenaMath.Clamp01(MathF.Abs(Speed) / (TopSpeed * c.RadarMovingSpeedFraction))
                : (Speed != 0f ? 1f : 0f);
            float motion = ArenaMath.Lerp(c.RadarStillRangeMultiplier, c.RadarMovingRangeMultiplier, moving);
            if (_match.Time < c.OpeningRadarSeconds) motion = c.OpeningRadarMultiplier;
            return BaseRadarRange * damage * motion;
        }

        internal bool BlockedByRepair(ArenaConfig c) => c.RepairBlocksFiring && Repairing != null;

        internal bool MainGunCanFire(ArenaConfig c) =>
            Loadout.HasMainGun && !Part(PartId.MainGun).Destroyed && !Part(PartId.FrontHull).Destroyed &&
            MainGunCooldown <= 0f && Energy >= MainGunEnergyCost && !BlockedByRepair(c);

        internal bool SecondMainGunCanFire(ArenaConfig c) =>
            Loadout.HasSecondMainGun && !Part(PartId.SecondMainGun).Destroyed && !Part(PartId.FrontHull).Destroyed &&
            SecondMainGunCooldown <= 0f && Energy >= MainGunEnergyCost && !BlockedByRepair(c);

        internal bool MachineGunCanFire(ArenaConfig c) =>
            Loadout.HasMachineGun && !Part(PartId.MachineGun).Destroyed && MachineGunCooldown <= 0f &&
            Energy >= MachineGunEnergyCost && !BlockedByRepair(c);
    }

    internal sealed class BotControls : IControls
    {
        private float _throttle, _turn, _turretTurn, _radarTurn = 1f;
        internal readonly List<string> PendingLogs = new List<string>();

        public float Throttle { get => _throttle; set => _throttle = Sanitize(value); }
        public float Turn { get => _turn; set => _turn = Sanitize(value); }
        public float TurretTurn { get => _turretTurn; set => _turretTurn = Sanitize(value); }
        public float RadarTurn { get => _radarTurn; set => _radarTurn = Sanitize(value); }
        public bool FireMainGun { get; set; }
        public bool FireMachineGun { get; set; }
        public bool FireSecondMainGun { get; set; }
        public PartId? Repair { get; set; }

        public void Log(string message)
        {
            if (PendingLogs.Count < 16) PendingLogs.Add(message ?? "");
        }

        private static float Sanitize(float v) => float.IsNaN(v) ? 0f : ArenaMath.Clamp(v, -1f, 1f);

        internal void ResetTriggers() { FireMainGun = false; FireMachineGun = false; FireSecondMainGun = false; }
    }

    internal sealed class BotSensors : ISensors
    {
        private readonly Robot _r;
        private readonly Match _m;
        private readonly PartStatus[] _parts = new PartStatus[Robot.PartCount];
        internal readonly List<HitReport> Hits = new List<HitReport>();
        internal bool BumpedThisTick;

        internal BotSensors(Robot r, Match m) { _r = r; _m = m; }

        internal void Refresh()
        {
            for (int i = 0; i < Robot.PartCount; i++) _parts[i] = _r.Parts[i].ToStatus();
        }

        public int Tick => _m.Tick;
        public float Time => _m.Time;
        public Vec2 Position => _r.Position;
        public Vec2 Velocity => _r.Velocity;
        public float Speed => _r.Speed;
        public float Heading => _r.Heading;
        public float TurretHeading => _r.TurretHeading;
        public float RadarHeading => _r.RadarHeading;
        public float RadarRange => _r.CurrentRadarRange(_m.Config);
        public float Energy => _r.Energy;
        public IReadOnlyList<PartStatus> Parts => _parts;
        public PartStatus GetPart(PartId id) => _parts[(int)id];
        public bool CanMove => _r.CanMove;
        public bool MainGunReady => _r.MainGunCanFire(_m.Config);
        public float MainGunCooldown => MathF.Max(0f, _r.MainGunCooldown);
        public bool MachineGunReady => _r.MachineGunCanFire(_m.Config);
        public float MachineGunCooldown => MathF.Max(0f, _r.MachineGunCooldown);
        public bool SecondMainGunReady => _r.SecondMainGunCanFire(_m.Config);
        public float SecondMainGunCooldown => MathF.Max(0f, _r.SecondMainGunCooldown);
        public PartId? Repairing => _r.Repairing;
        public IReadOnlyList<RadarContact> Contacts => _r.ContactsThisTick;
        public IReadOnlyList<RadarContact> Allies => _r.AlliesThisTick;
        public IReadOnlyList<DroneContact> Drones => _r.DronesThisTick;
        public IReadOnlyList<HitReport> HitsTaken => Hits;
        public IReadOnlyList<PickupInfo> Pickups => _r.PickupsThisTick;
        public bool Bumped => BumpedThisTick;
        public float StillUpCloseSeconds => _r.StillUpCloseSeconds;
        public bool SittingDuck => _r.SittingDuck;
        public INavigation Nav => _r.Nav;
        public CoachOrders Orders => _r.Orders;
        public float Integrity => _r.Integrity;
        public AbilityType Ability => _r.Ability;
        public bool AbilityReady => _r.Ability != AbilityType.None && !_r.AbilityUsed && !_r.AbilityPending;
        public float AbilityActiveLeft => _r.AbilityTicksLeft * _m.Config.Dt;
        public EnergyMode EnergyMode => _r.EnergyMode;
        public int MinesLeft => _r.MinesLeft;
        public IReadOnlyList<MineInfo> Mines => _r.MinesThisTick;
        public ZoneInfo Zone => _m.ZoneInfoFor(_r);
    }
}
