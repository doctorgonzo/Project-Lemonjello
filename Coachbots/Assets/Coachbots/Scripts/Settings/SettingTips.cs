using System.Collections.Generic;

namespace Coachbots.Settings
{
    /// <summary>
    /// The tooltip for every setting in the Arena and SALVO settings assets (designer 2026-12-17), keyed by
    /// "ClassName.FieldName". Kept here rather than on the fields so the game code stays as it is. The Inspector shows
    /// them on hover. SimRunner's settings checks fail if a setting has no tooltip, so a new field needs one added here.
    /// Units: arena distances are in arena units (the arena is 1,600 x 900; a robot is about 60 long), speeds in units
    /// per second, angles in degrees, times in seconds, chances and fractions from 0 to 1.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class SettingTips
    {
        /// <summary>The tooltip for a field of this class, or null.</summary>
        public static string For(string className, string fieldName) =>
            Tips.TryGetValue(className + "." + fieldName, out string tip) ? tip : null;

        public static IReadOnlyDictionary<string, string> All => Tips;

        private static readonly Dictionary<string, string> Tips = new Dictionary<string, string>
        {
            // ================================================================ ARENA: shared parts of a setting

            ["PartSpec.Health"] = "Damage this part can take before it's destroyed.",
            ["PartSpec.Armor"] = "Taken off every hit's damage (more when the hit is angled). Each hit that doesn't bounce off wears it down; once it's gone, hits do full damage.",

            ["WeaponSpec.Damage"] = "Damage per hit, before the part's armor is taken off.",
            ["WeaponSpec.ProjectileSpeed"] = "How fast its shots fly, units per second.",
            ["WeaponSpec.FireInterval"] = "Seconds between shots when the gun is undamaged.",
            ["WeaponSpec.ArmorWear"] = "Armor worn off the struck part by each hit that doesn't bounce off.",
            ["WeaponSpec.SpreadDeg"] = "Aim error, plus or minus this many degrees, when the gun is undamaged.",
            ["WeaponSpec.EnergyCost"] = "Energy each shot costs (0 = free).",
            ["WeaponSpec.DamagedExtraSpreadDeg"] = "Extra aim error, in degrees, when the gun is at 0 health. Scales in with damage.",
            ["WeaponSpec.DamagedIntervalMultiplier"] = "Fire interval is multiplied by this when the gun is at 0 health. Scales in with damage.",
            ["WeaponSpec.MaxRange"] = "How far a shot travels before it disappears.",

            ["LoadoutSpec.Name"] = "The chassis's name, as players and bots see it.",
            ["LoadoutSpec.HasMainGun"] = "Mounts a main gun.",
            ["LoadoutSpec.HasMachineGun"] = "Mounts a machine gun.",
            ["LoadoutSpec.HasSecondMainGun"] = "Mounts a second main gun on the same turret, with its own trigger and reload.",
            ["LoadoutSpec.SpeedMultiplier"] = "Top speed compared with Standard (1 = the same, 1.4 = 40% faster).",
            ["LoadoutSpec.AccelerationMultiplier"] = "Acceleration compared with Standard.",
            ["LoadoutSpec.TurnMultiplier"] = "Turn rate compared with Standard.",
            ["LoadoutSpec.ArmorMultiplier"] = "Armor on every part compared with Standard (0.6 = 40% thinner).",
            ["LoadoutSpec.RadarRangeMultiplier"] = "Radar range compared with Standard.",
            ["LoadoutSpec.MainGunEnergyMultiplier"] = "Energy per main-gun shot compared with Standard.",
            ["LoadoutSpec.MachineGunEnergyMultiplier"] = "Energy per machine-gun shot compared with Standard.",
            ["LoadoutSpec.MachineGunArmorWearMultiplier"] = "How fast its machine gun wears armor, compared with Standard.",

            // ================================================================ ARENA: match and arena

            ["ArenaConfig.TickRate"] = "Simulation steps per second. Bots run once per step. Changing it changes how bots behave; leave it unless you mean to.",
            ["ArenaConfig.MaxMatchSeconds"] = "Length of a round, in seconds. When time runs out, the robot (or team) in the best shape wins.",
            ["ArenaConfig.ArenaWidth"] = "Arena width in units. The arena layouts are drawn for 1,600.",
            ["ArenaConfig.ArenaHeight"] = "Arena height in units. The arena layouts are drawn for 900.",
            ["ArenaConfig.CoverChunkSize"] = "Cover is cut into square chunks about this size (one robot is about 60), and shots chip them away one by one.",
            ["ArenaConfig.CoverChunkHealth"] = "Health of one cover chunk. Every hit takes its full damage, no armor: 90 is 3 main-gun or 18 machine-gun hits.",
            ["ArenaConfig.SpawnInsetX"] = "Distance from the side walls where robots start, when the arena layout doesn't place them.",

            // ================================================================ ARENA: robot body and parts

            ["ArenaConfig.RobotLength"] = "Robot body length, front to back.",
            ["ArenaConfig.RobotWidth"] = "Robot body width, tread to tread.",
            ["ArenaConfig.TreadWidth"] = "Width of each tread strip along the robot's sides. Shots striking there hit the tread.",
            ["ArenaConfig.CollisionRadius"] = "Radius used when robots bump into walls, cover and each other.",
            ["ArenaConfig.MuzzleDistance"] = "How far from the robot's centre shots appear.",
            ["ArenaConfig.FrontHull"] = "The front half of the body. A robot is out once both halves of its hull are destroyed.",
            ["ArenaConfig.RearHull"] = "The back half of the body. Losing it slows the robot and its turning; losing both halves puts the robot out.",
            ["ArenaConfig.Tread"] = "Each of the two treads. Losing one slows the robot and pulls it toward that side.",
            ["ArenaConfig.MainGunPart"] = "The main gun itself (both guns on a Titan). Destroyed, it can't fire.",
            ["ArenaConfig.MachineGunPart"] = "The machine gun itself. Destroyed, it can't fire.",
            ["ArenaConfig.Radar"] = "The radar dish. Damage shortens its range.",
            ["ArenaConfig.CriticalFraction"] = "Below this share of its health a part counts as critical (0.3 = 30%). The game announces it.",

            // ================================================================ ARENA: weapons and armor

            ["ArenaConfig.MainGun"] = "Slow, heavy shots that get through armor.",
            ["ArenaConfig.MachineGun"] = "Fast, light shots: weak against armor, strong once it's gone.",
            ["ArenaConfig.RicochetAngleDeg"] = "Hits at or beyond this angle from straight-on bounce off and do nothing.",
            ["ArenaConfig.FrontHullToGunChance"] = "Chance a front-hull hit strikes a gun instead (0.2 = 20%).",
            ["ArenaConfig.RearHullToRadarChance"] = "Chance a rear-hull hit strikes the radar instead (0.15 = 15%).",

            // ================================================================ ARENA: movement

            ["ArenaConfig.TopSpeed"] = "Top speed, units per second.",
            ["ArenaConfig.Acceleration"] = "How quickly robots speed up and slow down, units per second per second.",
            ["ArenaConfig.TurnRate"] = "How fast the body turns, degrees per second.",
            ["ArenaConfig.TurretTurnRate"] = "How fast the gun turret turns, degrees per second.",
            ["ArenaConfig.OneTreadLostSpeedMultiplier"] = "Top speed is multiplied by this with one tread destroyed.",
            ["ArenaConfig.TreadLostPullDeg"] = "With a tread destroyed, the robot pulls toward that side this many degrees per second at full speed.",
            ["ArenaConfig.DamagedTreadMinMultiplier"] = "Speed and turning multiplier from a tread at 0 health (1 at full health, in between as it's damaged).",
            ["ArenaConfig.DamagedTreadPullMaxDeg"] = "Most pull toward the more damaged tread, degrees per second at full speed.",
            ["ArenaConfig.RearHullLostSpeedMultiplier"] = "Top speed is multiplied by this once the rear hull is destroyed.",
            ["ArenaConfig.RearHullLostTurnMultiplier"] = "Turn rate is multiplied by this once the rear hull is destroyed.",

            // ================================================================ ARENA: radar

            ["ArenaConfig.RadarArcDeg"] = "Width of the radar cone, degrees.",
            ["ArenaConfig.RadarRange"] = "How far the radar sees at full health, before the still / moving multipliers.",
            ["ArenaConfig.RadarSweepRate"] = "How fast bots can turn their radar, degrees per second.",
            ["ArenaConfig.RadarMinRangeMultiplier"] = "Radar range multiplier when the radar is at 0 health (1 at full health).",
            ["ArenaConfig.RadarStillRangeMultiplier"] = "Radar range multiplier while holding still.",
            ["ArenaConfig.RadarMovingRangeMultiplier"] = "Radar range multiplier while moving.",
            ["ArenaConfig.RadarMovingSpeedFraction"] = "At this share of top speed the moving multiplier fully applies; below it, range blends from still to moving.",
            ["ArenaConfig.OpeningRadarSeconds"] = "For this many seconds at the start of a round, radar range is boosted, moving or not.",
            ["ArenaConfig.OpeningRadarMultiplier"] = "Radar range multiplier during the opening boost (instead of still / moving).",

            // ================================================================ ARENA: sitting duck

            ["ArenaConfig.SittingDuckRange"] = "Sitting duck rule: applies when the robot is this close to an enemy (centre to centre).",
            ["ArenaConfig.SittingDuckStillSpeed"] = "Sitting duck rule: below this speed a robot counts as sitting still.",
            ["ArenaConfig.SittingDuckGraceSeconds"] = "Sitting duck rule: seconds a robot may sit still up close before it becomes a sitting duck.",
            ["ArenaConfig.SittingDuckDamageMultiplier"] = "Sitting duck rule: damage a sitting duck takes is multiplied by this.",

            // ================================================================ ARENA: navigation (for bots)

            ["ArenaConfig.NavClearanceMargin"] = "Bots' route planner: extra gap routes keep from cover, beyond the robot's own size.",
            ["ArenaConfig.NavRouteVariety"] = "Bots' route planner: how much routes vary between matches (0 = always the same route; 0.15 = links cost up to 15% more at random).",
            ["ArenaConfig.NavCornerVariety"] = "Bots' route planner: corner waypoints sit up to this many units further out from cover, varied per match.",
            ["ArenaConfig.NavWander"] = "Bots' route planner: long straight legs bow sideways by up to this many units, varied per match.",
            ["ArenaConfig.NavPlanCost"] = "Operations charged to a bot's per-tick budget for each PathTo / HeadingTo call.",
            ["ArenaConfig.NavQueryCost"] = "Operations charged for each FindCover / FindFiringSpot / FlankRoute call.",
            ["ArenaConfig.NavCheckCost"] = "Operations charged for each IsFree / ClearShot call.",

            // ================================================================ ARENA: orders and abilities

            ["ArenaConfig.OrderCooldownSeconds"] = "Seconds of match time a coach waits between live orders to the same robot.",
            ["ArenaConfig.OverdriveSeconds"] = "Overdrive ability: how long it lasts.",
            ["ArenaConfig.OverdriveSpeedMultiplier"] = "Overdrive ability: top speed and acceleration are multiplied by this.",
            ["ArenaConfig.OverdriveFireRateMultiplier"] = "Overdrive ability: every gun fires this many times faster.",
            ["ArenaConfig.SmokeSeconds"] = "Smoke ability: how long the robot is hidden from enemy radar and drones.",

            // ================================================================ ARENA: energy, repair, pickups

            ["ArenaConfig.MaxEnergy"] = "Most energy a robot can hold.",
            ["ArenaConfig.StartEnergy"] = "Energy each robot starts the round with.",
            ["ArenaConfig.RepairRate"] = "Health repaired per second while repairing.",
            ["ArenaConfig.RepairEnergyPerHealth"] = "Energy each point of repaired health costs.",
            ["ArenaConfig.RepairSpeedMultiplier"] = "Top speed is multiplied by this while repairing.",
            ["ArenaConfig.RepairBlocksFiring"] = "On: a robot can't fire while it's repairing.",
            ["ArenaConfig.PickupEnergy"] = "Energy in each energy pickup.",
            ["ArenaConfig.PickupMinInterval"] = "Shortest wait, in seconds, before a new pickup appears.",
            ["ArenaConfig.PickupMaxInterval"] = "Longest wait, in seconds, before a new pickup appears.",
            ["ArenaConfig.MaxPickups"] = "Most pickups on the field at once.",
            ["ArenaConfig.PickupRadius"] = "How close a robot must come to collect a pickup.",
            ["ArenaConfig.PickupMargin"] = "Pickups don't appear closer than this to walls or cover.",
            ["ArenaConfig.PickupsAlwaysVisible"] = "On: bots always know where every pickup is. Off: only the ones inside their radar cone.",

            // ================================================================ ARENA: energy routing, mines, drones on call, zone

            ["ArenaConfig.EnergyCooldownSeconds"] = "Seconds between energy-routing switches (GUNS / ENGINE / ARMOR).",
            ["ArenaConfig.EnergyFavouredMultiplier"] = "Energy routing: the favoured system's boost (GUNS: fire rate; ENGINE: top speed and acceleration).",
            ["ArenaConfig.EnergyWeakMultiplier"] = "Energy routing: speed or fire-rate multiplier of a system that isn't favoured.",
            ["ArenaConfig.EnergyArmorDamageTaken"] = "Energy routing: damage taken is multiplied by this with ARMOR favoured.",
            ["ArenaConfig.EnergyWeakDamageTaken"] = "Energy routing: damage taken is multiplied by this with GUNS or ENGINE favoured.",
            ["ArenaConfig.RepairOrderCooldownSeconds"] = "Seconds between repair-priority presses.",
            ["ArenaConfig.MinesPerRound"] = "Mines each robot can drop per round.",
            ["ArenaConfig.MineArmSeconds"] = "Seconds after it's dropped before a mine can go off.",
            ["ArenaConfig.MineRevealRange"] = "An enemy mine becomes visible to a team once one of its robots comes this close (and stays visible).",
            ["ArenaConfig.MineTriggerRadius"] = "An armed mine goes off when an enemy robot's centre comes this close.",
            ["ArenaConfig.MineDropDistance"] = "How far behind the robot's centre mines are dropped.",
            ["ArenaConfig.MineTreadDamage"] = "Damage a mine does to the tread on its side, armor ignored (a tread has 60 health by default).",
            ["ArenaConfig.MineSlowSeconds"] = "How long a robot is slowed after hitting a mine.",
            ["ArenaConfig.MineSlowMultiplier"] = "Top speed is multiplied by this while slowed by a mine.",
            ["ArenaConfig.CallDroneEnergy"] = "Energy it costs to call a drone of your own.",
            ["ArenaConfig.CalledDroneSeconds"] = "How long a called drone stays.",
            ["ArenaConfig.CalledDroneSpeed"] = "How fast a called drone flies, so it keeps up with its robot.",
            ["ArenaConfig.ZoneEnabled"] = "The moving zone. Off: no zone at all.",
            ["ArenaConfig.ZoneAppearFraction"] = "The zone appears this far into the round (0.3 = 30% of the round length).",
            ["ArenaConfig.ZoneMoveSeconds"] = "Seconds the zone takes to move to a new spot.",
            ["ArenaConfig.ZoneRadius"] = "Radius of the zone circle.",
            ["ArenaConfig.ZoneHoldToWin"] = "Total seconds a team must hold the zone alone to win the round.",
            ["ArenaConfig.ZoneEnergyPerSecond"] = "Energy per second for the robot holding the zone.",
            ["ArenaConfig.ZoneRepairPerSecond"] = "Free repair per second, on the holder's most damaged part.",

            // ================================================================ ARENA: teams and drones

            ["ArenaConfig.FriendlyFire"] = "On: shots and rams hurt teammates. Off: they pass through harmlessly.",
            ["ArenaConfig.DroneHealth"] = "Health of a hostile drone.",
            ["ArenaConfig.DroneSpeed"] = "How fast hostile drones drift toward the nearest robot (robots' top speed is 120 by default).",
            ["ArenaConfig.DroneRange"] = "Drones shoot any robot this close.",
            ["ArenaConfig.DroneHoldDistance"] = "Drones stop closing in once this near their target.",
            ["ArenaConfig.DroneRadius"] = "Hit radius of a drone.",
            ["ArenaConfig.DroneRespawnSeconds"] = "Seconds before a destroyed drone is replaced.",
            ["ArenaConfig.DroneSpawnClearance"] = "New drones appear at least this far from every robot.",
            ["ArenaConfig.DroneEnergyDrop"] = "Energy in the pickup a destroyed drone drops.",
            ["ArenaConfig.DroneGun"] = "The drones' light gun.",

            // ================================================================ ARENA: ramming, chassis, bots

            ["ArenaConfig.RamDamageAtTopSpeed"] = "Damage a collision at full closing speed does to a part with no armor left. Armor itself is never damaged by rams.",
            ["ArenaConfig.RamMinClosingSpeed"] = "Collisions slower than this do no damage.",
            ["ArenaConfig.StandardChassis"] = "The Standard chassis: main gun and machine gun, the baseline every other chassis is compared with.",
            ["ArenaConfig.DartChassis"] = "The Dart chassis: fast glass cannon, machine gun only.",
            ["ArenaConfig.TitanChassis"] = "The Titan chassis: two main guns, no machine gun, thicker armor.",
            ["ArenaConfig.SniperChassis"] = "The Sniper chassis: long radar range, thinner armor.",
            ["ArenaConfig.MaxLogLinesPerTick"] = "Most log lines a bot may print per step (more are dropped).",

            // ================================================================ SALVO: map

            ["SalvoConfig.MapWidth"] = "Map width. One column of ground per unit.",
            ["SalvoConfig.MapHeight"] = "Map height. Only the sides end a shell: shells can fly above the top and come back down.",
            ["SalvoConfig.TerrainBase"] = "Average ground height of a new map.",
            ["SalvoConfig.TerrainMin"] = "New maps' ground never goes below this.",
            ["SalvoConfig.TerrainMax"] = "New maps' ground never goes above this.",
            ["SalvoConfig.HillAmplitude1"] = "Height of the broadest, gentlest hills.",
            ["SalvoConfig.HillAmplitude2"] = "Height of the second layer of hills.",
            ["SalvoConfig.HillAmplitude3"] = "Height of the third layer of hills.",
            ["SalvoConfig.HillAmplitude4"] = "Height of the smallest bumps.",
            ["SalvoConfig.PadHalfWidth"] = "Half the width of the flat pad levelled under each cannon at the start.",
            ["SalvoConfig.MaxStartSlope"] = "Cannons are placed where the ground is flatter than this (rise over run) when possible.",

            // ================================================================ SALVO: cannons

            ["SalvoConfig.MinCannons"] = "Fewest cannons in a match.",
            ["SalvoConfig.MaxCannons"] = "Most cannons in a match.",
            ["SalvoConfig.MinCannonSpacing"] = "Cannons start at least this far apart.",
            ["SalvoConfig.EdgeMargin"] = "No cannon starts closer than this to either side of the map.",
            ["SalvoConfig.CannonHealth"] = "Each cannon's health.",
            ["SalvoConfig.CannonRadius"] = "Size of a cannon (it's a circle of this radius sitting on the ground).",
            ["SalvoConfig.BarrelLength"] = "Shells leave from the barrel's tip, this far from the cannon's centre.",
            ["SalvoConfig.LightShield"] = "Points of damage a light shield soaks up.",
            ["SalvoConfig.HeavyShield"] = "Points of damage a heavy shield soaks up.",
            ["SalvoConfig.FallDamagePerUnit"] = "Damage per unit a cannon falls when the ground under it is blown away (0.2 = 2 per 10 units). None with a parachute.",
            ["SalvoConfig.FallDamageMax"] = "Most damage one fall can do.",
            ["SalvoConfig.FallIgnoreBelow"] = "Drops shorter than this are just settling: no damage, and no parachute used.",
            ["SalvoConfig.BuryDepth"] = "A cannon is buried, and can't fire, when dirt above its base is at least this deep.",

            // ================================================================ SALVO: shots

            ["SalvoConfig.TickRate"] = "Simulation steps per second. Changing it changes where shots land; leave it unless you mean to.",
            ["SalvoConfig.Gravity"] = "How strongly shells fall. Lower means higher, longer shots.",
            ["SalvoConfig.MaxShellSpeed"] = "Launch speed at 100% power. With gravity 300, a 45-degree full-power shot carries about 2,400 on flat ground.",
            ["SalvoConfig.WindMin"] = "Strongest wind to the left (negative). Wind is rolled fresh each volley.",
            ["SalvoConfig.WindMax"] = "Strongest wind to the right.",
            ["SalvoConfig.WindAccelPerUnit"] = "How hard each point of wind pushes shells sideways.",
            ["SalvoConfig.MaxVolleySeconds"] = "Safety net: a volley still flying after this long drops its remaining shells.",
            ["SalvoConfig.TurnLimit"] = "A round ends after this many volleys; most health left wins, a tie is a draw.",
            ["SalvoConfig.BasicDamage"] = "Basic shell: damage at the centre of the blast. It falls off to 0 at the edge.",
            ["SalvoConfig.BasicRadius"] = "Basic shell: blast radius.",
            ["SalvoConfig.HeavyRadiusMult"] = "Heavy shell: blast radius compared with the basic shell.",
            ["SalvoConfig.HeavyDamageMult"] = "Heavy shell: damage compared with the basic shell.",
            ["SalvoConfig.NukeRadiusMult"] = "Nuke: blast radius compared with the basic shell.",
            ["SalvoConfig.NukeDamageMult"] = "Nuke: damage compared with the basic shell.",
            ["SalvoConfig.ClusterBomblets"] = "Cluster shell: bomblets it splits into at the top of its arc.",
            ["SalvoConfig.BombletDamage"] = "Cluster shell: damage at the centre of each bomblet's blast.",
            ["SalvoConfig.BombletRadius"] = "Cluster shell: blast radius of each bomblet.",
            ["SalvoConfig.ClusterSpread"] = "Cluster shell: how widely the bomblets fan out when it splits.",
            ["SalvoConfig.DirtBallRadius"] = "Dirt ball: radius of the mound it piles up where it lands. No damage.",
            ["SalvoConfig.WallGap"] = "Dirt wall: gap between the cannon's centre and the wall.",
            ["SalvoConfig.WallWidth"] = "Dirt wall: thickness.",
            ["SalvoConfig.WallHeight"] = "Dirt wall: height above the cannon's base.",
            ["SalvoConfig.RepairAmount"] = "Health a repair kit gives back, up to full health.",
            ["SalvoConfig.DigoutRadius"] = "Digout: clears dirt down to the cannon's base within this distance of its centre.",

            // ================================================================ SALVO: series, money and shop

            ["SalvoConfig.StartingMoney"] = "Money each player starts the series with.",
            ["SalvoConfig.MoneyPerDamage"] = "Money earned per point of damage done to enemies.",
            ["SalvoConfig.MoneyPerKill"] = "Money earned per enemy cannon destroyed.",
            ["SalvoConfig.MoneySurvival"] = "Money earned for surviving a round.",
            ["SalvoConfig.PriceHeavy"] = "Shop price of a heavy shell.",
            ["SalvoConfig.PriceNuke"] = "Shop price of a nuke.",
            ["SalvoConfig.PriceCluster"] = "Shop price of a cluster shell.",
            ["SalvoConfig.PriceDirtBall"] = "Shop price of a dirt ball.",
            ["SalvoConfig.PriceDirtWall"] = "Shop price of a dirt wall.",
            ["SalvoConfig.PriceLightShield"] = "Shop price of a light shield.",
            ["SalvoConfig.PriceHeavyShield"] = "Shop price of a heavy shield.",
            ["SalvoConfig.PriceRepairKit"] = "Shop price of a repair kit.",
            ["SalvoConfig.PriceParachute"] = "Shop price of a parachute (no fall damage).",
            ["SalvoConfig.PriceDigout"] = "Shop price of a digout (frees a buried cannon).",
            ["SalvoConfig.MaxStack"] = "Most of any one item a player can hold.",
            ["SalvoConfig.ShotClockSeconds"] = "Seconds players have to give their gunner orders each volley. Words still in the box when it runs out are sent anyway.",
            ["SalvoConfig.TranslationGraceSeconds"] = "After the clock, how long the volley waits for the AI gunners' answers still coming back.",
            ["SalvoConfig.ShopSeconds"] = "Online: how long the shop stays open between rounds (it ends sooner when everyone presses READY).",
            ["SalvoConfig.AfterVolleySeconds"] = "Online: pause after a volley lands before the next shot clock starts.",
            ["SalvoConfig.GunnerVolleyBudget"] = "Operations a coded gunner may use per volley.",
            ["SalvoConfig.GunnerStartBudget"] = "Operations a coded gunner may use at the start of a round.",
            ["SalvoConfig.GunnerShopBudget"] = "Operations a coded gunner may use while shopping.",
        };
    }
}
