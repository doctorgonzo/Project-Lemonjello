namespace Coachbots.Api
{
    /// <summary>The seven parts of a robot. Each has its own health and armor.</summary>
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
        /// <summary>Fast turret gun. Damaged: less accurate, fires slower. Destroyed: can't fire.</summary>
        MachineGun = 5,
        /// <summary>Scanner. Damaged: shorter range. Destroyed: blind (hits still report their direction).</summary>
        Radar = 6,
    }

    public enum WeaponType
    {
        MainGun = 0,
        MachineGun = 1,
        /// <summary>A collision with another robot. Damages only parts with no armor left, and never wears armor.</summary>
        Ram = 2,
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

        public bool Destroyed => Health <= 0f;
        /// <summary>Health as a fraction, 0 to 1.</summary>
        public float Fraction => MaxHealth > 0f ? Health / MaxHealth : 0f;
        public bool Damaged => !Destroyed && Health < MaxHealth;
    }

    /// <summary>An enemy robot seen by radar this tick.</summary>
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

        public RadarContact(int robotIndex, Vec2 position, Vec2 velocity, float heading, float turretHeading, float distance, float bearing)
        {
            RobotIndex = robotIndex; Position = position; Velocity = velocity; Heading = heading;
            TurretHeading = turretHeading; Distance = distance; Bearing = bearing;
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
