using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>Health and armor for one kind of part.</summary>
    [Serializable]
    public class PartSpec
    {
        public float Health;
        public float Armor;

        public PartSpec() { }
        public PartSpec(float health, float armor) { Health = health; Armor = armor; }
    }

    [Serializable]
    public class WeaponSpec
    {
        public float Damage;
        public float ProjectileSpeed;
        /// <summary>Seconds between shots when undamaged.</summary>
        public float FireInterval;
        public float ArmorWear;
        /// <summary>Aim error, plus or minus degrees, when undamaged.</summary>
        public float SpreadDeg;
        public float EnergyCost;
        /// <summary>Extra spread at 0 health. Scales with damage.</summary>
        public float DamagedExtraSpreadDeg = 6f;
        /// <summary>Fire interval multiplier at 0 health. Scales with damage.</summary>
        public float DamagedIntervalMultiplier = 2f;
        /// <summary>How far a shot travels before it disappears.</summary>
        public float MaxRange = 2000f;
    }

    [Serializable]
    public class CoverSpec
    {
        public float MinX, MinY, MaxX, MaxY;

        public CoverSpec() { }
        public CoverSpec(float minX, float minY, float maxX, float maxY) { MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY; }
        public ArenaRect ToRect() => new ArenaRect(MinX, MinY, MaxX, MaxY);
    }

    /// <summary>One chassis: which guns it mounts and its stats compared with Standard. See DESIGN.md, Loadouts.</summary>
    [Serializable]
    public class LoadoutSpec
    {
        public string Name = "Standard";
        public bool HasMainGun = true;
        public bool HasMachineGun = true;
        public bool HasSecondMainGun;
        public float SpeedMultiplier = 1f;
        public float AccelerationMultiplier = 1f;
        public float TurnMultiplier = 1f;
        public float ArmorMultiplier = 1f;
        public float RadarRangeMultiplier = 1f;
        public float MainGunEnergyMultiplier = 1f;
        public float MachineGunEnergyMultiplier = 1f;
        public float MachineGunArmorWearMultiplier = 1f;

        public Loadout ToLoadout(ChassisType chassis) => new Loadout(chassis, Name, HasMainGun, HasMachineGun, HasSecondMainGun,
            SpeedMultiplier, AccelerationMultiplier, TurnMultiplier, ArmorMultiplier, RadarRangeMultiplier, MainGunEnergyMultiplier, MachineGunEnergyMultiplier, MachineGunArmorWearMultiplier);
    }

    /// <summary>
    /// Every tunable number in the game. Defaults are the proposed starting values in DESIGN.md.
    /// Plain public fields so any JSON serializer can load it.
    /// </summary>
    [Serializable]
    public class ArenaConfig
    {
        /// <summary>The code's defaults below, then the settings in force (Unity's Arena Settings asset, the server's settings file, or the connected server's): see GameSettings.</summary>
        public ArenaConfig() { Coachbots.Settings.GameSettings.Arena.ApplyTo(this); }

        // --- Match ---
        public int TickRate = 60;
        public float MaxMatchSeconds = 120f;
        public float ArenaWidth = 1600f;
        public float ArenaHeight = 900f;
        public List<CoverSpec> Cover = new List<CoverSpec>
        {
            new CoverSpec(700f, 560f, 780f, 750f),
            new CoverSpec(820f, 150f, 900f, 340f),
        };
        /// <summary>
        /// Destructible cover (designer 2026-12-16): every cover block is cut into a grid of square-ish chunks about
        /// this size (one robot diameter). Each side is cut into the number of pieces that comes closest to it.
        /// </summary>
        public float CoverChunkSize = 60f;
        /// <summary>
        /// Health of one cover chunk. Every shot that hits it (main gun, machine gun, drone gun) takes its weapon's
        /// full Damage off, no armor: 90 is 3 main-gun hits or 18 machine-gun hits. At 0 the chunk is gone.
        /// </summary>
        public float CoverChunkHealth = 90f;
        public float SpawnInsetX = 200f;
        /// <summary>When true, robots start at the Spawn fields below instead of mid-height at SpawnInsetX.</summary>
        public bool CustomSpawns;
        /// <summary>Radar sees robots and pickups through cover. Off (the default since 2026-12-17): cover blocks radar like it blocks shots.</summary>
        public bool RadarSeesThroughCover = false;
        public float Spawn0X, Spawn0Y, Spawn0Heading;
        public float Spawn1X, Spawn1Y, Spawn1Heading = 180f;

        // --- Robot body ---
        public float RobotLength = 60f;
        public float RobotWidth = 56f;
        /// <summary>Width of each tread strip along the robot's sides.</summary>
        public float TreadWidth = 11f;
        /// <summary>Radius used for robot-vs-wall and robot-vs-robot collisions.</summary>
        public float CollisionRadius = 30f;
        public float MuzzleDistance = 32f;

        // --- Parts ---
        public PartSpec FrontHull = new PartSpec(120f, 8f);
        public PartSpec RearHull = new PartSpec(100f, 5f);
        public PartSpec Tread = new PartSpec(60f, 4f);
        public PartSpec MainGunPart = new PartSpec(50f, 6f);
        public PartSpec MachineGunPart = new PartSpec(35f, 3f);
        public PartSpec Radar = new PartSpec(30f, 2f);
        /// <summary>Below this health fraction a part counts as critical.</summary>
        public float CriticalFraction = 0.3f;

        // --- Weapons ---
        public WeaponSpec MainGun = new WeaponSpec
        {
            Damage = 30f, ProjectileSpeed = 450f, FireInterval = 1.6f, ArmorWear = 1.5f, SpreadDeg = 1f, EnergyCost = 3f,
        };
        public WeaponSpec MachineGun = new WeaponSpec
        {
            Damage = 5f, ProjectileSpeed = 650f, FireInterval = 0.1f, ArmorWear = 0.1f, SpreadDeg = 3f, EnergyCost = 0f,
        };

        // --- Armor ---
        /// <summary>Hits at or beyond this angle from straight-on bounce off.</summary>
        public float RicochetAngleDeg = 70f;
        /// <summary>Chance a front-hull hit strikes a gun instead.</summary>
        public float FrontHullToGunChance = 0.2f;
        /// <summary>Chance a rear-hull hit strikes the radar instead.</summary>
        public float RearHullToRadarChance = 0.15f;

        // --- Movement ---
        public float TopSpeed = 120f;
        public float Acceleration = 240f;
        public float TurnRate = 90f;
        public float TurretTurnRate = 120f;
        /// <summary>Top speed multiplier with one tread destroyed.</summary>
        public float OneTreadLostSpeedMultiplier = 0.5f;
        /// <summary>Degrees per second of pull toward a destroyed tread's side, at full speed.</summary>
        public float TreadLostPullDeg = 25f;
        /// <summary>Speed and turn multiplier from a tread at 0 health (1 at full health).</summary>
        public float DamagedTreadMinMultiplier = 0.6f;
        /// <summary>Max pull toward the more damaged tread, degrees per second at full speed.</summary>
        public float DamagedTreadPullMaxDeg = 25f;
        public float RearHullLostSpeedMultiplier = 0.4f;
        public float RearHullLostTurnMultiplier = 0.5f;

        // --- Radar ---
        public float RadarArcDeg = 45f;
        public float RadarRange = 750f;
        public float RadarSweepRate = 180f;
        /// <summary>Radar range multiplier at 0 health (1 at full health).</summary>
        public float RadarMinRangeMultiplier = 0.4f;
        /// <summary>Radar range multiplier while holding still.</summary>
        public float RadarStillRangeMultiplier = 1.5f;
        /// <summary>Radar range multiplier while moving (raised 50% from 0.3125, then doubled, by the designer 2026-12-15). Adjustable on the setup screen.</summary>
        public float RadarMovingRangeMultiplier = 0.9375f;
        /// <summary>Speed (fraction of top speed) at which the moving penalty fully applies. Below it, range blends from still to moving.</summary>
        public float RadarMovingSpeedFraction = 0.15f;
        /// <summary>For this many seconds at the start of a match, radar gets a boosted range, moving or not.</summary>
        public float OpeningRadarSeconds = 5f;
        /// <summary>Radar range multiplier during the opening boost (replaces the still/moving multiplier).</summary>
        public float OpeningRadarMultiplier = 2f;

        // --- Sitting duck: robots locked in close must keep moving (rule set by the designer 2026-12-15) ---
        /// <summary>Center-to-center distance to the enemy within which the rule applies.</summary>
        public float SittingDuckRange = 120f;
        /// <summary>Below this speed (units per second) a robot counts as sitting still.</summary>
        public float SittingDuckStillSpeed = 15f;
        /// <summary>Seconds a robot may sit still up close before it becomes a sitting duck.</summary>
        public float SittingDuckGraceSeconds = 0.75f;
        /// <summary>Health damage a sitting duck takes is multiplied by this.</summary>
        public float SittingDuckDamageMultiplier = 1.5f;

        // --- Built-in navigation service (ISensors.Nav; designer chose a small fixed cost per call 2026-12-15) ---
        /// <summary>Extra gap routes keep from cover, beyond the robot's collision radius.</summary>
        public float NavClearanceMargin = 8f;
        /// <summary>
        /// Route variety per match (0 = always the same route). Each link between waypoints costs up to this
        /// fraction more, chosen at random per robot per match, so near-equal routes vary between seeds.
        /// </summary>
        public float NavRouteVariety = 0.15f;
        /// <summary>Corner waypoints sit up to this many units further out from cover, chosen per robot per match.</summary>
        public float NavCornerVariety = 24f;
        /// <summary>Long straight legs of a route bow sideways by up to this many units, chosen per robot per match.</summary>
        public float NavWander = 50f;
        /// <summary>Operations charged to a bot's tick budget per PathTo / HeadingTo call.</summary>
        public int NavPlanCost = 2000;
        /// <summary>Operations charged per FindCover / FindFiringSpot / FlankRoute call.</summary>
        public int NavQueryCost = 6000;
        /// <summary>Operations charged per IsFree / ClearShot call.</summary>
        public int NavCheckCost = 50;

        // --- Live coach orders (designer chose a cooldown 2026-12-15) ---
        /// <summary>Seconds of match time a coach must wait between orders to the same robot.</summary>
        public float OrderCooldownSeconds = 5f;

        // --- One-shot abilities (designer 2026-12-16: pick one of three before the match, one use per match) ---
        /// <summary>Overdrive lasts this long.</summary>
        public float OverdriveSeconds = 5f;
        /// <summary>Overdrive multiplies top speed and acceleration by this.</summary>
        public float OverdriveSpeedMultiplier = 1.6f;
        /// <summary>Overdrive multiplies every gun's fire rate by this (reload times are divided by it).</summary>
        public float OverdriveFireRateMultiplier = 1.6f;
        /// <summary>Smoke hides the robot from enemy radar and drones for this long.</summary>
        public float SmokeSeconds = 6f;

        // --- Energy, repair, pickups ---
        public float MaxEnergy = 100f;
        public float StartEnergy = 40f;
        public float RepairRate = 10f;
        public float RepairEnergyPerHealth = 0.5f;
        /// <summary>Top speed multiplier while repairing.</summary>
        public float RepairSpeedMultiplier = 0.5f;
        /// <summary>If true, a robot can't fire while it's repairing.</summary>
        public bool RepairBlocksFiring = true;
        public float PickupEnergy = 25f;
        public float PickupMinInterval = 5f;
        public float PickupMaxInterval = 15f;
        public int MaxPickups = 3;
        public float PickupRadius = 18f;
        /// <summary>Pickups don't spawn closer than this to walls or cover.</summary>
        public float PickupMargin = 60f;
        /// <summary>If false, robots only know about pickups inside their radar cone.</summary>
        public bool PickupsAlwaysVisible = false;

        // --- Player decisions (designer 2026-12-16): energy routing, repair priority, mines, called drone, the zone ---
        /// <summary>Seconds between energy-routing switches (its own cooldown, separate from the order cooldown).</summary>
        public float EnergyCooldownSeconds = 8f;
        /// <summary>The favoured system's multiplier: Guns fire rate, Engine top speed and acceleration.</summary>
        public float EnergyFavouredMultiplier = 1.3f;
        /// <summary>Speed and fire-rate multiplier of a system that isn't favoured (when one is).</summary>
        public float EnergyWeakMultiplier = 0.85f;
        /// <summary>Damage taken with ARMOR routing.</summary>
        public float EnergyArmorDamageTaken = 0.75f;
        /// <summary>Damage taken with GUNS or ENGINE routing.</summary>
        public float EnergyWeakDamageTaken = 1.15f;
        /// <summary>Seconds between repair-priority presses (own cooldown; the designer gave no length, 5 s is a placeholder).</summary>
        public float RepairOrderCooldownSeconds = 5f;
        public int MinesPerRound = 3;
        public float MineArmSeconds = 1f;
        /// <summary>An enemy mine becomes known to a team once one of its robots comes this close (and stays known).</summary>
        public float MineRevealRange = 120f;
        /// <summary>An armed mine goes off when an enemy robot's centre comes this close (about where its body covers the mine).</summary>
        public float MineTriggerRadius = 36f;
        /// <summary>How far behind the robot's centre a mine is dropped.</summary>
        public float MineDropDistance = 45f;
        /// <summary>Damage to the tread on the mine's side (a tread has 60), armor ignored; scaled by the victim's damage-taken multiplier.</summary>
        public float MineTreadDamage = 40f;
        public float MineSlowSeconds = 3f;
        /// <summary>Top speed multiplier while slowed by a mine.</summary>
        public float MineSlowMultiplier = 0.5f;
        public float CallDroneEnergy = 30f;
        public float CalledDroneSeconds = 15f;
        /// <summary>A called drone flies this fast (hostile drones drift at DroneSpeed), so it keeps up with its robot.</summary>
        public float CalledDroneSpeed = 70f;
        /// <summary>The moving zone. Off: no zone at all.</summary>
        public bool ZoneEnabled = true;
        /// <summary>The zone appears at this fraction of MaxMatchSeconds.</summary>
        public float ZoneAppearFraction = 0.3f;
        public float ZoneMoveSeconds = 5f;
        public float ZoneRadius = 90f;
        /// <summary>Total seconds a team must hold the zone alone to win the round.</summary>
        public float ZoneHoldToWin = 15f;
        public float ZoneEnergyPerSecond = 4f;
        /// <summary>Free repair of the holder's most damaged (not destroyed) part, health per second.</summary>
        public float ZoneRepairPerSecond = 2f;

        // --- Robots and teams (designer 2026-12-16) ---
        /// <summary>With 4 robots: 2v2, robots 0 and 2 (cyan, lime) against 1 and 3 (magenta, white). Otherwise every robot for itself.</summary>
        public bool TeamMode;
        /// <summary>False: shots and rams pass through teammates harmlessly.</summary>
        public bool FriendlyFire = false;

        // --- Drones (designer 2026-12-16: destroyable, drop energy, respawn after 20 s, light gun, robots only) ---
        /// <summary>Drones at the start of a match (setup screen slider, 0-6).</summary>
        public int DroneCount = 0;
        public float DroneHealth = 40f;
        /// <summary>Drift speed toward the nearest robot (robots' top speed is 120).</summary>
        public float DroneSpeed = 35f;
        /// <summary>Drones shoot any robot this close.</summary>
        public float DroneRange = 350f;
        /// <summary>Drones stop closing in once this near their target.</summary>
        public float DroneHoldDistance = 200f;
        /// <summary>Hit radius of a drone.</summary>
        public float DroneRadius = 14f;
        public float DroneRespawnSeconds = 20f;
        /// <summary>New drones appear at least this far from every robot.</summary>
        public float DroneSpawnClearance = 400f;
        /// <summary>Energy in the pickup a destroyed drone drops.</summary>
        public float DroneEnergyDrop = 25f;
        public WeaponSpec DroneGun = new WeaponSpec
        {
            // Fire interval doubled from 0.2 s (designer 2026-12-16: "they hit too hard").
            Damage = 4f, ProjectileSpeed = 550f, FireInterval = 0.4f, ArmorWear = 0.08f, SpreadDeg = 4f, EnergyCost = 0f, MaxRange = 400f,
        };

        // --- Ramming ---
        /// <summary>Health damage to an unarmored part from a collision at full closing speed (TopSpeed). Armor is never damaged.</summary>
        public float RamDamageAtTopSpeed = 4f;
        /// <summary>Collisions slower than this (closing speed) do no damage.</summary>
        public float RamMinClosingSpeed = 30f;

        // --- Loadouts (chassis), set by the designer 2026-12-15 ---
        public LoadoutSpec StandardChassis = new LoadoutSpec();
        /// <summary>
        /// Glass cannon: machine gun only, 40% more speed, acceleration and turn rate, 40% thinner armor.
        /// Its machine gun wears armor 4x as fast (designer's balance pick after the first round-robin).
        /// </summary>
        public LoadoutSpec DartChassis = new LoadoutSpec
        {
            Name = "Dart", HasMainGun = false, SpeedMultiplier = 1.4f, AccelerationMultiplier = 1.4f, TurnMultiplier = 1.4f, ArmorMultiplier = 0.6f,
            MachineGunArmorWearMultiplier = 4f,
        };
        /// <summary>
        /// Two main guns on one turret (separate triggers and reloads), no machine gun; main-gun shots cost 50% more.
        /// Armor 25% thicker (designer's balance pick after the first round-robin).
        /// </summary>
        public LoadoutSpec TitanChassis = new LoadoutSpec
        {
            Name = "Titan", HasMachineGun = false, HasSecondMainGun = true, MainGunEnergyMultiplier = 1.5f, ArmorMultiplier = 1.25f,
        };
        /// <summary>Cautious long-range shooter: 60% more radar range, 15% thinner armor.</summary>
        public LoadoutSpec SniperChassis = new LoadoutSpec
        {
            Name = "Sniper", RadarRangeMultiplier = 1.6f, ArmorMultiplier = 0.85f,
        };

        public LoadoutSpec LoadoutFor(ChassisType chassis)
        {
            switch (chassis)
            {
                case ChassisType.Dart: return DartChassis;
                case ChassisType.Titan: return TitanChassis;
                case ChassisType.Sniper: return SniperChassis;
                default: return StandardChassis;
            }
        }

        /// <summary>Every chassis as the bots see it, indexed by (int)ChassisType.</summary>
        public Loadout[] AllLoadouts() => new[]
        {
            StandardChassis.ToLoadout(ChassisType.Standard), DartChassis.ToLoadout(ChassisType.Dart),
            TitanChassis.ToLoadout(ChassisType.Titan), SniperChassis.ToLoadout(ChassisType.Sniper),
        };

        // --- Bots ---
        public int MaxLogLinesPerTick = 5;

        public float Dt => 1f / TickRate;
        public int MaxTicks => (int)MathF.Round(MaxMatchSeconds * TickRate);

        public PartSpec SpecFor(PartId id)
        {
            switch (id)
            {
                case PartId.TreadLeft:
                case PartId.TreadRight: return Tread;
                case PartId.FrontHull: return FrontHull;
                case PartId.RearHull: return RearHull;
                case PartId.MainGun:
                case PartId.SecondMainGun: return MainGunPart;
                case PartId.MachineGun: return MachineGunPart;
                default: return Radar;
            }
        }
    }
}
