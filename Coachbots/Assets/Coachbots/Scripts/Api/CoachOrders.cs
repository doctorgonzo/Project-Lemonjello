namespace Coachbots.Api
{
    /// <summary>How hard to press the fight.</summary>
    public enum Stance
    {
        /// <summary>No order: play your own game plan.</summary>
        BotDecides,
        /// <summary>Close in, trade shots, take risks to finish the enemy.</summary>
        Aggressive,
        /// <summary>Even-handed: fight at your normal range, don't over-commit.</summary>
        Balanced,
        /// <summary>Keep your distance, protect your health, only take good shots.</summary>
        Cautious,
    }

    /// <summary>Which way to circle the enemy. Left means keep the enemy on your right as you circle (counter-clockwise).</summary>
    public enum FlankSide { BotDecides, Left, Right }

    /// <summary>How to use cover.</summary>
    public enum CoverUse
    {
        BotDecides,
        /// <summary>Stay close to cover; duck behind it while reloading or when hurt.</summary>
        HugCover,
        /// <summary>Ignore cover and fight in the open.</summary>
        FightInOpen,
        /// <summary>
        /// Shoot away the cover the enemy hides behind, right away: whenever the enemy is on radar but cover blocks
        /// the shot, turn the guns on the cover chunk in the way (see BotInfo.CoverChunkHealth) instead of waiting.
        /// </summary>
        BlastCover,
    }

    /// <summary>Whether to go after energy pickups.</summary>
    public enum PickupPolicy
    {
        BotDecides,
        /// <summary>Grab pickups whenever it's reasonably safe, even with energy to spare.</summary>
        Chase,
        /// <summary>Leave pickups alone and keep fighting.</summary>
        Ignore,
    }

    /// <summary>Which parts to repair first when you repair (the coach's REPAIR buttons).</summary>
    public enum RepairPriority
    {
        /// <summary>No order: repair in your own order.</summary>
        BotDecides,
        /// <summary>TreadLeft and TreadRight first.</summary>
        Treads,
        /// <summary>FrontHull and RearHull first.</summary>
        Hull,
        /// <summary>MainGun, SecondMainGun and MachineGun first.</summary>
        Guns,
    }

    /// <summary>What to do about the zone (ISensors.Zone; holding it for 15 seconds in total wins the round).</summary>
    public enum ZonePolicy
    {
        /// <summary>No order: your own call (for example contest it while the fight is going well, or when the enemy's hold time gets dangerous).</summary>
        BotDecides,
        /// <summary>Go to the zone and fight there: stand in it (keep moving inside it) and drive enemies out.</summary>
        Contest,
        /// <summary>Leave the zone alone and play the fight.</summary>
        Ignore,
    }

    /// <summary>
    /// The coach's live orders, given during the match (ISensors.Orders). They change how the robot should
    /// play without changing its code. Every field has a "no order" value (BotDecides, 0 or null): then the
    /// robot plays its own plan for that aspect. Orders stay in force until the coach gives new ones.
    /// </summary>
    public sealed class CoachOrders
    {
        /// <summary>No orders: every field at its "bot decides" value.</summary>
        public static CoachOrders None => new CoachOrders();

        public Stance Stance { get; }
        /// <summary>Preferred fighting distance to the enemy in units (center to center). 0 = bot decides.</summary>
        public float PreferredRange { get; }
        public FlankSide Flank { get; }
        public CoverUse Cover { get; }
        /// <summary>Pull back to cover and repair when your integrity (0..1, as on the HUD) drops below this. 0 = bot decides.</summary>
        public float RetreatBelow { get; }
        /// <summary>The enemy part to go after (for example RearHull: get behind it; TreadLeft/TreadRight: hit its side). Null = bot decides.</summary>
        public PartId? TargetPart { get; }
        public PickupPolicy Pickups { get; }
        /// <summary>
        /// Which part group to repair first when you repair: when one of its parts needs repair, repair it before any
        /// other part (and switch to it from a repair of another group). BotDecides = your own order.
        /// </summary>
        public RepairPriority RepairFirst { get; }
        /// <summary>Contest the zone, ignore it, or your own call (ISensors.Zone).</summary>
        public ZonePolicy Zone { get; }
        /// <summary>The coach's words, as given (for logging or extra hints). Empty if none.</summary>
        public string Note { get; }
        /// <summary>Counts up each time the coach gives orders (0 = never). Compare with a saved value to notice new orders.</summary>
        public int Version { get; }
        /// <summary>Match time (seconds) when these orders were given.</summary>
        public float IssuedAt { get; }

        public CoachOrders(Stance stance = Stance.BotDecides, float preferredRange = 0f, FlankSide flank = FlankSide.BotDecides,
            CoverUse cover = CoverUse.BotDecides, float retreatBelow = 0f, PartId? targetPart = null,
            PickupPolicy pickups = PickupPolicy.BotDecides, string note = "", int version = 0, float issuedAt = 0f,
            RepairPriority repairFirst = RepairPriority.BotDecides, ZonePolicy zone = ZonePolicy.BotDecides)
        {
            RepairFirst = repairFirst;
            Zone = zone;
            Stance = stance;
            PreferredRange = preferredRange < 0f || float.IsNaN(preferredRange) ? 0f : preferredRange;
            Flank = flank;
            Cover = cover;
            RetreatBelow = float.IsNaN(retreatBelow) ? 0f : ArenaMath.Clamp01(retreatBelow);
            TargetPart = targetPart;
            Pickups = pickups;
            Note = note ?? "";
            Version = version;
            IssuedAt = issuedAt;
        }

        /// <summary>The same orders, stamped with a version and time (the game does this when they're given).</summary>
        public CoachOrders Stamped(int version, float time) =>
            new CoachOrders(Stance, PreferredRange, Flank, Cover, RetreatBelow, TargetPart, Pickups, Note, version, time, RepairFirst, Zone);

        /// <summary>True if no field carries an order.</summary>
        public bool IsEmpty => Stance == Stance.BotDecides && PreferredRange == 0f && Flank == FlankSide.BotDecides
            && Cover == CoverUse.BotDecides && RetreatBelow == 0f && TargetPart == null && Pickups == PickupPolicy.BotDecides
            && RepairFirst == RepairPriority.BotDecides && Zone == ZonePolicy.BotDecides;

        /// <summary>Short summary, e.g. "AGGRESSIVE · RANGE 250 · FLANK LEFT". "NO ORDERS" if empty.</summary>
        public override string ToString()
        {
            var parts = new System.Collections.Generic.List<string>();
            if (Stance != Stance.BotDecides) parts.Add(Stance.ToString().ToUpperInvariant());
            if (PreferredRange > 0f) parts.Add("RANGE " + PreferredRange.ToString("0"));
            if (Flank != FlankSide.BotDecides) parts.Add("FLANK " + Flank.ToString().ToUpperInvariant());
            if (Cover == CoverUse.HugCover) parts.Add("HUG COVER");
            if (Cover == CoverUse.FightInOpen) parts.Add("FIGHT IN OPEN");
            if (Cover == CoverUse.BlastCover) parts.Add("BLAST COVER");
            if (RetreatBelow > 0f) parts.Add("RETREAT <" + (RetreatBelow * 100f).ToString("0") + "%");
            if (TargetPart != null) parts.Add("TARGET " + PartName(TargetPart.Value));
            if (Pickups == PickupPolicy.Chase) parts.Add("CHASE PICKUPS");
            if (Pickups == PickupPolicy.Ignore) parts.Add("IGNORE PICKUPS");
            if (RepairFirst != RepairPriority.BotDecides) parts.Add("REPAIR " + RepairFirst.ToString().ToUpperInvariant() + " FIRST");
            if (Zone == ZonePolicy.Contest) parts.Add("CONTEST ZONE");
            if (Zone == ZonePolicy.Ignore) parts.Add("IGNORE ZONE");
            return parts.Count == 0 ? "NO ORDERS" : string.Join(" · ", parts);
        }

        private static string PartName(PartId p)
        {
            switch (p)
            {
                case PartId.MainGun: return "MAIN GUN";
                case PartId.MachineGun: return "MG";
                case PartId.FrontHull: return "FRONT HULL";
                case PartId.RearHull: return "REAR HULL";
                case PartId.TreadLeft: return "LEFT TREAD";
                case PartId.TreadRight: return "RIGHT TREAD";
                default: return p.ToString().ToUpperInvariant();
            }
        }
    }
}
