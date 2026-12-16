using System.Collections.Generic;

namespace Coachbots.Api
{
    /// <summary>
    /// A robot's brain. The game calls OnStart once, then OnTick every tick (60 per second).
    /// Read the world from sensors and set what you want to do on controls.
    /// </summary>
    public interface IBot
    {
        void OnStart(BotInfo info);
        void OnTick(ISensors sensors, IControls controls);
    }

    /// <summary>What your robot knows this tick. Read-only.</summary>
    public interface ISensors
    {
        int Tick { get; }
        /// <summary>Seconds since the round started.</summary>
        float Time { get; }

        Vec2 Position { get; }
        Vec2 Velocity { get; }
        /// <summary>Signed speed along the hull heading. Negative when reversing.</summary>
        float Speed { get; }
        /// <summary>Absolute hull heading in degrees.</summary>
        float Heading { get; }
        /// <summary>Absolute turret heading in degrees. All guns fire along it.</summary>
        float TurretHeading { get; }
        /// <summary>Absolute direction the radar cone points, in degrees.</summary>
        float RadarHeading { get; }
        /// <summary>
        /// Current radar range. Much longer while holding still, about a quarter of normal while moving.
        /// Boosted for the first few seconds of a match (see BotInfo.OpeningRadarSeconds).
        /// Shrinks as the radar is damaged; 0 when destroyed.
        /// </summary>
        float RadarRange { get; }

        float Energy { get; }

        /// <summary>Every part slot, indexed by (int)PartId. Slots your chassis doesn't mount have Mounted == false.</summary>
        IReadOnlyList<PartStatus> Parts { get; }
        PartStatus GetPart(PartId id);
        /// <summary>False once both treads are destroyed.</summary>
        bool CanMove { get; }

        /// <summary>True when the main gun can fire right now (mounted, ready, intact, front hull intact, enough energy, not repairing).</summary>
        bool MainGunReady { get; }
        /// <summary>Seconds until the main gun has reloaded.</summary>
        float MainGunCooldown { get; }
        bool MachineGunReady { get; }
        float MachineGunCooldown { get; }
        /// <summary>Titan only: true when the second main gun can fire right now. Always false on other chassis.</summary>
        bool SecondMainGunReady { get; }
        /// <summary>Seconds until the second main gun has reloaded.</summary>
        float SecondMainGunCooldown { get; }

        /// <summary>The part being repaired, or null. While repairing you can't fire and move at half speed.</summary>
        PartId? Repairing { get; }

        /// <summary>Enemy robots inside the radar cone this tick (with 3-4 robots there can be several). Never teammates.</summary>
        IReadOnlyList<RadarContact> Contacts { get; }
        /// <summary>Your living teammates, always known wherever they are (empty in a free-for-all). See BotInfo.Teammates.</summary>
        IReadOnlyList<RadarContact> Allies { get; }
        /// <summary>Hostile drones inside the radar cone this tick. Shooting one down leaves an energy pickup where it fell.</summary>
        IReadOnlyList<DroneContact> Drones { get; }
        /// <summary>Hits taken this tick, including rams.</summary>
        IReadOnlyList<HitReport> HitsTaken { get; }
        /// <summary>Energy pickups inside the radar cone this tick. Remember them yourself if you need to.</summary>
        IReadOnlyList<PickupInfo> Pickups { get; }
        /// <summary>True if the robot bumped a wall, cover or another robot this tick.</summary>
        bool Bumped { get; }

        /// <summary>
        /// Seconds you have sat nearly still (see BotInfo.SittingDuckStillSpeed) within BotInfo.SittingDuckRange
        /// of the enemy. Resets to 0 as soon as you move or get clear. Pushing against the enemy counts as still.
        /// </summary>
        float StillUpCloseSeconds { get; }
        /// <summary>
        /// True once StillUpCloseSeconds passes BotInfo.SittingDuckGraceSeconds: every hit you take does
        /// BotInfo.SittingDuckDamageMultiplier times its normal damage until you move. Don't park next to the enemy.
        /// </summary>
        bool SittingDuck { get; }

        /// <summary>
        /// The arena's navigation service: shortest routes around cover, and searches for cover, firing spots
        /// and flanking routes. Each call costs a fixed number of operations (BotInfo.NavPlanCost and friends).
        /// </summary>
        INavigation Nav { get; }

        /// <summary>
        /// The coach's live orders: stance, range, flank side, cover use, when to retreat, which enemy part to go
        /// after, pickups. Given during the match; fields at their "bot decides" value carry no order. Never null.
        /// Follow them when they're set: they're how the coach steers the robot without changing its code.
        /// </summary>
        CoachOrders Orders { get; }

        /// <summary>Your overall health, 0..1, as shown on the HUD (hulls count double). Time-ups are decided on this.</summary>
        float Integrity { get; }
    }

    /// <summary>
    /// What your robot does. Throttle, turns and Repair keep their values until you change them.
    /// The Fire triggers reset to false after every tick. Firing a gun your chassis doesn't mount does nothing.
    /// </summary>
    public interface IControls
    {
        /// <summary>-1 (full reverse) to 1 (full ahead).</summary>
        float Throttle { get; set; }
        /// <summary>-1 to 1. Positive turns counter-clockwise (left).</summary>
        float Turn { get; set; }
        /// <summary>-1 to 1. Turns the turret relative to the hull. Positive = counter-clockwise.</summary>
        float TurretTurn { get; set; }
        /// <summary>-1 to 1. Turns the radar relative to the hull. Starts at 1 (sweeping).</summary>
        float RadarTurn { get; set; }
        /// <summary>Fire the main gun this tick if it's ready.</summary>
        bool FireMainGun { get; set; }
        /// <summary>Fire the machine gun this tick if it's ready.</summary>
        bool FireMachineGun { get; set; }
        /// <summary>Titan only: fire the second main gun this tick if it's ready. It has its own reload and costs main-gun energy.</summary>
        bool FireSecondMainGun { get; set; }
        /// <summary>
        /// The part to repair, or null to stop. Only damaged (not destroyed) parts can be repaired. Costs energy.
        /// While repairing, the robot can't fire and moves at half speed.
        /// </summary>
        PartId? Repair { get; set; }
        /// <summary>Write a debug line to the match log (limited per tick).</summary>
        void Log(string message);
    }
}
