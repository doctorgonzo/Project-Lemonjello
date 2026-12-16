using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>Chassis rules (Dart, Titan, Sniper) and the all-bots round-robin.</summary>
    public static class LoadoutChecks
    {
        private static bool Near(float a, float b) => MathF.Abs(a - b) < 0.01f;

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Loadouts");
            var cfg = new ArenaConfig { PickupMinInterval = 999, PickupMaxInterval = 999 };

            // Stats each chassis reports to its bot.
            BotInfo Info(ChassisType t) => new Match(cfg, 1, new ScriptedBot(null), new ScriptedBot(null), chassis0: t).MakeBotInfo(0);
            BotInfo st = Info(ChassisType.Standard), da = Info(ChassisType.Dart), ti = Info(ChassisType.Titan), sn = Info(ChassisType.Sniper);
            check("Standard: both normal guns, normal stats", st.Loadout.HasMainGun && st.Loadout.HasMachineGun && !st.Loadout.HasSecondMainGun
                && Near(st.TopSpeed, cfg.TopSpeed) && Near(st.RadarRange, cfg.RadarRange) && Near(st.MainGun.EnergyCost, cfg.MainGun.EnergyCost));
            check($"Dart: no main gun, speed/accel/turn x1.4 ({da.TopSpeed:0}/{da.Acceleration:0}/{da.TurnRate:0})",
                !da.Loadout.HasMainGun && da.Loadout.HasMachineGun && Near(da.TopSpeed, cfg.TopSpeed * 1.4f)
                && Near(da.Acceleration, cfg.Acceleration * 1.4f) && Near(da.TurnRate, cfg.TurnRate * 1.4f)
                && Near(da.TurretTurnRate, cfg.TurretTurnRate));
            check($"Titan: two main guns, no MG, {ti.MainGun.EnergyCost} energy per shot",
                ti.Loadout.HasMainGun && ti.Loadout.HasSecondMainGun && !ti.Loadout.HasMachineGun && ti.Loadout.MainGunCount == 2
                && Near(ti.MainGun.EnergyCost, cfg.MainGun.EnergyCost * 1.5f) && Near(ti.TopSpeed, cfg.TopSpeed));
            check($"Sniper: radar x1.6 ({sn.RadarRange:0})", Near(sn.RadarRange, cfg.RadarRange * 1.6f) && sn.Loadout.HasMainGun && sn.Loadout.HasMachineGun);
            check("bots can look up any chassis", st.LoadoutOf(ChassisType.Titan).HasSecondMainGun && !sn.LoadoutOf(ChassisType.Dart).HasMainGun);

            // Parts and armor on the robots themselves.
            var parts = new Match(cfg, 1, new ScriptedBot(null), new ScriptedBot(null), chassis0: ChassisType.Dart, chassis1: ChassisType.Titan);
            Robot dart = parts.Robots[0], titan = parts.Robots[1];
            check($"Dart machine gun wears armor x4 ({da.MachineGun.ArmorWear:0.##} per hit)", Near(da.MachineGun.ArmorWear, cfg.MachineGun.ArmorWear * 4f) && Near(st.MachineGun.ArmorWear, cfg.MachineGun.ArmorWear));
            check("Dart armor x0.6 on every part, same health", dart.Parts.Where(p => p.Mounted).All(p => Near(p.MaxArmor, cfg.SpecFor(p.Id).Armor * 0.6f) && Near(p.MaxHealth, cfg.SpecFor(p.Id).Health)));
            check("Dart has no main gun part, Titan no machine gun part",
                !dart.Part(PartId.MainGun).Mounted && !dart.Part(PartId.SecondMainGun).Mounted && !titan.Part(PartId.MachineGun).Mounted && titan.Part(PartId.SecondMainGun).Mounted);
            var snM = new Match(cfg, 1, new ScriptedBot(null), new ScriptedBot(null), chassis0: ChassisType.Sniper);
            check("Sniper armor x0.85", Near(snM.Robots[0].Part(PartId.FrontHull).MaxArmor, cfg.FrontHull.Armor * 0.85f));
            check("Titan armor x1.25", titan.Parts.Where(p => p.Mounted).All(p => Near(p.MaxArmor, cfg.SpecFor(p.Id).Armor * 1.25f)));
            check("unmounted parts don't count toward integrity", Near(titan.Integrity, 1f) && Near(dart.Integrity, 1f));

            // Movement and radar in play.
            float topSpeed = 0f, stillRadar = 0f;
            var m = new Match(cfg, 2, new ScriptedBot((s, c) => { c.Throttle = 1; c.Turn = 0.2f; topSpeed = MathF.Max(topSpeed, s.Speed); }),
                new ScriptedBot((s, c) => { c.Throttle = 0; stillRadar = s.RadarRange; }), chassis0: ChassisType.Dart, chassis1: ChassisType.Sniper);
            for (int i = 0; i < 60 * 6; i++) m.Step();
            check($"Dart reaches {cfg.TopSpeed * 1.4f:0} speed ({topSpeed:0})", MathF.Abs(topSpeed - cfg.TopSpeed * 1.4f) < 0.5f);
            check($"Sniper radar while still = {cfg.RadarRange * 1.6f * cfg.RadarStillRangeMultiplier:0} ({stillRadar:0})", MathF.Abs(stillRadar - cfg.RadarRange * 1.6f * cfg.RadarStillRangeMultiplier) < 1f);

            // Absent weapons do nothing.
            foreach ((ChassisType t, bool main, bool mg, bool second, string what) in new[]
            {
                (ChassisType.Dart, true, false, false, "Dart main gun"),
                (ChassisType.Titan, false, true, false, "Titan machine gun"),
                (ChassisType.Standard, false, false, true, "Standard second main gun"),
                (ChassisType.Sniper, false, false, true, "Sniper second main gun"),
            })
            {
                bool reportedReady = false;
                var shooter = new ScriptedBot((s, c) =>
                {
                    c.FireMainGun = main; c.FireMachineGun = mg; c.FireSecondMainGun = second;
                    reportedReady |= main && s.MainGunReady || mg && s.MachineGunReady || second && s.SecondMainGunReady;
                });
                var am = new Match(cfg, 3, shooter, new ScriptedBot(null), chassis0: t);
                float e0 = am.Robots[0].Energy;
                for (int i = 0; i < 120; i++) am.Step();
                int fired = am.Events.Count(e => e.Type == SimEventType.Fired && e.Robot == 0);
                check($"firing the absent {what} does nothing (shots {fired}, energy {e0:0} -> {am.Robots[0].Energy:0}, ready {reportedReady})",
                    fired == 0 && am.Robots[0].Energy == e0 && !reportedReady);
            }

            // Titan: 4.5 energy per shot, separate triggers and reloads.
            int tick = 0;
            var titanBot = new ScriptedBot((s, c) =>
            {
                tick++;
                if (tick == 1) c.FireMainGun = true;          // one barrel
                if (tick == 3) c.FireSecondMainGun = true;    // other barrel while the first reloads
                if (tick == 5) { c.FireMainGun = true; c.FireSecondMainGun = true; } // both reloading: nothing
            });
            var tm = new Match(cfg, 4, titanBot, new ScriptedBot(null), chassis0: ChassisType.Titan);
            float start = tm.Robots[0].Energy;
            tm.Step();
            float afterOne = tm.Robots[0].Energy;
            for (int i = 0; i < 5; i++) tm.Step();
            var fires = tm.Events.Where(e => e.Type == SimEventType.Fired && e.Robot == 0).ToList();
            check($"Titan main-gun shot costs {cfg.MainGun.EnergyCost * 1.5f} energy ({start - afterOne:0.##})", Near(start - afterOne, cfg.MainGun.EnergyCost * 1.5f));
            check($"Titan barrels fire on their own triggers and reloads ({fires.Count} shots: {string.Join(", ", fires.Select(f => f.Part))})",
                fires.Count == 2 && fires[0].Part == PartId.MainGun && fires[1].Part == PartId.SecondMainGun && fires.All(f => f.Weapon == WeaponType.MainGun)
                && Near(start - tm.Robots[0].Energy, cfg.MainGun.EnergyCost * 3f));
            var low = new Match(cfg, 4, new ScriptedBot((s, c) => { c.FireMainGun = true; c.FireSecondMainGun = true; }), new ScriptedBot(null), chassis0: ChassisType.Titan);
            low.Robots[0].Energy = 6f;
            low.Step();
            check("Titan with 6 energy can fire only one barrel", low.Events.Count(e => e.Type == SimEventType.Fired) == 1 && Near(low.Robots[0].Energy, 1.5f));

            // Bots pick their chassis; the enemy's chassis shows on radar.
            ChassisType seen = ChassisType.Standard;
            var watcher = new ScriptedBot((s, c) => { c.RadarTurn = 1; foreach (RadarContact k in s.Contacts) seen = k.Chassis; });
            var pick = new Match(cfg, 5, watcher, new Titan());
            for (int i = 0; i < 120; i++) pick.Step();
            check("a bot's declared chassis is used", pick.Robots[1].Chassis == ChassisType.Titan && new Match(cfg, 1, new Dart(), new Sniper()).Robots.Select(r => r.Chassis).SequenceEqual(new[] { ChassisType.Dart, ChassisType.Sniper }));
            check($"radar contacts report the enemy's chassis ({seen})", seen == ChassisType.Titan);
            check("bots without IChassisChoice get Standard", new Match(cfg, 1, new Brawler(), new Skirmisher()).Robots.All(r => r.Chassis == ChassisType.Standard));
        }

        /// <summary>Every sample against every other, on every arena, sides swapped. Prints the win matrix.</summary>
        public static void RoundRobin(Action<string, bool> check, int seedsPerArena)
        {
            Console.WriteLine();
            Console.WriteLine($"=== Round-robin: every pair, {ArenaLayouts.All.Count} arenas x {seedsPerArena} seeds x both sides ===");
            string[] names = { "Brawler", "Skirmisher", "Dart", "Titan", "Sniper" };
            Func<IBot>[] makers = { () => new Brawler(), () => new Skirmisher(), () => new Dart(), () => new Titan(), () => new Sniper() };
            int n = names.Length;
            var wins = new int[n, n];
            var games = new int[n, n];
            int errors = 0, overruns = 0, ghostHits = 0, ko = 0, total = 0;
            float seconds = 0f;
            for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
            foreach (ArenaLayout layout in ArenaLayouts.All)
            for (int seed = 0; seed < seedsPerArena; seed++)
            for (int side = 0; side < 2; side++)
            {
                var cfg = new ArenaConfig();
                layout.ApplyTo(cfg);
                int i0 = side == 0 ? a : b, i1 = side == 0 ? b : a;
                var m = new Match(cfg, 900 + seed, makers[i0](), makers[i1](), names[i0], names[i1]);
                m.RunToEnd();
                total++; seconds += m.Time;
                if (m.Result.Seconds < cfg.MaxMatchSeconds - 0.01f && m.Result.Winner >= 0) ko++;
                games[a, b]++; games[b, a]++;
                if (m.Result.Winner >= 0)
                {
                    int w = m.Result.Winner == 0 ? i0 : i1;
                    wins[w, w == a ? b : a]++;
                }
                errors += m.Events.Count(e => e.Type == SimEventType.BotError && e.Value == 0f);
                overruns += m.Robots.Sum(r => r.BudgetOverruns);
                ghostHits += m.Events.Count(e => (e.Type == SimEventType.Hit || e.Type == SimEventType.Ricochet) && !m.Robots[e.Robot].Part(e.Part).Mounted);
            }

            Console.WriteLine("   Wins of the row bot against the column bot (out of " + games[0, 1] + "):");
            Console.WriteLine("   " + "".PadRight(11) + string.Concat(names.Select(x => x.PadLeft(11))) + "     total");
            for (int r = 0; r < n; r++)
            {
                int tw = 0, tg = 0;
                string row = "";
                for (int c = 0; c < n; c++)
                {
                    if (r == c) { row += "-".PadLeft(11); continue; }
                    row += wins[r, c].ToString().PadLeft(11);
                    tw += wins[r, c]; tg += games[r, c];
                }
                Console.WriteLine($"   {names[r],-11}{row}   {tw * 100f / tg,5:0}%");
            }
            Console.WriteLine($"   {total} matches, avg {seconds / total:0.0}s, knockouts {ko}");
            check("round-robin: no bot crashes", errors == 0);
            check($"round-robin: no budget overruns ({overruns})", overruns == 0);
            check($"round-robin: unmounted parts are never hit ({ghostHits})", ghostHits == 0);
            bool everyoneWins = true;
            for (int r = 0; r < n; r++)
            {
                int tw = 0;
                for (int c = 0; c < n; c++) if (r != c) tw += wins[r, c];
                if (tw == 0) everyoneWins = false;
            }
            check("round-robin: every bot wins some matches", everyoneWins);
        }
    }
}
