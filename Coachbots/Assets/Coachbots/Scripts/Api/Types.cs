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
        /// <summary>A drone's gun: a hostile drone's, or an enemy coach's called drone (see DroneContact.Friendly).</summary>
        DroneGun = 3,
        /// <summary>
        /// An enemy mine you drove over (see ISensors.Mines): heavy damage to the tread on the mine's side, armor
        /// ignored, and 3 seconds at half speed. FromDirection points at where the mine was.
        /// </summary>
        Mine = 4,
    }

    /// <summary>
    /// Where the coach routes the robot's power (ISensors.EnergyMode). Only the coach switches it, never bot code,
    /// and at most once every 8 seconds. The favoured system gets +30%, the other two -15%:
    /// Guns: every gun reloads 30% faster; you drive 15% slower and take 15% more damage.
    /// Engine: 30% more top speed and acceleration; guns reload 15% slower and you take 15% more damage.
    /// Armor: you take 25% less damage; you drive 15% slower and guns reload 15% slower.
    /// Even: no change (the default). Stacks with Overdrive (the multipliers multiply).
    /// </summary>
    public enum EnergyMode
    {
        Even = 0,
        Guns = 1,
        Engine = 2,
        Armor = 3,
    }

    /// <summary>
    /// A mine your robot knows about (ISensors.Mines). Coaches drop mines behind their robot (3 per round). A mine arms
    /// 1 second after it is dropped; an armed mine goes off when an enemy robot's body drives over it (its centre
    /// within about 36 units): heavy damage to one tread and 3 seconds at half speed. Drones and shots don't set mines
    /// off. Your own and your teammates' mines never hurt you. Enemy mines are hidden until your robot or a teammate
    /// comes within 120 units of one; from then on you know where it is until it goes off.
    /// </summary>
    public readonly struct MineInfo
    {
        public readonly Vec2 Position;
        /// <summary>True for a mine of yours or a teammate's (harmless to you); false for an enemy mine (avoid it).</summary>
        public readonly bool Own;
        /// <summary>True once armed (1 second after it was dropped). An unarmed mine can be driven over safely.</summary>
        public readonly bool Armed;
        /// <summary>Index of the robot whose coach dropped it.</summary>
        public readonly int Owner;

        public MineInfo(Vec2 position, bool own, bool armed, int owner) { Position = position; Own = own; Armed = armed; Owner = owner; }
    }

    /// <summary>
    /// The zone (ISensors.Zone). It appears 30% of the way into the match at a random open spot, and jumps to a new
    /// random open spot every 5 seconds. A robot standing in it (its centre inside Radius) with no living enemy robot
    /// inside gains energy and slowly repairs its most damaged part, and its team's hold time grows. If enemies are
    /// inside too, it is contested and nobody gains. A team that holds the zone for HoldToWin seconds in total (added
    /// up over every spot; progress is never lost) wins the round outright.
    /// </summary>
    public readonly struct ZoneInfo
    {
        /// <summary>False before the zone has appeared (see AppearsAt); the other position fields are then meaningless.</summary>
        public readonly bool Active;
        public readonly Vec2 Center;
        public readonly float Radius;
        /// <summary>Seconds until it jumps to a new spot.</summary>
        public readonly float SecondsToMove;
        /// <summary>Match time (seconds) when the zone appears.</summary>
        public readonly float AppearsAt;
        /// <summary>Seconds your team has held the zone so far.</summary>
        public readonly float OwnHold;
        /// <summary>The most any enemy team has held it so far. When this nears HoldToWin, contest the zone or lose.</summary>
        public readonly float EnemyHold;
        /// <summary>Hold time that wins the round (15 seconds).</summary>
        public readonly float HoldToWin;
        /// <summary>True while your team holds it alone right now.</summary>
        public readonly bool HeldByYou;
        /// <summary>True while robots of two or more teams stand in it (nobody gains).</summary>
        public readonly bool Contested;

        public ZoneInfo(bool active, Vec2 center, float radius, float secondsToMove, float appearsAt, float ownHold, float enemyHold, float holdToWin, bool heldByYou, bool contested)
        {
            Active = active; Center = center; Radius = radius; SecondsToMove = secondsToMove; AppearsAt = appearsAt;
            OwnHold = ownHold; EnemyHold = enemyHold; HoldToWin = holdToWin; HeldByYou = heldByYou; Contested = contested;
        }
    }

    /// <summary>
    /// The one-shot ability the coach picked for this robot before the match (ISensors.Ability). It can be used once
    /// per match (per round of a series), and only the coach fires it, never bot code. ISensors.AbilityActiveLeft says
    /// when one is running, so the code can make the most of it.
    /// </summary>
    public enum AbilityType
    {
        /// <summary>No ability picked.</summary>
        None,
        /// <summary>5 seconds of +60% top speed and acceleration and +60% fire rate on every gun.</summary>
        Overdrive,
        /// <summary>Instantly restores the most damaged part (lowest health fraction, a destroyed one included) to full health and armor.</summary>
        EmergencyRepair,
        /// <summary>
        /// 6 seconds hidden in smoke: enemy robots get no radar contact of you and drones don't see you, so they can only
        /// fire at where you were. Shots already in flight still hit, and teammates still know where you are.
        /// </summary>
        Smoke,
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

    /// <summary>
    /// A drone seen this tick. Hostile drones fly over cover, chase slowly and shoot any robot in range. A coach can
    /// also call a drone for 15 seconds (once per round): it attacks the enemies of the robot that called it (robots and
    /// drones) and never hurts that robot's team. Your own team's called drones are always listed (Friendly = true,
    /// don't shoot them: your shots pass through them anyway); enemy called drones and hostile drones only when on radar.
    /// </summary>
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
        /// <summary>True for a drone called by your own team's coach: it fights for you. Don't shoot it.</summary>
        public readonly bool Friendly;
        /// <summary>Index of the robot whose coach called it, or -1 for a hostile drone.</summary>
        public readonly int Owner;

        public DroneContact(int id, Vec2 position, Vec2 velocity, float distance, float bearing, float health, bool friendly = false, int owner = -1)
        {
            Id = id; Position = position; Velocity = velocity; Distance = distance; Bearing = bearing; Health = health; Friendly = friendly; Owner = owner;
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

    /// <summary>An axis-aligned rectangle, used for cover (one rectangle per standing cover chunk).</summary>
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
