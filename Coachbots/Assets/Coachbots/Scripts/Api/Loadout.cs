namespace Coachbots.Api
{
    /// <summary>
    /// What a chassis carries and how it differs from Standard. BotInfo's own numbers (TopSpeed, TurnRate,
    /// RadarRange, weapon EnergyCost, part armor) already include your chassis; the multipliers here are
    /// for comparing chassis, for example to size up an enemy you've seen (RadarContact.Chassis).
    /// </summary>
    public sealed class Loadout
    {
        public ChassisType Chassis { get; }
        /// <summary>Display name, e.g. "Titan".</summary>
        public string Name { get; }

        /// <summary>The MainGun part is mounted. Firing an unmounted gun does nothing.</summary>
        public bool HasMainGun { get; }
        /// <summary>The MachineGun part is mounted.</summary>
        public bool HasMachineGun { get; }
        /// <summary>The SecondMainGun part is mounted (fired with IControls.FireSecondMainGun).</summary>
        public bool HasSecondMainGun { get; }

        /// <summary>Top speed compared with Standard. 1.4 = 40% faster.</summary>
        public float SpeedMultiplier { get; }
        /// <summary>Acceleration compared with Standard.</summary>
        public float AccelerationMultiplier { get; }
        /// <summary>Hull turn rate compared with Standard.</summary>
        public float TurnMultiplier { get; }
        /// <summary>Armor on every part compared with Standard. Health is the same for every chassis.</summary>
        public float ArmorMultiplier { get; }
        /// <summary>Radar range compared with Standard.</summary>
        public float RadarRangeMultiplier { get; }
        /// <summary>Energy per main-gun shot (either main gun) compared with Standard.</summary>
        public float MainGunEnergyMultiplier { get; }
        /// <summary>Energy per machine-gun shot compared with Standard.</summary>
        public float MachineGunEnergyMultiplier { get; }
        /// <summary>Armor each machine-gun hit wears off compared with Standard. 4 = strips armor four times as fast.</summary>
        public float MachineGunArmorWearMultiplier { get; }

        public Loadout(ChassisType chassis, string name, bool hasMainGun, bool hasMachineGun, bool hasSecondMainGun,
            float speedMultiplier, float accelerationMultiplier, float turnMultiplier, float armorMultiplier, float radarRangeMultiplier,
            float mainGunEnergyMultiplier, float machineGunEnergyMultiplier, float machineGunArmorWearMultiplier)
        {
            Chassis = chassis; Name = name;
            HasMainGun = hasMainGun; HasMachineGun = hasMachineGun; HasSecondMainGun = hasSecondMainGun;
            SpeedMultiplier = speedMultiplier; AccelerationMultiplier = accelerationMultiplier; TurnMultiplier = turnMultiplier; ArmorMultiplier = armorMultiplier;
            RadarRangeMultiplier = radarRangeMultiplier;
            MainGunEnergyMultiplier = mainGunEnergyMultiplier; MachineGunEnergyMultiplier = machineGunEnergyMultiplier;
            MachineGunArmorWearMultiplier = machineGunArmorWearMultiplier;
        }

        /// <summary>True if this chassis has the part. Hulls, treads and radar are always mounted.</summary>
        public bool Mounts(PartId part)
        {
            switch (part)
            {
                case PartId.MainGun: return HasMainGun;
                case PartId.MachineGun: return HasMachineGun;
                case PartId.SecondMainGun: return HasSecondMainGun;
                default: return true;
            }
        }

        /// <summary>Number of main guns mounted: 0, 1 or 2.</summary>
        public int MainGunCount => (HasMainGun ? 1 : 0) + (HasSecondMainGun ? 1 : 0);
    }

    /// <summary>
    /// Implement this on your bot to say which chassis it is built on. Bots that don't implement it get Standard.
    /// The game reads it once, before OnStart; a coached bot keeps the chassis it was built on.
    /// </summary>
    public interface IChassisChoice
    {
        ChassisType Chassis { get; }
    }
}
