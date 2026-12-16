using Coachbots.Api;

namespace Coachbots.Sim
{
    public enum SimEventType
    {
        Fired,
        Hit,
        Ricochet,
        PartDestroyed,
        PartCritical,
        RobotOut,
        PickupSpawned,
        PickupCollected,
        RepairStarted,
        RepairFinished,
        Bump,
        BotError,
        /// <summary>A robot became a sitting duck (sat still too long up close). Value = damage multiplier.</summary>
        SittingDuck,
        BotLog,
        MatchEnded,
        /// <summary>The coach gave the robot live orders. Text = the orders' summary, Text2 = the coach's words.</summary>
        OrdersGiven,
        /// <summary>A drone appeared. Value = drone id.</summary>
        DroneSpawned,
        /// <summary>A drone fired. Value = drone id, Value2 = shot angle, OtherRobot = the robot it aimed at.</summary>
        DroneFired,
        /// <summary>A robot's shot hit a drone. Robot = the shooter, Value = damage, Value2 = drone id.</summary>
        DroneHit,
        /// <summary>A drone was shot down. Robot = the shooter, Value = drone id. It drops an energy pickup.</summary>
        DroneDestroyed,
        /// <summary>A shot hit a cover chunk. Robot = the shooter (-1 for a drone), Value = damage, Value2 = chunk index (Match.CoverChunks), Position = where it hit.</summary>
        CoverHit,
        /// <summary>A cover chunk was destroyed. Robot = the shooter (-1 for a drone), Value2 = chunk index, Position = the chunk's centre.</summary>
        CoverDestroyed,
        /// <summary>
        /// A robot's coach fired its one-shot ability. Value = (float)AbilityType. For EmergencyRepair, Part = the part
        /// restored and Value2 = the health it got back. Everyone sees this (the pick itself stays hidden until fired).
        /// </summary>
        AbilityUsed,
        /// <summary>A robot's ability effect ran out (Overdrive, Smoke), or an instant one (EmergencyRepair) finished. Value = (float)AbilityType.</summary>
        AbilityEnded,
        /// <summary>
        /// A coach dropped a mine behind its robot. Robot = the owner, Value = mine id, Position = the mine. Online only the
        /// owner's team gets this event (mines are hidden from enemies until revealed).
        /// </summary>
        MineDropped,
        /// <summary>A mine went off. Robot = the victim, Value2 = the mine's owner (OtherRobot too), Value = mine id, Part = the part hit, Position = the mine.</summary>
        MineTriggered,
        /// <summary>A coach called its robot's drone. Robot = the owner, Value = drone id, Position = where it appeared. (No DroneSpawned for called drones.)</summary>
        DroneCalled,
        /// <summary>The zone appeared. Position = its centre, Value = its radius.</summary>
        ZoneAppeared,
        /// <summary>The zone jumped to a new spot. Position = the new centre, Value = its radius.</summary>
        ZoneMoved,
        /// <summary>A coach switched its robot's energy routing. Robot = the robot, Value = (float)EnergyMode. Online only the robot's team gets this event.</summary>
        EnergyModeChanged,
        /// <summary>A called drone's 15 seconds ran out and it left. Robot = its owner, Value = drone id.</summary>
        DroneExpired,
    }

    /// <summary>Something that happened during a match. The viewer and match summaries are built from these.</summary>
    public sealed class SimEvent
    {
        public int Tick;
        public SimEventType Type;
        /// <summary>The robot it happened to (the one hit, the one firing, ...), or -1.</summary>
        public int Robot = -1;
        /// <summary>The other robot involved (the shooter, for hits), or -1.</summary>
        public int OtherRobot = -1;
        public PartId Part;
        public WeaponType Weapon;
        /// <summary>Damage, energy, or another amount, depending on Type.</summary>
        public float Value;
        /// <summary>A second amount: for hits, the effective armor.</summary>
        public float Value2;
        public Vec2 Position;
        public string Text;
        /// <summary>Extra text: for OrdersGiven, the coach's own words.</summary>
        public string Text2;

        public override string ToString()
        {
            string t = $"{Tick / 60f,6:0.00}s";
            switch (Type)
            {
                case SimEventType.Fired: return $"{t} R{Robot} fired {Weapon}";
                case SimEventType.Hit: return $"{t} R{Robot} {Part} hit by R{OtherRobot} {Weapon}: -{Value:0.#} (eff. armor {Value2:0.#})";
                case SimEventType.Ricochet: return $"{t} R{Robot} {Part} ricochet from R{OtherRobot} {Weapon}";
                case SimEventType.PartDestroyed: return $"{t} R{Robot} {Part} DESTROYED";
                case SimEventType.PartCritical: return $"{t} R{Robot} {Part} critical";
                case SimEventType.RobotOut: return $"{t} R{Robot} OUT";
                case SimEventType.PickupSpawned: return $"{t} pickup spawned at {Position}";
                case SimEventType.PickupCollected: return $"{t} R{Robot} collected +{Value:0} energy";
                case SimEventType.RepairStarted: return $"{t} R{Robot} repairing {Part}";
                case SimEventType.RepairFinished: return $"{t} R{Robot} finished repairing {Part}";
                case SimEventType.Bump: return $"{t} R{Robot} bump";
                case SimEventType.SittingDuck: return $"{t} R{Robot} SITTING DUCK (x{Value:0.##} damage)";
                case SimEventType.BotError: return $"{t} R{Robot} bot error: {Text}";
                case SimEventType.BotLog: return $"{t} R{Robot} log: {Text}";
                case SimEventType.MatchEnded: return $"{t} match ended: {Text}";
                case SimEventType.OrdersGiven: return $"{t} R{Robot} coach orders: {Text}";
                case SimEventType.DroneSpawned: return $"{t} drone {Value:0} appeared at {Position}";
                case SimEventType.DroneFired: return $"{t} drone {Value:0} fired at R{OtherRobot}";
                case SimEventType.DroneHit: return $"{t} drone {Value2:0} hit by R{Robot} {Weapon}: -{Value:0.#}";
                case SimEventType.DroneDestroyed: return $"{t} drone {Value:0} shot down by R{Robot}";
                case SimEventType.CoverHit: return $"{t} cover chunk {Value2:0} hit by {(Robot >= 0 ? "R" + Robot : "a drone")} {Weapon}: -{Value:0.#}";
                case SimEventType.AbilityUsed: return $"{t} R{Robot} used {(AbilityType)(int)Value}{((AbilityType)(int)Value == AbilityType.EmergencyRepair ? $" on its {Part} (+{Value2:0})" : "")}";
                case SimEventType.AbilityEnded: return $"{t} R{Robot} {(AbilityType)(int)Value} ended";
                case SimEventType.MineDropped: return $"{t} R{Robot} dropped mine {Value:0} at {Position}";
                case SimEventType.MineTriggered: return $"{t} R{Robot} hit R{(int)Value2}'s mine {Value:0} ({Part})";
                case SimEventType.DroneCalled: return $"{t} R{Robot} called drone {Value:0}";
                case SimEventType.DroneExpired: return $"{t} R{Robot}'s drone {Value:0} left";
                case SimEventType.ZoneAppeared: return $"{t} zone appeared at {Position}";
                case SimEventType.ZoneMoved: return $"{t} zone moved to {Position}";
                case SimEventType.EnergyModeChanged: return $"{t} R{Robot} energy {(EnergyMode)(int)Value}";
                case SimEventType.CoverDestroyed: return $"{t} cover chunk {Value2:0} DESTROYED by {(Robot >= 0 ? "R" + Robot : "a drone")}";
                default: return $"{t} {Type}";
            }
        }
    }
}
