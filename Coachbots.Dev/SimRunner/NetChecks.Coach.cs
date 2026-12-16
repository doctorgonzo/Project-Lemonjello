using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Multiplayer phase 5: series, coaching breaks, rewrites and the online bot library through the real server, which runs
    /// the fake coach (--fake-coach: a real sandbox compile of a harmless change, never Claude). The server is started with
    /// 4 rewrites per player per hour, a 10 s break and an 8 s late wait.
    /// </summary>
    public static partial class NetChecks
    {
        private const int TestRewritesPerHour = 4;
        private const float TestBreakSeconds = 10f, TestLateSeconds = 8f;

        private static string CoachFlags =>
            FormattableString.Invariant($"--fake-coach --rewrites-per-hour {TestRewritesPerHour} --break-seconds {TestBreakSeconds} --late-seconds {TestLateSeconds}");

        /// <summary>A client and everything it has received, so a check can look back at what arrived (and what didn't).</summary>
        private sealed class Inbox
        {
            public readonly TestClient C;
            public readonly List<byte[]> Log = new List<byte[]>();
            public Inbox(TestClient c) { C = c; }
            public int Mark => Log.Count;

            /// <summary>The first message matching, looking back from <paramref name="since"/> (or only new ones), or null after the timeout.</summary>
            public async Task<byte[]> Until(Func<byte[], bool> match, double timeout = 30, int since = -1)
            {
                if (since >= 0) for (int i = since; i < Log.Count; i++) if (match(Log[i])) return Log[i];
                var clock = Stopwatch.StartNew();
                while (true)
                {
                    double left = timeout - clock.Elapsed.TotalSeconds;
                    if (left <= 0) return null;
                    byte[] m = await C.Next(left);
                    if (m == null) return null;
                    Log.Add(m);
                    if (match(m)) return m;
                }
            }

            public Task<byte[]> Next(MsgType t, double timeout = 30, int since = -1) => Until(m => Codec.TypeOf(m) == t, timeout, since);

            public async Task<RoomStateInfo> Room(Func<RoomStateInfo, bool> pred, double timeout = 30, int since = -1)
            {
                byte[] m = await Until(x => Codec.TypeOf(x) == MsgType.RoomState && pred(Codec.ReadRoomState(Codec.Body(x))), timeout, since);
                return m == null ? null : Codec.ReadRoomState(Codec.Body(m));
            }

            public async Task<CoachStatusInfo> Status(Func<CoachStatusInfo, bool> pred, double timeout = 30, int since = -1)
            {
                byte[] m = await Until(x => Codec.TypeOf(x) == MsgType.CoachStatus && pred(Codec.ReadCoachStatus(Codec.Body(x))), timeout, since);
                return m == null ? null : Codec.ReadCoachStatus(Codec.Body(m));
            }

            public async Task<string> Error(double timeout = 5)
            {
                byte[] m = await Next(MsgType.Error, timeout);
                return m == null ? "(no error)" : Codec.ReadString(Codec.Body(m)) ?? "";
            }

            public async Task Drain(double seconds) => await Until(_ => false, seconds);

            public IEnumerable<byte[]> Since(int mark, MsgType t) => Log.Skip(mark).Where(m => Codec.TypeOf(m) == t);

            /// <summary>The next match from its start to its end (null if it doesn't come).</summary>
            public async Task<Stream> Run(double timeout = 120, int since = -1)
            {
                byte[] start = await Next(MsgType.MatchStart, timeout, since);
                if (start == null) return null;
                int from = Log.IndexOf(start);
                if (await Next(MsgType.MatchEnd, timeout, from) == null) return null;
                var run = new Stream { Start = Codec.ReadMatchStart(Codec.Body(start)) };
                for (int i = from + 1; i < Log.Count; i++)
                {
                    MsgType t = Codec.TypeOf(Log[i]);
                    if (t == MsgType.Frame) { run.Frames.Add(Codec.ReadFrame(Codec.Body(Log[i]))); run.FrameBytes += Log[i].Length; }
                    else if (t == MsgType.MatchEnd) { run.End = Codec.ReadMatchEnd(Codec.Body(Log[i])); break; }
                }
                return run;
            }
        }

        private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Builds library bots on the check side for a local rebuild: each "lib:" id's code is fetched from whichever
        /// owner has it and compiled here in the sandbox, exactly as the server did.
        /// </summary>
        private static async Task<Func<string, IBot>> Resolver(IEnumerable<string> bots, params Inbox[] owners)
        {
            var built = new Dictionary<string, CompileResult>();
            foreach (string b in bots.Where(OnlineCoaching.IsLibrary).Distinct())
                foreach (Inbox o in owners)
                {
                    o.C.Send(Codec.GetBotCode(b));
                    byte[] m = await o.Next(MsgType.BotCode, 10);
                    BotCodeInfo info = m == null ? null : Codec.ReadBotCode(Codec.Body(m));
                    if (info == null || info.Code.Length == 0) continue;
                    built[b] = BotCompiler.Compile(info.Code);
                    break;
                }
            return id => built.TryGetValue(id, out CompileResult cr) && cr.Success ? LoadedBot.Load(cr.Assembly, cr.BotTypeName).Create() : null;
        }

        private static async Task CoachChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            Console.WriteLine("== multiplayer code coaching, series and the online bot library (phase 5)");
            await UploadChecks(check, url, auth);
            await SeriesChecks(check, url, auth);
        }

        // ------------------------------------------------------------------ uploads and the library

        private const string BannedBot =
            "using Coachbots.Api;\n\npublic class Sneaky : IBot\n{\n" +
            "    public void OnStart(BotInfo info) { System.IO.File.Exists(\"secrets.txt\"); }\n" +
            "    public void OnTick(ISensors sensors, IControls controls) { var t = typeof(string); }\n}\n";

        private static async Task UploadChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var uc = await TestClient.Connect(url, await Dev(auth, "Uma5"));
            await using var vc = await TestClient.Connect(url, await Dev(auth, "Vic5"));
            await using var nc = await TestClient.Connect(url, null);
            var uma = new Inbox(uc);
            var vic = new Inbox(vc);
            var nobody = new Inbox(nc);

            string code = BotSources.Sample("Dart") + "\n// Tuned in single-player.\n";
            var info = new UploadBotInfo { LocalId = "local-dart-3", Name = "Dart v3", BaseName = "Dart", Changes = "- Tighter strafing", Code = code, Notes = new[] { "strafe more" } };
            uma.C.Send(Codec.UploadBot(info));
            byte[] upMsg = await uma.Next(MsgType.UploadReply, 60);
            UploadReplyInfo up = upMsg == null ? new UploadReplyInfo() : Codec.ReadUploadReply(Codec.Body(upMsg));
            byte[] listMsg = await uma.Next(MsgType.BotList);
            List<BotEntry> list = listMsg == null ? new List<BotEntry>() : Codec.ReadBotList(Codec.Body(listMsg));
            ChassisType dartChassis = (MatchSetup.MakeSample("Dart") as IChassisChoice)?.Chassis ?? ChassisType.Standard;
            check($"an uploaded single-player bot is re-checked, compiled and stored in the player's library (\"{up.Bot?.Name}\" v{up.Bot?.Version}, {up.Bot?.Chassis}, local id {up.Bot?.LocalId}; {list.Count} in the list){(up.Ok ? "" : ": " + up.Error)}",
                up.Ok && up.Bot != null && up.LocalId == "local-dart-3" && up.Bot.LocalId == "local-dart-3" && up.Bot.Name == "DART V3" && up.Bot.Version == 3
                && up.Bot.BaseName == "Dart" && up.Bot.Chassis == dartChassis && list.Count == 1 && list[0].Id == up.Bot.Id);
            if (!up.Ok || up.Bot == null) return;

            uma.C.Send(Codec.UploadBot(info));
            byte[] againMsg = await uma.Next(MsgType.UploadReply, 60);
            UploadReplyInfo again = againMsg == null ? new UploadReplyInfo() : Codec.ReadUploadReply(Codec.Body(againMsg));
            uma.C.Send(Codec.ListBots());
            byte[] list2Msg = await uma.Next(MsgType.BotList);
            List<BotEntry> list2 = list2Msg == null ? new List<BotEntry>() : Codec.ReadBotList(Codec.Body(list2Msg));
            check($"uploading the same code again returns the entry already there ({again.Bot?.Id} = {up.Bot.Id}; {list2.Count} in the list)",
                again.Ok && again.Bot?.Id == up.Bot.Id && list2.Count == 1);

            uma.C.Send(Codec.UploadBot(new UploadBotInfo { LocalId = "local-bad", Name = "Sneaky", BaseName = "Brawler", Code = BannedBot }));
            byte[] badMsg = await uma.Next(MsgType.UploadReply, 60);
            UploadReplyInfo bad = badMsg == null ? new UploadReplyInfo { Ok = true } : Codec.ReadUploadReply(Codec.Body(badMsg));
            nobody.C.Send(Codec.UploadBot(info));
            byte[] anonMsg = await nobody.Next(MsgType.UploadReply, 30);
            UploadReplyInfo anon = anonMsg == null ? new UploadReplyInfo { Ok = true } : Codec.ReadUploadReply(Codec.Body(anonMsg));
            check($"code the sandbox bans (System.IO, typeof) is refused with the compiler's reasons, and uploads need a sign-in (\"{bad.Error.Split('\n')[0]}\" · \"{anon.Error}\")",
                !bad.Ok && bad.Bot == null && bad.LocalId == "local-bad" && bad.Error.Length > 0 && bad.Error.Contains("line") && !anon.Ok && anon.Error.Contains("sign in"));

            uma.C.Send(Codec.GetBotCode(up.Bot.PickId));
            byte[] codeMsg = await uma.Next(MsgType.BotCode);
            BotCodeInfo mine = codeMsg == null ? new BotCodeInfo() : Codec.ReadBotCode(Codec.Body(codeMsg));
            vic.C.Send(Codec.GetBotCode(up.Bot.Id));
            byte[] theirsMsg = await vic.Next(MsgType.BotCode);
            BotCodeInfo theirs = theirsMsg == null ? new BotCodeInfo() : Codec.ReadBotCode(Codec.Body(theirsMsg));
            check($"a player can read their own bot's code, not someone else's (\"{theirs.Error}\")",
                mine.Code == code && mine.Name == "DART V3" && mine.Error == "" && theirs.Code == "" && theirs.Error.Length > 0);

            // Someone else's library bot can't be picked; your own can, and it plays.
            vic.C.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 2, Speed = 100f }));
            await vic.Room(_ => true);
            vic.C.Send(Codec.PickBot(up.Bot.PickId));
            string notYours = await vic.Error();
            vic.C.Send(Codec.Leave());

            uma.C.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 0, Speed = 100f }));
            await uma.Room(_ => true);
            uma.C.Send(Codec.PickBot(up.Bot.PickId));
            RoomStateInfo picked = await uma.Room(s => s.Seats[0].Bot == up.Bot.PickId);
            uma.C.Send(Codec.SetReady(true));
            await uma.Room(s => s.Seats[0].Ready);
            int mark = uma.Mark;
            uma.C.Send(Codec.StartMatch());
            Stream run = await uma.Run(120, mark);
            Func<string, IBot> resolve = await Resolver(run?.Start.Settings.Bots ?? Array.Empty<string>(), uma);
            Replay rep = run == null ? null : Replay.Verify(run, wholeStream: true, resolve);
            check($"picking another player's library bot is refused (\"{notYours}\"); your own shows in the seat (\"{picked?.Seats[0].BotName}\") and plays a match that equals a local rebuild from its code ({rep?.Summary})",
                notYours.Contains("library") && picked != null && picked.Seats[0].BotName == "DART V3" && run != null && run.Start.Settings.Bots[0] == up.Bot.PickId
                && run.Start.Chassis[0] == dartChassis && rep.Ok && rep.EndMatches);
            uma.C.Send(Codec.Leave());
        }

        // ------------------------------------------------------------------ a coached series

        private static RoomConfig SeriesCfg(int bestOf) => new RoomConfig { Robots = 2, Arena = 1, Speed = 100f, BestOf = bestOf };

        private static async Task SeriesChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var c1 = await TestClient.Connect(url, await Dev(auth, "Cody5"));
            await using var c2 = await TestClient.Connect(url, await Dev(auth, "Dana5"));
            await using var c3 = await TestClient.Connect(url, await Dev(auth, "Eve5"));
            await using var c4 = await TestClient.Connect(url, null);
            Inbox cody = new Inbox(c1), dana = new Inbox(c2), eve = new Inbox(c3), watch = new Inbox(c4);

            cody.C.Send(Codec.CreateRoom(SeriesCfg(1)));
            RoomStateInfo room = await cody.Room(_ => true);
            foreach (Inbox i in new[] { dana, eve, watch }) { i.C.Send(Codec.Watch(room.Id)); await i.Room(_ => true); }
            dana.C.Send(Codec.TakeSeat(1));
            await cody.Room(s => s.Seats[1].Taken);

            // Best of N: host only, 1/3/5/7.
            cody.C.Send(Codec.UpdateConfig(SeriesCfg(3)));
            RoomStateInfo bo3 = await watch.Room(s => s.Config.BestOf == 3);
            dana.C.Send(Codec.UpdateConfig(SeriesCfg(5)));
            string notHost = await dana.Error();
            cody.C.Send(Codec.UpdateConfig(SeriesCfg(4)));
            string badBestOf = await cody.Error();
            check($"the host sets best of 3 and everyone sees it; others can't, and only 1/3/5/7 are allowed (\"{notHost}\" · \"{badBestOf}\")",
                bo3 != null && bo3.Series.BestOf == 3 && bo3.Series.Phase == SeriesPhase.None && notHost.Contains("host") && badBestOf.Contains("best of"));

            // A best of 7 guarantees at least three breaks.
            cody.C.Send(Codec.UpdateConfig(SeriesCfg(7)));
            await cody.Room(s => s.Config.BestOf == 7);
            cody.C.Send(Codec.PickBot("Skirmisher"));
            dana.C.Send(Codec.PickBot("Dart"));
            await cody.Room(s => s.Seats[0].Bot == "Skirmisher" && s.Seats[1].Bot == "Dart");
            cody.C.Send(Codec.SetReady(true));
            dana.C.Send(Codec.SetReady(true));
            await cody.Room(s => s.Seats.All(x => x.Ready));
            int eveMark = eve.Mark, watchMark = watch.Mark, danaMark0 = dana.Mark, codyMark0 = cody.Mark;
            cody.C.Send(Codec.StartMatch());
            Stream r1 = await cody.Run();

            // ---- break 1
            RoomStateInfo brk = await cody.Room(s => s.State == 2, 30, codyMark0);
            var breakClock = Stopwatch.StartNew();
            RoomStateInfo brkW = await watch.Room(s => s.State == 2, 10, watchMark);
            RoomStateInfo brkE = await eve.Room(s => s.State == 2, 10, eveMark);
            CoachStatusInfo cs0 = await cody.Status(_ => true, 5, codyMark0);
            CoachStatusInfo ds0 = await dana.Status(_ => true, 5, danaMark0);
            check($"after round 1 of a series the room goes into its coaching break, which everyone sees, watchers included (round {brk?.Series.Round}, {brk?.Series.Phase}, {brk?.Series.SecondsLeft:0.0} s left, wins {string.Join("-", brk?.Series.Wins ?? new int[0])})",
                r1 != null && brk != null && brkW != null && brkE != null && brk.Series.Phase == SeriesPhase.Break && brk.Series.Round == 2 && brk.Series.BestOf == 7
                && brk.Series.SecondsLeft > TestBreakSeconds - 3 && brk.Series.SecondsLeft <= TestBreakSeconds && brk.Series.Wins.Length == 2
                && brk.Series.RoundWinners.Length == 1 && brk.Series.RoundWinners[0] == r1.End.Winner && brk.Series.Wins.Sum() == (r1.End.Winner >= 0 ? 1 : 0)
                && brkW.Series.Phase == SeriesPhase.Break && brkE.Series.Round == 2 && brk.Seats.All(x => !x.Ready));
            await eve.Drain(0.2); await watch.Drain(0.2);
            check($"when the break starts each seated player gets their coach status with the rewrites left ({cs0?.RewritesLeft}/{cs0?.RewritesPerHour}); watchers get none",
                cs0 != null && ds0 != null && cs0.Phase == CoachPhase.None && cs0.RewritesLeft == TestRewritesPerHour && cs0.RewritesPerHour == TestRewritesPerHour
                && ds0.RewritesLeft == TestRewritesPerHour && !eve.Since(eveMark, MsgType.CoachStatus).Any() && !watch.Since(watchMark, MsgType.CoachStatus).Any());

            eve.C.Send(Codec.CoachNote("be braver"));
            string eveErr = await eve.Error();
            watch.C.Send(Codec.CoachNote("be braver"));
            string watchErr = await watch.Error();
            dana.C.Send(Codec.LeaveSeat());
            string leaveErr = await dana.Error();
            dana.C.Send(Codec.PickBot("Titan"));
            string pickErr = await dana.Error();
            eve.C.Send(Codec.TakeSeat(0));
            string takeErr = await eve.Error();
            check($"watchers can't coach, signed in or not (\"{eveErr}\" · \"{watchErr}\"); seats and bots are locked during a series (\"{leaveErr}\" · \"{pickErr}\" · \"{takeErr}\")",
                eveErr.Contains("seated") && watchErr.Contains("sign in") && leaveErr.Contains("locked") && pickErr.Contains("locked") && takeErr.Contains("locked"));

            int danaMark = dana.Mark, watchMark1 = watch.Mark;
            cody.C.Send(Codec.CoachNote("keep your distance"));
            CoachStatusInfo rewriting = await cody.Status(s => s.Phase == CoachPhase.Rewriting);
            CoachStatusInfo done = await cody.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 30);
            byte[] libMsg = await cody.Next(MsgType.BotList, 10);
            List<BotEntry> lib = libMsg == null ? new List<BotEntry>() : Codec.ReadBotList(Codec.Body(libMsg));
            string v2 = done?.NewBot?.PickId ?? "none";
            RoomStateInfo seatV2 = await watch.Room(s => s.Seats[0].Bot == v2, 10, watchMark1);
            bool othersSawRewriting = watch.Since(watchMark1, MsgType.RoomState).Any(m => Codec.ReadRoomState(Codec.Body(m)).Seats[0].Coach == CoachPhase.Rewriting);
            check($"a coaching note rewrites the seat's bot into a new library version (Rewriting → {done?.Phase}, \"{done?.NewBot?.Name}\", {done?.RewritesLeft}/{done?.RewritesPerHour} left; seat shows \"{seatV2?.Seats[0].BotName}\"){(done?.Error.Length > 0 ? ": " + done.Error : "")}",
                rewriting != null && rewriting.Note == "keep your distance" && done != null && done.Phase == CoachPhase.Ready && done.NewBot != null
                && done.NewBot.Name == "SKIRMISHER V2" && done.NewBot.Version == 2 && done.NewBot.BaseName == "Skirmisher" && done.NewBot.ParentId == ""
                && done.RewritesLeft == TestRewritesPerHour - 1 && lib.Count > 0 && lib[0].Id == done.NewBot.Id && seatV2 != null && seatV2.Seats[0].BotName == "SKIRMISHER V2"
                && othersSawRewriting);
            await dana.Drain(0.2);
            check("the opponent and watchers see that a rewrite is running, but never get the coaching player's status",
                !dana.Since(danaMark, MsgType.CoachStatus).Any() && !watch.Since(watchMark1, MsgType.CoachStatus).Any());

            // Everyone READY ends the break early; the next round fights with the new version.
            cody.C.Send(Codec.SetReady(true));
            dana.C.Send(Codec.SetReady(true));
            int codyMark2 = cody.Mark, watchMark2 = watch.Mark, danaMark2 = dana.Mark;
            Stream r2 = await cody.Run(60, codyMark2);
            double breakTook = breakClock.Elapsed.TotalSeconds;
            Func<string, IBot> resolve2 = await Resolver(r2?.Start.Settings.Bots ?? Array.Empty<string>(), cody, dana);
            Replay rep2 = r2 == null ? null : Replay.Verify(r2, wholeStream: true, resolve2);
            check($"everyone READY ends the break early ({breakTook:0.0} s of {TestBreakSeconds:0}); round 2 fights with the new version ({string.Join(", ", r2?.Start.Settings.Bots ?? new string[0])})",
                r2 != null && breakTook < TestBreakSeconds - 1 && r2.Start.Settings.Bots[0] == v2 && r2.Start.Settings.Bots[1] == "Dart");
            check($"the round with a coached bot streams exactly like a local rebuild from its code ({rep2?.Summary})", rep2 != null && rep2.Ok && rep2.EndMatches);

            byte[] rvMsg = await watch.Until(m => Codec.TypeOf(m) == MsgType.RoundReveal && Codec.ReadRoundReveal(Codec.Body(m)).Round == 2, 10, watchMark2);
            byte[] rvDanaMsg = await dana.Next(MsgType.RoundReveal, 10, danaMark2);
            RoundRevealInfo rv = rvMsg == null ? new RoundRevealInfo() : Codec.ReadRoundReveal(Codec.Body(rvMsg));
            RevealEntry e = rv.Entries.FirstOrDefault();
            check($"after the round its code changes are revealed to everyone ({rv.Entries.Count} change: {e?.Player} said \"{e?.Note}\", {e?.OldName} → {e?.NewName}, {e?.OldCode.Length} → {e?.NewCode.Length} chars)",
                rvDanaMsg != null && rv.Round == 2 && rv.Entries.Count == 1 && e.Robot == 0 && SameName(e.Player, "Cody5") && e.Note == "keep your distance"
                && e.OldName == "Skirmisher" && e.NewName == "SKIRMISHER V2" && e.OldCode.Length > 0 && e.NewCode.Contains("keep your distance") && e.OldCode != e.NewCode
                && e.Changes.Length > 0);

            // ---- break 2: a slow rewrite makes the room wait (Late); a failed one leaves the old bot.
            RoomStateInfo brk2 = await cody.Room(s => s.State == 2 && s.Series.Round == 3, 60, codyMark2);
            int codyMark3 = cody.Mark, watchMark3 = watch.Mark;
            dana.C.Send(Codec.CoachNote("slow and steady"));
            cody.C.Send(Codec.CoachNote("fail on purpose"));
            CoachStatusInfo failed = await cody.Status(s => s.Phase == CoachPhase.Failed || s.Phase == CoachPhase.Ready, 20);
            cody.C.Send(Codec.SetReady(true));
            dana.C.Send(Codec.SetReady(true));
            RoomStateInfo late = await watch.Room(s => s.Series.Phase == SeriesPhase.Late, 10, watchMark3);
            var lateClock = Stopwatch.StartNew();
            CoachStatusInfo danaDone = await dana.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 15);
            Stream r3 = await cody.Run(60, codyMark3);
            double lateTook = lateClock.Elapsed.TotalSeconds;
            check($"a failed rewrite says why and leaves the old bot (\"{failed?.Error.Split('\n')[0]}\", {failed?.RewritesLeft} left)",
                brk2 != null && failed != null && failed.Phase == CoachPhase.Failed && failed.Error.Contains("fail") && failed.NewBot == null
                && failed.RewritesLeft == TestRewritesPerHour - 2 && r3 != null && r3.Start.Settings.Bots[0] == v2);
            check($"a rewrite still running when everyone is ready puts the room in the late wait ({late?.Series.SecondsLeft:0.0} s), and the round starts once it's done ({lateTook:0.0} s later, with \"{danaDone?.NewBot?.Name}\")",
                late != null && late.State == 2 && late.Series.SecondsLeft > 0 && late.Series.SecondsLeft <= TestLateSeconds && danaDone != null && danaDone.Phase == CoachPhase.Ready
                && danaDone.NewBot.Name == "DART V2" && r3 != null && r3.Start.Settings.Bots[1] == danaDone.NewBot.PickId && lateTook < TestLateSeconds - 1);

            // ---- break 3: two notes in one break, then the hourly limit.
            await cody.Room(s => s.State == 2 && s.Series.Round == 4, 60, codyMark3);
            int codyMark4 = cody.Mark, watchMark4 = watch.Mark;
            var lefts = new List<int> { done?.RewritesLeft ?? -1, failed?.RewritesLeft ?? -1 };
            cody.C.Send(Codec.CoachNote("hug cover"));
            CoachStatusInfo s3 = await cody.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 20);
            cody.C.Send(Codec.CoachNote("shoot first"));
            CoachStatusInfo s4 = await cody.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 20, cody.Mark);
            lefts.Add(s3?.RewritesLeft ?? -1); lefts.Add(s4?.RewritesLeft ?? -1);
            cody.C.Send(Codec.CoachNote("one more"));
            string refused = await cody.Error();
            check($"every rewrite counts against the hourly limit, failed ones too, and at zero notes are refused ({string.Join(" → ", lefts)} · \"{refused}\")",
                lefts.SequenceEqual(Enumerable.Range(1, TestRewritesPerHour).Select(i => TestRewritesPerHour - i)) && refused.Contains("out of rewrites"));
            check($"after a rewrite finishes another note is allowed in the same break; versions count up (\"{s3?.NewBot?.Name}\" → \"{s4?.NewBot?.Name}\")",
                s3?.NewBot?.Name == "SKIRMISHER V3" && s4?.NewBot?.Name == "SKIRMISHER V4" && s4.NewBot.ParentId == s3.NewBot.Id);
            dana.C.Send(Codec.CoachNote("slow, then never mind"));
            CoachStatusInfo danaRunning = await dana.Status(x => x.Phase == CoachPhase.Rewriting, 10);
            dana.C.Send(Codec.CancelCoach());
            CoachStatusInfo cancelled = await dana.Status(x => x.Phase != CoachPhase.Rewriting, 10);
            check($"a player can cancel their running rewrite; it still counts (\"{cancelled?.Error}\", {cancelled?.RewritesLeft} left)",
                danaRunning != null && cancelled != null && cancelled.Phase == CoachPhase.Failed && cancelled.Error.Contains("ancel") && cancelled.RewritesLeft == TestRewritesPerHour - 2);
            cody.C.Send(Codec.SetReady(true));
            dana.C.Send(Codec.SetReady(true));
            Stream r4 = await cody.Run(60, codyMark4);
            byte[] rv4Msg = await watch.Until(m => Codec.TypeOf(m) == MsgType.RoundReveal && Codec.ReadRoundReveal(Codec.Body(m)).Round == 4, 10, watchMark4);
            RoundRevealInfo rv4 = rv4Msg == null ? new RoundRevealInfo() : Codec.ReadRoundReveal(Codec.Body(rv4Msg));
            RevealEntry e4 = rv4.Entries.FirstOrDefault();
            check($"a reveal covers every version since the last round ({e4?.OldName} → {e4?.NewName}: \"{e4?.Note.Replace("\n", " / ")}\")",
                r4 != null && r4.Start.Settings.Bots[0] == s4?.NewBot?.PickId && r4.Start.Settings.Bots[1] == danaDone?.NewBot?.PickId && rv4.Round == 4 && rv4.Entries.Count == 1 && e4.Robot == 0
                && e4.OldName == "SKIRMISHER V2" && e4.NewName == "SKIRMISHER V4" && e4.Note == "hug cover\nshoot first");

            // ---- play it out: everyone READY in each break until someone has a majority.
            int lastRound = 4;
            RoomStateInfo fin = null;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 120)
            {
                RoomStateInfo s = await cody.Room(x => x.Series.Phase == SeriesPhase.Over || (x.State == 2 && x.Series.Phase == SeriesPhase.Break && x.Series.Round > lastRound), 60, codyMark4);
                if (s == null) break;
                codyMark4 = cody.Mark;
                if (s.Series.Phase == SeriesPhase.Over) { fin = s; break; }
                lastRound = s.Series.Round;
                cody.C.Send(Codec.SetReady(true));
                dana.C.Send(Codec.SetReady(true));
            }
            int best = fin == null ? 0 : fin.Series.Wins.Max();
            int expect = fin == null ? -9 : fin.Series.Wins.Count(w => w == best) == 1 && best > 0 ? Array.IndexOf(fin.Series.Wins, best) : -1;
            check($"the series ends when a side has a majority (or after all 7 rounds): room waiting, final wins shown (wins {string.Join("-", fin?.Series.Wins ?? new int[0])} over {fin?.Series.Round} rounds, winner side {fin?.Series.Winner})",
                fin != null && fin.State == 0 && fin.Series.Phase == SeriesPhase.Over && (best >= 4 || fin.Series.RoundWinners.Length == 7)
                && fin.Series.Winner == expect && fin.Series.RoundWinners.Length == fin.Series.Round && fin.LastWinner != -2 && fin.Seats.All(x => !x.Ready));
            await dana.Drain(0.1);
        }
    }
}
