using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// The coach's instant order buttons (designer 2026-12-16). Each press sets one field of the robot's current orders and
    /// keeps the others; it is free (no AI call) and shares the order cooldown with typed orders (Match.PressButton).
    /// </summary>
    public enum OrderButton
    {
        Aggressive, Balanced, Timid,
        HugCover, FightInOpen, BlastCover,
        TargetRear, TargetLeftTread, TargetRightTread, TargetGun,
        ChasePickups, IgnorePickups,
        /// <summary>Pull back to cover and repair now: sets RetreatBelow a little above the robot's current integrity.</summary>
        RetreatNow,

        // Player decisions (designer 2026-12-16). Energy and repair buttons have their own cooldowns (8 s and 5 s); zone
        // buttons share the order cooldown; mines and the drone have none (3 mines and 1 drone per round).
        /// <summary>Energy routing: no system favoured (the default).</summary>
        EnergyEven, EnergyGuns, EnergyEngine, EnergyArmor,
        /// <summary>Repair priority (sets CoachOrders.RepairFirst).</summary>
        RepairTreads, RepairHull, RepairGuns, RepairBotDecides,
        /// <summary>Zone policy (sets CoachOrders.Zone).</summary>
        ZoneContest, ZoneIgnore,
        /// <summary>Drops a mine behind the robot (3 per round).</summary>
        DropMine,
        /// <summary>Calls a friendly drone for 15 s (once per round, 30 energy).</summary>
        CallDrone,
    }

    /// <summary>What a button changes, and so which cooldown it is under.</summary>
    public enum ButtonKind
    {
        /// <summary>A field of the orders; the shared order cooldown (OrderCooldownLeft).</summary>
        Orders,
        /// <summary>Energy routing; its own cooldown (EnergyCooldownLeft).</summary>
        Energy,
        /// <summary>Repair priority (an orders field); its own cooldown (RepairCooldownLeft).</summary>
        Repair,
        /// <summary>DROP MINE: no cooldown, limited count.</summary>
        Mine,
        /// <summary>CALL DRONE: once per round.</summary>
        Drone,
    }

    public static class OrderButtons
    {
        public const int Count = (int)OrderButton.CallDrone + 1;

        public static ButtonKind KindOf(OrderButton b)
        {
            if (b >= OrderButton.EnergyEven && b <= OrderButton.EnergyArmor) return ButtonKind.Energy;
            if (b >= OrderButton.RepairTreads && b <= OrderButton.RepairBotDecides) return ButtonKind.Repair;
            if (b == OrderButton.DropMine) return ButtonKind.Mine;
            if (b == OrderButton.CallDrone) return ButtonKind.Drone;
            return ButtonKind.Orders;
        }

        /// <summary>The energy routing an ENERGY button picks.</summary>
        public static EnergyMode EnergyOf(OrderButton b) =>
            b == OrderButton.EnergyGuns ? EnergyMode.Guns : b == OrderButton.EnergyEngine ? EnergyMode.Engine : b == OrderButton.EnergyArmor ? EnergyMode.Armor : EnergyMode.Even;

        /// <summary>The ENERGY button for a routing.</summary>
        public static OrderButton EnergyButton(EnergyMode m) =>
            m == EnergyMode.Guns ? OrderButton.EnergyGuns : m == EnergyMode.Engine ? OrderButton.EnergyEngine : m == EnergyMode.Armor ? OrderButton.EnergyArmor : OrderButton.EnergyEven;

        public static string EnergyLabel(EnergyMode m) => m == EnergyMode.Guns ? "GUNS" : m == EnergyMode.Engine ? "ENGINE" : m == EnergyMode.Armor ? "ARMOR" : "EVEN";

        /// <summary>How far above the robot's integrity RETREAT NOW puts the retreat line (as the order translator does for "fall back and repair now").</summary>
        public const float RetreatNowMargin = 0.15f;
        public const float RetreatNowMax = 0.95f;

        /// <summary>The button's label as the bar shows it, e.g. "LEFT TREAD".</summary>
        public static string Label(OrderButton b)
        {
            switch (b)
            {
                case OrderButton.Aggressive: return "AGGRESSIVE";
                case OrderButton.Balanced: return "BALANCED";
                case OrderButton.Timid: return "TIMID";
                case OrderButton.HugCover: return "HUG COVER";
                case OrderButton.FightInOpen: return "FIGHT IN OPEN";
                case OrderButton.BlastCover: return "BLAST COVER";
                case OrderButton.TargetRear: return "REAR";
                case OrderButton.TargetLeftTread: return "LEFT TREAD";
                case OrderButton.TargetRightTread: return "RIGHT TREAD";
                case OrderButton.TargetGun: return "GUN";
                case OrderButton.ChasePickups: return "CHASE PICKUPS";
                case OrderButton.IgnorePickups: return "IGNORE PICKUPS";
                case OrderButton.RetreatNow: return "RETREAT NOW";
                case OrderButton.EnergyEven: return "EVEN";
                case OrderButton.EnergyGuns: return "GUNS";
                case OrderButton.EnergyEngine: return "ENGINE";
                case OrderButton.EnergyArmor: return "ARMOR";
                case OrderButton.RepairTreads: return "FIX TREADS";
                case OrderButton.RepairHull: return "FIX HULL";
                case OrderButton.RepairGuns: return "FIX GUNS";
                case OrderButton.RepairBotDecides: return "FIX: BOT DECIDES";
                case OrderButton.ZoneContest: return "CONTEST ZONE";
                case OrderButton.ZoneIgnore: return "IGNORE ZONE";
                case OrderButton.DropMine: return "DROP MINE";
                case OrderButton.CallDrone: return "CALL DRONE";
                default: return b.ToString().ToUpperInvariant();
            }
        }

        public static bool IsValid(OrderButton b) => (int)b >= 0 && (int)b < Count;

        /// <summary>
        /// The orders after a press: <paramref name="current"/> with the button's one field changed. RETREAT NOW sets
        /// RetreatBelow to the robot's integrity plus <see cref="RetreatNowMargin"/> (at most <see cref="RetreatNowMax"/>),
        /// so the robot falls back and repairs at once and keeps that line afterwards. The note is cleared (a press has no words).
        /// </summary>
        public static CoachOrders Apply(CoachOrders current, OrderButton b, float integrity)
        {
            CoachOrders o = current ?? CoachOrders.None;
            Stance stance = o.Stance;
            CoverUse cover = o.Cover;
            PartId? target = o.TargetPart;
            PickupPolicy pickups = o.Pickups;
            float retreat = o.RetreatBelow;
            RepairPriority repair = o.RepairFirst;
            ZonePolicy zone = o.Zone;
            switch (b)
            {
                case OrderButton.Aggressive: stance = Stance.Aggressive; break;
                case OrderButton.Balanced: stance = Stance.Balanced; break;
                case OrderButton.Timid: stance = Stance.Cautious; break;
                case OrderButton.HugCover: cover = CoverUse.HugCover; break;
                case OrderButton.FightInOpen: cover = CoverUse.FightInOpen; break;
                case OrderButton.BlastCover: cover = CoverUse.BlastCover; break;
                case OrderButton.TargetRear: target = PartId.RearHull; break;
                case OrderButton.TargetLeftTread: target = PartId.TreadLeft; break;
                case OrderButton.TargetRightTread: target = PartId.TreadRight; break;
                case OrderButton.TargetGun: target = PartId.MainGun; break;
                case OrderButton.ChasePickups: pickups = PickupPolicy.Chase; break;
                case OrderButton.IgnorePickups: pickups = PickupPolicy.Ignore; break;
                case OrderButton.RetreatNow: retreat = System.MathF.Min(RetreatNowMax, integrity + RetreatNowMargin); break;
                case OrderButton.RepairTreads: repair = RepairPriority.Treads; break;
                case OrderButton.RepairHull: repair = RepairPriority.Hull; break;
                case OrderButton.RepairGuns: repair = RepairPriority.Guns; break;
                case OrderButton.RepairBotDecides: repair = RepairPriority.BotDecides; break;
                case OrderButton.ZoneContest: zone = ZonePolicy.Contest; break;
                case OrderButton.ZoneIgnore: zone = ZonePolicy.Ignore; break;
            }
            return new CoachOrders(stance, o.PreferredRange, o.Flank, cover, retreat, target, pickups, "", repairFirst: repair, zone: zone);
        }

        /// <summary>
        /// True if the orders already carry what this button sets (for highlighting the active choice on the bar).
        /// RETREAT NOW counts as active while a retreat line is set.
        /// </summary>
        public static bool IsActive(CoachOrders o, OrderButton b)
        {
            if (o == null) return false;
            switch (b)
            {
                case OrderButton.Aggressive: return o.Stance == Stance.Aggressive;
                case OrderButton.Balanced: return o.Stance == Stance.Balanced;
                case OrderButton.Timid: return o.Stance == Stance.Cautious;
                case OrderButton.HugCover: return o.Cover == CoverUse.HugCover;
                case OrderButton.FightInOpen: return o.Cover == CoverUse.FightInOpen;
                case OrderButton.BlastCover: return o.Cover == CoverUse.BlastCover;
                case OrderButton.TargetRear: return o.TargetPart == PartId.RearHull;
                case OrderButton.TargetLeftTread: return o.TargetPart == PartId.TreadLeft;
                case OrderButton.TargetRightTread: return o.TargetPart == PartId.TreadRight;
                case OrderButton.TargetGun: return o.TargetPart == PartId.MainGun;
                case OrderButton.ChasePickups: return o.Pickups == PickupPolicy.Chase;
                case OrderButton.IgnorePickups: return o.Pickups == PickupPolicy.Ignore;
                case OrderButton.RetreatNow: return o.RetreatBelow > 0f;
                case OrderButton.RepairTreads: return o.RepairFirst == RepairPriority.Treads;
                case OrderButton.RepairHull: return o.RepairFirst == RepairPriority.Hull;
                case OrderButton.RepairGuns: return o.RepairFirst == RepairPriority.Guns;
                case OrderButton.RepairBotDecides: return o.RepairFirst == RepairPriority.BotDecides;
                case OrderButton.ZoneContest: return o.Zone == ZonePolicy.Contest;
                case OrderButton.ZoneIgnore: return o.Zone == ZonePolicy.Ignore;
                default: return false;
            }
        }

        /// <summary>
        /// As IsActive, for any button of a robot: an ENERGY button lights for the routing in force, CALL DRONE once the
        /// drone was called, DROP MINE never; the rest read the robot's orders. Works on a client's mirror (own robot).
        /// </summary>
        public static bool IsActive(Robot r, OrderButton b)
        {
            if (r == null) return false;
            switch (KindOf(b))
            {
                case ButtonKind.Energy: return r.EnergyMode == EnergyOf(b);
                case ButtonKind.Mine: return false;
                case ButtonKind.Drone: return r.DroneCalled;
                default: return IsActive(r.Orders, b);
            }
        }

        public static string AbilityLabel(AbilityType a) =>
            a == AbilityType.Overdrive ? "OVERDRIVE" : a == AbilityType.EmergencyRepair ? "EMERGENCY REPAIR" : a == AbilityType.Smoke ? "SMOKE" : "NONE";

        public static bool IsValid(AbilityType a) => a >= AbilityType.None && a <= AbilityType.Smoke;
    }
}
