using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    // Punch! online (phase 8): the copy each client plays (PunchMirror) stays in step with the server's fight, offline
    // and on a real test server with two coaches, a watcher, both corners heard by everyone, and the computer's corner.
    public static partial class NetChecks
    {
        /// <summary>Punch! timings on test servers (game seconds; rooms there run fast): long enough that READY is what rings the bell.</summary>
        private const string PunchFlags = "--punch-prefight 200 --punch-break 100";

        /// <summary>`punch-net`: the offline mirror checks, then the online ones on a test server of their own.</summary>
        /// <summary>A stage starting (for `watch-punch-net.ps1`'s progress window): "   .. what", with the time since the run began.</summary>
        private static readonly System.Diagnostics.Stopwatch _stepClock = System.Diagnostics.Stopwatch.StartNew();
        internal static void Step(string what) => Console.WriteLine($"   .. [{_stepClock.Elapsed:mm\\:ss}] {what}");

        public static void RunPunch(Action<string, bool> check)
        {
            Console.WriteLine("== Punch! online: the client's copy of the fight");
            PunchMirrorChecks(check);
            PunchListenCodecChecks(check);
            using var oauth = new FakeOAuth();
            using var data = new TempDir();
            Step("starting a test server");
            ServerProcess server = ServerProcess.Start(oauth, data.Path, out string why);
            check($"server for the Punch! checks starts{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            try
            {
                using var auth = new AuthClient(server.HttpBase);
                PunchNetChecks(check, server, auth).GetAwaiter().GetResult();
                long chips = PunchBetNetChecks(check, server, auth).GetAwaiter().GetResult();
                // The wallet lives with the account on the server: it's still there after a restart.
                server.Dispose();
                Step("restarting the test server on the same data");
                server = ServerProcess.Start(oauth, data.Path, out why);
                check($"the Punch! test server starts again on the same data{(server == null ? ": " + why : "")}", server != null);
                if (server != null)
                {
                    using var auth2 = new AuthClient(server.HttpBase);
                    PunchWalletRestartCheck(check, server, auth2, chips).GetAwaiter().GetResult();
                }
                server?.Dispose();
                Step("a server whose fight breaks part-way");
                server = ServerProcess.Start(oauth, data.Path, out why, ServerProcess.SharedFlags + " --punch-fail-at 200");
                check($"the Punch! test server starts with a fault planted{(server == null ? ": " + why : "")}", server != null);
                if (server != null)
                {
                    using var auth3 = new AuthClient(server.HttpBase);
                    PunchFaultCheck(check, server, auth3).GetAwaiter().GetResult();
                }
            }
            catch (Exception e) { check($"Punch! online checks ran without an exception ({e.GetType().Name}: {e.Message})", false); }
            finally { server?.Dispose(); }
        }

        /// <summary>`punch-hash [seed]`: a fight with standing orders, hashed at fixed ticks (paste the same loop into Unity to compare).</summary>
        public static int PunchHashes(string[] args)
        {
            int seed = args.Length > 1 && int.TryParse(args[1], out int s) ? s : 12345;
            var m = new PunchMatch(new PunchConfig(), seed, new PunchOrders(), new PunchOrders());
            if (args.Length > 3 && args[2] == "dump")
            {
                int from = int.Parse(args[3]);
                while (m.Tick < from + 6)
                {
                    m.Step();
                    if (m.Tick < from) continue;
                    foreach (PunchFighter f in m.Fighters)
                        Console.WriteLine($"{m.Tick} f{f.Index} {BitConverter.SingleToInt32Bits(f.Position.X):x} {BitConverter.SingleToInt32Bits(f.Position.Y):x} h{BitConverter.SingleToInt32Bits(f.Health):x} s{BitConverter.SingleToInt32Bits(f.Stamina):x} {f.State} {f.StateTicks} e{BitConverter.SingleToInt32Bits(f.Eye[0]):x},{BitConverter.SingleToInt32Bits(f.Eye[1]):x} c{BitConverter.SingleToInt32Bits(f.Cheek[0]):x},{BitConverter.SingleToInt32Bits(f.Cheek[1]):x} r{BitConverter.SingleToInt32Bits(f.Ribs[0]):x},{BitConverter.SingleToInt32Bits(f.Ribs[1]):x}");
                }
                return 0;
            }
            int[] at = args.Length > 2 ? System.Linq.Enumerable.Range(int.Parse(args[2]), 40).Select(i => i * 5).ToArray() : new[] { 1, 2, 5, 10, 20, 50, 100, 200, 400, 800, 1600, 3000 };
            int k = 0;
            var sb = new System.Text.StringBuilder();
            while (!m.IsOver && k < at.Length)
            {
                if (m.Phase == PunchPhase.BetweenRounds) { m.StartNextRound(); continue; }
                m.Step();
                if (m.Tick == at[k]) { sb.Append(m.Tick + ":" + m.StateHash().ToString("x") + " "); k++; }
            }
            Console.WriteLine(sb.ToString());
            return 0;
        }

        // ------------------------------------------------------------------ offline

        /// <summary>
        /// A fight played the way PunchRoom plays it (shouts with refinements, late shouts carried over the bell, stool
        /// talk, computer corners), its plans and clocks recorded as the room sends them, then replayed by a mirror in
        /// uneven steps: it must land on every hash.
        /// </summary>
        private static void PunchMirrorChecks(Action<string, bool> check)
        {
            int fights = 0, clocks = 0, bad = 0, roundStarts = 0, refined = 0, sameEnd = 0, nudges = 0, loads = 0, driftSameEnd = 0;
            for (int seed = 1; seed <= 12; seed++)
            {
                var start = new PunchStartInfo { Seed = seed * 7919, Title = seed % 3 == 0, Names = new[] { "ANN", "BEN" } };
                PunchMatch m = start.Build();
                var cpu = new PunchCpuCorner(1, PunchStyle.Standard, seed);
                var rng = new Random(seed);
                var sent = new PunchOrders[] { m.Fighters[0].Orders, m.Fighters[1].Orders };
                var log = new List<object>();
                void Sync(PunchOrdersKind kind)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        if (ReferenceEquals(m.Fighters[i].Orders, sent[i])) continue;
                        sent[i] = m.Fighters[i].Orders;
                        if (kind == PunchOrdersKind.RoundStart) roundStarts++;
                        log.Add(new PunchOrdersInfo { Fighter = i, Tick = m.Tick, Round = m.Round, Kind = kind, LastOrderTick = m.Fighters[i].LastOrderTick, Orders = m.Fighters[i].Orders.Clone() });
                    }
                }
                void Clock(PunchRoomPhase phase) => log.Add(new PunchClockInfo { Phase = phase, Tick = m.Tick, Round = m.Round, Hash = m.StateHash(), State = PunchCodec.StateOf(m) });
                PunchOrders Random() => new PunchOrders
                {
                    Guard = (Guard)rng.Next(3), Aggression = (Aggression)rng.Next(5), Target = (Target)rng.Next(5), Range = (RangePref)rng.Next(3),
                    Tempo = (Tempo)rng.Next(3), Focus = (Focus)rng.Next(10), GetUpAtCount = rng.Next(10),
                };

                // Before the first bell: both corners set a plan.
                Step("Before the first bell: both corners set a plan.");
                m.GiveOrders(1, cpu.PlanFor(m, 1, out _), out _);
                m.GiveOrders(0, Random(), out _);
                Sync(PunchOrdersKind.Stool);
                Clock(PunchRoomPhase.PreFight);
                int refineAt = -1;
                while (!m.IsOver)
                {
                    if (m.Phase == PunchPhase.BetweenRounds)
                    {
                        Clock(PunchRoomPhase.Break);
                        Step($"offline copy check: round {m.Round} played");
                        if (rng.Next(2) == 0) { m.GiveOrders(0, Random(), out _); Sync(PunchOrdersKind.Stool); }
                        m.GiveOrders(1, cpu.PlanFor(m, m.Round + 1, out _), out _);
                        Sync(PunchOrdersKind.Stool);
                        m.StartNextRound();
                        Sync(PunchOrdersKind.RoundStart);
                        Clock(PunchRoomPhase.Fighting);
                        continue;
                    }
                    // A shout now and then (some right at the end of a round, still on their way at the bell), and the AI's refinement a beat later.
                    int toEnd = m.Config.RoundTicks - m.RoundTick;
                    if ((rng.Next(140) == 0 || toEnd == 12) && m.GiveOrders(0, Random(), out _)) refineAt = m.Tick + 20 + rng.Next(60);
                    if (m.Tick == refineAt && m.RefineOrders(0, Random())) refined++;
                    cpu.During(m, out _);
                    m.Step();
                    Sync(PunchOrdersKind.AtTick);
                    if (m.Tick % 6 == 0 || m.Phase != PunchPhase.Fighting) Clock(m.IsOver ? PunchRoomPhase.Over : PunchRoomPhase.Fighting);
                }

                // The copy: messages in order, stepping a few ticks at a time as a viewer would.
                Step("The copy: messages in order, stepping a few ticks at a time as a viewer would.");
                var mirror = new PunchMirror(start);
                // And a copy that drifts, as one on another runtime does: a hair of health off now and then.
                Step("And a copy that drifts, as one on another runtime does: a hair of health off now and then.");
                var drifting = new PunchMirror(start);
                int nudge = 0;
                foreach (object msg in log)
                {
                    if (msg is PunchOrdersInfo o) { mirror.Add(o); drifting.Add(o); }
                    else
                    {
                        mirror.SetClock((PunchClockInfo)msg);
                        while (mirror.Advance(1 + rng.Next(4)) > 0) { }
                        drifting.SetClock((PunchClockInfo)msg);
                        while (drifting.Advance(1 + rng.Next(4)) > 0) { }
                        if (++nudge % 97 == 0 && !drifting.Match.IsOver) { drifting.Match.Fighters[nudge % 2].Health -= 0.001f; nudges++; }
                    }
                }
                fights++;
                clocks += mirror.Checked;
                bad += mirror.OutOfStep + mirror.Loaded;
                loads += drifting.Loaded;
                if (drifting.Match.IsOver && drifting.Match.StateHash() == m.StateHash() && drifting.Match.Result.Winner == m.Result.Winner) driftSameEnd++;
                if (mirror.Match.IsOver && mirror.Match.StateHash() == m.StateHash() && mirror.Match.Result.Winner == m.Result.Winner
                    && mirror.Match.OrderLog.Count == m.OrderLog.Count) sameEnd++;
            }
            check($"a client's copy of the fight stays in step: {fights} fights replayed in uneven steps, {clocks} hashes checked, {bad} out of step, {sameEnd} with the same ending and plan log",
                bad == 0 && clocks > 1000 && sameEnd == fights);
            check($"a copy that drifts (as on Unity's Mono, which rounds floats differently) loads the server's state and still ends the fight as the server did ({nudges} nudges, {loads} loads, {driftSameEnd}/{fights} same endings)",
                loads >= nudges && nudges > 0 && driftSameEnd == fights);
            check($"the copy follows plans that change mid-round ({refined} AI refinements) and shouts still on their way at the bell ({roundStarts} went in at the next bell)",
                refined > 0 && roundStarts > 0);

            // The wire: a plan, a clock and a corner line come back as they went.
            Step("The wire: a plan, a clock and a corner line come back as they went.");
            var orders = new PunchOrdersInfo { Fighter = 1, Tick = 4321, Round = 3, Kind = PunchOrdersKind.RoundStart, LastOrderTick = 4000, Orders = new PunchOrders { Guard = Guard.High, Focus = Focus.CircleLeft, GetUpAtCount = 8 } };
            PunchOrdersInfo o2 = PunchCodec.ReadOrders(Codec.Body(PunchCodec.Orders(orders)));
            var corner = new PunchCornerInfo { Fighter = 0, Words = "jab, jab, get out", Say = "On it.", Phonemes = "AA1 N _ IH1 T", Reply = 3, Between = true };
            PunchCornerInfo c2 = PunchCodec.ReadCorner(Codec.Body(PunchCodec.Corner(corner)));
            var start2 = new PunchStartInfo { Seed = 99, Title = true, Names = new[] { "ANN", "RIVAL" }, Owners = new[] { "u1", null } };
            PunchStartInfo s2 = PunchCodec.ReadStart(Codec.Body(PunchCodec.Start(start2)));
            check("Punch! messages read back as written (a plan, a corner line, the fight's start)",
                o2.Fighter == 1 && o2.Tick == 4321 && o2.Round == 3 && o2.Kind == PunchOrdersKind.RoundStart && o2.LastOrderTick == 4000
                && o2.Orders.Guard == Guard.High && o2.Orders.Focus == Focus.CircleLeft && o2.Orders.GetUpAtCount == 8
                && c2.Words == corner.Words && c2.Say == "On it." && c2.Phonemes == corner.Phonemes && c2.Reply == 3 && c2.Between && !c2.Computer
                && s2.Seed == 99 && s2.Title && s2.Names[1] == "RIVAL" && s2.Owners[0] == "u1" && s2.Owners[1] == null);
        }

        // ------------------------------------------------------------------ online

        /// <summary>One client's view of a Punch! room: every message, in order, with a copy of the fight.</summary>
        private sealed class PunchView
        {
            public readonly TestClient Client;
            public readonly string Who;
            public PunchMirror Mirror;
            public PunchClockInfo Clock;
            public RoomStateInfo Room;
            public readonly List<PunchCornerInfo> Corners = new List<PunchCornerInfo>();
            public readonly List<PunchOrdersInfo> Orders = new List<PunchOrdersInfo>();
            public readonly List<string> Errors = new List<string>();
            public int Starts;
            // Phase 11: betting and listen-in.
            public readonly List<PunchBoard> Boards = new List<PunchBoard>();
            public readonly List<FlashQuestion> Flashes = new List<FlashQuestion>();
            public readonly List<PunchBookInfo> Books = new List<PunchBookInfo>();
            public readonly List<PunchVoiceChunk> VoiceIn = new List<PunchVoiceChunk>();
            public int Listeners = -1;
            public PunchBookInfo Book => Books.Count > 0 ? Books[Books.Count - 1] : null;

            public PunchView(TestClient c, string who) { Client = c; Who = who; }

            /// <summary>Reads messages until the condition holds; false after the timeout.</summary>
            public async Task<bool> Until(Func<PunchView, bool> done, double seconds = 30)
            {
                var clock = Stopwatch.StartNew();
                while (!done(this))
                {
                    double left = seconds - clock.Elapsed.TotalSeconds;
                    if (left <= 0) return false;
                    byte[] msg = await Client.Next(Math.Min(left, 1.0));
                    if (msg != null) Take(msg);
                }
                return true;
            }

            private void Take(byte[] msg)
            {
                var body = Codec.Body(msg);
                switch (Codec.TypeOf(msg))
                {
                    case MsgType.RoomState: Room = Codec.ReadRoomState(body); break;
                    case MsgType.Error: Errors.Add(Codec.ReadString(body) ?? ""); break;
                    case MsgType.PunchStart: Mirror = new PunchMirror(PunchCodec.ReadStart(body)); Starts++; Corners.Clear(); Orders.Clear(); break;
                    case MsgType.PunchOrders: { PunchOrdersInfo o = PunchCodec.ReadOrders(body); Orders.Add(o); Mirror?.Add(o); break; }
                    case MsgType.PunchCorner: Corners.Add(PunchCodec.ReadCorner(body)); break;
                    case MsgType.PunchBoard: Boards.Add(PunchBetCodec.ReadBoard(body)); break;
                    case MsgType.PunchFlash: Flashes.Add(PunchBetCodec.ReadFlash(body)); break;
                    case MsgType.PunchBook: Books.Add(PunchBetCodec.ReadBook(body)); break;
                    case MsgType.PunchVoiceOut: VoiceIn.Add(PunchVoiceCodec.ReadVoiceOut(body)); break;
                    case MsgType.PunchListeners: Listeners = body.ReadInt32(); break;
                    case MsgType.PunchClock:
                        Clock = PunchCodec.ReadClock(body);
                        if (Mirror != null) { Mirror.SetClock(Clock); Mirror.Advance(); }
                        break;
                }
            }
        }

        /// <summary>An error in the fight's loop calls the fight off; the room lives, says why, and can start another.</summary>
        private static async Task PunchFaultCheck(Action<string, bool> check, ServerProcess server, AuthClient auth)
        {
            await using var annC = await TestClient.Connect(server.WsUrl, await Dev(auth, "AnnF"));
            await using var benC = await TestClient.Connect(server.WsUrl, await Dev(auth, "BenF"));
            annC.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Punch, Robots = 2, Speed = 20f }));
            RoomStateInfo room = await annC.Room();
            benC.Send(Codec.Watch(room.Id)); await benC.Room();
            benC.Send(Codec.TakeSeat(1)); await annC.Room(s => s.Seats[1].Taken);
            var ann = new PunchView(annC, "Ann");
            async Task Begin()
            {
                annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
                await ann.Until(v => v.Room != null && v.Room.Seats.All(s => s.Ready), 10);
                annC.Send(Codec.StartMatch());
                await ann.Until(v => v.Clock != null && v.Clock.Phase == PunchRoomPhase.PreFight && v.Room.State == 1, 10);
                annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
            }
            await Begin();
            bool fought = await ann.Until(v => v.Clock != null && v.Clock.Phase == PunchRoomPhase.Fighting, 15);
            bool off = await ann.Until(v => v.Room.State == 0, 15);
            string why = ann.Room?.LastReason ?? "";
            int before = ann.Starts;
            await Begin();
            bool again = ann.Starts > before && await ann.Until(v => v.Clock.Phase == PunchRoomPhase.Fighting && v.Clock.Tick > 400, 15);
            check($"a fight that breaks on the server is called off (\"{why}\"), and the same room fights again", fought && off && why.Contains("called off") && again);
        }

        private static async Task PunchNetChecks(Action<string, bool> check, ServerProcess server, AuthClient auth)
        {
            Console.WriteLine("== Punch! online (phase 8)");
            string url = server.WsUrl;
            await using var annC = await TestClient.Connect(url, await Dev(auth, "AnnP"));
            await using var benC = await TestClient.Connect(url, await Dev(auth, "BenP"));
            await using var watchC = await TestClient.Connect(url, null);
            check($"the server's Welcome carries its Punch! settings ({annC.Welcome.PunchSettings.Length} characters)",
                annC.Welcome.Protocol == Codec.ProtocolVersion && annC.Welcome.PunchSettings.Contains("RoundSeconds"));

            annC.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Punch, Robots = 3 }));
            string threeCorners = await annC.Error();
            annC.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Punch, Robots = 2, Speed = 20f, Name = "PUNCH TEST" }));
            RoomStateInfo room = await annC.Room();
            annC.Send(Codec.UpdateConfig(new RoomConfig { Mode = GameMode.Salvo, Robots = 2 }));
            string switchMode = await annC.Error();
            benC.Send(Codec.ListRooms());
            RoomInfo listed = Codec.ReadRoomList(Codec.Body(await benC.Expect(MsgType.RoomList))).FirstOrDefault(r => r.Id == room.Id);
            check($"a Punch! room has two corners, is listed as Punch!, and can't become another game (\"{threeCorners}\" / \"{switchMode}\")",
                threeCorners.Contains("2 seats") && room.Config.Mode == GameMode.Punch && room.Seats.Length == 2 && room.Seats[0].Taken
                && listed != null && listed.Mode == GameMode.Punch && switchMode.Contains("chosen when the room is made"));

            benC.Send(Codec.Watch(room.Id)); await benC.Room();
            watchC.Send(Codec.Watch(room.Id)); await watchC.Room();
            benC.Send(Codec.TakeSeat(1)); await annC.Room(s => s.Seats[1].Taken);
            benC.Send(Codec.PickBot("Sniper"));
            string noBots = await benC.Error();
            annC.Send(Codec.Order("work the body"));
            string tooEarly = await annC.Error();
            check($"no bots to pick in Punch!, and orders before the fight are refused (\"{noBots}\" / \"{tooEarly}\")",
                noBots.Contains("you are the corner") && tooEarly.Contains("during the fight"));

            var ann = new PunchView(annC, "Ann");
            var ben = new PunchView(benC, "Ben");
            var watch = new PunchView(watchC, "watcher");
            annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
            await ann.Until(v => v.Room != null && v.Room.Seats.All(s => s.Ready));
            annC.Send(Codec.StartMatch());
            bool started = await ann.Until(v => v.Mirror != null && v.Clock != null) & await watch.Until(v => v.Mirror != null && v.Clock != null) & await ben.Until(v => v.Mirror != null);
            PunchStartInfo s0 = ann.Mirror?.Start;
            check($"START: everyone gets the fight (seed, names {s0?.Names[0]} v {s0?.Names[1]}, owners) and the corners talk before the first bell",
                started && s0 != null && s0.Names[0] == "ANNP" && s0.Names[1] == "BENP" && s0.Owners[0] != null && s0.Owners[1] != null
                && watch.Mirror.Start.Seed == s0.Seed && ann.Clock.Phase == PunchRoomPhase.PreFight && ann.Clock.SecondsLeft > 50f);

            // Before the bell: Ann talks the plan through. Everyone hears her words and her fighter's answer.
            Step("Before the bell: Ann talks the plan through. Everyone hears her words and her fighter's...");
            annC.Send(Codec.Order("work the body all night, stay inside"));
            bool talked = await watch.Until(v => v.Corners.Any(c => c.Fighter == 0 && c.Words.Length > 0) && v.Corners.Any(c => c.Fighter == 0 && c.Say.Length > 0)
                && v.Orders.Any(o => o.Fighter == 0 && o.Kind == PunchOrdersKind.Stool && o.Orders.Target == Target.Body));
            PunchCornerInfo said = watch.Corners.FirstOrDefault(c => c.Fighter == 0 && c.Say.Length > 0);
            check($"pre-fight talk: the watcher hears Ann's words and her fighter's answer (\"{said?.Say}\"), and the plan goes in at once (body, inside)",
                talked && said != null && said.Between && !said.Computer && said.Phonemes.Length > 0
                && ann.Mirror != null && await ann.Until(v => v.Mirror.Match.Fighters[0].Orders.Target == Target.Body && v.Mirror.Match.Fighters[0].Orders.Range == RangePref.Inside));

            // Both corners READY: the bell rings now (the pre-fight wait was 10 s at this speed).
            Step("Both corners READY: the bell rings now (the pre-fight wait was 10 s at this speed).");
            var bell = Stopwatch.StartNew();
            annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
            bool rang = await ann.Until(v => v.Clock.Phase == PunchRoomPhase.Fighting, 8);
            check($"both corners READY ring the first bell early ({bell.Elapsed.TotalSeconds:0.0} s)", rang && bell.Elapsed.TotalSeconds < 5);

            // In the round: Ben shouts; Ann shouts twice, too fast for the second.
            Step("In the round: Ben shouts; Ann shouts twice, too fast for the second.");
            await ben.Until(v => v.Clock != null && v.Clock.Tick > 120);
            benC.Send(Codec.Order("hands up, high guard"));
            bool heardBen = await watch.Until(v => v.Corners.Any(c => c.Fighter == 1 && c.Words.Contains("high guard") && c.Reply != PunchCornerInfo.NoReply && !c.Between)
                && v.Orders.Any(o => o.Fighter == 1 && o.Kind == PunchOrdersKind.AtTick && o.Orders.Guard == Guard.High));
            annC.Send(Codec.Order("double the jab"));
            annC.Send(Codec.Order("now go to the body"));
            bool tooSoon = await ann.Until(v => v.Errors.Any(e => e.Contains("can't take more yet")));
            check($"in the round: Ben's shout and his fighter's answer reach the watcher, the plan lands a beat later; Ann's second shout inside 3 s is refused",
                heardBen && tooSoon);

            // The rest of the fight: the breaks (READY rings the bell), to the end; every copy stays in step.
            Step("The rest of the fight: the breaks (READY rings the bell), to the end; every copy stays ...");
            int breaks = 0;
            var fight = Stopwatch.StartNew();
            while (fight.Elapsed.TotalSeconds < 150)
            {
                bool ended = await ann.Until(v => (v.Clock != null && v.Clock.Phase == PunchRoomPhase.Break) || v.Mirror.Match.IsOver || (v.Room != null && v.Room.State == 0 && v.Room.LastReason.Length > 0), 60);
                if (!ended) break;
                if (ann.Room.State == 0 && ann.Room.LastReason.Length > 0) break;
                if (ann.Clock.Phase == PunchRoomPhase.Break)
                {
                    breaks++;
                    int round = ann.Clock.Round;
                    Step($"online fight: round {round} over, both corners READY (the server's mirror hashes checked so far: {watch.Mirror.Checked})");
                    if (breaks == 1)
                    {
                        benC.Send(Codec.Order("keep doing what you're doing"));
                        await watch.Until(v => v.Corners.Any(c => c.Fighter == 1 && c.Between && c.Say.Length > 0), 10);
                    }
                    annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
                    await ann.Until(v => v.Clock.Round > round || v.Mirror.Match.IsOver, 20);
                }
            }
            await ann.Until(v => v.Room != null && v.Room.State == 0 && v.Room.LastReason.Length > 0, 30);
            await watch.Until(v => v.Mirror.Match.IsOver, 10);
            await ben.Until(v => v.Mirror.Match.IsOver, 10);
            RoomStateInfo end = ann.Room;
            PunchMatch seen = watch.Mirror.Match;
            check($"the fight ends for everyone ({end?.LastReason}, {breaks} breaks): every copy in step ({ann.Mirror.Checked}/{watch.Mirror.Checked}/{ben.Mirror.Checked} hashes, {ann.Mirror.OutOfStep + watch.Mirror.OutOfStep + ben.Mirror.OutOfStep} out) with the server's winner",
                end != null && end.State == 0 && seen.IsOver && ann.Mirror.Match.IsOver && ben.Mirror.Match.IsOver
                && ann.Mirror.OutOfStep == 0 && watch.Mirror.OutOfStep == 0 && ben.Mirror.OutOfStep == 0 && watch.Mirror.Checked > 50
                && seen.Result.Winner == end.LastWinner && ann.Mirror.Match.StateHash() == seen.StateHash() && breaks >= 1);
            check($"the break: Ben's stool talk is heard by the watcher",
                watch.Corners.Any(c => c.Fighter == 1 && c.Between && c.Say.Length > 0 && !c.Computer));

            // A late joiner, then Ann alone against the computer's corner.
            Step("A late joiner, then Ann alone against the computer's corner.");
            benC.Send(Codec.Leave());
            await ann.Until(v => v.Room != null && !v.Room.Seats[1].Taken, 10);
            annC.Send(Codec.SetReady(true));
            await ann.Until(v => v.Room != null && v.Room.Seats[0].Ready, 10);
            annC.Send(Codec.StartMatch());
            await ann.Until(v => v.Starts == 2 && v.Clock != null && v.Clock.Phase == PunchRoomPhase.PreFight, 10);
            annC.Send(Codec.SetReady(true));
            bool barked = await ann.Until(v => v.Corners.Any(c => c.Fighter == 1 && c.Computer && c.Say.Length > 0), 15);
            await ann.Until(v => v.Clock.Tick > 400, 20);
            await using var lateC = await TestClient.Connect(url, null);
            var late = new PunchView(lateC, "late");
            lateC.Send(Codec.Watch(room.Id));
            bool caught = await late.Until(v => v.Mirror != null && v.Clock != null && v.Mirror.Match.Tick >= 400, 15);
            await late.Until(v => v.Mirror.Checked > 5, 10);
            check($"alone against the computer's corner: its bark at the bell reaches the room (\"{ann.Corners.FirstOrDefault(c => c.Computer).Say}\"), and a late watcher catches up in step ({late.Mirror?.Checked} hashes, {late.Mirror?.OutOfStep} out)",
                barked && caught && late.Mirror.OutOfStep == 0 && late.Mirror.Start.Names[1] == "RIVAL" && late.Mirror.Start.Owners[1] == null);
            annC.Send(Codec.Leave());
            lateC.Send(Codec.Leave());
        }
    }
}
