using System.Collections.Generic;

namespace Coachbots.Api
{
    /// <summary>
    /// Facts about the match and your robot's specs, given once at the start. Everything here is fixed for the
    /// match except <see cref="Cover"/>, which shrinks as cover is shot away.
    /// </summary>
    public sealed class BotInfo
    {
        public int RobotIndex { get; }
        public float ArenaWidth { get; }
        public float ArenaHeight { get; }
        /// <summary>
        /// The cover still standing, as rectangles. They stop robots and shots. Cover is destructible: every cover
        /// block is made of square chunks about the size of a robot, each rectangle here is one chunk, and a block
        /// several chunks across is several rectangles side by side. Every shot that hits a chunk (main gun, machine
        /// gun, drone gun, yours or anyone's) is stopped and takes its full damage off the chunk's health
        /// (<see cref="CoverChunkHealth"/>, no armor); at 0 the chunk disappears and stops blocking robots, shots and
        /// radar. This list is live: destroyed chunks drop out of it, so it gets shorter during the match and the
        /// index of a chunk can change. Read it afresh each tick and never keep your own copy of it (or of a spot
        /// "behind cover": check the cover is still there). sensors.Nav always plans with the cover standing now.
        /// </summary>
        public IReadOnlyList<ArenaRect> Cover { get; }
        /// <summary>Health of one undamaged cover chunk. A chunk takes CoverChunkHealth / weapon Damage hits to destroy.</summary>
        public float CoverChunkHealth { get; }
        /// <summary>Ticks per second. One OnTick call per tick.</summary>
        public int TickRate { get; }
        public float SecondsPerTick => 1f / TickRate;
        public float MaxMatchSeconds { get; }

        /// <summary>Your chassis: which guns you have and how it differs from Standard. The specs below already include it.</summary>
        public Loadout Loadout { get; }
        /// <summary>Every chassis in the game, indexed by (int)ChassisType.</summary>
        public IReadOnlyList<Loadout> Loadouts { get; }
        /// <summary>The loadout of any chassis, e.g. LoadoutOf(contact.Chassis) for an enemy you've seen.</summary>
        public Loadout LoadoutOf(ChassisType chassis)
        {
            int i = (int)chassis;
            return Loadouts != null && i >= 0 && i < Loadouts.Count ? Loadouts[i] : Loadout;
        }

        /// <summary>Your top speed, chassis included.</summary>
        public float TopSpeed { get; }
        /// <summary>Your acceleration, units per second per second, chassis included.</summary>
        public float Acceleration { get; }
        /// <summary>Hull turn rate, degrees per second, with healthy treads.</summary>
        public float TurnRate { get; }
        public float TurretTurnRate { get; }
        public float RadarSweepRate { get; }
        /// <summary>Normal radar range with an undamaged radar, chassis included.</summary>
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

        /// <summary>Main gun stats (EnergyCost includes your chassis). Present even if your chassis has no main gun: check Loadout.HasMainGun.</summary>
        public WeaponSpecs MainGun { get; }
        /// <summary>Machine gun stats (ArmorWear includes your chassis). Present even if your chassis has no machine gun: check Loadout.HasMachineGun.</summary>
        public WeaponSpecs MachineGun { get; }
        /// <summary>Second main gun stats (Titan). Same as MainGun. Check Loadout.HasSecondMainGun.</summary>
        public WeaponSpecs SecondMainGun { get; }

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

        /// <summary>Operations a Nav.PathTo or Nav.HeadingTo call takes from your tick budget.</summary>
        public int NavPlanCost { get; }
        /// <summary>Operations a Nav.FindCover, Nav.FindFiringSpot or Nav.FlankRoute call takes from your tick budget.</summary>
        public int NavQueryCost { get; }
        /// <summary>Operations a Nav.IsFree or Nav.ClearShot call takes from your tick budget.</summary>
        public int NavCheckCost { get; }

        /// <summary>Robots in the match, 2 to 4.</summary>
        public int RobotCount { get; }
        /// <summary>Your team. In a free-for-all every robot is its own team (team = robot index); in 2v2, robots 0 and 2 are team 0, robots 1 and 3 team 1.</summary>
        public int Team { get; }
        /// <summary>Robot indexes of your teammates (empty in a free-for-all). Their positions are always in ISensors.Allies.</summary>
        public IReadOnlyList<int> Teammates { get; }
        /// <summary>False: your shots and rams pass through and never hurt teammates.</summary>
        public bool FriendlyFire { get; }
        /// <summary>Hostile drones at the start (see ISensors.Drones). They shoot any robot within DroneRange.</summary>
        public int DroneCount { get; }
        public float DroneRange { get; }
        public float DroneSpeed { get; }
        public float DroneHealth { get; }

        public BotInfo(int robotIndex, float arenaWidth, float arenaHeight, IReadOnlyList<ArenaRect> cover, int tickRate,
            float maxMatchSeconds, float topSpeed, float acceleration, float turnRate, float turretTurnRate,
            float radarSweepRate, float radarRange, float radarArc, WeaponSpecs mainGun, WeaponSpecs machineGun,
            float maxEnergy, float repairRate, float repairEnergyPerHealth, float radarStillMultiplier, float radarMovingMultiplier,
            float openingRadarSeconds, float openingRadarMultiplier, bool radarSeesThroughCover = false,
            float sittingDuckRange = 120f, float sittingDuckStillSpeed = 15f, float sittingDuckGraceSeconds = 0.75f, float sittingDuckDamageMultiplier = 1.5f,
            Loadout loadout = null, IReadOnlyList<Loadout> loadouts = null,
            int navPlanCost = 2000, int navQueryCost = 6000, int navCheckCost = 50,
            int robotCount = 2, int team = -1, IReadOnlyList<int> teammates = null, bool friendlyFire = false,
            int droneCount = 0, float droneRange = 0f, float droneSpeed = 0f, float droneHealth = 0f, float coverChunkHealth = 90f)
        {
            CoverChunkHealth = coverChunkHealth;
            RobotCount = robotCount; Team = team >= 0 ? team : robotIndex; Teammates = teammates ?? System.Array.Empty<int>();
            FriendlyFire = friendlyFire; DroneCount = droneCount; DroneRange = droneRange; DroneSpeed = droneSpeed; DroneHealth = droneHealth;
            NavPlanCost = navPlanCost; NavQueryCost = navQueryCost; NavCheckCost = navCheckCost;
            Loadout = loadout ?? new Loadout(ChassisType.Standard, "Standard", true, true, false, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f);
            Loadouts = loadouts ?? new[] { Loadout };
            SecondMainGun = mainGun;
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
