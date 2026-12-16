using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// A hostile drone (designer 2026-12-16): flies over cover, drifts slowly toward the nearest robot and
    /// shoots any robot within range with a light gun. Never shoots other drones. Shot down, it drops an
    /// energy pickup and a new drone appears somewhere else after ArenaConfig.DroneRespawnSeconds.
    /// A called drone (a coach's CALL DRONE, once per round) belongs to a robot (Owner, Team): for 15 s it attacks that
    /// team's enemies, robots and drones (hostile ones and enemy called ones), and its shots never hurt its own team.
    /// It drops nothing and doesn't come back when shot down or when its time runs out.
    /// </summary>
    public sealed class Drone
    {
        public int Id { get; internal set; }
        public Vec2 Position { get; internal set; }
        public Vec2 Velocity { get; internal set; }
        /// <summary>Where its gun points, in degrees.</summary>
        public float GunHeading { get; internal set; }
        public float Health { get; internal set; }
        public float MaxHealth { get; internal set; }
        public bool Alive => Health > 0f;
        public float Fraction => MaxHealth > 0f ? Health / MaxHealth : 0f;
        /// <summary>Robot index it is shooting at, or -1.</summary>
        public int Target { get; internal set; } = -1;
        internal float Cooldown;
        /// <summary>Tick at which a destroyed drone is replaced.</summary>
        internal int RespawnTick;
        /// <summary>The robot whose coach called it, or -1 for a hostile drone.</summary>
        public int Owner { get; internal set; } = -1;
        /// <summary>Its owner's team, or -1 for a hostile drone.</summary>
        public int Team { get; internal set; } = -1;
        /// <summary>True for a called (friendly to its team) drone.</summary>
        public bool Called => Owner >= 0;
        /// <summary>Tick at which a called drone leaves (0 for hostile drones).</summary>
        public int ExpireTick { get; internal set; }
    }
}
