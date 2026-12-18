using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Coachbots.Settings
{
    /// <summary>
    /// How settings are laid out in the Inspector and in the settings files (designer 2026-12-17): grouped by category,
    /// alphabetical inside each group. Nested settings (a gun, a part, a chassis) are alphabetical too. The order here is
    /// only for people: the game reads settings by name, so moving one between groups changes nothing in play.
    /// SimRunner's settings checks fail if a setting is in no group, in two, or a group names one that doesn't exist.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class SettingGroups
    {
        /// <summary>One group's heading and its settings, alphabetical.</summary>
        public sealed class Group
        {
            public string Name;
            public List<FieldInfo> Fields;
        }

        /// <summary>
        /// The fields of <paramref name="t"/> (minus <paramref name="skip"/>) in display order. Classes without groups
        /// come back as one unnamed group. Anything left out of the groups lands in "Other" at the end.
        /// </summary>
        public static List<Group> Ordered(Type t, ICollection<string> skip = null)
        {
            List<FieldInfo> fields = SettingsText.Fields(t, skip);
            IEnumerable<FieldInfo> Sorted(IEnumerable<FieldInfo> fs) => fs.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase);
            if (!Layout.TryGetValue(t.Name, out (string, string[])[] groups))
                return new List<Group> { new Group { Name = null, Fields = Sorted(fields).ToList() } };
            var byName = fields.ToDictionary(f => f.Name);
            var result = new List<Group>();
            var placed = new HashSet<string>();
            foreach ((string name, string[] members) in groups)
            {
                List<FieldInfo> fs = Sorted(members.Where(byName.ContainsKey).Select(n => byName[n])).ToList();
                foreach (FieldInfo f in fs) placed.Add(f.Name);
                if (fs.Count > 0) result.Add(new Group { Name = name, Fields = fs });
            }
            List<FieldInfo> rest = Sorted(fields.Where(f => !placed.Contains(f.Name))).ToList();
            if (rest.Count > 0) result.Add(new Group { Name = "Other", Fields = rest });
            return result;
        }

        /// <summary>For the checks: every class with groups, and its groups' member names.</summary>
        public static IReadOnlyDictionary<string, (string Name, string[] Fields)[]> All => Layout;

        private static readonly Dictionary<string, (string, string[])[]> Layout = new Dictionary<string, (string, string[])[]>
        {
            ["ArenaConfig"] = new[]
            {
                ("Match and arena", new[] { "TickRate", "MaxMatchSeconds", "ArenaWidth", "ArenaHeight", "CoverChunkSize", "CoverChunkHealth", "SpawnInsetX", "FriendlyFire" }),
                ("Robot body", new[] { "RobotLength", "RobotWidth", "TreadWidth", "CollisionRadius", "MuzzleDistance" }),
                ("Parts and armor", new[] { "FrontHull", "RearHull", "Tread", "MainGunPart", "MachineGunPart", "Radar", "CriticalFraction", "RicochetAngleDeg", "FrontHullToGunChance", "RearHullToRadarChance" }),
                ("Weapons", new[] { "MainGun", "MachineGun" }),
                ("Chassis", new[] { "StandardChassis", "DartChassis", "TitanChassis", "SniperChassis" }),
                ("Movement", new[] { "TopSpeed", "Acceleration", "TurnRate", "TurretTurnRate", "OneTreadLostSpeedMultiplier", "TreadLostPullDeg", "DamagedTreadMinMultiplier", "DamagedTreadPullMaxDeg", "RearHullLostSpeedMultiplier", "RearHullLostTurnMultiplier" }),
                ("Close combat (ramming, sitting duck)", new[] { "RamDamageAtTopSpeed", "RamMinClosingSpeed", "SittingDuckRange", "SittingDuckStillSpeed", "SittingDuckGraceSeconds", "SittingDuckDamageMultiplier" }),
                ("Radar", new[] { "RadarArcDeg", "RadarRange", "RadarSweepRate", "RadarMinRangeMultiplier", "RadarStillRangeMultiplier", "RadarMovingRangeMultiplier", "RadarMovingSpeedFraction", "OpeningRadarSeconds", "OpeningRadarMultiplier" }),
                ("Energy and repair", new[] { "MaxEnergy", "StartEnergy", "RepairRate", "RepairEnergyPerHealth", "RepairSpeedMultiplier", "RepairBlocksFiring", "RepairOrderCooldownSeconds", "EnergyCooldownSeconds", "EnergyFavouredMultiplier", "EnergyWeakMultiplier", "EnergyArmorDamageTaken", "EnergyWeakDamageTaken" }),
                ("Pickups", new[] { "PickupEnergy", "PickupMinInterval", "PickupMaxInterval", "MaxPickups", "PickupRadius", "PickupMargin", "PickupsAlwaysVisible" }),
                ("Coach orders and abilities", new[] { "OrderCooldownSeconds", "OverdriveSeconds", "OverdriveSpeedMultiplier", "OverdriveFireRateMultiplier", "SmokeSeconds" }),
                ("Mines", new[] { "MinesPerRound", "MineArmSeconds", "MineRevealRange", "MineTriggerRadius", "MineDropDistance", "MineTreadDamage", "MineSlowSeconds", "MineSlowMultiplier" }),
                ("Drones", new[] { "DroneHealth", "DroneSpeed", "DroneRange", "DroneHoldDistance", "DroneRadius", "DroneRespawnSeconds", "DroneSpawnClearance", "DroneEnergyDrop", "DroneGun", "CallDroneEnergy", "CalledDroneSeconds", "CalledDroneSpeed" }),
                ("Zone", new[] { "ZoneEnabled", "ZoneAppearFraction", "ZoneMoveSeconds", "ZoneRadius", "ZoneHoldToWin", "ZoneEnergyPerSecond", "ZoneRepairPerSecond" }),
                ("Bots (navigation and limits)", new[] { "NavClearanceMargin", "NavRouteVariety", "NavCornerVariety", "NavWander", "NavPlanCost", "NavQueryCost", "NavCheckCost", "MaxLogLinesPerTick" }),
            },
            ["SalvoConfig"] = new[]
            {
                ("Map", new[] { "MapWidth", "MapHeight", "TerrainBase", "TerrainMin", "TerrainMax", "HillAmplitude1", "HillAmplitude2", "HillAmplitude3", "HillAmplitude4", "PadHalfWidth", "MaxStartSlope" }),
                ("Cannons", new[] { "MinCannons", "MaxCannons", "MinCannonSpacing", "EdgeMargin", "CannonHealth", "CannonRadius", "BarrelLength", "BuryDepth", "FallDamagePerUnit", "FallDamageMax", "FallIgnoreBelow" }),
                ("Shells in flight", new[] { "TickRate", "Gravity", "MaxShellSpeed", "WindMin", "WindMax", "WindAccelPerUnit", "MaxVolleySeconds" }),
                ("Weapons and items", new[] { "BasicDamage", "BasicRadius", "HeavyRadiusMult", "HeavyDamageMult", "NukeRadiusMult", "NukeDamageMult", "ClusterBomblets", "BombletDamage", "BombletRadius", "ClusterSpread", "DirtBallRadius", "WallGap", "WallWidth", "WallHeight", "RepairAmount", "DigoutRadius", "LightShield", "HeavyShield" }),
                ("Rounds and timing", new[] { "TurnLimit", "ShotClockSeconds", "OrdersInSeconds", "TranslationGraceSeconds", "ShopSeconds", "AfterVolleySeconds", "RoundOverSeconds" }),
                ("Money and shop", new[] { "StartingMoney", "MoneyPerDamage", "MoneyPerKill", "MoneySurvival", "PriceHeavy", "PriceNuke", "PriceCluster", "PriceDirtBall", "PriceDirtWall", "PriceLightShield", "PriceHeavyShield", "PriceRepairKit", "PriceParachute", "PriceDigout", "MaxStack" }),
                ("Coded gunners", new[] { "GunnerVolleyBudget", "GunnerStartBudget", "GunnerShopBudget" }),
            },
            ["PunchConfig"] = new[]
            {
                ("Fight", new[] { "DamageScale", "RingSize", "RopesMargin", "RoundSeconds", "Rounds", "TickRate", "TitleRounds" }),
                ("Health and stamina", new[] { "EmptyDamageMultiplier", "EmptyWindUpMultiplier", "MaxHealth", "MaxStamina", "MinRegenFraction", "StaminaRegen", "StaminaRegenMoving", "TiredWindUpMultiplier" }),
                ("Eyes and cheeks", new[] { "CheekDamageBonus", "CheekDamagePerHit", "CheekRegenPenalty", "EyeDamagePerHit", "EyeReactChancePenalty", "EyeReactionPenaltyTicks" }),
                ("Ribs and body shots", new[] { "BodyHealthFraction", "BodyKnockdownChance", "BodyKnockdownRibs", "BodyKnockdownStamina", "BodyStaminaDrain", "RibDamagePerHit", "RibRegenPenalty" }),
                ("Punches and counters", new[] { "CounterAdaptation", "CounterFocusReact", "CounterMultiplier", "CounterWindUpMultiplier", "CounterWindowTicks", "Punches", "StepBackCounterChance", "UppercutVsDuck" }),
                ("Haymakers", new[] { "HaymakerBlockFactor", "HaymakerChance", "HaymakerChip", "HaymakerCooldownSeconds", "HaymakerDamage", "HaymakerPassiveBlockFactor", "HaymakerStamina", "HaymakerWindUp" }),
                ("Defence", new[] { "ActiveBlockChance", "BaseReactionTicks", "BlockChip", "BlockStaminaCost", "DuckVsHook", "DuckVsStraight", "SlipVsHook", "SlipVsStraight", "StepBackDistance" }),
                ("Parry", new[] { "ParryChance", "ParryFocusBlockFactor", "ParryFocusBonus", "ParryRecoverTicks" }),
                ("Weaving and head movement", new[] { "StillBlockBonus", "StillPunchRate", "WeaveBodyBonus", "WeaveMinStamina", "WeavePunchRate", "WeaveStaminaPerSecond", "WeaveUppercutBonus", "WeaveVsHook", "WeaveVsStraight" }),
                ("Stun", new[] { "StunBurst", "StunBurstHalfLifeTicks", "StunClinchRecovery", "StunCooldownSeconds", "StunDamage", "StunEasier", "StunHurtFactor", "StunKnockdownChance", "StunKnockdownDamage", "StunMishearChance", "StunMoveFactor", "StunPassiveBlock", "StunPunchRate", "StunReactFactor", "StunReactionTicks", "StunSecondsMax", "StunSecondsMin" }),
("Fouls", new[] { "DesperateFouls", "DesperateHealth", "FoulCooldownSeconds", "HeadbuttClinchRate", "HeadbuttCut", "HeadbuttDamage", "HeadbuttRate", "HeadbuttStun", "HoldHitDamage", "HoldHitRate", "LateChance", "LateDamage", "LowBlowChance", "LowBlowDamage", "LowBlowDoubleOver", "LowBlowStamina", "OtherFoulsFactor", "RabbitChance", "RabbitDamage", "SneakyView" }),
                ("Referee", new[] { "AnnoyedPoint", "AnnoyedWarn", "ClinchLenient", "ClinchStrict", "ComplaintMemorySeconds", "ComplaintWatch", "DqPointsFair", "DqPointsLenient", "DqPointsStrict", "HoldingFair", "HoldingLenient", "HoldingStrict", "RefDistance", "RefEyesFair", "RefEyesLenient", "RefEyesStrict", "RefSpeed", "RefThinkMax", "RefThinkMin", "RefWanderFair", "RefWanderLenient", "RefWanderStrict", "SeeHeadbutt", "SeeHoldHit", "SeeLate", "SeeLowBlow", "SeeRabbit", "StopEyes", "StopEyesHealth", "StopFair", "StopLenient", "StopRunSeconds", "StopStrict", "StopStunnedHealth", "TimeHeadbutt", "TimeLowBlow", "TimeRabbit", "WarningsFair", "WarningsLenient", "WarningsStrict" }),
                ("Cuts and the doctor", new[] { "CutEyeFactor", "CutPerDamage", "DoctorCut", "DoctorStopMin", "HeadClashRate", "NoContestFraction", "RestCut" }),
                ("Footwork and distance", new[] { "InsideDistance", "MidDistance", "MinDistance", "OutsideDistance", "StartDistance", "WalkSpeed" }),
                ("Clinch", new[] { "ClinchBelowHealth", "ClinchHealth", "ClinchStamina", "ClinchTicks" }),
                ("Knockdowns", new[] { "CountPerKnockdown", "GetUpHealth", "GetUpHealthPerKnockdown", "GetUpHealthPerStamina", "KnockdownsForTko", "TicksPerCount" }),
                ("Scoring", new[] { "DrawMargin", "EvenRoundMargin" }),
                ("Between rounds (the corner)", new[] { "BreakSeconds", "RestHealth", "RestInjury", "RestStamina" }),
                ("The crowd", new[] { "CrowdLift" }),
                ("Orders and voice", new[] { "FighterVoiceSpeed", "OrderAckSeconds", "OrderCooldownSeconds" }),
            },
        };
    }
}
