using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Coachbots.Dev
{
    /// <summary>
    /// The check sections, which game mode each belongs to, and which code each one covers, so a run can test only what
    /// changed (designer, 2026-12-17: "only test the game mode we're working on, and only the sections we touched").
    ///
    ///   SimRunner list                  every section, its mode and what it watches
    ///   SimRunner punch nav ...        just those sections
    ///   SimRunner mode arena            every section of one mode (arena, salvo, punch, tutorial, shared)
    ///   SimRunner changed [base]        only the sections whose code changed since base (default: the last commit),
    ///                                   counting uncommitted and new files
    ///   SimRunner                       everything, including the slow sweeps
    /// </summary>
    public static partial class Program
    {
        private const string S = "Coachbots/Assets/Coachbots/Scripts/";
        private const string D = "Coachbots.Dev/";
        private const string R = "Coachbots.Dev/SimRunner/";

        private sealed class Section
        {
            public string Name, Mode, What;
            public Action Run;
            public string[] Watches;
        }

        private static readonly Section[] Sections =
        {
            // --- Arena (the robot game) ---
            new Section { Name = "core", Mode = "arena", What = "rules, loadouts, the bot sandbox, viewer logic, sim sanity",
                Run = () => { RunChecks(); RuleChecks.Run(Check); LoadoutChecks.Run(Check); SandboxChecks.Run(Check); ViewerLogicChecks.Run(Check); },
                Watches = new[] { S + "Sim/", S + "Api/", D + "Coachbots.Api/", S + "Bots/", S + "Viewer/", R + "RuleChecks.cs", R + "LoadoutChecks.cs", R + "SandboxChecks.cs", R + "ViewerLogicChecks.cs" } },
            new Section { Name = "nav", Mode = "arena", What = "navigation: routes, flanking, cover finding",
                Run = () => NavChecks.Run(Check),
                Watches = new[] { S + "Sim/Navigator.cs", S + "Sim/ArenaLayouts.cs", S + "Sim/Cover.cs", S + "Sim/Geometry.cs", R + "NavChecks.cs" } },
            new Section { Name = "orders", Mode = "arena", What = "coaching orders and their translation",
                Run = () => OrderChecks.Run(Check),
                Watches = new[] { D + "Coach/", S + "Sim/OrderButtons.cs", S + "Sim/CpuCoach.cs", R + "OrderChecks.cs", R + "CoachTrial.cs" } },
            new Section { Name = "multi", Mode = "arena", What = "3+ robot and team matches, drones",
                Run = () => MultiChecks.Run(Check),
                Watches = new[] { S + "Sim/Match.cs", S + "Sim/Robot.cs", S + "Sim/Drone.cs", R + "MultiChecks.cs" } },
            new Section { Name = "search", Mode = "arena", What = "sample bots hunting with no enemy in sight",
                Run = () => SearchChecks.Run(Check),
                Watches = new[] { S + "Bots/", S + "Sim/Navigator.cs", S + "Sim/ArenaLayouts.cs", R + "SearchChecks.cs" } },
            new Section { Name = "cover", Mode = "arena", What = "destructible cover, shooting through and around it",
                Run = () => CoverChecks.Run(Check),
                Watches = new[] { S + "Sim/Cover.cs", S + "Sim/Navigator.cs", S + "Sim/ArenaLayouts.cs", S + "Sim/Geometry.cs", S + "Sim/DamageModel.cs", R + "CoverChecks.cs" } },
            new Section { Name = "abilities", Mode = "arena", What = "abilities and their effects",
                Run = () => AbilityChecks.Run(Check),
                Watches = new[] { S + "Sim/Robot.cs", S + "Sim/DamageModel.cs", S + "Sim/Drone.cs", R + "AbilityChecks.cs" } },
            new Section { Name = "tactics", Mode = "arena", What = "team tactics",
                Run = () => TacticsChecks.Run(Check),
                Watches = new[] { S + "Sim/Tactics.cs", R + "TacticsChecks.cs" } },
            new Section { Name = "net", Mode = "arena", What = "online matches: server, streaming, rooms, coaching online",
                Run = () => NetChecks.Run(Check),
                Watches = new[] { S + "Net/", D + "Server/", D + "CoachHost/", R + "NetChecks.cs", R + "NetChecks.Abilities.cs", R + "NetChecks.Coach.cs", R + "NetChecks.Hosting.cs", R + "NetChecks.Orders.cs", R + "NetChecks.Rematch.cs", R + "NetChecks.Server.cs", R + "NetChecks.Tactics.cs" } },
            new Section { Name = "updates", Mode = "arena", What = "server update checks",
                Run = () => NetChecks.RunUpdates(Check),
                Watches = new[] { D + "Server/", R + "NetChecks.Updates.cs" } },
            new Section { Name = "local-ai", Mode = "arena", What = "local AI coaching",
                Run = () => NetChecks.RunLocalAi(Check),
                Watches = new[] { D + "Server/LocalAi.cs", S + "Net/LocalAiClient.cs", S + "Viewer/CoachLink.cs", R + "NetChecks.LocalAi.cs" } },
            new Section { Name = "zone-log", Mode = "arena", What = "the server's zone log",
                Run = () => ZoneLogChecks.Run(Check),
                Watches = new[] { D + "Server/ZoneLog.cs", R + "ZoneLogChecks.cs" } },

            // --- SALVO ---
            new Section { Name = "salvo", Mode = "salvo", What = "SALVO rounds, series, crews, viewer models",
                Run = () => { SalvoChecks.Run(Check); SalvoSeriesChecks.Run(Check); SalvoCrewChecks.Run(Check); SalvoViewerChecks.Run(Check); },
                Watches = new[] { S + "Salvo/", S + "SalvoViewer/", R + "SalvoChecks.cs", R + "SalvoSeriesChecks.cs", R + "SalvoCrewChecks.cs", R + "SalvoViewerChecks.cs", R + "HostSalvoTranslator.cs", D + "Coach/Salvo" } },
            new Section { Name = "salvo-net", Mode = "salvo", What = "SALVO online",
                Run = () => { NetChecks.RunSalvo(Check); NetChecks.RunSettings(Check); },
                Watches = new[] { S + "Salvo/", D + "Server/", R + "NetChecks.Salvo.cs" } },

            // --- Punch! (boxing by voice) ---
            new Section { Name = "punch", Mode = "punch", What = "Punch!: the boxing fight sim",
                Run = () => PunchChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchChecks.cs" } },
            new Section { Name = "punch-net", Mode = "punch", What = "Punch! online: the client's copy of the fight, rooms, both corners heard",
                Run = () => NetChecks.RunPunch(Check),
                Watches = new[] { S + "Net/PunchProtocol.cs", S + "Net/Protocol.cs", D + "Server/PunchRoom.cs", D + "Server/Lobby.cs", R + "NetChecks.Punch.cs" } },
            new Section { Name = "punch-view", Mode = "punch", What = "Punch!: the wireframe view (poses, camera, hidden lines, whole fights rendered)",
                Run = () => PunchViewChecks.Run(Check),
                Watches = new[] { S + "PunchWire/", S + "PunchViewer/", S + "Punch/", R + "PunchViewChecks.cs" } },
            new Section { Name = "punch-crowd", Mode = "punch", What = "Punch!: the crowd (sides, reactions, colours, signs, meeples)",
                Run = () => PunchCrowdChecks.Run(Check),
                Watches = new[] { S + "PunchWire/WireCrowd.cs", S + "PunchWire/WireScene.cs", R + "PunchCrowdChecks.cs" } },
            new Section { Name = "punch-polish", Mode = "punch", What = "Punch!: the coaching report, ringside commentary, the bell, punches and crowd sounds",
                Run = () => PunchPolishChecks.Run(Check),
                Watches = new[] { S + "Punch/", S + "Audio/Sfx.cs", S + "Audio/CrowdBed.cs", R + "PunchPolishChecks.cs" } },
            new Section { Name = "punch-hud", Mode = "punch", What = "Punch!: HUD and screens (fight numbers from the event log, orders card, result headline)",
                Run = () => PunchHudChecks.Run(Check),
                Watches = new[] { S + "Punch/", S + "PunchViewer/", R + "PunchHudChecks.cs" } },
            new Section { Name = "punch-voice", Mode = "punch", What = "Punch!: voice orders (keyword fallback, the AI's wire format)",
                Run = () => PunchVoiceChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchVoiceChecks.cs" } },
            new Section { Name = "punch-defence", Mode = "punch", What = "Punch!: parries, weaving, counters on one punch, stuns and haymakers (phase 9)",
                Run = () => PunchDefenceChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchDefenceChecks.cs" } },
            new Section { Name = "punch-combos", Mode = "punch", What = "Punch!: combinations and single shots (orders, words, balance)",
                Run = () => PunchComboChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchComboChecks.cs" } },
            new Section { Name = "punch-fouls", Mode = "punch", What = "Punch!: dirty moves, the ref, cuts and the doctor (phase 10)",
                Run = () => PunchFoulChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchFoulChecks.cs" } },
            new Section { Name = "punch-bets", Mode = "punch", What = "Punch!: spectator betting, simulated odds, flash bets and settling (phase 11)",
                Run = () => PunchBetChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchBetChecks.cs" } },
            new Section { Name = "punch-house", Mode = "punch", What = "Punch!: the house in the sim: surges, settling, anger, the lift (phase 12)",
                Run = () => PunchHouseChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchHouseChecks.cs" } },
            new Section { Name = "punch-opponents", Mode = "punch", What = "Punch!: the ladder's opponents (each needs its own advice), their corners and barks",
                Run = () => PunchOpponentChecks.Run(Check),
                Watches = new[] { S + "Punch/", R + "PunchOpponentChecks.cs" } },
            new Section { Name = "punch-break", Mode = "punch", What = "Punch!: the corner between rounds (the fighter's report, the stool talk's message, phonemes, the stool pose)",
                Run = () => PunchCornerChecks.Run(Check),
                Watches = new[] { S + "Punch/", S + "PunchWire/WirePose.cs", S + "Audio/Speech.cs", R + "PunchCornerChecks.cs", D + "Coach/PunchCornerTranslator.cs" } },

            // --- Tutorial (scripted against the arena sim, so sim and sample-bot changes can break it) ---
            new Section { Name = "tutorial", Mode = "tutorial", What = "every tutorial lesson plays through",
                Run = () => TutorialChecks.Run(Check),
                Watches = new[] { S + "Tutorial/", S + "Viewer/ArenaViewer.Tutorial.cs", S + "Sim/", S + "Bots/Samples/", R + "TutorialChecks.cs" } },

            // --- Shared by every mode ---
            new Section { Name = "settings", Mode = "shared", What = "game settings, local and online",
                Run = () => { SettingsChecks.Run(Check); NetChecks.RunSettings(Check); },
                Watches = new[] { S + "Punch/PunchConfig.cs", S + "Settings/", S + "GameSettings/", S + "Sim/ArenaConfig.cs", "Coachbots/Assets/Coachbots/Resources/Settings/", R + "SettingsChecks.cs", R + "NetChecks.Settings.cs" } },
            new Section { Name = "audio", Mode = "shared", What = "speech and sound",
                Run = () => AudioChecks.Run(Check, null),
                Watches = new[] { S + "Audio/", R + "AudioChecks.cs" } },

            // --- Slow: never picked by "changed"; run by name before a balance pass ---
            new Section { Name = "sweeps", Mode = "arena", What = "SLOW: sample match, batches, arena sweeps, round-robin (balance numbers)",
                Run = () => { ShowMatch(1); CheckDeterminism(1); Batch(40); RadarCoverCheck(); ArenaSweep(20, true); ArenaSweep(10, false); LoadoutChecks.RoundRobin(Check, 4); },
                Watches = new string[0] },
        };

        /// <summary>Files that need no checks (docs, Unity project settings, the runner's own wiring).</summary>
        private static bool NeedsNoChecks(string path) =>
            path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || path.StartsWith("Coachbots/ProjectSettings/") || path.StartsWith("Coachbots/Packages/")
            || path == R + "Program.cs" || path == R + "Program.Sections.cs" || path.EndsWith(".csproj") || path.EndsWith(".asmdef") || path.StartsWith("Coachbots/Assets/Coachbots/Scenes/");

        /// <summary>Handles list / mode / changed / several section names. Returns false to let Main handle the arguments.</summary>
        private static bool RunSections(string[] args, out int exit)
        {
            exit = 0;
            if (args.Length == 0) return false;
            Section Find(string n) => Sections.FirstOrDefault(s => s.Name == n);

            if (args[0] == "list")
            {
                foreach (var g in Sections.GroupBy(s => s.Mode))
                {
                    Console.WriteLine($"{g.Key}:");
                    foreach (Section s in g) Console.WriteLine($"  {s.Name,-10} {s.What}");
                }
                Console.WriteLine();
                Console.WriteLine("SimRunner <section> [more sections] | mode <mode> | changed [git base] | (nothing: everything)");
                return true;
            }

            List<Section> run;
            if (args[0] == "mode")
            {
                string mode = args.Length > 1 ? args[1] : "";
                run = Sections.Where(s => s.Mode == mode && s.Name != "sweeps").ToList();
                if (run.Count == 0) { Console.WriteLine($"No mode '{mode}'. Modes: {string.Join(", ", Sections.Select(s => s.Mode).Distinct())}"); exit = 2; return true; }
            }
            else if (args[0] == "changed")
            {
                string baseRef = args.Length > 1 ? args[1] : "HEAD";
                List<string> files = ChangedFiles(baseRef, out string error);
                if (files == null) { Console.WriteLine(error); exit = 2; return true; }
                run = new List<Section>();
                var uncovered = new List<string>();
                foreach (string f in files)
                {
                    string p = f.EndsWith(".meta") ? f.Substring(0, f.Length - 5) : f;
                    var hits = Sections.Where(s => s.Watches.Any(w => (p + "/").StartsWith(w, StringComparison.Ordinal))).ToList(); // "/" so a folder's own .meta matches
                    foreach (Section s in hits) if (!run.Contains(s)) run.Add(s);
                    if (hits.Count == 0 && !NeedsNoChecks(p)) uncovered.Add(f);
                }
                run = Sections.Where(run.Contains).ToList(); // in table order
                Console.WriteLine($"{files.Count} changed file(s) since {baseRef}; running: {(run.Count > 0 ? string.Join(", ", run.Select(s => s.Name)) : "nothing")}");
                if (uncovered.Count > 0) Console.WriteLine("Not watched by any section (check these by hand): " + string.Join(", ", uncovered));
                if (run.Count == 0) return true;
            }
            else
            {
                // Only when every argument is a section name (so "audio probe", "duel a b", a seed etc. still reach Main).
                if (!args.All(a => Find(a) != null)) return false;
                run = args.Select(Find).ToList();
            }

            foreach (Section s in run) s.Run();
            exit = Done();
            return true;
        }

        /// <summary>Files changed since <paramref name="baseRef"/> (committed or not), plus new untracked files, repo-relative.</summary>
        private static List<string> ChangedFiles(string baseRef, out string error)
        {
            error = null;
            string Git(string arguments)
            {
                var psi = new ProcessStartInfo("git", arguments)
                {
                    RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                    WorkingDirectory = AppContext.BaseDirectory,
                };
                using Process p = Process.Start(psi);
                string output = p.StandardOutput.ReadToEnd();
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException($"git {arguments}: {err.Trim()}");
                return output;
            }
            try
            {
                string root = Git("rev-parse --show-toplevel").Trim();
                string Run(string a) => Git($"-C \"{root}\" {a}");
                IEnumerable<string> Lines(string s) => s.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
                return Lines(Run($"diff --name-only {baseRef}")).Concat(Lines(Run("ls-files --others --exclude-standard")))
                    .Select(l => l.Replace('\\', '/')).Distinct().ToList();
            }
            catch (Exception e) { error = e.Message; return null; }
        }
    }
}
