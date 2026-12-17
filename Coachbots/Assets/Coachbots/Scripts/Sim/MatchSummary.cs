using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Coachbots.Api;

namespace Coachbots.Sim
{
    /// <summary>
    /// Turns a finished (or stopped) match into a plain-text report for the AI that rewrites a bot.
    /// Written from one robot's point of view: "you" is the robot being coached. Works for 2 to 4 robots;
    /// with more than one enemy, the "enemy" column adds all enemies together.
    /// </summary>
    public static class MatchSummary
    {
        /// <summary>Every WeaponType, up to the last one (it was a fixed 4, so any match with a mine hit crashed its summary).</summary>
        private const int WeaponCount = (int)WeaponType.Mine + 1;

        public static string Build(Match m, int me, string arenaName)
        {
            var sb = new StringBuilder();
            int n = m.Robots.Count;
            Robot rMe = m.Robots[me];
            var enemies = new List<int>();
            var allies = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (i == me) continue;
                if (m.Robots[i].Team == rMe.Team) allies.Add(i); else enemies.Add(i);
            }
            bool duel = n == 2;
            CultureInfo ci = CultureInfo.InvariantCulture;

            sb.AppendLine($"Arena: {arenaName} ({m.Config.ArenaWidth:0} x {m.Config.ArenaHeight:0}), {m.Config.Cover.Count} cover blocks in {m.CoverChunks.Count} destructible chunks. Radar sees through cover: {(m.Config.RadarSeesThroughCover ? "yes" : "no")}.");
            if (duel)
            {
                int foe = enemies[0];
                sb.AppendLine($"You are robot {me} (\"{rMe.Name}\"), spawned on the {(me == 0 ? "left" : "right")}. The enemy is robot {foe} (\"{m.Robots[foe].Name}\").");
            }
            else
            {
                sb.AppendLine($"{n} robots, {(m.Teams ? "2v2 teams" : "free-for-all")}. You are robot {me} (\"{rMe.Name}\").");
                sb.AppendLine($"  Enemies: {string.Join(", ", enemies.ConvertAll(i => $"robot {i} (\"{m.Robots[i].Name}\", {m.Robots[i].Loadout.Name})"))}.");
                if (allies.Count > 0)
                    sb.AppendLine($"  Teammate: {string.Join(", ", allies.ConvertAll(i => $"robot {i} (\"{m.Robots[i].Name}\", {m.Robots[i].Loadout.Name})"))}. Your shots and rams {(m.Config.FriendlyFire ? "DO" : "do not")} hurt it.");
            }
            if (m.Drones.Count > 0)
                sb.AppendLine($"Hostile drones: {m.Drones.Count} (they fly over cover, drift toward the nearest robot at {m.Config.DroneSpeed:0} u/s and shoot any robot within {m.Config.DroneRange:0} units; {m.Config.DroneHealth:0} health, no armor; shot down they drop +{m.Config.DroneEnergyDrop:0} energy and a new one appears after {m.Config.DroneRespawnSeconds:0}s).");

            if (m.Result != null)
            {
                string outcome = m.Result.Winner < 0 ? "DRAW" : m.Result.Winner == rMe.Team ? (allies.Count > 0 ? "YOUR TEAM WON" : "YOU WON") : (allies.Count > 0 ? "YOUR TEAM LOST" : "YOU LOST");
                sb.AppendLine($"Result: {outcome} after {m.Result.Seconds:0.0}s ({m.Result.Reason}).");
            }
            else sb.AppendLine($"Match stopped early at {m.Time:0.0}s.");
            if (duel) sb.AppendLine($"Integrity at the end: you {rMe.Integrity:P0}, enemy {m.Robots[enemies[0]].Integrity:P0}.");
            else
            {
                var parts = new List<string> { $"you {rMe.Integrity:P0}" };
                foreach (int i in allies) parts.Add($"teammate {m.Robots[i].Name} {m.Robots[i].Integrity:P0}");
                foreach (int i in enemies) parts.Add($"enemy {m.Robots[i].Name} {m.Robots[i].Integrity:P0}");
                sb.AppendLine("Integrity at the end: " + string.Join(", ", parts) + ".");
            }
            if (m.CoverChunks.Count > 0)
            {
                int byMe = 0, byAllies = 0, byEnemies = 0, byDrones = 0;
                foreach (SimEvent e in m.Events)
                {
                    if (e.Type != SimEventType.CoverDestroyed) continue;
                    if (e.Robot == me) byMe++;
                    else if (e.Robot < 0 || e.Robot >= n) byDrones++;
                    else if (m.Robots[e.Robot].Team == rMe.Team) byAllies++;
                    else byEnemies++;
                }
                int gone = m.CoverChunksDestroyed;
                var who = new List<string> { $"your shots {byMe}" };
                if (allies.Count > 0) who.Add($"teammate {byAllies}");
                who.Add($"{(enemies.Count > 1 ? "enemies" : "enemy")} {byEnemies}");
                if (m.Drones.Count > 0) who.Add($"drones {byDrones}");
                sb.AppendLine($"Cover destroyed: {gone} of {m.CoverChunks.Count} chunks{(gone > 0 ? " (" + string.Join(", ", who) + ")" : "")}. Each chunk has {m.Config.CoverChunkHealth:0} health and every shot that hits it takes its full damage off; a destroyed chunk no longer blocks anything.");
            }
            sb.AppendLine();

            var stats = new Stats[n];
            for (int i = 0; i < n; i++) stats[i] = new Stats();
            var timeline = new List<string>();
            var liveOrders = new List<string>();
            var logs = new List<string>();
            var errors = new List<string>();
            string Who(int robot) => WhoIs(m, robot, me, duel);

            foreach (SimEvent e in m.Events)
            {
                string t = (e.Tick * m.Config.Dt).ToString("0.0", ci) + "s";
                int who = e.Robot;
                bool valid = who >= 0 && who < n;
                switch (e.Type)
                {
                    case SimEventType.Fired:
                        if (valid) stats[who].Fired[(int)e.Weapon]++;
                        break;
                    case SimEventType.Hit:
                        if (valid)
                        {
                            stats[who].DamageTaken[(int)e.Part] += e.Value;
                            bool byRobot = e.OtherRobot >= 0 && e.OtherRobot < n;
                            if (byRobot && e.Weapon != WeaponType.Ram) stats[e.OtherRobot].Hits[(int)e.Weapon]++;
                            if (byRobot)
                            {
                                stats[e.OtherRobot].DamageDealt += e.Value;
                                if (who == me) stats[e.OtherRobot].DamageToYou += e.Value;
                            }
                            if (e.Weapon == WeaponType.Ram) stats[who].RamsTaken++;
                            if (e.Weapon == WeaponType.DroneGun) stats[who].DroneDamageTaken += e.Value;
                        }
                        break;
                    case SimEventType.Ricochet:
                        if (e.OtherRobot >= 0 && e.OtherRobot < n) stats[e.OtherRobot].Ricochets++;
                        break;
                    case SimEventType.PartDestroyed:
                        timeline.Add($"{t} {Who(who)} lost the {e.Part}{(e.OtherRobot < 0 && who == me ? " (to a drone)" : "")}");
                        break;
                    case SimEventType.PartCritical:
                        timeline.Add($"{t} {Who(who)} {e.Part} critical");
                        break;
                    case SimEventType.RobotOut:
                        timeline.Add($"{t} {Who(who)} knocked out{(e.OtherRobot >= 0 && !duel ? " by " + Who(e.OtherRobot) : e.OtherRobot < 0 ? " by a drone" : "")}");
                        break;
                    case SimEventType.PickupCollected:
                        if (valid) { stats[who].Pickups++; stats[who].EnergyCollected += e.Value; }
                        timeline.Add($"{t} {Who(who)} grabbed an energy pickup (+{e.Value:0})");
                        break;
                    case SimEventType.RepairStarted:
                        if (valid) stats[who].Repairs++;
                        timeline.Add($"{t} {Who(who)} started repairing the {e.Part}");
                        break;
                    case SimEventType.OrdersGiven:
                        // Only your own coach's orders: the other coaches' calls stay private.
                        if (who == me)
                        {
                            liveOrders.Add($"{t} \"{e.Text2}\" -> {e.Text}");
                            timeline.Add($"{t} YOUR COACH gave live orders: {e.Text}");
                        }
                        break;
                    case SimEventType.AbilityUsed:
                    {
                        var a = (AbilityType)(int)e.Value;
                        timeline.Add($"{t} {Who(who)} {(who == me ? "(your coach) " : "")}fired the {a} ability{(a == AbilityType.EmergencyRepair ? $" (restored the {e.Part})" : "")}");
                        break;
                    }
                    case SimEventType.SittingDuck:
                        if (valid) stats[who].SittingDucks++;
                        timeline.Add($"{t} {Who(who)} became a SITTING DUCK (stopped up close too long, taking x{e.Value:0.##} damage)");
                        break;
                    case SimEventType.Bump:
                        if (valid) stats[who].Bumps++;
                        break;
                    case SimEventType.DroneHit:
                        if (valid) stats[who].DroneHits++;
                        break;
                    case SimEventType.DroneDestroyed:
                        if (valid) stats[who].DronesDowned++;
                        timeline.Add($"{t} {Who(who)} shot down a drone (it dropped +{m.Config.DroneEnergyDrop:0} energy)");
                        break;
                    case SimEventType.BotError:
                        if (who == me && errors.Count < 6) errors.Add($"{t} {e.Text}");
                        break;
                    case SimEventType.BotLog:
                        if (who == me && logs.Count < 40) logs.Add($"{t} {e.Text}");
                        break;
                }
            }

            Stats foes = Stats.Sum(stats, enemies);
            Stats mine = stats[me];
            string col = duel ? "enemy" : enemies.Count > 1 ? "all enemies" : "enemy";
            sb.AppendLine($"Stats (you / {col}):");
            sb.AppendLine($"  Main gun(s): fired {mine.Fired[0]} / {foes.Fired[0]}, hits {mine.Hits[0]} / {foes.Hits[0]}");
            sb.AppendLine($"  Machine gun: fired {mine.Fired[1]} / {foes.Fired[1]}, hits {mine.Hits[1]} / {foes.Hits[1]}");
            sb.AppendLine($"  Ricochets off enemy armor: {mine.Ricochets} / {foes.Ricochets}");
            sb.AppendLine($"  Health damage dealt: {mine.DamageDealt:0} / {foes.DamageDealt:0}");
            sb.AppendLine($"  Energy pickups: {mine.Pickups} (+{mine.EnergyCollected:0}) / {foes.Pickups} (+{foes.EnergyCollected:0})");
            sb.AppendLine($"  Repairs started: {mine.Repairs} / {foes.Repairs}");
            sb.AppendLine($"  Bumps into walls, cover or robots (ticks): {mine.Bumps} / {foes.Bumps}");
            sb.AppendLine($"  Times caught as a sitting duck (stopped within {m.Config.SittingDuckRange:0} units of an enemy for over {m.Config.SittingDuckGraceSeconds:0.#}s, x{m.Config.SittingDuckDamageMultiplier:0.##} damage taken): {mine.SittingDucks} / {foes.SittingDucks}");
            if (m.Drones.Count > 0)
            {
                sb.AppendLine($"  Health damage taken from drones: {mine.DroneDamageTaken:0} / {foes.DroneDamageTaken:0}");
                sb.AppendLine($"  Hits on drones: {mine.DroneHits} / {foes.DroneHits}, drones shot down: {mine.DronesDowned} / {foes.DronesDowned}");
            }
            if (duel) sb.AppendLine($"  Energy left: {rMe.Energy:0} / {m.Robots[enemies[0]].Energy:0}");
            else
            {
                sb.AppendLine($"  Energy left: you {rMe.Energy:0}");
                sb.AppendLine("  Health damage done to you, by robot: " + string.Join(", ", enemies.ConvertAll(i => $"{m.Robots[i].Name} {stats[i].DamageToYou:0}")) + (m.Drones.Count > 0 ? $", drones {mine.DroneDamageTaken:0}" : ""));
            }
            sb.AppendLine();

            if (duel) sb.AppendLine($"Chassis: yours {rMe.Loadout.Name}, enemy {m.Robots[enemies[0]].Loadout.Name}.");
            else sb.AppendLine($"Your chassis: {rMe.Loadout.Name}.");
            sb.AppendLine("Your parts at the end (health/max, armor/max, health damage taken):");
            for (int i = 0; i < Robot.PartCount; i++)
            {
                PartState p = rMe.Parts[i];
                if (!p.Mounted) continue;
                sb.AppendLine($"  {(PartId)i}: {p.Health:0}/{p.MaxHealth:0}, armor {p.Armor:0}/{p.MaxArmor:0}, took {mine.DamageTaken[i]:0}{(p.Destroyed ? "  DESTROYED" : "")}");
            }
            foreach (int foe in enemies)
            {
                sb.AppendLine(duel ? "Enemy parts at the end:" : $"Enemy {m.Robots[foe].Name}'s parts at the end:");
                for (int i = 0; i < Robot.PartCount; i++)
                {
                    PartState p = m.Robots[foe].Parts[i];
                    if (!p.Mounted) continue;
                    sb.AppendLine($"  {(PartId)i}: {p.Health:0}/{p.MaxHealth:0}, armor {p.Armor:0}/{p.MaxArmor:0}{(p.Destroyed ? "  DESTROYED" : "")}");
                }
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

            var order = new List<int> { me };
            order.AddRange(allies);
            order.AddRange(enemies);
            string heads = duel ? "you | enemy" : string.Join(" | ", order.ConvertAll(i => i == me ? "you" : (allies.Contains(i) ? "teammate " : "") + m.Robots[i].Name));
            sb.AppendLine($"Positions every 2 seconds ({heads}): x,y heading speed");
            int step = Math.Max(1, (int)Math.Round(2f / (Match.TrackInterval * m.Config.Dt)));
            for (int i = 0; i < m.Track.Count; i += step)
            {
                TrackSample s = m.Track[i];
                var poses = order.ConvertAll(r => Pose(s.Pos[r], s.Heading[r], s.Speed[r], s.Alive[r]));
                sb.AppendLine($"  {s.Tick * m.Config.Dt,5:0}s  {string.Join(" | ", poses)}");
            }
            sb.AppendLine();

            if (errors.Count > 0 || rMe.BudgetOverruns > 0)
            {
                sb.AppendLine($"Problems with your code ({rMe.BudgetOverruns} calls cut short for going over the operation budget):");
                foreach (string s in errors) sb.AppendLine("  " + s);
                sb.AppendLine();
            }
            if (logs.Count > 0)
            {
                sb.AppendLine("Your Log() output (first 40 lines):");
                foreach (string s in logs) sb.AppendLine("  " + s);
            }
            return sb.ToString();
        }

        private static string WhoIs(Match m, int robot, int me, bool duel)
        {
            if (robot < 0 || robot >= m.Robots.Count) return "?";
            if (robot == me) return "YOU";
            if (duel) return "ENEMY";
            bool ally = m.Robots[robot].Team == m.Robots[me].Team;
            return (ally ? "TEAMMATE " : "ENEMY ") + m.Robots[robot].Name;
        }

        private static string Pose(Vec2 p, float heading, float speed, bool alive) =>
            alive ? string.Format(CultureInfo.InvariantCulture, "{0,4:0},{1,4:0} {2,4:0}° {3,4:0}", p.X, p.Y, heading, speed) : "  (out)            ";

        private sealed class Stats
        {
            public readonly int[] Fired = new int[WeaponCount];
            public readonly int[] Hits = new int[WeaponCount];
            public readonly float[] DamageTaken = new float[Robot.PartCount];
            public float DamageDealt, DamageToYou, DroneDamageTaken;
            public int Ricochets, Pickups, Repairs, Bumps, RamsTaken, SittingDucks, DroneHits, DronesDowned;
            public float EnergyCollected;

            public static Stats Sum(Stats[] all, List<int> which)
            {
                var s = new Stats();
                foreach (int i in which)
                {
                    Stats o = all[i];
                    for (int w = 0; w < WeaponCount; w++) { s.Fired[w] += o.Fired[w]; s.Hits[w] += o.Hits[w]; }
                    for (int p = 0; p < Robot.PartCount; p++) s.DamageTaken[p] += o.DamageTaken[p];
                    s.DamageDealt += o.DamageDealt; s.DroneDamageTaken += o.DroneDamageTaken; s.EnergyCollected += o.EnergyCollected;
                    s.Ricochets += o.Ricochets; s.Pickups += o.Pickups; s.Repairs += o.Repairs; s.Bumps += o.Bumps;
                    s.RamsTaken += o.RamsTaken; s.SittingDucks += o.SittingDucks; s.DroneHits += o.DroneHits; s.DronesDowned += o.DronesDowned;
                }
                return s;
            }
        }
    }
}
