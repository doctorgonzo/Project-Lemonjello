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
    /// Multiplayer phase 4: live orders through the real server, which runs the keyword stand-in translator (--fake-orders)
    /// so these checks never call Claude. The server is started with 5 orders per player per hour.
    /// </summary>
    public static partial class NetChecks
    {
        private const int TestOrdersPerHour = 5;

        private static async Task OrderChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            Console.WriteLine("== multiplayer live orders (phase 4)");
            await using var ann = await TestClient.Connect(url, await Dev(auth, "Ann4"));
            await using var ben = await TestClient.Connect(url, await Dev(auth, "Ben4"));
            await using var watcher = await TestClient.Connect(url, null);

            // A real-time 1v1 between two players, plus someone watching.
            ann.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 1, Speed = 1f }));
            RoomStateInfo room = await ann.Room();
            ben.Send(Codec.Watch(room.Id)); await ben.Room();
            watcher.Send(Codec.Watch(room.Id)); await watcher.Room();
            ben.Send(Codec.TakeSeat(1)); await ann.Room(s => s.Seats[1].Taken);
            ann.Send(Codec.SetReady(true)); ben.Send(Codec.SetReady(true));
            await ann.Room(s => s.Seats.All(x => x.Ready));
            ann.Send(Codec.StartMatch());
            await ann.Expect(MsgType.MatchStart); await ben.Expect(MsgType.MatchStart); await watcher.Expect(MsgType.MatchStart);
            PlayerStatusInfo annStatus = Codec.ReadPlayerStatus(Codec.Body(await ann.Expect(MsgType.PlayerStatus)));
            PlayerStatusInfo benStatus = Codec.ReadPlayerStatus(Codec.Body(await ben.Expect(MsgType.PlayerStatus)));
            PlayerStatusInfo watchStatus = Codec.ReadPlayerStatus(Codec.Body(await watcher.Expect(MsgType.PlayerStatus)));
            check($"at the start each player hears which robot is theirs, their 10 s of slow-mo and their orders left (Ann robot {annStatus.Robot}, {annStatus.SlowMoLeft:0} s, {annStatus.OrdersLeft}/{annStatus.OrdersPerHour}; watcher robot {watchStatus.Robot})",
                annStatus.Robot == 0 && benStatus.Robot == 1 && watchStatus.Robot == -1 && annStatus.SlowMoLeft == 10f && annStatus.OrdersLeft == TestOrdersPerHour);

            // An order: the reply goes to Ann only; everyone's frames carry the event without its words.
            ann.Send(Codec.Order("go aggressive, flank left"));
            OrderReplyInfo ok = Codec.ReadOrderReply(Codec.Body(await ann.Expect(MsgType.OrderReply)));
            List<byte[]> benSaw = await ben.Collect(1.0);
            List<byte[]> watchSaw = await watcher.Collect(0.2);
            List<SimEvent> benOrderEvents = OrderEvents(benSaw), watchOrderEvents = OrderEvents(watchSaw);
            check($"an order for your own robot is translated and applied; the robot's reply comes back to you (\"{ok.Reply}\" · {ok.Summary} · {ok.OrdersLeft} left)",
                ok.Ok && ok.Robot == 0 && ok.Summary.Contains("AGGRESSIVE") && ok.Summary.Contains("FLANK LEFT") && ok.OrdersLeft == TestOrdersPerHour - 1);
            check("opponents and watchers never get your order's reply",
                benSaw.All(m => Codec.TypeOf(m) != MsgType.OrderReply) && watchSaw.All(m => Codec.TypeOf(m) != MsgType.OrderReply));
            check($"the order takes effect in the match, but its words are blanked in everyone's frames ({benOrderEvents.Count} order event seen by the opponent)",
                benOrderEvents.Count == 1 && benOrderEvents[0].Robot == 0 && benOrderEvents[0].Text == "" && benOrderEvents[0].Text2 == ""
                && watchOrderEvents.All(e => e.Text == "" && e.Text2 == ""));

            ann.Send(Codec.Order("now cautious"));
            OrderReplyInfo tooSoon = Codec.ReadOrderReply(Codec.Body(await ann.Expect(MsgType.OrderReply)));
            watcher.Send(Codec.Order("cautious"));
            string watchErr = await watcher.Error();
            ben.Send(Codec.Order("slow and aggressive"));
            ben.Send(Codec.Order("cautious"));
            OrderReplyInfo busy = Codec.ReadOrderReply(Codec.Body(await ben.Expect(MsgType.OrderReply)));
            OrderReplyInfo slowOk = Codec.ReadOrderReply(Codec.Body(await ben.Expect(MsgType.OrderReply)));
            check($"orders respect the cooldown, one at a time per robot, and only players can give them (\"{tooSoon.Error}\" · \"{busy.Error}\" · \"{watchErr}\")",
                !tooSoon.Ok && tooSoon.Error.Contains("next order") && tooSoon.Cooldown > 0f && !busy.Ok && busy.Error.Contains("still taking")
                && slowOk.Ok && slowOk.Robot == 1 && (watchErr.Contains("only players") || watchErr.Contains("sign in")));

            // Slow-mo: everyone sees who slowed the match; the match runs at a quarter speed; it comes off the budget.
            Frame f0 = LastFrame(await watcher.Collect(0.3));
            ann.Send(Codec.SlowMo(true));
            SlowMoInfo on = Codec.ReadSlowMoState(Codec.Body(await ben.Expect(MsgType.SlowMoState)));
            SlowMoInfo onW = Codec.ReadSlowMoState(Codec.Body(await watcher.Expect(MsgType.SlowMoState)));
            var t = Stopwatch.StartNew();
            Frame a = LastFrame(await watcher.Collect(0.3));
            Frame b = LastFrame(await watcher.Collect(2.0));
            double slowRate = (b.Tick - a.Tick) / 2.0;
            ann.Send(Codec.SlowMo(false));
            double held = t.Elapsed.TotalSeconds;
            SlowMoInfo off = Codec.ReadSlowMoState(Codec.Body(await ben.Expect(MsgType.SlowMoState)));
            PlayerStatusInfo annAfter = await LatestStatus(ann, 0.6);
            Frame c = LastFrame(await watcher.Collect(0.3));
            Frame d = LastFrame(await watcher.Collect(1.0));
            double normalRate = (d.Tick - c.Tick) / 1.0;
            check($"opening the order line slows the match for everyone, who see who did it (\"{on.Who}\" · x{on.Factor:0.00} · {slowRate:0} ticks/s slowed, {normalRate:0} after)",
                on.On && onW.On && on.Who == "ANN4" | on.Who == "Ann4" && Math.Abs(on.Factor - 0.25f) < 0.001f && slowRate > 11 && slowRate < 19 && !off.On && normalRate > 50);
            check($"slow-mo comes off that player's 10 s budget ({annAfter?.SlowMoLeft:0.0} s left after holding it {held:0.0} s)",
                annAfter != null && annAfter.SlowMoLeft < 10f - (float)held + 0.6f && annAfter.SlowMoLeft > 10f - (float)held - 0.8f);

            // Ben holds it past his budget: it switches off by itself and can't come back this match.
            await ann.Collect(0.3); await ben.Collect(0.3); // what's left from Ann's turn
            ben.Send(Codec.SlowMo(true));
            SlowMoInfo benOn = await NextSlowMo(ann, 5);
            var held2 = Stopwatch.StartNew();
            SlowMoInfo autoOff = await NextSlowMo(ann, 14);
            double ranOutAfter = held2.Elapsed.TotalSeconds;
            PlayerStatusInfo benEmpty = await LatestStatus(ben, 0.6);
            ben.Send(Codec.SlowMo(true));
            List<byte[]> afterEmpty = await ann.Collect(0.8);
            check($"when a player's slow-mo runs out it switches off by itself and stays off (\"{benOn.Who}\" ran out after {ranOutAfter:0.0} s; {benEmpty?.SlowMoLeft:0.0} s left)",
                benOn.On && benOn.Who.Contains("Ben4") && !autoOff.On && ranOutAfter > 8.5 && ranOutAfter < 11 && benEmpty != null && benEmpty.SlowMoLeft == 0f && afterEmpty.All(m => Codec.TypeOf(m) != MsgType.SlowMoState || !Codec.ReadSlowMoState(Codec.Body(m)).On));

            Frame stillGoing = LastFrame(await watcher.Collect(0.2));
            Console.WriteLine($"    (the real-time match was at tick {stillGoing?.Tick} when these checks finished; it plays on without us)");

            await LimitAndRevealChecks(check, url, auth);
        }

        /// <summary>The hourly limit, and the reveal after the match, in a quick room at 4x speed.</summary>
        private static async Task LimitAndRevealChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var cara = await TestClient.Connect(url, await Dev(auth, "Cara4"));
            await using var watcher = await TestClient.Connect(url, null);
            cara.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 2, Speed = 4f }));
            RoomStateInfo room = await cara.Room();
            watcher.Send(Codec.Watch(room.Id)); await watcher.Room();
            cara.Send(Codec.SetReady(true));
            await cara.Room(s => s.Seats[0].Ready);
            cara.Send(Codec.StartMatch());
            await cara.Expect(MsgType.MatchStart);

            // Failed translations set no cooldown, so they go first; the one that works uses the last order of the hour.
            var lefts = new List<int>();
            for (int i = 0; i < TestOrdersPerHour - 1; i++)
            {
                cara.Send(Codec.Order("fail on purpose"));
                lefts.Add(Codec.ReadOrderReply(Codec.Body(await cara.Expect(MsgType.OrderReply))).OrdersLeft);
            }
            cara.Send(Codec.Order("chase pickups, hug cover"));
            OrderReplyInfo first = Codec.ReadOrderReply(Codec.Body(await cara.Expect(MsgType.OrderReply)));
            lefts.Add(first.OrdersLeft);
            cara.Send(Codec.Order("aggressive"));
            OrderReplyInfo refused = Codec.ReadOrderReply(Codec.Body(await cara.Expect(MsgType.OrderReply)));
            check($"each order sent counts against the hourly limit, failed ones too, and at zero they're refused with a wait ({string.Join(" → ", lefts)} · \"{refused.Error}\")",
                first.Ok && lefts.SequenceEqual(Enumerable.Range(0, TestOrdersPerHour).Select(i => TestOrdersPerHour - 1 - i)) && !refused.Ok
                && refused.Error.Contains("out of orders") && refused.OrdersLeft == 0);

            // (The AI seat's CPU coach also shows its ability pick in the reveal; only typed orders are counted here.)
            List<OrderLogEntry> log = Codec.ReadMatchOrders(Codec.Body(await watcher.Expect(MsgType.MatchOrders, 60))).Where(e => e.Kind == OrderLogKind.Typed).ToList();
            OrderLogEntry entry = log.FirstOrDefault();
            check($"after the match every order is revealed to everyone, watchers included ({log.Count} order: {entry?.Player} said \"{entry?.Words}\" → {entry?.Summary})",
                log.Count == 1 && entry.Robot == 0 && entry.Player == "CARA4" | entry.Player == "Cara4" && entry.Words == "chase pickups, hug cover" && entry.Summary.Contains("CHASE PICKUPS"));
        }

        private static List<SimEvent> OrderEvents(List<byte[]> msgs) =>
            msgs.Where(m => Codec.TypeOf(m) == MsgType.Frame).SelectMany(m => Codec.ReadFrame(Codec.Body(m)).Events)
                .Where(e => e.Type == SimEventType.OrdersGiven).ToList();

        private static Frame LastFrame(List<byte[]> msgs) =>
            msgs.Where(m => Codec.TypeOf(m) == MsgType.Frame).Select(m => Codec.ReadFrame(Codec.Body(m))).LastOrDefault();

        private static async Task<SlowMoInfo> NextSlowMo(TestClient c, double timeout) =>
            Codec.ReadSlowMoState(Codec.Body(await c.Expect(MsgType.SlowMoState, timeout)));

        private static async Task<PlayerStatusInfo> LatestStatus(TestClient c, double seconds) =>
            (await c.Collect(seconds)).Where(m => Codec.TypeOf(m) == MsgType.PlayerStatus).Select(m => Codec.ReadPlayerStatus(Codec.Body(m))).LastOrDefault();
    }
}
