using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Settings;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>Game settings as text (settings assets, server files): the format, the slots, and a server using its files.</summary>
    public static class SettingsChecks
    {
        /// <summary>Every setting the Inspector shows has a tooltip, and every tooltip belongs to a setting.</summary>
        private static void Tips(Action<string, bool> check)
        {
            var missing = new List<string>();
            var used = new HashSet<string>();
            void Walk(Type t, ICollection<string> skip)
            {
                foreach (System.Reflection.FieldInfo f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                {
                    if (f.IsInitOnly || (skip != null && skip.Contains(f.Name))) continue;
                    string key = t.Name + "." + f.Name;
                    if (SettingTips.For(t.Name, f.Name) == null) missing.Add(key); else used.Add(key);
                    Type ft = f.FieldType;
                    if (ft.IsClass && ft != typeof(string) && !ft.IsGenericType && !ft.IsArray && ft.Namespace != null && ft.Namespace.StartsWith("Coachbots")) Walk(ft, null);
                }
            }
            Walk(typeof(ArenaConfig), GameSettings.Arena.PerRoom);
            Walk(typeof(SalvoConfig), GameSettings.Salvo.PerRoom);
            Walk(typeof(Coachbots.Punch.PunchConfig), GameSettings.Punch.PerRoom);
            Walk(typeof(Coachbots.Punch.PunchSpec), null); // the punch list's elements (lists aren't walked)
            var orphans = SettingTips.All.Keys.Where(k => !used.Contains(k)).ToList();
            check($"every setting has a tooltip ({used.Count}){(missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : "")}", missing.Count == 0);
            check($"every tooltip belongs to a setting{(orphans.Count > 0 ? "; not a setting: " + string.Join(", ", orphans) : "")}", orphans.Count == 0);

            // Groups: every shown setting in exactly one, and no group naming a setting that doesn't exist.
            var problems = new List<string>();
            foreach ((Type t, ICollection<string> skip) in new (Type, ICollection<string>)[] { (typeof(ArenaConfig), GameSettings.Arena.PerRoom), (typeof(SalvoConfig), GameSettings.Salvo.PerRoom), (typeof(Coachbots.Punch.PunchConfig), GameSettings.Punch.PerRoom) })
            {
                var shown = SettingsText.Fields(t, skip).Select(f => f.Name).ToHashSet();
                var listed = SettingGroups.All[t.Name].SelectMany(g => g.Fields).ToList();
                problems.AddRange(listed.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => $"{t.Name}.{g.Key} is in two groups"));
                problems.AddRange(listed.Where(n => !shown.Contains(n)).Select(n => $"{t.Name}.{n} is grouped but isn't a setting"));
                problems.AddRange(shown.Where(n => !listed.Contains(n)).Select(n => $"{t.Name}.{n} is in no group"));
                foreach (SettingGroups.Group g in SettingGroups.Ordered(t, skip))
                    if (!g.Fields.Select(f => f.Name).SequenceEqual(g.Fields.Select(f => f.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))) problems.Add($"{g.Name} isn't alphabetical");
            }
            check($"every setting is in exactly one group, alphabetical inside it{(problems.Count > 0 ? ": " + string.Join("; ", problems) : "")}", problems.Count == 0);
            string arenaText = SettingsText.Write(new ArenaConfig(), null, null, GameSettings.Arena.PerRoom);
            check("the settings files show the groups as comment headings, and read back unchanged",
                arenaText.Contains("// ---- Movement ----") && arenaText.IndexOf("\"Acceleration\"") < arenaText.IndexOf("\"TopSpeed\""));
        }

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== Game settings (text files and the settings in force)");
            try { Offline(check); Tips(check); Punch(check); }
            finally
            {
                GameSettings.Arena.UseLocal(null, typeof(ArenaConfig)); GameSettings.Salvo.UseLocal(null, typeof(SalvoConfig)); GameSettings.Punch.UseLocal(null, typeof(Coachbots.Punch.PunchConfig));
                GameSettings.Arena.ClearRemote(); GameSettings.Salvo.ClearRemote(); GameSettings.Punch.ClearRemote();
            }
        }

        /// <summary>Punch!'s settings: written out and read back whole (the punch list included), and the asset's values reach every new fight.</summary>
        private static void Punch(Action<string, bool> check)
        {
            var d = GameSettings.Bare(() => new Coachbots.Punch.PunchConfig());
            string text = SettingsText.Write(d, d, GameSettings.Header(GameSettings.Punch), GameSettings.Punch.PerRoom);
            var back = GameSettings.Bare(() => new Coachbots.Punch.PunchConfig { BreakSeconds = 1f, DamageScale = 9f });
            back.Punches[0].Damage = 99f;
            var problems = new List<string>();
            SettingsText.Apply(SettingsText.Parse(text, out _), back, problems, GameSettings.Punch.PerRoom);
            int n = SettingsText.Fields(typeof(Coachbots.Punch.PunchConfig)).Count;
            check($"every Punch! setting writes out and reads back unchanged ({n} entries, the punch list included)",
                problems.Count == 0 && SettingsText.Differences(back, d).Count == 0 && text.Contains("// ---- Orders and voice ----"));
            List<string> used = GameSettings.Punch.UseLocal("{ \"BreakSeconds\": 25, \"FighterVoiceSpeed\": 2 }", typeof(Coachbots.Punch.PunchConfig));
            var live = new Coachbots.Punch.PunchConfig();
            var match = new Coachbots.Punch.PunchMatch(new Coachbots.Punch.PunchConfig(), 1, new Coachbots.Punch.PunchOrders(), new Coachbots.Punch.PunchOrders());
            check($"the Punch! Settings asset's values reach every new fight (break {live.BreakSeconds} s, voice x{live.FighterVoiceSpeed})",
                used.Count == 0 && live.BreakSeconds == 25f && live.FighterVoiceSpeed == 2f && match.Config.BreakSeconds == 25f && live.RoundSeconds == d.RoundSeconds);
            GameSettings.Punch.UseLocal(null, typeof(Coachbots.Punch.PunchConfig));
        }

        private static void Offline(Action<string, bool> check)
        {
            // Every setting written out reads back to the same values, for both games.
            var arena = GameSettings.Bare(() => new ArenaConfig());
            var salvo = GameSettings.Bare(() => new SalvoConfig());
            string arenaText = SettingsText.Write(arena, arena, GameSettings.Header(GameSettings.Arena), GameSettings.Arena.PerRoom);
            string salvoText = SettingsText.Write(salvo, salvo, GameSettings.Header(GameSettings.Salvo), GameSettings.Salvo.PerRoom);
            var arenaBack = GameSettings.Bare(() => new ArenaConfig());
            arenaBack.TopSpeed = 1f; arenaBack.MainGun.Damage = 1f; arenaBack.StandardChassis.Name = "x";
            var problems = new List<string>();
            SettingsText.Apply(SettingsText.Parse(arenaText, out _), arenaBack, problems, GameSettings.Arena.PerRoom);
            var salvoBack = GameSettings.Bare(() => new SalvoConfig { Gravity = 1f, PriceNuke = 1 });
            SettingsText.Apply(SettingsText.Parse(salvoText, out _), salvoBack, problems, GameSettings.Salvo.PerRoom);
            int arenaCount = SettingsText.Fields(typeof(ArenaConfig), GameSettings.Arena.PerRoom).Count, salvoCount = SettingsText.Fields(typeof(SalvoConfig), GameSettings.Salvo.PerRoom).Count;
            check($"every setting writes out and reads back unchanged ({arenaCount} arena, {salvoCount} SALVO entries; nested groups included)",
                problems.Count == 0 && SettingsText.Differences(arenaBack, arena).Count == 0 && SettingsText.Differences(salvoBack, salvo).Count == 0);
            check("per-room and per-arena choices stay out of the files (cover, spawns, teams, drones; SALVO's rounds)",
                !arenaText.Contains("\"Cover\"") && !arenaText.Contains("\"Spawn0X\"") && !arenaText.Contains("\"TeamMode\"") && !salvoText.Contains("\"BestOf\"") && arenaText.StartsWith("// Coachbots arena settings."));

            // A hand-edited file: comments, trailing commas, a few lines only, a nested group, mistakes.
            const string edited = @"// my server
{
  ""ShotClockSeconds"": 20, // longer to talk
  ""Gravity"": 250.5,
  /* a block comment */
  ""PriceNuke"": 1_500,
  ""NoSuchSetting"": 3,
  ""MaxStack"": ""lots"",
  ""BestOf"": 5,
}";
            problems.Clear();
            var e = GameSettings.Bare(() => new SalvoConfig());
            SettingsText.Apply(SettingsText.Parse(edited, out string err), e, problems, GameSettings.Salvo.PerRoom);
            check($"a hand-edited file applies only its own lines and reports its mistakes ({problems.Count}: {string.Join(" | ", problems)})",
                err == null && e.ShotClockSeconds == 20f && e.Gravity == 250.5f && e.PriceNuke == 1500 && e.MaxStack == salvo.MaxStack && e.BestOf == 1 && e.StartingMoney == salvo.StartingMoney
                && problems.Count == 3 && problems.Any(p => p.Contains("unknown setting \"NoSuchSetting\"") && p.StartsWith("line 7"))
                && problems.Any(p => p.Contains("\"MaxStack\" should be a whole number") || p.Contains("\"MaxStack\" should be a number")) && problems.Any(p => p.Contains("\"BestOf\" is chosen per room")));
            var nested = GameSettings.Bare(() => new ArenaConfig());
            SettingsText.Apply(SettingsText.Parse("{ \"MainGun\": { \"Damage\": 99 }, \"DartChassis\": { \"Name\": \"Zip\" } }", out _), nested);
            check("a nested group takes just the entries given",
                nested.MainGun.Damage == 99f && nested.MainGun.FireInterval == arena.MainGun.FireInterval && nested.DartChassis.Name == "Zip" && nested.DartChassis.SpeedMultiplier == arena.DartChassis.SpeedMultiplier);
            SettingsText.Parse("{ \"Gravity\": 3,\n \"Wind\" 4 }", out string broken);
            check($"an unreadable file says where (\"{broken}\")", broken != null && broken.StartsWith("line 2"));
            string marked = SettingsText.Write(e, salvo, null, GameSettings.Salvo.PerRoom);
            check("a value that differs from the default says so in the file", marked.Contains("\"ShotClockSeconds\": 20, // default 15"));

            // The slots: every new settings object takes the settings in force; the server's win while connected.
            GameSettings.Salvo.UseLocal("{ \"ShotClockSeconds\": 21 }", typeof(SalvoConfig));
            float local = new SalvoConfig().ShotClockSeconds, bare = GameSettings.Bare(() => new SalvoConfig()).ShotClockSeconds, inRoom = new SalvoConfig { BestOf = 3 }.ShotClockSeconds;
            GameSettings.Salvo.UseRemote("{ \"ShotClockSeconds\": 9 }", typeof(SalvoConfig));
            float remote = new SalvoConfig().ShotClockSeconds;
            GameSettings.Salvo.ClearRemote();
            float back = new SalvoConfig().ShotClockSeconds;
            List<string> bad = GameSettings.Salvo.UseLocal("{ oops", typeof(SalvoConfig));
            float afterBad = new SalvoConfig().ShotClockSeconds;
            GameSettings.Salvo.UseLocal(null, typeof(SalvoConfig));
            check($"new settings take the local settings ({local}), the server's while connected ({remote}), then the local again ({back}); an unreadable file falls back to the defaults ({afterBad})",
                local == 21f && inRoom == 21f && bare == salvo.ShotClockSeconds && remote == 9f && back == 21f && bad.Count == 1 && afterBad == salvo.ShotClockSeconds && new SalvoConfig().ShotClockSeconds == salvo.ShotClockSeconds);
            GameSettings.Arena.UseLocal("{ \"TopSpeed\": 150, \"Cover\": [] }", typeof(ArenaConfig));
            ArenaConfig a = MatchSetup.Config(new MatchSettings { Arena = 0 });
            GameSettings.Arena.UseLocal(null, typeof(ArenaConfig));
            check("arena matches are built from the settings in force (and the layouts still place the cover)", a.TopSpeed == 150f && a.Cover.Count > 0);
        }

    }
}
