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
        public static string Cover(CoverUse c) => c == CoverUse.HugCover ? "hug_cover" : c == CoverUse.FightInOpen ? "fight_in_open" : "bot_decides";
        public static string Pickups(PickupPolicy p) => p == PickupPolicy.Chase ? "chase" : p == PickupPolicy.Ignore ? "ignore" : "bot_decides";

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
        public static CoverUse ParseCover(string s) => s == "hug_cover" ? CoverUse.HugCover : s == "fight_in_open" ? CoverUse.FightInOpen : CoverUse.BotDecides;
        public static PickupPolicy ParsePickups(string s) => s == "chase" ? PickupPolicy.Chase : s == "ignore" ? PickupPolicy.Ignore : PickupPolicy.BotDecides;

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

        public static CoachOrders Make(string stance, float preferredRange, string flank, string cover, float retreatBelow, string targetPart, string pickups, string words) =>
            new CoachOrders(ParseStance(stance), preferredRange, ParseFlank(flank), ParseCover(cover), retreatBelow, ParsePart(targetPart), ParsePickups(pickups), words);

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
            return $"Match time {m.Time:0.0} s of {cfg.MaxMatchSeconds:0}. This robot: integrity {r.Integrity * 100f:0}%, energy {r.Energy:0}. " + foeText + crowd + drones;
        }
    }
}
