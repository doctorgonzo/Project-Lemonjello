using System;
using Coachbots.Api;
using Coachbots.Sim;

namespace Coachbots.Net
{
    /// <summary>
    /// Live orders as the strings the order translator speaks ("aggressive", "hug_cover"...), both ways, plus the short
    /// situation report the AI hears with each order. Shared by the game (local play) and the server (online play).
    /// </summary>
    public static class OrderKeys
    {
        public static string Stance(Stance s) => s == Api.Stance.Aggressive ? "aggressive" : s == Api.Stance.Balanced ? "balanced" : s == Api.Stance.Cautious ? "cautious" : "bot_decides";
        public static string Flank(FlankSide f) => f == FlankSide.Left ? "left" : f == FlankSide.Right ? "right" : "bot_decides";
        public static string Cover(CoverUse c) => c == CoverUse.HugCover ? "hug_cover" : c == CoverUse.FightInOpen ? "fight_in_open" : c == CoverUse.BlastCover ? "blast_cover" : "bot_decides";
        public static string Pickups(PickupPolicy p) => p == PickupPolicy.Chase ? "chase" : p == PickupPolicy.Ignore ? "ignore" : "bot_decides";
        public static string RepairFirst(RepairPriority r) => r == RepairPriority.Treads ? "treads" : r == RepairPriority.Hull ? "hull" : r == RepairPriority.Guns ? "guns" : "bot_decides";
        public static string Zone(ZonePolicy z) => z == ZonePolicy.Contest ? "contest" : z == ZonePolicy.Ignore ? "ignore" : "bot_decides";
        public static string Energy(EnergyMode m) => m == EnergyMode.Guns ? "guns" : m == EnergyMode.Engine ? "engine" : m == EnergyMode.Armor ? "armor" : "even";

        public static string Part(PartId? p)
        {
            if (p == null) return "none";
            switch (p.Value)
            {
                case PartId.RearHull: return "rear_hull";
                case PartId.FrontHull: return "front_hull";
                case PartId.TreadLeft: return "tread_left";
                case PartId.TreadRight: return "tread_right";
                case PartId.MainGun: return "main_gun";
                case PartId.MachineGun: return "machine_gun";
                case PartId.Radar: return "radar";
                default: return "none";
            }
        }

        public static Stance ParseStance(string s) => s == "aggressive" ? Api.Stance.Aggressive : s == "balanced" ? Api.Stance.Balanced : s == "cautious" ? Api.Stance.Cautious : Api.Stance.BotDecides;
        public static FlankSide ParseFlank(string s) => s == "left" ? FlankSide.Left : s == "right" ? FlankSide.Right : FlankSide.BotDecides;
        public static CoverUse ParseCover(string s) => s == "hug_cover" ? CoverUse.HugCover : s == "fight_in_open" ? CoverUse.FightInOpen : s == "blast_cover" ? CoverUse.BlastCover : CoverUse.BotDecides;
        public static PickupPolicy ParsePickups(string s) => s == "chase" ? PickupPolicy.Chase : s == "ignore" ? PickupPolicy.Ignore : PickupPolicy.BotDecides;
        public static RepairPriority ParseRepairFirst(string s) => s == "treads" ? RepairPriority.Treads : s == "hull" ? RepairPriority.Hull : s == "guns" ? RepairPriority.Guns : RepairPriority.BotDecides;
        public static ZonePolicy ParseZone(string s) => s == "contest" ? ZonePolicy.Contest : s == "ignore" ? ZonePolicy.Ignore : ZonePolicy.BotDecides;
        /// <summary>An energy routing from the translator's word, or null for "keep" (or anything unknown): leave it as it is.</summary>
        public static EnergyMode? ParseEnergy(string s) => s == "even" ? EnergyMode.Even : s == "guns" ? EnergyMode.Guns : s == "engine" ? EnergyMode.Engine : s == "armor" ? (EnergyMode?)EnergyMode.Armor : null;

