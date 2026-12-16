namespace Coachbots.Api
{
    /// <summary>
    /// The part slots of a robot. Each has its own health and armor. Not every chassis mounts every
    /// slot: see Loadout. An unmounted slot has MaxHealth 0 (PartStatus.Mounted is false) and also
    /// counts as Destroyed, so it can't fire, be hit or be repaired.
    /// </summary>
    public enum PartId
    {
        /// <summary>Left side track. Damaged: slower, turns worse, pulls left. Destroyed: half speed, pulls left.</summary>
        TreadLeft = 0,
        /// <summary>Right side track. Damaged: slower, turns worse, pulls right. Destroyed: half speed, pulls right.</summary>
        TreadRight = 1,
        /// <summary>Front half of the body. Destroyed: main gun disabled. Both hulls destroyed: robot is out.</summary>
        FrontHull = 2,
        /// <summary>Back half of the body. Destroyed: big loss of speed and turning. Both hulls destroyed: robot is out.</summary>
        RearHull = 3,
        /// <summary>Heavy turret gun. Damaged: less accurate, fires slower. Destroyed: can't fire.</summary>
        MainGun = 4,
        /// <summary>Fast turret gun. Damaged: less accurate, fires slower. Destroyed: can't fire. Not on Titan.</summary>
        MachineGun = 5,
        /// <summary>Scanner. Damaged: shorter range. Destroyed: blind (hits still report their direction).</summary>
        Radar = 6,
        /// <summary>
        /// Titan only: a second heavy gun on the same turret, with its own trigger and reload.
        /// Works like MainGun (also disabled when the front hull is destroyed). Unmounted on every other chassis.
        /// </summary>
        SecondMainGun = 7,
    }

    /// <summary>
    /// Robot body types. Each chassis has its own Loadout: which guns it mounts and how fast, tough and
    /// far-seeing it is. Read the numbers from BotInfo.Loadout (yours) and BotInfo.LoadoutOf (anyone's).
    /// </summary>
    public enum ChassisType
    {
        /// <summary>Main gun and machine gun, normal speed, armor and radar.</summary>
        Standard = 0,
        /// <summary>Machine gun only, no main gun. Much faster and quicker to turn, much thinner armor.</summary>
        Dart = 1,
        /// <summary>Two main guns (MainGun and SecondMainGun), no machine gun. Main-gun shots cost more energy.</summary>
        Titan = 2,
        /// <summary>Main gun and machine gun. Much longer radar range, slightly thinner armor.</summary>
        Sniper = 3,
    }

    public enum WeaponType
    {
        MainGun = 0,
        MachineGun = 1,
        /// <summary>A collision with another robot. Damages only parts with no armor left, and never wears armor.</summary>
        Ram = 2,
        /// <summary>A hostile drone's gun.</summary>
        DroneGun = 3,
    }

    /// <summary>The state of one part, as the robot sees it.</summary>
    public readonly struct PartStatus
    {
        public readonly PartId Id;
        public readonly float Health;
        public readonly float MaxHealth;
        public readonly float Armor;
        public readonly float MaxArmor;

        public PartStatus(PartId id, float health, float maxHealth, float armor, float maxArmor)
        {
            Id = id; Health = health; MaxHealth = maxHealth; Armor = armor; MaxArmor = maxArmor;
        }

        /// <summary>True when the part is destroyed, or not mounted on this chassis at all.</summary>
        public bool Destroyed => Health <= 0f;
        /// <summary>False when this chassis doesn't have the part (see Loadout).</summary>
        public bool Mounted => MaxHealth > 0f;
        /// <summary>Health as a fraction, 0 to 1.</summary>
        public float Fraction => MaxHealth > 0f ? Health / MaxHealth : 0f;
        public bool Damaged => !Destroyed && Health < MaxHealth;
    }

    /// <summary>A hostile drone seen by radar this tick. Drones fly over cover, chase slowly and shoot any robot in range.</summary>
    public readonly struct DroneContact
    {
        public readonly int Id;
        public readonly Vec2 Position;
        public readonly Vec2 Velocity;
        public readonly float Distance;
        /// <summary>Absolute angle from you to the drone.</summary>
        public readonly float Bearing;
        /// <summary>Health left, 0..1.</summary>
        public readonly float Health;

        public DroneContact(int id, Vec2 position, Vec2 velocity, float distance, float bearing, float health)
        {
            Id = id; Position = position; Velocity = velocity; Distance = distance; Bearing = bearing; Health = health;
        }
    }

    /// <summary>An enemy robot seen by radar this tick (or, in ISensors.Allies, a teammate).</summary>
    public readonly struct RadarContact
    {
        public readonly int RobotIndex;
        public readonly Vec2 Position;
        public readonly Vec2 Velocity;
        /// <summary>The enemy's body heading.</summary>
        public readonly float Heading;
        /// <summary>The enemy's turret heading.</summary>
        public readonly float TurretHeading;
        public readonly float Distance;
        /// <summary>Absolute angle from you to the enemy.</summary>
        public readonly float Bearing;
        /// <summary>The enemy's chassis. Look up its guns and stats with BotInfo.LoadoutOf(Chassis).</summary>
        public readonly ChassisType Chassis;

        public RadarContact(int robotIndex, Vec2 position, Vec2 velocity, float heading, float turretHeading, float distance, float bearing,
            ChassisType chassis = ChassisType.Standard)
        {
            RobotIndex = robotIndex; Position = position; Velocity = velocity; Heading = heading;
            TurretHeading = turretHeading; Distance = distance; Bearing = bearing; Chassis = chassis;
        }
    }

    /// <summary>A hit your robot took this tick.</summary>
    public readonly struct HitReport
    {
        public readonly PartId Part;
        public readonly WeaponType Weapon;
        /// <summary>Health the part lost. 0 if the armor stopped it.</summary>
        public readonly float Damage;
        public readonly bool Ricochet;
        /// <summary>Absolute angle pointing back toward where the shot came from.</summary>
        public readonly float FromDirection;

        public HitReport(PartId part, WeaponType weapon, float damage, bool ricochet, float fromDirection)
        {
            Part = part; Weapon = weapon; Damage = damage; Ricochet = ricochet; FromDirection = fromDirection;
        }
    }

    /// <summary>An energy pickup on the field.</summary>
    public readonly struct PickupInfo
    {
        public readonly Vec2 Position;
        public readonly float Energy;

        public PickupInfo(Vec2 position, float energy) { Position = position; Energy = energy; }
    }

    /// <summary>An axis-aligned rectangle, used for cover blocks.</summary>
    public readonly struct ArenaRect
    {
        public readonly float MinX, MinY, MaxX, MaxY;

        public ArenaRect(float minX, float minY, float maxX, float maxY)
        {
            MinX = minX; MinY = minY; MaxX = maxX; MaxY = maxY;
        }

        public Vec2 Center => new Vec2((MinX + MaxX) * 0.5f, (MinY + MaxY) * 0.5f);
        public bool Contains(Vec2 p) => p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;
    }
}
