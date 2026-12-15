using System.Collections.Generic;

namespace Coachbots.Api
{
    /// <summary>Fixed facts about the match and your robot's specs, given once at the start.</summary>
    public sealed class BotInfo
    {
        public int RobotIndex { get; }
        public float ArenaWidth { get; }
        public float ArenaHeight { get; }
        /// <summary>Cover blocks. They stop robots and shots.</summary>
        public IReadOnlyList<ArenaRect> Cover { get; }
        /// <summary>Ticks per second. One OnTick call per tick.</summary>
        public int TickRate { get; }
        public float SecondsPerTick => 1f / TickRate;
        public float MaxMatchSeconds { get; }

        public float TopSpeed { get; }
        public float Acceleration { get; }
        /// <summary>Hull turn rate, degrees per second, with healthy treads.</summary>
        public float TurnRate { get; }
        public float TurretTurnRate { get; }
        public float RadarSweepRate { get; }
        /// <summary>Normal radar range with an undamaged radar.</summary>
        public float RadarRange { get; }
        /// <summary>Radar range multiplier while holding still (speed 0).</summary>
        public float RadarStillMultiplier { get; }
        /// <summary>Radar range multiplier while moving.</summary>
        public float RadarMovingMultiplier { get; }
        /// <summary>For this many seconds at the start, radar range is boosted, moving or not.</summary>
        public float OpeningRadarSeconds { get; }
        /// <summary>Radar range multiplier during the opening boost.</summary>
        public float OpeningRadarMultiplier { get; }
        /// <summary>True if radar sees through cover. If false, cover hides robots and pickups from radar.</summary>
        public bool RadarSeesThroughCover { get; }
        /// <summary>Full width of the radar cone in degrees.</summary>
        public float RadarArc { get; }

        public WeaponSpecs MainGun { get; }
        public WeaponSpecs MachineGun { get; }

        public float MaxEnergy { get; }
        /// <summary>Health restored per second while repairing.</summary>
        public float RepairRate { get; }
        /// <summary>Energy spent per point of health repaired.</summary>
        public float RepairEnergyPerHealth { get; }

        /// <summary>Within this distance (center to center) of the enemy, sitting still is punished. See ISensors.SittingDuck.</summary>
        public float SittingDuckRange { get; }
        /// <summary>Below this speed you count as sitting still.</summary>
        public float SittingDuckStillSpeed { get; }
        /// <summary>Seconds you may sit still up close before you become a sitting duck.</summary>
        public float SittingDuckGraceSeconds { get; }
        /// <summary>Damage multiplier on hits you take while you're a sitting duck.</summary>
        public float SittingDuckDamageMultiplier { get; }

        public BotInfo(int robotIndex, float arenaWidth, float arenaHeight, IReadOnlyList<ArenaRect> cover, int tickRate,
            float maxMatchSeconds, float topSpeed, float acceleration, float turnRate, float turretTurnRate,
            float radarSweepRate, float radarRange, float radarArc, WeaponSpecs mainGun, WeaponSpecs machineGun,
            float maxEnergy, float repairRate, float repairEnergyPerHealth, float radarStillMultiplier, float radarMovingMultiplier,
            float openingRadarSeconds, float openingRadarMultiplier, bool radarSeesThroughCover = true,
            float sittingDuckRange = 120f, float sittingDuckStillSpeed = 15f, float sittingDuckGraceSeconds = 0.75f, float sittingDuckDamageMultiplier = 1.5f)
        {
            SittingDuckRange = sittingDuckRange; SittingDuckStillSpeed = sittingDuckStillSpeed;
            SittingDuckGraceSeconds = sittingDuckGraceSeconds; SittingDuckDamageMultiplier = sittingDuckDamageMultiplier;
            OpeningRadarSeconds = openingRadarSeconds; OpeningRadarMultiplier = openingRadarMultiplier;
            RadarSeesThroughCover = radarSeesThroughCover;
            RadarStillMultiplier = radarStillMultiplier; RadarMovingMultiplier = radarMovingMultiplier;
            RobotIndex = robotIndex; ArenaWidth = arenaWidth; ArenaHeight = arenaHeight; Cover = cover;
            TickRate = tickRate; MaxMatchSeconds = maxMatchSeconds; TopSpeed = topSpeed; Acceleration = acceleration;
            TurnRate = turnRate; TurretTurnRate = turretTurnRate; RadarSweepRate = radarSweepRate;
            RadarRange = radarRange; RadarArc = radarArc; MainGun = mainGun; MachineGun = machineGun;
            MaxEnergy = maxEnergy; RepairRate = repairRate; RepairEnergyPerHealth = repairEnergyPerHealth;
        }
    }

    /// <summary>A weapon's stats when undamaged.</summary>
    public sealed class WeaponSpecs
    {
        public float Damage { get; }
        public float ProjectileSpeed { get; }
        /// <summary>Seconds between shots.</summary>
        public float FireInterval { get; }
        /// <summary>Armor removed from the part hit, per hit.</summary>
        public float ArmorWear { get; }
        /// <summary>Random aim error, plus or minus this many degrees.</summary>
        public float Spread { get; }
        public float EnergyCost { get; }

        public WeaponSpecs(float damage, float projectileSpeed, float fireInterval, float armorWear, float spread, float energyCost)
        {
            Damage = damage; ProjectileSpeed = projectileSpeed; FireInterval = fireInterval;
            ArmorWear = armorWear; Spread = spread; EnergyCost = energyCost;
        }
    }
}
