using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>Matches with 3-4 robots (free-for-all and 2v2) and hostile drones.</summary>
    public static class MultiChecks
    {
        private static readonly Func<IBot>[] Makers =
        {
            () => new Brawler(), () => new Skirmisher(), () => new Dart(), () => new Titan(), () => new Sniper(),
        };

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== 3-4 robots and drones");
            Spawns(check);
            FreeForAll(check);
            Teams(check);
            Drones(check);
            Tournament();
        }

        private static IBot[] Bots(int n, int offset) => Enumerable.Range(0, n).Select(i => Makers[(i + offset) % Makers.Length]()).ToArray();

        private static ArenaConfig Config(ArenaLayout layout, int drones = 0, bool teams = false)
        {
            var c = new ArenaConfig { DroneCount = drones, TeamMode = teams };
            layout?.ApplyTo(c);
            return c;
        }

        private static void Spawns(Action<string, bool> check)
        {
            int bad = 0, total = 0;
            float closest = float.MaxValue;
            foreach (ArenaLayout a in ArenaLayouts.All)
                foreach (int n in new[] { 3, 4 })
                {
                    var m = new Match(Config(a), 1, Bots(n, 0));
                    foreach (Robot r in m.Robots)
                    {
                        total++;
                        foreach (ArenaRect b in m.Cover)
                        {
                            float dx = Math.Max(b.MinX - r.Position.X, Math.Max(0f, r.Position.X - b.MaxX));
                            float dy = Math.Max(b.MinY - r.Position.Y, Math.Max(0f, r.Position.Y - b.MaxY));
                            if (MathF.Sqrt(dx * dx + dy * dy) < m.Config.CollisionRadius) { bad++; break; }
                        }
                        foreach (Robot o in m.Robots) if (o != r) closest = Math.Min(closest, Vec2.Distance(r.Position, o.Position));
                    }
                }
            check($"3- and 4-robot spawns are clear of cover on every arena ({total - bad}/{total})", bad == 0);
            check($"spawned robots start well apart (closest pair {closest:0} units)", closest >= 150f);

            var t = new Match(Config(ArenaLayouts.All[0], 0, true), 1, Bots(4, 0));
            float sideA = (t.Robots[0].Position.X + t.Robots[2].Position.X) * 0.5f, sideB = (t.Robots[1].Position.X + t.Robots[3].Position.X) * 0.5f;
            check("in 2v2 teammates start on the same side", Math.Abs(t.Robots[0].Position.X - t.Robots[2].Position.X) < 300f && Math.Abs(sideA - sideB) > 600f);
        }

        private static void FreeForAll(Action<string, bool> check)
        {
            foreach (int n in new[] { 3, 4 })
            {
                int errors = 0, knockouts = 0, matches = 0;
                var winners = new int[n + 1];
                foreach (ArenaLayout a in ArenaLayouts.All)
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        var m = new Match(Config(a), seed, Bots(n, seed));
                        m.RunToEnd();
                        matches++;
                        errors += m.Events.Count(e => e.Type == SimEventType.BotError);
                        if (m.Result.Reason.Contains("last standing")) knockouts++;
                        winners[m.Result.Winner + 1]++;
                    }
                check($"{n}-robot free-for-all: {matches} matches, no bot errors", errors == 0);
                check($"{n}-robot free-for-all ends with a last robot standing most of the time ({knockouts}/{matches})", knockouts > matches / 2);
                check($"{n}-robot free-for-all: the winner is a robot index or a draw", winners.Sum() == matches);
            }

            ulong Hash(int seed) { var m = new Match(Config(ArenaLayouts.All[1], 3), seed, Bots(4, 0)); m.RunToEnd(); return m.StateHash(); }
            check("a 4-robot match with drones replays identically from its seed", Hash(5) == Hash(5) && Hash(5) != Hash(6));
        }

        private static void Teams(Action<string, bool> check)
        {
            int friendlyHits = 0, teammateContacts = 0, allyMisses = 0, errors = 0, matches = 0, decided = 0;
            foreach (ArenaLayout a in ArenaLayouts.All)
                for (int seed = 1; seed <= 3; seed++)
                {
                    IBot[] inner = Bots(4, seed);
                    Probe[] probes = inner.Select(b => new Probe(b)).ToArray();
                    ChassisType?[] chassis = inner.Select(b => (ChassisType?)((b as IChassisChoice)?.Chassis ?? ChassisType.Standard)).ToArray();
                    var m = new Match(Config(a, 0, true), seed, probes, null, chassis);
                    while (!m.IsOver)
                    {
                        m.Step();
                        for (int i = 0; i < 4; i++)
                        {
                            Robot mate = m.Robots[(i + 2) % 4];
                            if (m.Robots[i].Alive && mate.Alive && probes[i].LastTick == m.Tick - 1 && !probes[i].LastAllies.Contains(mate.Index)) allyMisses++;
                        }
                    }
                    teammateContacts += probes.Sum(p => p.TeammateContacts);
                    matches++;
                    if (m.Result.Winner >= 0) decided++;
                    errors += m.Events.Count(e => e.Type == SimEventType.BotError);
                    friendlyHits += m.Events.Count(e => e.Type == SimEventType.Hit && e.OtherRobot >= 0 && e.Value > 0f && m.Robots[e.OtherRobot].Team == m.Robots[e.Robot].Team);
                }
            check($"2v2: {matches} matches, no bot errors, winner is team 0 or 1 ({decided} decided)", errors == 0 && decided > 0);
            check("2v2: teammates never hurt each other (friendly fire off)", friendlyHits == 0);
            check("2v2: radar contacts never list a teammate", teammateContacts == 0);
            check("2v2: a living teammate is always in Allies", allyMisses == 0);
        }

        private static void Drones(Action<string, bool> check)
        {
            var c = Config(ArenaLayouts.All[0], 4);
            var m = new Match(c, 7, new Sniper(), new Titan());
            float fastest = 0f;
            int droneOnDrone = 0;
            while (!m.IsOver)
            {
                m.Step();
                foreach (Drone d in m.Drones) if (d.Alive) fastest = Math.Max(fastest, d.Velocity.Length);
            }
            var ev = m.Events;
            int fired = ev.Count(e => e.Type == SimEventType.DroneFired);
            float droneDamage = ev.Where(e => e.Type == SimEventType.Hit && e.Weapon == WeaponType.DroneGun).Sum(e => e.Value);
            int downed = ev.Count(e => e.Type == SimEventType.DroneDestroyed);
            check($"drones start in the match ({m.Drones.Count}) and shoot ({fired} shots)", m.Drones.Count == 4 && fired > 0);
            check($"drone shots damage robots ({droneDamage:0} health)", droneDamage > 0f);
            check($"drones only drift slowly (fastest {fastest:0} u/s, limit {c.DroneSpeed:0})", fastest <= c.DroneSpeed + 0.01f && fastest > 0f);
            check($"robots shoot drones down ({downed} downed)", downed > 0);
            check("drones never hit other drones", ev.Where(e => e.Type == SimEventType.DroneHit).All(e => e.Robot >= 0) && droneOnDrone == 0);

            // Each downed drone drops a pickup where it fell and is replaced 20 s later.
            bool drops = true, respawns = true;
            foreach (SimEvent down in ev.Where(e => e.Type == SimEventType.DroneDestroyed))
            {
                drops &= ev.Any(e => e.Type == SimEventType.PickupSpawned && e.Tick == down.Tick && Vec2.Distance(e.Position, down.Position) < 1f);
                int due = down.Tick + (int)MathF.Round(c.DroneRespawnSeconds * c.TickRate);
                if (due < m.Tick) respawns &= ev.Any(e => e.Type == SimEventType.DroneSpawned && e.Value == down.Value && Math.Abs(e.Tick - due) <= 1);
            }
            check("a downed drone drops an energy pickup where it fell", drops);
            check($"a downed drone is replaced {c.DroneRespawnSeconds:0}s later", respawns);

            var still = new Match(Config(ArenaLayouts.All[0], 0), 7, new Sniper(), new Titan());
            still.RunToEnd();
            check("with the slider at 0 there are no drones at all", still.Drones.Count == 0 && !still.Events.Any(e => e.Type == SimEventType.DroneSpawned || e.Type == SimEventType.DroneFired));

            // How much drones change a duel: average match length, and how many drones the sample bots shoot down.
            float len0 = 0f, len4 = 0f;
            for (int seed = 1; seed <= 10; seed++)
            {
                var a = new Match(Config(ArenaLayouts.All[seed % ArenaLayouts.All.Count], 0), seed, new Skirmisher(), new Dart()); a.RunToEnd(); len0 += a.Time;
                var b = new Match(Config(ArenaLayouts.All[seed % ArenaLayouts.All.Count], 4), seed, new Skirmisher(), new Dart()); b.RunToEnd(); len4 += b.Time;
            }
            Console.WriteLine($"    duel length, Skirmisher vs Dart: {len0 / 10f:0.0}s with no drones, {len4 / 10f:0.0}s with 4 drones");
            float downedPerMatch = 0f, downedPerMinute = 0f;
            int runs = 0;
            for (int i = 0; i < Makers.Length; i++)
                for (int j = 0; j < Makers.Length; j++)
                {
                    if (i == j) continue;
                    var dm = new Match(Config(ArenaLayouts.All[(i + j) % ArenaLayouts.All.Count], 4), 11 + i * 5 + j, Makers[i](), Makers[j]());
                    dm.RunToEnd();
                    int k = dm.Events.Count(e => e.Type == SimEventType.DroneDestroyed);
                    downedPerMatch += k; downedPerMinute += k / Math.Max(1f, dm.Time) * 60f; runs++;
                }
            downedPerMatch /= runs; downedPerMinute /= runs;
            Console.WriteLine($"    drones shot down by sample bots (4 drones, every pairing): {downedPerMatch:0.0} per match, {downedPerMinute:0.0} per minute");
            check($"sample bots shoot drones down regularly ({downedPerMinute:0.0} per minute)", downedPerMinute >= 6f);
        }

        /// <summary>Wraps a bot and records what its sensors say about teammates.</summary>
        private sealed class Probe : IBot
        {
            private readonly IBot _inner;
            private BotInfo _info;
            public int TeammateContacts, LastTick = -1;
            public readonly List<int> LastAllies = new List<int>();
            public Probe(IBot inner) { _inner = inner; }
            public void OnStart(BotInfo info) { _info = info; _inner.OnStart(info); }
            public void OnTick(ISensors s, IControls c)
            {
                foreach (RadarContact k in s.Contacts) if (_info.Teammates.Contains(k.RobotIndex)) TeammateContacts++;
                LastAllies.Clear();
                foreach (RadarContact k in s.Allies) LastAllies.Add(k.RobotIndex);
                LastTick = s.Tick;
                _inner.OnTick(s, c);
            }
        }

        /// <summary>Not a check: how each sample bot does in 4-robot free-for-alls, all arenas, rotating seats.</summary>
        private static void Tournament()
        {
            var wins = new int[Makers.Length];
            var played = new int[Makers.Length];
            int draws = 0;
            foreach (ArenaLayout a in ArenaLayouts.All)
                for (int seed = 1; seed <= 10; seed++)
                {
                    int offset = seed % Makers.Length;
                    var m = new Match(Config(a), seed, Bots(4, offset));
                    m.RunToEnd();
                    for (int i = 0; i < 4; i++) played[(i + offset) % Makers.Length]++;
                    if (m.Result.Winner < 0) draws++;
                    else wins[(m.Result.Winner + offset) % Makers.Length]++;
                }
            string[] names = { "Brawler", "Skirmisher", "Dart", "Titan", "Sniper" };
            Console.WriteLine("    4-robot free-for-all wins (won / played): " + string.Join(", ", names.Select((nm, i) => $"{nm} {wins[i]}/{played[i]}")) + $", draws {draws}");
        }
    }
}
