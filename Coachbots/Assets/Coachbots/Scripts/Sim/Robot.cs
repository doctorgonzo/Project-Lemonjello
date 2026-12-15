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

        internal PartState(PartId id, PartSpec spec)
        {
            Id = id; MaxHealth = spec.Health; Health = spec.Health; MaxArmor = spec.Armor; Armor = spec.Armor;
        }

        public bool Destroyed => Health <= 0f;
        public float Fraction => MaxHealth > 0f ? Health / MaxHealth : 0f;
        public bool Damaged => !Destroyed && Health < MaxHealth;
        public PartStatus ToStatus() => new PartStatus(Id, Health, MaxHealth, Armor, MaxArmor);
    }

    /// <summary>One robot's full state. The viewer reads this; only the match changes it.</summary>
    public sealed class Robot
    {
        public const int PartCount = 7;

        public int Index { get; }
        public string Name { get; }
        internal IBot Bot { get; }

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
        public PartId? Repairing { get; internal set; }

        private readonly PartState[] _parts = new PartState[PartCount];
        public IReadOnlyList<PartState> Parts => _parts;
        public PartState Part(PartId id) => _parts[(int)id];

        public bool Alive => !(Part(PartId.FrontHull).Destroyed && Part(PartId.RearHull).Destroyed);
        public bool CanMove => !(Part(PartId.TreadLeft).Destroyed && Part(PartId.TreadRight).Destroyed);

        internal readonly BotControls Controls = new BotControls();
        internal readonly BotSensors Sensors;
        internal readonly List<RadarContact> ContactsThisTick = new List<RadarContact>();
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
        private readonly Match _match;

        internal Robot(int index, string name, IBot bot, ArenaConfig config, Match match)
        {
            Index = index; Name = name; Bot = bot; _match = match;
            for (int i = 0; i < PartCount; i++)
                _parts[i] = new PartState((PartId)i, config.SpecFor((PartId)i));
            Energy = config.StartEnergy;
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
                ? ArenaMath.Clamp01(MathF.Abs(Speed) / (c.TopSpeed * c.RadarMovingSpeedFraction))
                : (Speed != 0f ? 1f : 0f);
            float motion = ArenaMath.Lerp(c.RadarStillRangeMultiplier, c.RadarMovingRangeMultiplier, moving);
            if (_match.Time < c.OpeningRadarSeconds) motion = c.OpeningRadarMultiplier;
            return c.RadarRange * damage * motion;
        }

        internal bool BlockedByRepair(ArenaConfig c) => c.RepairBlocksFiring && Repairing != null;

        internal bool MainGunCanFire(ArenaConfig c) =>
            !Part(PartId.MainGun).Destroyed && !Part(PartId.FrontHull).Destroyed &&
            MainGunCooldown <= 0f && Energy >= c.MainGun.EnergyCost && !BlockedByRepair(c);

        internal bool MachineGunCanFire(ArenaConfig c) =>
            !Part(PartId.MachineGun).Destroyed && MachineGunCooldown <= 0f && !BlockedByRepair(c);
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
        public PartId? Repair { get; set; }

        public void Log(string message)
        {
            if (PendingLogs.Count < 16) PendingLogs.Add(message ?? "");
        }

        private static float Sanitize(float v) => float.IsNaN(v) ? 0f : ArenaMath.Clamp(v, -1f, 1f);

        internal void ResetTriggers() { FireMainGun = false; FireMachineGun = false; }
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
        public PartId? Repairing => _r.Repairing;
        public IReadOnlyList<RadarContact> Contacts => _r.ContactsThisTick;
        public IReadOnlyList<HitReport> HitsTaken => Hits;
        public IReadOnlyList<PickupInfo> Pickups => _r.PickupsThisTick;
        public bool Bumped => BumpedThisTick;
        public float StillUpCloseSeconds => _r.StillUpCloseSeconds;
        public bool SittingDuck => _r.SittingDuck;
    }
}
