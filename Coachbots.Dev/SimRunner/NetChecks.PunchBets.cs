using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    // Punch! online, phase 11: watchers bet on a live fight with server-held chips, answer the bookie's flash questions,
    // and listen in on both corners' live voices. Part of `punch-net`.
    public static partial class NetChecks
    {
        // ------------------------------------------------------------------ offline: the wire and the voice codec

        private static void PunchListenCodecChecks(Action<string, bool> check)
        {
            Console.WriteLine("== Punch! online: betting messages and the listen-in voice codec (phase 11)");
            // A board, a question and a book come back as they went.
            Step("A board, a question and a book come back as they went.");
            var spec = new FightSpec { Seed = 4242, Names = new[] { "ANN", "BEN" } };
            PunchBoard board = PunchOdds.Price(spec, null, 40, 7);
            PunchBoard b2 = PunchBetCodec.ReadBoard(Codec.Body(PunchBetCodec.Board(board)));
            var q = new FlashQuestion { Kind = FlashKind.TenPlus, Fighter = 1, Round = 2, PricedTick = 1000, LockTick = 1300, Text = "DOES BEN LAND 10?", Options = new[] { "YES", "NO" }, Prob = new[] { 0.4f, 0.6f }, Pays = new long[] { 60, 40 }, Answer = 1, Result = -1 };
            FlashQuestion q2 = PunchBetCodec.ReadFlash(Codec.Body(PunchBetCodec.Flash(q)));
            var book = new PunchBookInfo { Wallet = new PunchWallet { Chips = 777 }.Save(), Note = "ON", Paid = 5, Refused = true };
            book.Bets.Add(new PunchBet { Market = BetMarket.Round, Option = 3, Stake = 50, Odds = 4.5f, PlacedRound = 2, Status = BetStatus.Won, Payout = 225, Label = "GOES THE DISTANCE" });
            PunchBookInfo bk2 = PunchBetCodec.ReadBook(Codec.Body(PunchBetCodec.Book(book)));
            bool boardSame = true;
            for (int k = 0; k < 3; k++)
                for (int o = 0; o < board.Odds[k].Length; o++)
                    boardSame &= b2.Odds[k][o] == board.Odds[k][o] && b2.Prob[k][o] == board.Prob[k][o] && b2.Labels[k][o] == board.Labels[k][o] && b2.Counts[k][o] == board.Counts[k][o];
            check("protocol 14: a board, a flash question and a watcher's book read back as written",
                Codec.ProtocolVersion == 14 && boardSame && b2.Sims == 40
                && q2.Kind == FlashKind.TenPlus && q2.Fighter == 1 && q2.LockTick == 1300 && q2.Options[1] == "NO" && q2.Pays[0] == 60 && q2.Answer == 1 && q2.Result == -1
                && PunchWallet.Load(bk2.Wallet).Chips == 777 && bk2.Bets.Count == 1 && bk2.Bets[0].Payout == 225 && bk2.Bets[0].Label == "GOES THE DISTANCE" && bk2.Refused && bk2.Paid == 5);

            // The voice: a 48 kHz "voice" in, 8 kHz IMA ADPCM chunks out, and back.
            Step("The voice: a 48 kHz \"voice\" in, 8 kHz IMA ADPCM chunks out, and back.");
            var enc = new PunchVoiceEncoder();
            enc.Begin();
            const int inRate = 48000;
            var mic = new float[inRate]; // one second
            for (int i = 0; i < mic.Length; i++) mic[i] = 0.5f * MathF.Sin(2f * MathF.PI * 300f * i / inRate) + 0.2f * MathF.Sin(2f * MathF.PI * 700f * i / inRate);
            for (int at = 0; at < mic.Length; at += 960) enc.Feed(mic, at, 960, inRate); // 20 ms at a time, as the microphone gives it
            var chunks = new List<PunchVoiceChunk>();
            PunchVoiceChunk c;
            while ((c = enc.Take()) != null) chunks.Add(c);
            chunks.Add(enc.Take(true));
            int samples = chunks.Sum(x => x.Samples);
            var wire = chunks.Select(x => PunchVoiceCodec.ReadVoice(Codec.Body(PunchVoiceCodec.Voice(x)))).ToList();
            float[] back = wire.SelectMany(PunchVoiceCodec.Decode).ToArray();
            double sig = 0, err = 0;
            for (int i = 200; i < back.Length - 50; i++)
            {
                float want = 0.5f * MathF.Sin(2f * MathF.PI * 300f * i / 8000f) + 0.2f * MathF.Sin(2f * MathF.PI * 700f * i / 8000f);
                sig += want * want; err += (want - back[i]) * (want - back[i]);
            }
            double snr = 10 * Math.Log10(sig / Math.Max(err, 1e-12));
            int bytesPerSecond = wire.Sum(x => x.Data.Length + 12) * PunchVoiceCodec.Rate / Math.Max(1, samples);
            check($"listen in: the microphone goes out as 8 kHz 4-bit ADPCM in {chunks.Count} chunks of ~160 ms ({bytesPerSecond * 8 / 1000} kbps), and comes back recognisably ({snr:0} dB)",
                Math.Abs(samples - 8000) <= 2 && chunks[0].Samples == PunchVoiceCodec.ChunkSamples && chunks.Last().End && bytesPerSecond * 8 <= 34000 && snr > 12);

            // The listener's jitter buffer: waits for ~200 ms, plays both corners mixed, starves to silence, never stalls.
            Step("The listener's jitter buffer: waits for ~200 ms, plays both corners mixed, starves to s...");
            var jit = new PunchVoiceJitter();
            var out1 = new float[400];
            PunchVoiceChunk first = wire[0];
            first.Fighter = 0;
            jit.Add(first); // 160 ms: not enough to start
            jit.Mix(out1, 0, out1.Length);
            bool waited = out1.All(v => v == 0f);
            PunchVoiceChunk second = wire[1]; second.Fighter = 0;
            jit.Add(second);
            jit.Mix(out1, 0, out1.Length);
            bool plays = out1.Any(v => v != 0f);
            var big = new float[PunchVoiceCodec.Rate];
            jit.Mix(big, 0, big.Length);
            bool starved = big.Skip(3000).All(v => v == 0f);
            check($"listen in: the jitter buffer waits for {PunchVoiceJitter.Prefill * 1000 / PunchVoiceCodec.Rate} ms, then plays, and goes quiet when the coach stops", waited && plays && starved);

            var lim = new PunchVoiceLimiter();
            int took = 0;
            for (int i = 0; i < 40; i++) if (lim.Take(PunchVoiceCodec.ChunkSamples, 0.0)) took++;   // five seconds' worth in an instant
            bool later = lim.Take(PunchVoiceCodec.ChunkSamples, 0.5);                                    // half a second on: room again
            check($"listen in: a coach sending faster than real time has the excess dropped ({took} of 40 chunks sent at once got through)", took <= 7 && took >= 5 && later);
        }

        // ------------------------------------------------------------------ online

        private static PunchVoiceChunk[] TestVoice(int count)
        {
            var enc = new PunchVoiceEncoder();
            enc.Begin();
            var pcm = new float[PunchVoiceCodec.ChunkSamples * count];
            for (int i = 0; i < pcm.Length; i++) pcm[i] = 0.4f * MathF.Sin(i * 0.2f);
            enc.Feed(pcm, 0, pcm.Length, PunchVoiceCodec.Rate);
            var list = new List<PunchVoiceChunk>();
            PunchVoiceChunk c;
            while ((c = enc.Take()) != null) list.Add(c);
            return list.ToArray();
        }

        /// <summary>Two coaches, two signed-in watchers (one listening in), a full fight. Returns the bettor's chips at the end.</summary>
        private static async Task<long> PunchBetNetChecks(Action<string, bool> check, ServerProcess server, AuthClient auth)
        {
            Console.WriteLine("== Punch! online: betting and listen-in (phase 11)");
            string url = server.WsUrl;
            await using var annC = await TestClient.Connect(url, await Dev(auth, "AnnB"));
            await using var benC = await TestClient.Connect(url, await Dev(auth, "BenB"));
            await using var calC = await TestClient.Connect(url, await Dev(auth, "CalB"));
            await using var deeC = await TestClient.Connect(url, await Dev(auth, "DeeB"));
            annC.Send(PunchBetCodec.VoiceShare(true));
            benC.Send(PunchBetCodec.VoiceShare(false)); // Ben opted out
            calC.Send(PunchBetCodec.VoiceShare(true));
            var ann = new PunchView(annC, "Ann");
            var ben = new PunchView(benC, "Ben");
            var cal = new PunchView(calC, "Cal");
            var dee = new PunchView(deeC, "Dee");

            annC.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Punch, Robots = 2, Speed = 20f, Name = "BETTING TEST" }));
            await ann.Until(v => v.Room != null);
            string roomId = ann.Room.Id;
            benC.Send(Codec.Watch(roomId));
            await ben.Until(v => v.Room != null && v.Book != null); // as a watcher he's sent his own wallet, before he takes the corner
            benC.Send(Codec.TakeSeat(1));
            await ann.Until(v => v.Room.Seats[1].Taken);
            calC.Send(Codec.Watch(roomId));
            deeC.Send(Codec.Watch(roomId));
            await cal.Until(v => v.Room != null && v.Book != null);
            await dee.Until(v => v.Room != null && v.Book != null);
            long calStart = PunchWallet.Load(cal.Book.Wallet).Chips;

            // The spectator cap: 12 watchers (the coaches don't count); the 13th is turned away with the reason.
            Step("The spectator cap: 12 watchers (the coaches don't count); the 13th is turned away with ...");
            var extras = new List<TestClient>();
            for (int i = 0; i < PunchRoomRules.MaxWatchers - 2; i++)
            {
                TestClient x = await TestClient.Connect(url, null);
                x.Send(Codec.Watch(roomId));
                await x.Room();
                extras.Add(x);
            }
            await using var thirteenth = await TestClient.Connect(url, null);
            thirteenth.Send(Codec.Watch(roomId));
            string full = await thirteenth.Error();
            await ann.Until(v => v.Room.Watchers == PunchRoomRules.MaxWatchers, 5);
            check($"a fight takes {PunchRoomRules.MaxWatchers} spectators and the coaches don't count; the 13th is turned away (\"{full}\")",
                full.Contains("full of spectators (12)") && ann.Room.Watchers == PunchRoomRules.MaxWatchers);
            foreach (TestClient x in extras) { x.Send(Codec.Leave()); await x.DisposeAsync(); }
            await ann.Until(v => v.Room.Watchers == 2, 10);

            annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
            await ann.Until(v => v.Room.Seats.All(s => s.Ready));
            int Seen(PunchView v) => v.Boards.Count + v.Flashes.Count + v.Books.Count;
            int annBefore = Seen(ann), benBefore = Seen(ben); // Ben watched before he took his corner: his own wallet only
            annC.Send(Codec.StartMatch());
            bool priced = await cal.Until(v => v.Mirror != null && v.Boards.Count > 0, 30) & await dee.Until(v => v.Boards.Count > 0, 10);
            PunchBoard pre = cal.Boards.LastOrDefault();
            check($"before the first bell the watchers get the board ({pre?.Sims} sims: {pre?.Labels[0][0]} {pre?.Odds[0][0]:0.00}, {pre?.Labels[0][1]} {pre?.Odds[0][1]:0.00})",
                priced && pre.Sims == 400 && pre.Odds[0].Length == 3 && pre.Labels[2].Length == cal.Mirror.Match.RoundsTotal + 1);

            // Bets: good and bad. A coach can't bet on his own fight.
            Step("Bets: good and bad. A coach can't bet on his own fight.");
            float calOdds = pre.Odds[0][0];
            int distance = pre.Labels[2].Length - 1;
            int Refusals(PunchView v) => v.Books.Count(b => b.Refused);
            calC.Send(PunchBetCodec.Bet(BetMarket.Winner, 0, 100));
            await cal.Until(v => v.Book.Note.StartsWith("ON:"), 10);
            long afterBet = PunchWallet.Load(cal.Book.Wallet).Chips;
            int r0 = Refusals(cal);
            calC.Send(PunchBetCodec.Bet(BetMarket.Winner, 0, 5));
            calC.Send(PunchBetCodec.Bet(BetMarket.Winner, 0, 10_000_000));
            calC.Send(PunchBetCodec.Bet(BetMarket.Winner, 7, 20));
            calC.Send(PunchBetCodec.Bet(BetMarket.Flash, 0, 20));
            await cal.Until(v => Refusals(v) >= r0 + 4, 10);
            string[] why = cal.Books.Where(b => b.Refused).Select(b => b.Note).ToArray();
            deeC.Send(PunchBetCodec.Bet(BetMarket.Round, distance, 50));
            await dee.Until(v => v.Book.Note.StartsWith("ON:"), 10);
            annC.Send(PunchBetCodec.Bet(BetMarket.Winner, 0, 100));
            string ownFight = await ann.Until(v => v.Errors.Count > 0, 10) ? ann.Errors.Last() : "";
            check($"watchers bet before the bell (Cal {calStart} -> {afterBet} chips); the server refuses the rest ({string.Join(" / ", why)}); a coach can't bet on his own fight (\"{ownFight}\")",
                afterBet == calStart - 100 && cal.Book.Bets.Count == 1 && cal.Book.Bets[0].Odds == calOdds
                && why.Any(w => w.Contains("MINIMUM")) && why.Any(w => w.Contains("NOT ENOUGH")) && why.Any(w => w.Contains("NO SUCH BET")) && why.Any(w => w.Contains("BOOKIE"))
                && dee.Book.Bets.Count == 1 && ownFight.Contains("own fight"));

            // Listen in: Cal switches it on, the coaches see "1 LISTENING". Ann's voice reaches Cal only; Ben opted out.
            Step("Listen in: Cal switches it on, the coaches see \"1 LISTENING\". Ann's voice reaches Cal...");
            calC.Send(PunchBetCodec.Listen(true));
            bool told = await ann.Until(v => v.Listeners == 1, 5) & await ben.Until(v => v.Listeners == 1, 5);
            annC.Send(PunchBetCodec.Listen(true));
            string coachListen = await ann.Until(v => v.Errors.Count > 1, 5) ? ann.Errors.Last() : "";
            foreach (PunchVoiceChunk ch in TestVoice(6)) annC.Send(PunchVoiceCodec.Voice(ch));
            foreach (PunchVoiceChunk ch in TestVoice(6)) benC.Send(PunchVoiceCodec.Voice(ch));
            await cal.Until(v => v.VoiceIn.Count >= 6, 5);
            await Task.Delay(500);
            await dee.Until(v => false, 0.3); await ben.Until(v => false, 0.3); await ann.Until(v => false, 0.3); await cal.Until(v => false, 0.3);
            check($"listen in: the watcher listening gets Ann's voice ({cal.VoiceIn.Count(x => x.Fighter == 0)} chunks), the coaches are told \"1 LISTENING\"; the watcher who isn't listening ({dee.VoiceIn.Count}) and the other coach ({ben.VoiceIn.Count}) get none",
                told && cal.VoiceIn.Count(x => x.Fighter == 0) == 6 && dee.VoiceIn.Count == 0 && ben.VoiceIn.Count == 0 && ann.VoiceIn.Count == 0 && coachListen.Contains("can't listen"));
            check($"listen in: a coach who opted out is never relayed ({cal.VoiceIn.Count(x => x.Fighter == 1)} of Ben's chunks reached the listener)",
                cal.VoiceIn.Count(x => x.Fighter == 1) == 0);
            await Task.Delay(1200); // the bucket refills
            int had = cal.VoiceIn.Count;
            foreach (PunchVoiceChunk ch in TestVoice(40)) annC.Send(PunchVoiceCodec.Voice(ch)); // five seconds of voice in an instant
            await cal.Until(v => false, 1.5);
            int through = cal.VoiceIn.Count - had;
            check($"listen in: faster than real time is dropped ({through} of 40 chunks sent in an instant were relayed)", through >= 3 && through <= 9);

            // The bell. Mid-round: no bets; the bookie's question about 30 s in; answers after the lock are refused.
            Step("The bell. Mid-round: no bets; the bookie's question about 30 s in; answers after the lo...");
            annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
            await cal.Until(v => v.Clock != null && v.Clock.Phase == PunchRoomPhase.Fighting, 15);
            int r1 = Refusals(cal);
            calC.Send(PunchBetCodec.Bet(BetMarket.Winner, 1, 50));
            await cal.Until(v => Refusals(v) > r1, 10);
            string midRound = cal.Book.Note;

            string deeNote = "";
            bool asked = false, calLocked = false, deeLate = false, settledFlash = false, breakBoard = false;
            int breaks = 0;
            FlashQuestion calQ = null;
            var fight = Stopwatch.StartNew();
            while (fight.Elapsed.TotalSeconds < 150 && !(cal.Room != null && cal.Room.State == 0 && cal.Room.LastReason.Length > 0))
            {
                // In the round: a question, Cal answers at once, Dee after the lock.
                Step("In the round: a question, Cal answers at once, Dee after the lock.");
                int round = cal.Clock.Round;
                bool q = await cal.Until(v => v.Flashes.Any(f => f.Round == round && !f.Settled) || v.Clock.Phase != PunchRoomPhase.Fighting || v.Mirror.Match.IsOver, 30);
                FlashQuestion open = cal.Flashes.FirstOrDefault(f => f.Round == round && !f.Settled);
                if (open != null && !asked)
                {
                    asked = true;
                    calQ = open;
                    calC.Send(PunchBetCodec.FlashAnswer(round, 0));
                    calLocked = await cal.Until(v => v.Book.Note.StartsWith("LOCKED IN"), 5);
                    await dee.Until(v => v.Clock != null && (v.Clock.Tick > open.LockTick + 2 || v.Clock.Round != round), 20);
                    int d0 = Refusals(dee);
                    deeC.Send(PunchBetCodec.FlashAnswer(round, 0));
                    deeLate = await dee.Until(v => Refusals(v) > d0, 5) && (dee.Book.Note.Contains("LOCKED") || dee.Book.Note.Contains("GONE"));
                    deeNote = dee.Book.Note;
                }
                bool phased = await cal.Until(v => v.Clock.Phase == PunchRoomPhase.Break || (v.Room != null && v.Room.State == 0 && v.Room.LastReason.Length > 0), 60);
                if (!phased) break;
                if (cal.Room.State == 0 && cal.Room.LastReason.Length > 0) break;
                breaks++;
                int r = cal.Clock.Round;
                // The break: the question settles, the board is priced again from here; then both corners ring the bell.
                Step("The break: the question settles, the board is priced again from here; then both corners...");
                if (calQ != null && calQ.Round == r) settledFlash |= await cal.Until(v => v.Flashes.Any(f => f.Round == r && f.Settled && f.Answer == 0), 10);
                breakBoard |= await cal.Until(v => v.Boards.Any(b => b.Round == r && b.Sims == 200), 15);
                annC.Send(Codec.SetReady(true)); benC.Send(Codec.SetReady(true));
                await cal.Until(v => v.Clock.Round > r || v.Mirror.Match.IsOver || v.Room.State == 0, 20);
            }
            await cal.Until(v => v.Room != null && v.Room.State == 0 && v.Room.LastReason.Length > 0 && v.Mirror.Match.IsOver, 30);
            await cal.Until(v => v.Book.Bets.All(b => b.Status != BetStatus.Open), 10);
            await ann.Until(v => v.Mirror.Match.IsOver, 10);
            await dee.Until(v => v.Book.Bets.All(b => b.Status != BetStatus.Open), 10);

            check($"mid-round bets are refused (\"{midRound}\")", midRound.Contains("CLOSE AT THE BELL"));
            check($"the bookie asks a question in the round (\"{calQ?.Text}\"); Cal's answer locks in, Dee's after the lock is refused (\"{deeNote}\")",
                asked && calLocked && deeLate);
            check($"in the break the question settles for the watcher and the board is priced again from the fight's state ({breaks} breaks)",
                breaks == 0 || (breakBoard && (calQ == null || calQ.Round > breaks || settledFlash)));

            // Settling: Cal's bet against the fight's real result, and his chips to the last one.
            Step("Settling: Cal's bet against the fight's real result, and his chips to the last one.");
            PunchMatch seen = cal.Mirror.Match;
            PunchBet bet = cal.Book.Bets.FirstOrDefault();
            int answer = PunchOdds.Option(BetMarket.Winner, seen.Result, seen.RoundsTotal);
            long payout = answer < 0 ? 100 : answer == 0 ? (long)MathF.Floor(100 * calOdds) : 0;
            FlashQuestion calSettled = cal.Flashes.LastOrDefault(f => f.Settled && f.Answer >= 0);
            long flashWin = calSettled != null && calSettled.Answer == calSettled.Result ? calSettled.Pays[calSettled.Answer] : 0;
            long end = PunchWallet.Load(cal.Book.Wallet).Chips;
            PunchWallet calWallet = PunchWallet.Load(cal.Book.Wallet);
            check($"the fight's bets settle on the server: Cal's {bet?.Label} bet is {bet?.Status} ({bet?.Payout} back), {calStart} -> {end} chips (flash {flashWin}), and the record counts it",
                bet != null && bet.Payout == payout && (bet.Status == BetStatus.Won) == (answer == 0) && end == calStart - 100 + payout + flashWin
                && calWallet.Bets >= 1 && (answer != 0 || calWallet.BetsWon >= 1)
                && dee.Book.Bets.Count == 1 && dee.Book.Bets[0].Status != BetStatus.Open);

            check($"the coaches never see a board, a question or a watcher's book during their fight (Ann {Seen(ann) - annBefore}, Ben {Seen(ben) - benBefore})",
                Seen(ann) == annBefore && Seen(ben) == benBefore && ann.Boards.Count + ben.Boards.Count == 0);
            check($"betting leaves the fight alone: every copy replayed from the seed and plans alone stays on the server's hashes ({cal.Mirror.Checked}/{ann.Mirror.Checked} checked, {cal.Mirror.OutOfStep + ann.Mirror.OutOfStep} out) and ends with the same state hash",
                cal.Mirror.OutOfStep == 0 && ann.Mirror.OutOfStep == 0 && cal.Mirror.Loaded == 0 && cal.Mirror.Checked > 50 && seen.IsOver && seen.StateHash() == ann.Mirror.Match.StateHash());

            foreach (TestClient c in new[] { annC, benC, calC, deeC }) c.Send(Codec.Leave());
            return end;
        }

        /// <summary>After a restart on the same data: Cal's chips are where the fight left them.</summary>
        private static async Task PunchWalletRestartCheck(Action<string, bool> check, ServerProcess server, AuthClient auth, long chips)
        {
            await using var annC = await TestClient.Connect(server.WsUrl, await Dev(auth, "AnnB"));
            await using var calC = await TestClient.Connect(server.WsUrl, await Dev(auth, "CalB"));
            var cal = new PunchView(calC, "Cal");
            annC.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Punch, Robots = 2, Speed = 20f, Name = "AFTER THE RESTART" }));
            RoomStateInfo room = await annC.Room();
            calC.Send(Codec.Watch(room.Id));
            bool got = await cal.Until(v => v.Book != null, 10);
            long now = got ? PunchWallet.Load(cal.Book.Wallet).Chips : -1;
            check($"a watcher's chips live with their account on the server and survive a restart ({chips} -> {now})", got && now == chips && chips >= PunchWallet.TopUpTo);
        }
    }
}
