using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// Turns a finished (or stopped) match into a plain-text report for the AI that rewrites a bot.
    /// Written from one robot's point of view: "you" is the robot being coached.
    /// </summary>
    public static class MatchSummary
    {
        public static string Build(Match m, int me, string arenaName)
        {
            var sb = new StringBuilder();
            int foe = 1 - me;
            Robot rMe = m.Robots[me], rFoe = m.Robots[foe];
            CultureInfo ci = CultureInfo.InvariantCulture;

            sb.AppendLine($"Arena: {arenaName} ({m.Config.ArenaWidth:0} x {m.Config.ArenaHeight:0}), {m.Cover.Count} cover blocks. Radar sees through cover: {(m.Config.RadarSeesThroughCover ? "yes" : "no")}.");
            sb.AppendLine($"You are robot {me} (\"{rMe.Name}\"), spawned on the {(me == 0 ? "left" : "right")}. The enemy is robot {foe} (\"{rFoe.Name}\").");

            if (m.Result != null)
            {
                string outcome = m.Result.Winner < 0 ? "DRAW" : m.Result.Winner == me ? "YOU WON" : "YOU LOST";
                sb.AppendLine($"Result: {outcome} after {m.Result.Seconds:0.0}s ({m.Result.Reason}).");
            }
            else sb.AppendLine($"Match stopped early at {m.Time:0.0}s.");
            sb.AppendLine($"Integrity at the end: you {rMe.Integrity:P0}, enemy {rFoe.Integrity:P0}.");
            sb.AppendLine();

            var stats = new Stats[2] { new Stats(), new Stats() };
            var timeline = new List<string>();
            var liveOrders = new List<string>();
            var logs = new List<string>[2] { new List<string>(), new List<string>() };
            var errors = new List<string>[2] { new List<string>(), new List<string>() };

            foreach (SimEvent e in m.Events)
            {
                string t = (e.Tick * m.Config.Dt).ToString("0.0", ci) + "s";
                int who = e.Robot;
                switch (e.Type)
                {
                    case SimEventType.Fired:
                        if (who >= 0) stats[who].Fired[(int)e.Weapon]++;
                        break;
                    case SimEventType.Hit:
                        if (who >= 0)
                        {
                            stats[who].DamageTaken[(int)e.Part] += e.Value;
                            if (e.OtherRobot >= 0 && e.Weapon != WeaponType.Ram) stats[e.OtherRobot].Hits[(int)e.Weapon]++;
                            if (e.OtherRobot >= 0) stats[e.OtherRobot].DamageDealt += e.Value;
                            if (e.Weapon == WeaponType.Ram) stats[who].RamsTaken++;
                        }
                        break;
                    case SimEventType.Ricochet:
                        if (e.OtherRobot >= 0) stats[e.OtherRobot].Ricochets++;
                        break;
                    case SimEventType.PartDestroyed:
                        timeline.Add($"{t} {Who(who, me)} lost the {e.Part}");
                        break;
                    case SimEventType.PartCritical:
                        timeline.Add($"{t} {Who(who, me)} {e.Part} critical");
                        break;
                    case SimEventType.RobotOut:
                        timeline.Add($"{t} {Who(who, me)} knocked out");
                        break;
                    case SimEventType.PickupCollected:
                        if (who >= 0) { stats[who].Pickups++; stats[who].EnergyCollected += e.Value; }
                        timeline.Add($"{t} {Who(who, me)} grabbed an energy pickup (+{e.Value:0})");
                        break;
                    case SimEventType.RepairStarted:
                        if (who >= 0) stats[who].Repairs++;
                        timeline.Add($"{t} {Who(who, me)} started repairing the {e.Part}");
                        break;
                    case SimEventType.OrdersGiven:
                        // Only your own coach's orders: the other coach's calls stay private.
                        if (who == me)
                        {
                            liveOrders.Add($"{t} \"{e.Text2}\" -> {e.Text}");
                            timeline.Add($"{t} YOUR COACH gave live orders: {e.Text}");
                        }
                        break;
                    case SimEventType.SittingDuck:
                        if (who >= 0) stats[who].SittingDucks++;
                        timeline.Add($"{t} {Who(who, me)} became a SITTING DUCK (stopped up close too long, taking x{e.Value:0.##} damage)");
                        break;
                    case SimEventType.Bump:
                        if (who >= 0) stats[who].Bumps++;
                        break;
                    case SimEventType.BotError:
                        if (who >= 0 && errors[who].Count < 6) errors[who].Add($"{t} {e.Text}");
                        break;
                    case SimEventType.BotLog:
                        if (who == me && logs[who].Count < 40) logs[who].Add($"{t} {e.Text}");
                        break;
                }
            }

            sb.AppendLine("Stats (you / enemy):");
            sb.AppendLine($"  Main gun(s): fired {stats[me].Fired[0]} / {stats[foe].Fired[0]}, hits {stats[me].Hits[0]} / {stats[foe].Hits[0]}");
            sb.AppendLine($"  Machine gun: fired {stats[me].Fired[1]} / {stats[foe].Fired[1]}, hits {stats[me].Hits[1]} / {stats[foe].Hits[1]}");
            sb.AppendLine($"  Ricochets off enemy armor: {stats[me].Ricochets} / {stats[foe].Ricochets}");
            sb.AppendLine($"  Health damage dealt: {stats[me].DamageDealt:0} / {stats[foe].DamageDealt:0}");
            sb.AppendLine($"  Energy pickups: {stats[me].Pickups} (+{stats[me].EnergyCollected:0}) / {stats[foe].Pickups} (+{stats[foe].EnergyCollected:0})");
            sb.AppendLine($"  Repairs started: {stats[me].Repairs} / {stats[foe].Repairs}");
            sb.AppendLine($"  Bumps into walls, cover or robots (ticks): {stats[me].Bumps} / {stats[foe].Bumps}");
            sb.AppendLine($"  Times caught as a sitting duck (stopped within {m.Config.SittingDuckRange:0} units of the enemy for over {m.Config.SittingDuckGraceSeconds:0.#}s, x{m.Config.SittingDuckDamageMultiplier:0.##} damage taken): {stats[me].SittingDucks} / {stats[foe].SittingDucks}");
            sb.AppendLine($"  Energy left: {rMe.Energy:0} / {rFoe.Energy:0}");
            sb.AppendLine();

            sb.AppendLine($"Chassis: yours {rMe.Loadout.Name}, enemy {rFoe.Loadout.Name}.");
            sb.AppendLine("Your parts at the end (health/max, armor/max, health damage taken):");
            for (int i = 0; i < Robot.PartCount; i++)
            {
                PartState p = rMe.Parts[i];
                if (!p.Mounted) continue;
                sb.AppendLine($"  {(PartId)i}: {p.Health:0}/{p.MaxHealth:0}, armor {p.Armor:0}/{p.MaxArmor:0}, took {stats[me].DamageTaken[i]:0}{(p.Destroyed ? "  DESTROYED" : "")}");
            }
            sb.AppendLine("Enemy parts at the end:");
            for (int i = 0; i < Robot.PartCount; i++)
            {
                PartState p = rFoe.Parts[i];
                if (!p.Mounted) continue;
                sb.AppendLine($"  {(PartId)i}: {p.Health:0}/{p.MaxHealth:0}, armor {p.Armor:0}/{p.MaxArmor:0}{(p.Destroyed ? "  DESTROYED" : "")}");
            }
            sb.AppendLine();

            if (liveOrders.Count > 0)
            {
                sb.AppendLine("Live orders your coach gave during the match (their words -> the orders your code read from ISensors.Orders):");
                foreach (string s in liveOrders) sb.AppendLine("  " + s);
                sb.AppendLine();
            }

            if (timeline.Count > 0)
            {
                sb.AppendLine("Key moments:");
                int start = Math.Max(0, timeline.Count - 40);
                if (start > 0) sb.AppendLine($"  ({start} earlier moments left out)");
                for (int i = start; i < timeline.Count; i++) sb.AppendLine("  " + timeline[i]);
                sb.AppendLine();
            }

            sb.AppendLine("Positions every 2 seconds (you | enemy): x,y heading speed");
            int step = Math.Max(1, (int)Math.Round(2f / (Match.TrackInterval * m.Config.Dt)));
            for (int i = 0; i < m.Track.Count; i += step)
            {
                TrackSample s = m.Track[i];
                string a = Pose(me == 0 ? s.Pos0 : s.Pos1, me == 0 ? s.Heading0 : s.Heading1, me == 0 ? s.Speed0 : s.Speed1, me == 0 ? s.Alive0 : s.Alive1);
                string b = Pose(me == 0 ? s.Pos1 : s.Pos0, me == 0 ? s.Heading1 : s.Heading0, me == 0 ? s.Speed1 : s.Speed0, me == 0 ? s.Alive1 : s.Alive0);
                sb.AppendLine($"  {s.Tick * m.Config.Dt,5:0}s  {a} | {b}");
            }
            sb.AppendLine();

            if (errors[me].Count > 0 || rMe.BudgetOverruns > 0)
            {
                sb.AppendLine($"Problems with your code ({rMe.BudgetOverruns} calls cut short for going over the operation budget):");
                foreach (string s in errors[me]) sb.AppendLine("  " + s);
                sb.AppendLine();
            }
            if (logs[me].Count > 0)
            {
                sb.AppendLine("Your Log() output (first 40 lines):");
                foreach (string s in logs[me]) sb.AppendLine("  " + s);
            }
            return sb.ToString();
        }

        private static string Who(int robot, int me) => robot < 0 ? "?" : robot == me ? "YOU" : "ENEMY";

        private static string Pose(Vec2 p, float heading, float speed, bool alive) =>
            alive ? string.Format(CultureInfo.InvariantCulture, "{0,4:0},{1,4:0} {2,4:0}° {3,4:0}", p.X, p.Y, heading, speed) : "  (out)            ";

        private sealed class Stats
        {
            public readonly int[] Fired = new int[3];
            public readonly int[] Hits = new int[3];
            public readonly float[] DamageTaken = new float[Robot.PartCount];
            public float DamageDealt;
            public int Ricochets, Pickups, Repairs, Bumps, RamsTaken, SittingDucks;
            public float EnergyCollected;
        }
    }
}
