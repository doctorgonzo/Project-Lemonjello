using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    public static class Program
    {
        private static int _failures;

        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (args.Length > 0 && args[0] == "coach")
                return CoachTrial.Run(args.Length > 1 ? args[1] : "Stop charging straight in. Circle the enemy at medium range and aim for its side armor.").GetAwaiter().GetResult();
            if (args.Length > 0 && args[0] == "sandbox-only") { SandboxChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "nav") { NavChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "orders") { OrderChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "multi") { MultiChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "net") { NetChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "salvo-net") { NetChecks.RunSalvo(Check); NetChecks.RunSettings(Check); return Done(); }
            if (args.Length > 0 && args[0] == "updates") { NetChecks.RunUpdates(Check); return Done(); }
            if (args.Length > 0 && args[0] == "tutorial") { TutorialChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "tutorial-scout") { TutorialChecks.Scout(args); return 0; }
            if (args.Length > 0 && args[0] == "tutorial-trace") { TutorialChecks.Trace(args); return 0; }
            if (args.Length > 1 && args[0] == "tutorial-seeds") { TutorialChecks.SeedScout(args); return 0; }
            if (args.Length > 0 && args[0] == "local-ai") { NetChecks.RunLocalAi(Check); return Done(); }
            if (args.Length > 0 && args[0] == "settings") { SettingsChecks.Run(Check); NetChecks.RunSettings(Check); return Done(); }
            if (args.Length > 0 && args[0] == "zone-log") { ZoneLogChecks.Run(Check); return Done(); }
            if (args.Length > 3 && args[0] == "say") { AudioChecks.SayToWav(args[1], args[2], args[3]); return 0; }
            if (args.Length > 0 && args[0] == "audio") { AudioChecks.Probe = args.Contains("probe"); AudioChecks.Run(Check, args.Length > 1 ? args[1] : null); return Done(); }
            if (args.Length > 0 && args[0] == "cover") { CoverChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "search") { SearchChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "punch") { PunchChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "measure") { CoverChecks.Measure(Check); return Done(); }
            if (args.Length > 0 && args[0] == "abilities") { AbilityChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "tactics") { TacticsChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "salvo") { SalvoChecks.Run(Check); SalvoSeriesChecks.Run(Check); SalvoCrewChecks.Run(Check); SalvoViewerChecks.Run(Check); return Done(); }
            if (args.Length > 0 && args[0] == "salvo-radio") return SalvoRadio.Run(args);
            if (args.Length > 0 && args[0] == "salvo-play") { SalvoSeriesChecks.Play(args.Length > 1 && int.TryParse(args[1], out int ps) ? ps : 1, args.Length > 2 && int.TryParse(args[2], out int pb) ? pb : 3); return 0; }
            if (args.Length > 0 && args[0] == "robin-cpu")
            {
                int cs = args.Length > 1 && int.TryParse(args[1], out int c1) ? c1 : 4;
                AbilityChecks.Measure(cs, cpu: false);
                AbilityChecks.Measure(cs, abilities: false);
                AbilityChecks.Measure(cs);
                return Done();
            }
            RunChecks();
            if (args.Length > 0 && args[0] == "robin")
            {
                LoadoutChecks.RoundRobin(Check, args.Length > 1 && int.TryParse(args[1], out int rs) ? rs : 4);
                return Done();
            }
            if (args.Length > 2 && args[0] == "duel") { Duel(args[1], args[2]); return 0; }
            RuleChecks.Run(Check);
            LoadoutChecks.Run(Check);
            SandboxChecks.Run(Check);
            ViewerLogicChecks.Run(Check);
            NavChecks.Run(Check);
            OrderChecks.Run(Check);
            MultiChecks.Run(Check);
            SearchChecks.Run(Check);
            PunchChecks.Run(Check);
            CoverChecks.Run(Check);
            AbilityChecks.Run(Check);
            TacticsChecks.Run(Check);
            SalvoChecks.Run(Check);
            SalvoSeriesChecks.Run(Check);
            SalvoCrewChecks.Run(Check);
            SalvoViewerChecks.Run(Check);
            SettingsChecks.Run(Check);
            NetChecks.Run(Check);
            NetChecks.RunSettings(Check);
            NetChecks.RunUpdates(Check);
            NetChecks.RunLocalAi(Check);
            ZoneLogChecks.Run(Check);
            TutorialChecks.Run(Check);
            AudioChecks.Run(Check, null);
            if (args.Length > 0 && args[0] == "sandbox") return Done();

            int seed = args.Length > 0 && int.TryParse(args[0], out int s) ? s : 1;
            ShowMatch(seed);
            CheckDeterminism(seed);
            Batch(40);
            RadarCoverCheck();
            ArenaSweep(20, true);
            ArenaSweep(10, false);
            LoadoutChecks.RoundRobin(Check, 4);

            return Done();
        }

        private static int Done()
        {
            Console.WriteLine();
            Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
            return _failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------ unit checks

        private static void RunChecks()
        {
            Console.WriteLine("== Damage model");
            var cfg = new ArenaConfig();
            float ric = cfg.RicochetAngleDeg;
            float Cos(float deg) => MathF.Cos(deg * ArenaMath.DegToRad);

            HitOutcome a = DamageModel.Resolve(30, 8, 1.5f, Cos(0), ric);
            Check("main gun vs front hull, straight on = 22", Near(a.Damage, 22) && Near(a.ArmorAfter, 6.5f));
            HitOutcome b = DamageModel.Resolve(30, 8, 1.5f, Cos(60), ric);
            Check("main gun vs front hull at 60deg = 14 (eff. armor 16)", Near(b.Damage, 14) && Near(b.EffectiveArmor, 16));
            HitOutcome r = DamageModel.Resolve(30, 8, 1.5f, Cos(75), ric);
            Check("hit at 75deg ricochets, no wear", r.Ricochet && r.Damage == 0 && Near(r.ArmorAfter, 8));
            HitOutcome m = DamageModel.Resolve(5, 8, 0.1f, Cos(0), ric);
            Check("machine gun vs fresh front hull = 0 damage, armor 7.9", m.Damage == 0 && Near(m.ArmorAfter, 7.9f));
            HitOutcome t = DamageModel.Resolve(5, 4, 0.1f, Cos(0), ric);
            Check("machine gun vs fresh tread = 1", Near(t.Damage, 1));
            HitOutcome z = DamageModel.Resolve(5, 0, 0.1f, Cos(30), ric);
            Check("machine gun vs stripped armor = full 5", Near(z.Damage, 5));

            Console.WriteLine("== Geometry");
            bool hit = Geometry.SegmentVsBox(new Vec2(-10, 0), new Vec2(20, 0), -1, -1, 1, 1, out float tt, out Vec2 n);
            Check("segment enters box from the left", hit && Near(tt, 0.45f) && n.X == -1 && n.Y == 0);
            Check("segment misses box", !Geometry.SegmentVsBox(new Vec2(-10, 5), new Vec2(20, 0), -1, -1, 1, 1, out _, out _));

            Console.WriteLine("== Aiming");
            bool ok = ArenaMath.LeadAngle(Vec2.Zero, new Vec2(400, 0), new Vec2(0, 100), 400, out float lead);
            Check("lead angle on a crossing target is ~14.5deg", ok && MathF.Abs(lead - 14.48f) < 0.2f);
            Check("angle delta wraps", Near(ArenaMath.AngleDelta(170, -170), 20));
        }

        // ------------------------------------------------------------ one match, narrated

        private static void ShowMatch(int seed)
        {
            Console.WriteLine();
            Console.WriteLine($"== Match, seed {seed}: Skirmisher (R0) vs Brawler (R1)");
            var match = new Match(new ArenaConfig(), seed, new Skirmisher(), new Brawler(), "Skirmisher", "Brawler");
            MatchResult res = match.RunToEnd();

            var keyTypes = new HashSet<SimEventType>
            {
                SimEventType.PartDestroyed, SimEventType.PartCritical, SimEventType.RobotOut, SimEventType.PickupCollected,
                SimEventType.RepairStarted, SimEventType.BotError, SimEventType.MatchEnded,
            };
            foreach (SimEvent e in match.Events.Where(e => keyTypes.Contains(e.Type)).Take(60))
                Console.WriteLine("   " + e);

            Console.WriteLine($"   Result: {(res.Winner < 0 ? "draw" : match.Robots[res.Winner].Name)} — {res.Reason} at {res.Seconds:0.0}s");
            foreach (Robot rb in match.Robots)
            {
                string parts = string.Join("  ", rb.Parts.Where(p => p.Mounted).Select(p => $"{Short(p.Id)} {p.Health:0}/{p.MaxHealth:0} a{p.Armor:0.#}"));
                Console.WriteLine($"   {rb.Name,-10} E{rb.Energy,5:0.0}  {parts}");
            }
            PrintStats(match.Events, "   ");
        }

        // ------------------------------------------------------------ determinism

        private static void CheckDeterminism(int seed)
        {
            Console.WriteLine();
            Console.WriteLine("== Determinism");
            ulong Run(int sd)
            {
                var m = new Match(new ArenaConfig(), sd, new Skirmisher(), new Brawler());
                m.RunToEnd();
                return m.StateHash();
            }
            ulong h1 = Run(seed), h2 = Run(seed), h3 = Run(seed + 1);
            Console.WriteLine($"   seed {seed}: {h1:X16}, again: {h2:X16}, seed {seed + 1}: {h3:X16}");
            Check("same seed gives identical match", h1 == h2);
            Check("different seed gives a different match", h1 != h3);
        }

        // ------------------------------------------------------------ batch

        /// <summary>Every arena, every matchup (including mirrors): spawns clear of cover, and how the fights go.</summary>
        private static void RadarCoverCheck()
        {
            Console.WriteLine();
            Console.WriteLine("=== Radar vs cover ===");
            ArenaLayout wall = null;
            foreach (ArenaLayout l in ArenaLayouts.All) if (l.Name == "The Wall") wall = l;
            foreach (bool through in new[] { true, false })
            {
                var cfg = new ArenaConfig { RadarSeesThroughCover = through };
                wall.ApplyTo(cfg);
                var m = new Match(cfg, 1, new Skirmisher(), new Brawler());
                bool sees = m.InRadarCone(m.Robots[0], m.Robots[1].Position, 5000f, out _, out _);
                Check(through ? "radar sees through the wall when the toggle is on" : "wall blocks radar when the toggle is off", sees == through);
            }
        }

        private static void ArenaSweep(int perPairing, bool radarThroughCover)
        {
            Console.WriteLine();
            Console.WriteLine($"=== Arena sweep (radar through cover: {(radarThroughCover ? "ON" : "OFF")}) ===");
            Func<IBot>[] makers = { () => new Skirmisher(), () => new Brawler() };
            string[] names = { "Skirmisher", "Brawler" };
            foreach (ArenaLayout layout in ArenaLayouts.All)
            {
                var cfg = new ArenaConfig { RadarSeesThroughCover = radarThroughCover };
                layout.ApplyTo(cfg);
                bool clear = true;
                foreach ((float x, float y) in new[] { (layout.Spawn0X, layout.Spawn0Y), (layout.Spawn1X, layout.Spawn1Y) })
                    foreach (CoverSpec c in cfg.Cover)
                        if (x > c.MinX - cfg.CollisionRadius && x < c.MaxX + cfg.CollisionRadius && y > c.MinY - cfg.CollisionRadius && y < c.MaxY + cfg.CollisionRadius) clear = false;
                Check($"{layout.Name}: spawns clear of cover", clear);

                int ko = 0, draws = 0, timeouts = 0, matches = 0;
                float totalTime = 0f;
                var wins = new int[2];
                for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                for (int i = 0; i < perPairing; i++)
                {
                    var m = new Match(cfg, 500 + i, makers[a](), makers[b](), names[a], names[b]);
                    m.RunToEnd();
                    matches++;
                    totalTime += m.Time;
                    if (m.Result.Winner < 0) draws++;
                    else if (a != b) wins[m.Result.Winner == 0 ? a : b]++;
                    if (m.Time >= cfg.MaxMatchSeconds - 0.01f) timeouts++;
                    else if (m.Result.Winner >= 0) ko++;
                }
                Console.WriteLine($"  {layout.Name,-12} {matches} matches  avg {totalTime / matches,5:0.0}s  knockouts {ko}  timeouts {timeouts}  draws {draws}  | Skirmisher {wins[0]} - Brawler {wins[1]} (cross matchups)");
            }
        }

        private static void Batch(int count)
        {
            Console.WriteLine();
            Console.WriteLine($"== Batch: {count} matches, sides swapped every other match");
            int skWins = 0, brWins = 0, draws = 0, errors = 0;
            var durations = new List<float>();
            var allEvents = new List<SimEvent>();
            var reasons = new Dictionary<string, int>();

            for (int i = 0; i < count; i++)
            {
                bool swap = i % 2 == 1;
                IBot sk = new Skirmisher(), br = new Brawler();
                var m = swap ? new Match(new ArenaConfig(), 100 + i, br, sk) : new Match(new ArenaConfig(), 100 + i, sk, br);
                MatchResult res = m.RunToEnd();
                int skIndex = swap ? 1 : 0;
                if (res.Winner < 0) draws++;
                else if (res.Winner == skIndex) skWins++;
                else brWins++;
                durations.Add(res.Seconds);
                allEvents.AddRange(m.Events);
                errors += m.Events.Count(e => e.Type == SimEventType.BotError);
                string kind = res.Reason.StartsWith("time up") ? "time up" : "knockout";
                reasons[kind] = reasons.TryGetValue(kind, out int k) ? k + 1 : 1;
            }

            Console.WriteLine($"   Skirmisher {skWins} wins, Brawler {brWins} wins, {draws} draws");
            Console.WriteLine($"   Endings: {string.Join(", ", reasons.Select(kv => $"{kv.Key} {kv.Value}"))}");
            Console.WriteLine($"   Duration: avg {durations.Average():0.0}s, min {durations.Min():0.0}s, max {durations.Max():0.0}s");
            PrintStats(allEvents, "   ", count);
            Check("no bot errors", errors == 0);
            Check("matches end in knockouts at least sometimes", reasons.ContainsKey("knockout"));
        }

        /// <summary>Dev aid: 20 matches between two samples on every arena, with combined stats from the first bot's side.</summary>
        private static void Duel(string a, string b)
        {
            IBot Make(string n) => n switch { "Brawler" => new Brawler(), "Skirmisher" => new Skirmisher(), "Dart" => new Dart(), "Titan" => new Titan(), _ => (IBot)new Sniper() };
            int wins = 0, total = 0;
            var ev = new List<SimEvent>();
            foreach (ArenaLayout l in ArenaLayouts.All)
            for (int seed = 0; seed < 4; seed++)
            {
                var cfg = new ArenaConfig(); l.ApplyTo(cfg);
                var m = new Match(cfg, 900 + seed, Make(a), Make(b), a, b);
                m.RunToEnd(); total++;
                if (m.Result.Winner == 0) wins++;
                Console.WriteLine($"   {l.Name,-12} seed {seed}: {(m.Result.Winner < 0 ? "draw" : m.Robots[m.Result.Winner].Name)} - {m.Result.Reason} at {m.Result.Seconds:0}s");
                ev.AddRange(m.Events.Where(e => (e.Type == SimEventType.Fired && e.Robot == 0) || ((e.Type == SimEventType.Hit || e.Type == SimEventType.Ricochet) && e.Robot == 1) || (e.Type != SimEventType.Fired && e.Type != SimEventType.Hit && e.Type != SimEventType.Ricochet && e.Robot == 1)));
            }
            Console.WriteLine($"{a} won {wins}/{total}. {a}'s shots and damage to {b}:");
            PrintStats(ev, "   ", total);
        }

        private static void PrintStats(IReadOnlyList<SimEvent> ev, string indent, int matches = 1)
        {
            string per = matches > 1 ? " per match" : "";
            float N(int x) => (float)x / matches;
            foreach (WeaponType w in new[] { WeaponType.MainGun, WeaponType.MachineGun })
            {
                int fired = ev.Count(e => e.Type == SimEventType.Fired && e.Weapon == w);
                var hits = ev.Where(e => e.Type == SimEventType.Hit && e.Weapon == w).ToList();
                int rics = ev.Count(e => e.Type == SimEventType.Ricochet && e.Weapon == w);
                float dmg = hits.Sum(e => e.Value);
                int zero = hits.Count(e => e.Value <= 0f);
                Console.WriteLine($"{indent}{w,-10}: {N(fired),6:0.#} shots{per}, {N(hits.Count + rics),6:0.#} hits ({(fired > 0 ? (hits.Count + rics) * 100f / fired : 0):0}%), " +
                                  $"{N(rics):0.#} ricochets, {N(zero):0.#} stopped by armor, {N((int)dmg):0} damage{per}");
            }
            var destroyed = ev.Where(e => e.Type == SimEventType.PartDestroyed).GroupBy(e => e.Part)
                .Select(g => $"{Short(g.Key)} {N(g.Count()):0.##}");
            Console.WriteLine($"{indent}Parts destroyed{per}: {string.Join(", ", destroyed)}");
            int pickups = ev.Count(e => e.Type == SimEventType.PickupCollected);
            int repairs = ev.Count(e => e.Type == SimEventType.RepairStarted);
            Console.WriteLine($"{indent}Pickups collected{per}: {N(pickups):0.#}, repairs started{per}: {N(repairs):0.#}");
            Console.WriteLine($"{indent}Sitting ducks{per}: {N(ev.Count(e => e.Type == SimEventType.SittingDuck)):0.##}");
        }

        private static string Short(PartId id)
        {
            switch (id)
            {
                case PartId.TreadLeft: return "TrL";
                case PartId.TreadRight: return "TrR";
                case PartId.FrontHull: return "FHull";
                case PartId.RearHull: return "RHull";
                case PartId.MainGun: return "Main";
                case PartId.MachineGun: return "MG";
                case PartId.SecondMainGun: return "Main2";
                default: return "Radar";
            }
        }

        private static bool Near(float a, float b) => MathF.Abs(a - b) < 0.01f;

        private static void Check(string name, bool ok)
        {
            Console.WriteLine($"   [{(ok ? "PASS" : "FAIL")}] {name}");
            if (!ok) _failures++;
        }
    }
}