        public static PartId? ParsePart(string s)
        {
            switch (s)
            {
                case "rear_hull": return PartId.RearHull;
                case "front_hull": return PartId.FrontHull;
                case "tread_left": return PartId.TreadLeft;
                case "tread_right": return PartId.TreadRight;
                case "main_gun": return PartId.MainGun;
                case "machine_gun": return PartId.MachineGun;
                case "radar": return PartId.Radar;
                default: return null;
            }
        }

        /// <summary>Orders from the translator's words. Repair priority and zone policy are left at BotDecides: use the overload that takes them.</summary>
        public static CoachOrders Make(string stance, float preferredRange, string flank, string cover, float retreatBelow, string targetPart, string pickups, string words) =>
            new CoachOrders(ParseStance(stance), preferredRange, ParseFlank(flank), ParseCover(cover), retreatBelow, ParsePart(targetPart), ParsePickups(pickups), words);

        /// <summary>Orders from the translator's words, repair priority ("treads") and zone policy ("contest") included.</summary>
        public static CoachOrders Make(string stance, float preferredRange, string flank, string cover, float retreatBelow, string targetPart, string pickups,
            string repairFirst, string zone, string words) =>
            new CoachOrders(ParseStance(stance), preferredRange, ParseFlank(flank), ParseCover(cover), retreatBelow, ParsePart(targetPart), ParsePickups(pickups), words,
                repairFirst: ParseRepairFirst(repairFirst), zone: ParseZone(zone));

        /// <summary>The robot as the AI hears about it, e.g. "Ann (Standard chassis)".</summary>
        public static string RobotLine(Robot r) => $"{r.Name} ({r.Chassis} chassis)";

        /// <summary>The situation the AI hears about with an order: time, this robot, the nearest living enemy, the crowd and drones.</summary>
        public static string Situation(Match m, int robot)
        {
            Robot r = m.Robots[robot];
            ArenaConfig cfg = m.Config;
            Robot foe = null;
            foreach (Robot o in m.Robots)
                if (o != r && o.Alive && o.Team != r.Team && (foe == null || Vec2.Distance(r.Position, o.Position) < Vec2.Distance(r.Position, foe.Position))) foe = o;
            int dronesUp = 0;
            foreach (Drone d in m.Drones) if (d.Alive) dronesUp++;
            string foeText = foe == null ? "No enemy left standing." :
                $"Nearest enemy: {foe.Name} ({foe.Chassis} chassis), integrity {foe.Integrity * 100f:0}%, {Vec2.Distance(r.Position, foe.Position):0} units away.";
            string crowd = m.Robots.Count > 2 ? $" {m.Robots.Count} robots in the match ({(m.Teams ? "2v2 teams" : "free-for-all")})." : "";
            string drones = dronesUp > 0 ? $" {dronesUp} hostile drones are flying (they shoot any robot within {cfg.DroneRange:0} units)." : "";
            float enemyHold = 0f;
            foreach (Robot o in m.Robots) if (o.Team != r.Team) enemyHold = MathF.Max(enemyHold, m.ZoneHold(o.Team));
            string zone = m.Zone == null
                ? (cfg.ZoneEnabled ? $" The zone appears at {m.ZoneAppearTick * cfg.Dt:0} s." : "")
                : $" Zone: {Vec2.Distance(r.Position, m.Zone.Center):0} units away; held {m.ZoneHold(r.Team):0.0} s by this side, {enemyHold:0.0} s by the enemy ({cfg.ZoneHoldToWin:0} s wins).";
            string tactics = $" Energy routing {Energy(r.EnergyMode)}, {Math.Max(0, m.MinesLeft(robot))} mines left, drone {(m.DroneCalled(robot) ? "used" : "available")}.";
            return $"Match time {m.Time:0.0} s of {cfg.MaxMatchSeconds:0}. This robot: integrity {r.Integrity * 100f:0}%, energy {r.Energy:0}. " + foeText + crowd + drones + zone + tactics;
        }
    }
}
