using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Multiplayer phase 6: the rematch vote, and players dropping out of and coming back to a series, through the real
    /// server (fake orders and fake coach, never Claude).
    /// </summary>
    public static partial class NetChecks
    {
        private static async Task RematchChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            Console.WriteLine("== multiplayer rematch and resilience (phase 6)");
            // This one waits on a 30 s rewrite, so it runs beside the others and reports at the end.
            Task<List<(string, bool)>> gone = GoneRewrite(url, auth);
            await VoteAndRejoinChecks(check, url, auth);
            await MajorityChecks(check, url, auth);
            await MidMatchRejoin(check, url, auth);
            foreach ((string name, bool ok) in await gone) check(name, ok);
        }

        private static RoomConfig RematchCfg(int bestOf, float speed = 30f, int robots = 2) =>
            new RoomConfig { Robots = robots, Arena = 1, Speed = speed, BestOf = bestOf };

        private static async Task<List<BotEntry>> Library(Inbox i)
        {
            int mark = i.Mark;
            i.C.Send(Codec.ListBots());
            byte[] m = await i.Next(MsgType.BotList, 10, mark);
            return m == null ? new List<BotEntry>() : Codec.ReadBotList(Codec.Body(m));
        }

        private static string Wins(RoomStateInfo s) => s == null ? "?" : string.Join("-", s.Series.Wins);

        /// <summary>Readies the given players in every break until the series is over; returns the final room state.</summary>
        private static async Task<RoomStateInfo> PlayOut(Inbox watch, int mark, int lastRound, params Inbox[] ready)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 150)
            {
                RoomStateInfo s = await watch.Room(x => x.Series.Phase == SeriesPhase.Over || (x.State == 2 && x.Series.Phase == SeriesPhase.Break && x.Series.Round > lastRound), 60, mark);
                if (s == null) return null;
                mark = watch.Mark;
                if (s.Series.Phase == SeriesPhase.Over) return s;
                lastRound = s.Series.Round;
                foreach (Inbox i in ready) i.C.Send(Codec.SetReady(true));
            }
            return null;
        }

        // ------------------------------------------------------------------ the vote, then a series with a player dropping and returning

        private static async Task VoteAndRejoinChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            string samToken = await Dev(auth, "Sam6");
            await using var c1 = await TestClient.Connect(url, await Dev(auth, "Ria6"));
            await using var c3 = await TestClient.Connect(url, await Dev(auth, "Tom6"));
            await using var c4 = await TestClient.Connect(url, null);
            var samConn = await TestClient.Connect(url, samToken);
            Inbox ria = new Inbox(c1), sam = new Inbox(samConn), tom = new Inbox(c3), anon = new Inbox(c4);
            const string samId = "dev:sam6";

            ria.C.Send(Codec.CreateRoom(RematchCfg(1)));
            RoomStateInfo room = await ria.Room(_ => true);
            foreach (Inbox i in new[] { sam, tom, anon }) { i.C.Send(Codec.Watch(room.Id)); await i.Room(_ => true); }
            sam.C.Send(Codec.TakeSeat(1));
            await ria.Room(s => s.Seats[1].Taken);
            sam.C.Send(Codec.PickBot("Dart"));
            await ria.Room(s => s.Seats[1].Bot == "Dart");

            // ---- refusals
            ria.C.Send(Codec.VoteRematch(true));
            string early = await ria.Error();
            tom.C.Send(Codec.VoteRematch(true));
            string tomErr = await tom.Error();
            anon.C.Send(Codec.VoteRematch(true));
            string anonErr = await anon.Error();
            ria.C.Send(Codec.SetReady(true));
            sam.C.Send(Codec.SetReady(true));
            await ria.Room(s => s.Seats.All(x => x.Ready));
            int riaMark = ria.Mark;
            ria.C.Send(Codec.StartMatch());
            ria.C.Send(Codec.VoteRematch(true)); // handled right behind the start: the match is running
            string midErr = await ria.Error();
            Stream first = await ria.Run(120, riaMark);
            RoomStateInfo after = await ria.Room(s => s.State == 0 && s.Series.Phase == SeriesPhase.Over, 30, riaMark);
            check($"a rematch vote is refused before any match, for watchers, and mid-match (\"{early}\" · \"{tomErr}\" · \"{anonErr}\" · \"{midErr}\")",
                early.Contains("play a match") && tomErr.Contains("seated") && anonErr.Contains("sign in") && midErr.Contains("wait")
                && first != null && after != null && after.Seats.All(x => !x.Rematch));
            if (after == null) { await samConn.DisposeAsync(); return; }

            // ---- one vote of two: shown to everyone, nothing starts. A vote can be taken back; a rule change clears them.
            ria.C.Send(Codec.PickBot("Titan"));
            await ria.Room(s => s.Seats[0].Bot == "Titan");
            riaMark = ria.Mark;
            ria.C.Send(Codec.VoteRematch(true));
            RoomStateInfo oneAnon = await anon.Room(s => s.Seats[0].Rematch, 10);
            RoomStateInfo oneSam = await sam.Room(s => s.Seats[0].Rematch, 10);
            RoomStateInfo oneTom = await tom.Room(s => s.Seats[0].Rematch, 10);
            await ria.Drain(0.5);
            check("with two players, one REMATCH vote shows on the seat for everyone (players and watchers) and doesn't start anything",
                oneAnon != null && oneSam != null && oneTom != null && oneAnon.State == 0 && !oneAnon.Seats[1].Rematch && !ria.Since(riaMark, MsgType.MatchStart).Any());

            ria.C.Send(Codec.VoteRematch(false));
            RoomStateInfo tookBack = await anon.Room(s => !s.Seats[0].Rematch, 10);
            ria.C.Send(Codec.VoteRematch(true));
            RoomStateInfo votedAgain = await anon.Room(s => s.Seats[0].Rematch, 10);
            ria.C.Send(Codec.UpdateConfig(RematchCfg(3)));
            RoomStateInfo cleared = await anon.Room(s => s.Config.BestOf == 3, 10);
            await ria.Drain(0.3);
            check("a vote can be taken back, and the host changing the rules clears every vote",
                tookBack != null && votedAgain != null && cleared != null && cleared.State == 0 && cleared.Seats.All(x => !x.Rematch) && !ria.Since(riaMark, MsgType.MatchStart).Any());

            // ---- both vote: a best of 3 starts with the room's settings, no host START, nobody READY.
            riaMark = ria.Mark;
            int samMark = sam.Mark;
            ria.C.Send(Codec.VoteRematch(true));
            await anon.Room(s => s.Seats[0].Rematch, 10);
            sam.C.Send(Codec.VoteRematch(true));
            byte[] startMsg = await ria.Next(MsgType.MatchStart, 30, riaMark);
            MatchStartInfo st = startMsg == null ? null : Codec.ReadMatchStart(Codec.Body(startMsg));
            RoomStateInfo playing = await ria.Room(s => s.State == 1, 10, riaMark);
            check($"the second vote starts the rematch at once, as a new series with the same settings and the bots picked while waiting, without host START or READY ({string.Join(" v ", st?.Settings.Bots ?? new string[0])}, best of {playing?.Series.BestOf}, round {playing?.Series.Round})",
                st != null && playing != null && st.Settings.Bots[0] == "Titan" && st.Settings.Bots[1] == "Dart" && st.Owners[0] == "dev:ria6" && st.Owners[1] == samId
                && playing.Series.BestOf == 3 && playing.Series.Round == 1 && playing.Series.Phase == SeriesPhase.Playing && playing.Series.Wins.Sum() == 0
                && playing.Seats.All(x => !x.Ready) && playing.Seats.All(x => !x.Rematch));
            if (st == null) { await samConn.DisposeAsync(); return; }

            // ---- Sam drops mid-round 1 and stays away into the break.
            await sam.Next(MsgType.Frame, 10, samMark);
            ria.C.Send(Codec.Order("go aggressive"));
            await samConn.DisposeAsync();
            RoomStateInfo dropped = await ria.Room(s => s.Seats[1].Taken && !s.Seats[1].Connected, 30, riaMark);
            Stream r1 = await ria.Run(120, riaMark);
            RoomStateInfo brk = await ria.Room(s => s.State == 2, 30, riaMark);
            byte[] ordersMsg = await ria.Next(MsgType.MatchOrders, 10, riaMark);
            List<OrderLogEntry> orders = ordersMsg == null ? null : Codec.ReadMatchOrders(Codec.Body(ordersMsg));
            check($"a player who drops mid-round keeps their seat into the coaching break while their robot fights the round out (dropped in state {dropped?.State}; round 1: {r1?.End?.Reason}; wins {Wins(brk)})",
                dropped != null && dropped.State == 1 && r1 != null && r1.Start.Owners[1] == samId && brk != null && brk.Series.Round == 2
                && brk.Seats[1].UserId == samId && !brk.Seats[1].Connected && brk.Seats[1].Bot == "Dart");
            if (brk == null) return;

            // ---- a watcher arriving in the break gets the score and the round's orders.
            await using var lateConn = await TestClient.Connect(url, null);
            var late = new Inbox(lateConn);
            late.C.Send(Codec.Watch(room.Id));
            RoomStateInfo lateRoom = await late.Room(_ => true, 10);
            await late.Drain(0.4);
            byte[] lateOrdersMsg = late.Since(0, MsgType.MatchOrders).FirstOrDefault();
            List<OrderLogEntry> lateOrders = lateOrdersMsg == null ? null : Codec.ReadMatchOrders(Codec.Body(lateOrdersMsg));
            check($"a watcher who joins during a break gets the series score and the last round's orders, and no coach status (round {lateRoom?.Series.Round}, wins {Wins(lateRoom)}, {lateOrders?.Count} order: \"{lateOrders?.FirstOrDefault()?.Words}\")",
                lateRoom != null && lateRoom.State == 2 && lateRoom.Series.Phase == SeriesPhase.Break && lateRoom.Series.Round == 2 && lateRoom.Series.BestOf == 3
                && lateRoom.Series.Wins.SequenceEqual(brk.Series.Wins) && lateRoom.Series.RoundWinners.Length == 1 && lateRoom.Series.SecondsLeft > 0
                && orders != null && lateOrders != null && lateOrders.Count == orders.Count && lateOrders.Count == 1 && lateOrders[0].Words == "go aggressive" && lateOrders[0].Robot == 0
                && !late.Since(0, MsgType.CoachStatus).Any() && !late.Since(0, MsgType.MatchStart).Any());

            // ---- Sam comes back on a new connection: seat, score, orders and coach status; coaches, readies, plays on.
            await using var samConn2 = await TestClient.Connect(url, samToken);
            var sam2 = new Inbox(samConn2);
            sam2.C.Send(Codec.Watch(room.Id));
            RoomStateInfo back = await sam2.Room(_ => true, 10);
            CoachStatusInfo backStatus = await sam2.Status(_ => true, 5);
            bool backOrders = sam2.Since(0, MsgType.MatchOrders).Any();
            check($"rejoining in the break on a new connection gives the seat back, with the series score, the round's orders and their coach status (seat {(back?.Seats[1].Connected == true ? "connected" : "not connected")}, wins {Wins(back)}, {backStatus?.RewritesLeft}/{backStatus?.RewritesPerHour} rewrites)",
                back != null && back.State == 2 && back.Seats[1].UserId == samId && back.Seats[1].Connected && back.Series.Round == 2 && back.Series.Wins.SequenceEqual(brk.Series.Wins)
                && backOrders && backStatus != null && backStatus.Phase == CoachPhase.None && backStatus.RewritesLeft == TestRewritesPerHour);

            sam2.C.Send(Codec.CoachNote("stay back"));
            CoachStatusInfo done = await sam2.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 30);
            string v2 = done?.NewBot?.PickId ?? "none";
            riaMark = ria.Mark;
            ria.C.Send(Codec.SetReady(true));
            sam2.C.Send(Codec.SetReady(true));
            Stream r2 = await ria.Run(60, riaMark);
            RoomStateInfo fin = await PlayOut(ria, riaMark, 2, ria, sam2);
            check($"back in their seat they can coach and ready, and the series plays to its end (\"{done?.NewBot?.Name}\" fights round 2; final wins {Wins(fin)} over {fin?.Series.Round} rounds)",
                done != null && done.Phase == CoachPhase.Ready && done.NewBot.Name == "DART V2" && r2 != null && r2.Start.Settings.Bots[1] == v2 && r2.Start.Owners[1] == samId
                && fin != null && fin.State == 0 && fin.Series.Phase == SeriesPhase.Over && fin.Series.BestOf == 3 && fin.Seats[0].Taken && fin.Seats[1].UserId == samId && fin.Seats[1].Connected);
            if (fin == null || done?.NewBot == null) return;

            // ---- each player chooses their bot for the rematch; the default is the one they ended with; picking keeps a vote.
            ria.C.Send(Codec.UpdateConfig(RematchCfg(7)));
            await ria.Room(s => s.Config.BestOf == 7);
            sam2.C.Send(Codec.VoteRematch(true));
            await ria.Room(s => s.Seats[1].Rematch);
            sam2.C.Send(Codec.PickBot("Brawler"));
            RoomStateInfo pickedSample = await ria.Room(s => s.Seats[1].Bot == "Brawler");
            sam2.C.Send(Codec.PickBot(v2));
            RoomStateInfo pickedLib = await ria.Room(s => s.Seats[1].Bot == v2);
            ria.C.Send(Codec.PickBot("Skirmisher"));
            await ria.Room(s => s.Seats[0].Bot == "Skirmisher");
            riaMark = ria.Mark;
            int sam2Mark = sam2.Mark;
            ria.C.Send(Codec.VoteRematch(true));
            Stream b1 = await ria.Run(120, riaMark);
            check($"after the series the seat keeps the bot it ended with (\"{fin.Seats[1].BotName}\"); players can pick another, a version coached during the series included, without losing their vote, and the rematch uses the picks ({string.Join(" v ", b1?.Start.Settings.Bots ?? new string[0])})",
                fin.Seats[1].Bot == v2 && fin.Seats[1].BotName == "DART V2" && pickedSample != null && pickedSample.Seats[1].Rematch && pickedLib != null && pickedLib.Seats[1].Rematch
                && pickedLib.Seats[1].BotName == "DART V2" && b1 != null && b1.Start.Settings.Bots[0] == "Skirmisher" && b1.Start.Settings.Bots[1] == v2);
            if (b1 == null) return;

            // ---- best of 7, break 1: Sam starts a slow rewrite, drops, and comes back while it's still running.
            RoomStateInfo brk1 = await ria.Room(s => s.State == 2 && s.Series.Round == 2, 30, riaMark);
            await sam2.Room(s => s.State == 2 && s.Series.Round == 2, 30, sam2Mark);
            sam2.C.Send(Codec.CoachNote("slow and careful"));
            await sam2.Status(s => s.Phase == CoachPhase.Rewriting, 10);
            await samConn2.DisposeAsync();
            await ria.Room(s => !s.Seats[1].Connected, 10);
            await using var samConn3 = await TestClient.Connect(url, samToken);
            var sam3 = new Inbox(samConn3);
            sam3.C.Send(Codec.Watch(room.Id));
            RoomStateInfo back3 = await sam3.Room(_ => true, 10);
            CoachStatusInfo running = await sam3.Status(_ => true, 5);
            CoachStatusInfo done3 = await sam3.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 15);
            string v3 = done3?.NewBot?.PickId ?? "none";
            riaMark = ria.Mark;
            int sam3Mark = sam3.Mark;
            ria.C.Send(Codec.SetReady(true));
            sam3.C.Send(Codec.SetReady(true));
            Stream b2 = await ria.Run(60, riaMark);
            check($"a player who drops with a rewrite running and rejoins in the same break gets its status as it stands, then its result ({running?.Phase} \"{running?.Note}\" → {done3?.Phase} \"{done3?.NewBot?.Name}\", {done3?.RewritesLeft} left), and the version fights the next round",
                brk1 != null && back3 != null && back3.State == 2 && back3.Seats[1].UserId == samId && back3.Seats[1].Coach == CoachPhase.Rewriting
                && running != null && running.Phase == CoachPhase.Rewriting && running.Note == "slow and careful" && running.RewritesLeft == TestRewritesPerHour - 2
                && done3 != null && done3.Phase == CoachPhase.Ready && done3.NewBot.Name == "DART V3" && b2 != null && b2.Start.Settings.Bots[1] == v3);
            if (b2 == null) return;

            // ---- break 2: Sam starts another and stays away; a watcher arrives; the round starts without Sam.
            RoomStateInfo brk2 = await ria.Room(s => s.State == 2 && s.Series.Round == 3, 30, riaMark);
            await sam3.Room(s => s.State == 2 && s.Series.Round == 3, 30, sam3Mark);
            sam3.C.Send(Codec.CoachNote("slow once more"));
            await sam3.Status(s => s.Phase == CoachPhase.Rewriting, 10);
            await samConn3.DisposeAsync();
            await ria.Room(s => !s.Seats[1].Connected, 10);

            await using var lateConn2 = await TestClient.Connect(url, null);
            var late2 = new Inbox(lateConn2);
            late2.C.Send(Codec.Watch(room.Id));
            RoomStateInfo late2Room = await late2.Room(_ => true, 10);
            await late2.Drain(0.4);
            byte[] rvMsg = late2.Since(0, MsgType.RoundReveal).FirstOrDefault();
            RoundRevealInfo rv = rvMsg == null ? new RoundRevealInfo() : Codec.ReadRoundReveal(Codec.Body(rvMsg));
            RevealEntry e = rv.Entries.FirstOrDefault();
            check($"a watcher who joins mid-series gets the latest code reveal with the score (round {rv.Round}: {e?.Player} \"{e?.Note}\", {e?.OldName} → {e?.NewName}; wins {Wins(late2Room)})",
                brk2 != null && late2Room != null && late2Room.State == 2 && late2Room.Series.Round == 3 && late2Room.Series.BestOf == 7 && late2Room.Series.RoundWinners.Length == 2
                && late2Room.Series.Wins.SequenceEqual(brk2.Series.Wins) && rv.Round == 2 && rv.Entries.Count == 1 && e.Robot == 1 && e.Note == "slow and careful"
                && e.OldName == "DART V2" && e.NewName == "DART V3" && e.NewCode.Contains("slow and careful") && late2.Since(0, MsgType.MatchOrders).Any()
                && !late2.Since(0, MsgType.CoachStatus).Any());

            riaMark = ria.Mark;
            var waitClock = Stopwatch.StartNew();
            ria.C.Send(Codec.SetReady(true)); // the only connected player: the break ends, bar the rewrite still running
            byte[] start3 = await ria.Next(MsgType.MatchStart, 30, riaMark);
            double waited = waitClock.Elapsed.TotalSeconds;
            MatchStartInfo st3 = start3 == null ? null : Codec.ReadMatchStart(Codec.Body(start3));
            await using var samConn4 = await TestClient.Connect(url, samToken);
            var sam4 = new Inbox(samConn4);
            sam4.C.Send(Codec.Watch(room.Id));
            RoomStateInfo back4 = await sam4.Room(_ => true, 10);
            List<BotEntry> lib = await Library(sam4);
            BotEntry v4 = lib.FirstOrDefault(b => b.Name == "DART V4");
            check($"the break doesn't wait for a player who's gone; a rewrite that finished while they were away is theirs when they return and fights the round after it finished (round 3 started {waited:0.0} s after the other player's READY with {st3?.Settings.Bots[1]}; library: {string.Join(", ", lib.Select(b => b.Name))})",
                st3 != null && waited < TestLateSeconds && v4 != null && st3.Settings.Bots[1] == v4.PickId && st3.Owners[1] == samId
                && back4 != null && back4.Seats[1].UserId == samId && back4.Seats[1].Connected && back4.Series.BestOf == 7);

            RoomStateInfo fin7 = await PlayOut(ria, riaMark, 3, ria, sam4);
            check($"the series with a player coming and going plays to its end with both seats kept (wins {Wins(fin7)} over {fin7?.Series.Round} rounds)",
                fin7 != null && fin7.State == 0 && fin7.Series.Phase == SeriesPhase.Over && (fin7.Series.Wins.Max() >= 4 || fin7.Series.RoundWinners.Length == 7)
                && fin7.Seats[0].Taken && fin7.Seats[1].UserId == samId && v4 != null && fin7.Seats[1].Bot == v4.PickId);
        }

        // ------------------------------------------------------------------ majority, and people who didn't vote

        private static async Task MajorityChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var c1 = await TestClient.Connect(url, await Dev(auth, "Ann6"));
            await using var c2 = await TestClient.Connect(url, await Dev(auth, "Bob6"));
            await using var c3 = await TestClient.Connect(url, await Dev(auth, "Cy6"));
            await using var c4 = await TestClient.Connect(url, await Dev(auth, "Dee6"));
            Inbox ann = new Inbox(c1), bob = new Inbox(c2), cy = new Inbox(c3), dee = new Inbox(c4);

            ann.C.Send(Codec.CreateRoom(RematchCfg(1, 100f, 3)));
            RoomStateInfo room = await ann.Room(_ => true);
            foreach (Inbox i in new[] { bob, cy, dee }) { i.C.Send(Codec.Watch(room.Id)); await i.Room(_ => true); }
            bob.C.Send(Codec.TakeSeat(1));
            cy.C.Send(Codec.TakeSeat(2));
            await ann.Room(s => s.Seats[1].Taken && s.Seats[2].Taken);
            foreach (Inbox i in new[] { ann, bob, cy }) i.C.Send(Codec.SetReady(true));
            await ann.Room(s => s.Seats.All(x => x.Ready));
            int annMark = ann.Mark;
            ann.C.Send(Codec.StartMatch());
            Stream first = await ann.Run(120, annMark);
            await ann.Room(s => s.State == 0 && s.Series.Phase == SeriesPhase.Over, 30, annMark);

            // Two of three vote; the host doesn't.
            annMark = ann.Mark;
            bob.C.Send(Codec.VoteRematch(true));
            RoomStateInfo one = await ann.Room(s => s.Seats[1].Rematch, 10);
            await ann.Drain(0.4);
            bool quiet = !ann.Since(annMark, MsgType.MatchStart).Any();
            cy.C.Send(Codec.VoteRematch(true));
            Stream again = await ann.Run(120, annMark);
            int endMark = ann.Mark;
            RoomStateInfo playing = await ann.Room(s => s.State == 1, 10, annMark);
            byte[] statusMsg = await ann.Next(MsgType.PlayerStatus, 5, annMark);
            PlayerStatusInfo annStatus = statusMsg == null ? null : Codec.ReadPlayerStatus(Codec.Body(statusMsg));
            Replay rep = again == null ? null : Replay.Verify(again, wholeStream: true);
            check($"with three players one vote isn't enough, two are: the rematch starts ({(first == null ? "no first match" : "1 of 3 quiet: " + quiet)}, owners {string.Join(", ", again?.Start.Owners.Select(o => o ?? "AI") ?? new string[0])})",
                first != null && one != null && one.State == 0 && quiet && again != null && again.Start.Owners[1] == "dev:bob6" && again.Start.Owners[2] == "dev:cy6");
            check($"the player who didn't vote is moved to watching, their seat goes to an AI bot ({again?.Start.Names[0]}), they stay host, and they still get the whole match as a watcher ({rep?.Summary})",
                again != null && playing != null && again.Start.Owners[0] == null && MatchSetup.MakeSample(again.Start.Names[0]) != null && !playing.Seats[0].Taken
                && playing.Watchers == 2 && playing.HostUserId == "dev:ann6" && annStatus != null && annStatus.Robot == -1 && again.Frames.Count > 0 && rep.Ok && rep.EndMatches);
            if (again == null) return;

            // Four players: two votes of four is not a majority; when one who hadn't voted leaves their seat, two of three is.
            await ann.Room(s => s.State == 0 && s.Series.Phase == SeriesPhase.Over, 30, endMark);
            ann.C.Send(Codec.TakeSeat(0));
            await ann.Room(s => s.Seats[0].Taken);
            ann.C.Send(Codec.UpdateConfig(RematchCfg(1, 100f, 4)));
            await ann.Room(s => s.Config.Robots == 4);
            dee.C.Send(Codec.TakeSeat(3));
            await ann.Room(s => s.Seats[3].Taken);
            annMark = ann.Mark;
            bob.C.Send(Codec.VoteRematch(true));
            cy.C.Send(Codec.VoteRematch(true));
            RoomStateInfo two = await ann.Room(s => s.Seats[1].Rematch && s.Seats[2].Rematch, 10);
            await ann.Drain(0.4);
            bool quiet4 = !ann.Since(annMark, MsgType.MatchStart).Any();
            dee.C.Send(Codec.LeaveSeat());
            Stream four = await ann.Run(120, annMark);
            endMark = ann.Mark;
            RoomStateInfo playing4 = await ann.Room(s => s.State == 1, 10, annMark);
            RoomStateInfo over4 = await ann.Room(s => s.State == 0, 30, endMark);
            check($"with four players two votes aren't a majority; once a player who hadn't voted leaves their seat, two of three are, and it starts (2 of 4 quiet: {quiet4}; owners {string.Join(", ", four?.Start.Owners.Select(o => o ?? "AI") ?? new string[0])})",
                two != null && two.State == 0 && quiet4 && four != null && four.Start.Owners.Length == 4 && four.Start.Owners[0] == null && four.Start.Owners[1] == "dev:bob6"
                && four.Start.Owners[2] == "dev:cy6" && four.Start.Owners[3] == null && playing4 != null && playing4.Watchers == 2 && playing4.HostUserId == "dev:ann6");
            check("votes are cleared when the rematch starts and stay cleared after it",
                playing4 != null && playing4.Seats.All(x => !x.Rematch) && over4 != null && over4.Seats.All(x => !x.Rematch && !x.Ready));
        }

        // ------------------------------------------------------------------ rejoining a running match

        private static async Task MidMatchRejoin(Action<string, bool> check, string url, AuthClient auth)
        {
            string jayToken = await Dev(auth, "Jay6");
            await using var c1 = await TestClient.Connect(url, await Dev(auth, "Ida6"));
            var jayConn = await TestClient.Connect(url, jayToken);
            Inbox ida = new Inbox(c1), jay = new Inbox(jayConn);
            ida.C.Send(Codec.CreateRoom(RematchCfg(3, 4f)));
            RoomStateInfo room = await ida.Room(_ => true);
            jay.C.Send(Codec.Watch(room.Id)); await jay.Room(_ => true);
            jay.C.Send(Codec.TakeSeat(1));
            await ida.Room(s => s.Seats[1].Taken);
            ida.C.Send(Codec.SetReady(true)); jay.C.Send(Codec.SetReady(true));
            await ida.Room(s => s.Seats.All(x => x.Ready));
            ida.C.Send(Codec.StartMatch());
            await jay.Next(MsgType.MatchStart);
            await jay.Next(MsgType.Frame);
            await jayConn.DisposeAsync();
            await ida.Room(s => s.Seats[1].Taken && !s.Seats[1].Connected, 10);

            await using var jayConn2 = await TestClient.Connect(url, jayToken);
            var jay2 = new Inbox(jayConn2);
            jay2.C.Send(Codec.Watch(room.Id));
            await jay2.Next(MsgType.Frame, 10);
            await jay2.Drain(0.3);
            List<MsgType> got = jay2.Log.Select(Codec.TypeOf).ToList();
            int iRoom = got.IndexOf(MsgType.RoomState), iStart = got.IndexOf(MsgType.MatchStart), iStatus = got.IndexOf(MsgType.PlayerStatus),
                iSlow = got.IndexOf(MsgType.SlowMoState), iFrame = got.IndexOf(MsgType.Frame);
            RoomStateInfo rs = iRoom < 0 ? null : Codec.ReadRoomState(Codec.Body(jay2.Log[iRoom]));
            PlayerStatusInfo ps = iStatus < 0 ? null : Codec.ReadPlayerStatus(Codec.Body(jay2.Log[iStatus]));
            check($"rejoining a running round of a series gives, in order: the room with the series, the match start, your player status, the slow-mo state, then frames (robot {ps?.Robot}, {ps?.SlowMoLeft:0} s slow-mo; best of {rs?.Series.BestOf} round {rs?.Series.Round})",
                iRoom == 0 && iStart > iRoom && iStatus > iStart && iSlow > iStatus && iFrame > iSlow && rs.State == 1 && rs.Series.BestOf == 3 && rs.Series.Round == 1
                && rs.Series.Phase == SeriesPhase.Playing && rs.Seats[1].UserId == "dev:jay6" && rs.Seats[1].Connected && ps.Robot == 1 && ps.SlowMoLeft == 10f);
        }

        // ------------------------------------------------------------------ a rewrite outliving its player's seat

        /// <summary>
        /// A best of 3 where one player starts a very slow rewrite (30 s) in the first break and leaves for good: the series
        /// ends and frees their seat while it's still running, and it must still land in their library.
        /// </summary>
        private static async Task<List<(string, bool)>> GoneRewrite(string url, AuthClient auth)
        {
            var results = new List<(string, bool)>();
            try
            {
                string halToken = await Dev(auth, "Hal6");
                await using var c1 = await TestClient.Connect(url, await Dev(auth, "Gus6"));
                var halConn = await TestClient.Connect(url, halToken);
                Inbox gus = new Inbox(c1), hal = new Inbox(halConn);
                gus.C.Send(Codec.CreateRoom(RematchCfg(3, 100f)));
                RoomStateInfo room = await gus.Room(_ => true);
                hal.C.Send(Codec.Watch(room.Id)); await hal.Room(_ => true);
                hal.C.Send(Codec.TakeSeat(1));
                await gus.Room(s => s.Seats[1].Taken);
                hal.C.Send(Codec.PickBot("Dart"));
                await gus.Room(s => s.Seats[1].Bot == "Dart");
                gus.C.Send(Codec.SetReady(true)); hal.C.Send(Codec.SetReady(true));
                await gus.Room(s => s.Seats.All(x => x.Ready));
                int mark = gus.Mark, halMark = hal.Mark;
                gus.C.Send(Codec.StartMatch());
                await hal.Room(s => s.State == 2, 60, halMark);
                hal.C.Send(Codec.CoachNote("glacial patience"));
                CoachStatusInfo started = await hal.Status(s => s.Phase == CoachPhase.Rewriting, 10);
                var clock = Stopwatch.StartNew();
                await halConn.DisposeAsync();

                var rounds = new List<string>();
                RoomStateInfo fin = null;
                int lastRound = 1;
                while (clock.Elapsed.TotalSeconds < 60)
                {
                    RoomStateInfo s = await gus.Room(x => x.Series.Phase == SeriesPhase.Over || (x.State == 2 && x.Series.Phase == SeriesPhase.Break && x.Series.Round > lastRound), 60, mark);
                    if (s == null) break;
                    mark = gus.Mark;
                    if (s.Series.Phase == SeriesPhase.Over) { fin = s; break; }
                    lastRound = s.Series.Round;
                    gus.C.Send(Codec.SetReady(true));
                }
                double freedAt = clock.Elapsed.TotalSeconds;
                List<MatchStartInfo> starts = gus.Log.Where(m => Codec.TypeOf(m) == MsgType.MatchStart).Select(m => Codec.ReadMatchStart(Codec.Body(m))).ToList();
                results.Add(($"a player gone for the rest of a series: their robot fights every round with its bot, and at the end their seat is freed ({starts.Count} rounds, all with {string.Join("/", starts.Select(x => x.Settings.Bots[1]).Distinct())}; wins {Wins(fin)}; series over {freedAt:0.0} s after they left)",
                    started != null && fin != null && fin.State == 0 && !fin.Seats[1].Taken && starts.Count >= 2 && starts.All(x => x.Owners[1] == "dev:hal6" && x.Settings.Bots[1] == "Dart")));

                await using var halConn2 = await TestClient.Connect(url, halToken);
                var hal2 = new Inbox(halConn2);
                List<BotEntry> before = await Library(hal2);
                bool stillRunning = !before.Any(b => b.Name == "DART V2");
                List<BotEntry> lib = before;
                while (clock.Elapsed.TotalSeconds < 75 && !lib.Any(b => b.Name == "DART V2"))
                {
                    await Task.Delay(1000);
                    lib = await Library(hal2);
                }
                BotEntry v2 = lib.FirstOrDefault(b => b.Name == "DART V2");
                results.Add(($"a rewrite still running when its player's seat is freed isn't cancelled: it finishes and is in their library when they sign back in (still running at series end: {stillRunning}; \"{v2?.Name}\" there {clock.Elapsed.TotalSeconds:0} s after the note)",
                    fin != null && stillRunning && v2 != null && v2.Version == 2 && v2.BaseName == "Dart"));
            }
            catch (Exception e)
            {
                results.Add(($"the gone-player rewrite checks ran without an exception ({e.GetType().Name}: {e.Message})", false));
            }
            return results;
        }
    }
}
