using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Player decisions through the real server (designer 2026-12-16): energy, repair, zone, mine and drone presses are
    /// validated and private, the opponent's client never gets hidden mines, energy routing or mines left, everything
    /// is revealed after the match, the streamed match equals a local rebuild, a mid-match joiner is right, and a typed
    /// order ("go engine, hold the zone, fix your treads first") sets the energy routing, zone and repair priority.
    /// </summary>
    public static partial class NetChecks
    {
        private static async Task TacticsNetChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            Console.WriteLine("== multiplayer player decisions");
            await using var ann = await TestClient.Connect(url, await Dev(auth, "AnnT"));
            await using var ben = await TestClient.Connect(url, await Dev(auth, "BenT"));
            await using var watcher = await TestClient.Connect(url, null);

            // Fast enough that the zone (at 30% of the timer) shows up within a few seconds; two Titans last long enough to see it.
            ann.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 0, Speed = 6f }));
            RoomStateInfo room = await ann.Room();
            ann.Send(Codec.PickBot("Titan"));
            ben.Send(Codec.Watch(room.Id)); await ben.Room();
            watcher.Send(Codec.Watch(room.Id)); await watcher.Room();
            ben.Send(Codec.TakeSeat(1)); await ann.Room(s => s.Seats[1].Taken);
            ben.Send(Codec.PickBot("Titan"));
            await ann.Room(s => s.Seats[1].Bot.Contains("Titan") || s.Seats[1].Bot.Contains("TITAN"));
            ann.Send(Codec.SetReady(true)); ben.Send(Codec.SetReady(true));
            await ann.Room(s => s.Seats.All(x => x.Ready));
            ann.Send(Codec.StartMatch());
            var annRun = new Stream { Start = Codec.ReadMatchStart(Codec.Body(await ann.Expect(MsgType.MatchStart))) };
            await ben.Expect(MsgType.MatchStart); await watcher.Expect(MsgType.MatchStart);

            var annOther = new List<byte[]>();
            var benMsgs = new List<byte[]>();
            var watchMsgs = new List<byte[]>();
            async Task Pump(double seconds)
            {
                foreach (byte[] m in await ann.Collect(seconds))
                {
                    if (Codec.TypeOf(m) == MsgType.Frame) annRun.Frames.Add(Codec.ReadFrame(Codec.Body(m)));
                    else annOther.Add(m);
                }
                benMsgs.AddRange(await ben.Collect(0.02));
                watchMsgs.AddRange(await watcher.Collect(0.02));
            }
            bool Ended() => annOther.Any(m => Codec.TypeOf(m) == MsgType.MatchEnd);
            OrdersStateInfo LastState() => annOther.Where(m => Codec.TypeOf(m) == MsgType.OrdersState).Select(m => Codec.ReadOrdersState(Codec.Body(m))).LastOrDefault();
            OrderReplyInfo LastReply() => annOther.Where(m => Codec.TypeOf(m) == MsgType.OrderReply).Select(m => Codec.ReadOrderReply(Codec.Body(m))).LastOrDefault();

            // Both go TIMID first so the Titans keep their distance and the match lasts until the zone (at 36 s of
            // match time). TIMID shares only the order cooldown, which the presses below don't use until ZONE CONTEST.
            ann.Send(Codec.PressButton(OrderButton.Timid));
            ben.Send(Codec.PressButton(OrderButton.Timid));
            // Ben calls his drone at once (robots start with 40 energy).
            ben.Send(Codec.PressButton(OrderButton.CallDrone));
            // Ann: energy GUNS, repair treads, a mine; then a second energy switch inside its cooldown.
            await Pump(0.2);
            ann.Send(Codec.PressButton(OrderButton.EnergyGuns));
            await Pump(0.15);
            ann.Send(Codec.PressButton(OrderButton.RepairTreads));
            await Pump(0.15);
            ann.Send(Codec.PressButton(OrderButton.DropMine));
            await Pump(0.2);
            OrdersStateInfo st = LastState();
            ann.Send(Codec.PressButton(OrderButton.EnergyArmor));
            await Pump(0.2);
            OrderReplyInfo refused = LastReply();
            check($"energy, repair and mine presses are applied and come back in OrdersState ({st?.Energy}, {st?.Orders.RepairFirst}, {st?.MinesLeft} mines left); a second energy switch inside its cooldown is refused with the reason (\"{refused?.Error}\", {refused?.Cooldown:0.0} s)",
                st != null && st.Energy == EnergyMode.Guns && st.Orders.RepairFirst == RepairPriority.Treads && st.MinesLeft == 2 && st.LastEnergyTime >= 0f && st.LastRepairTime >= 0f
                && refused != null && !refused.Ok && refused.Error.Contains("energy") && refused.Cooldown > 0f);

            // Ben: a mine; his drone (called at the start, while he has the energy) a second time is refused.
            ben.Send(Codec.PressButton(OrderButton.DropMine));
            await Pump(0.15);
            ben.Send(Codec.PressButton(OrderButton.CallDrone));
            await Pump(0.2);
            OrderReplyInfo benTwice = benMsgs.Where(m => Codec.TypeOf(m) == MsgType.OrderReply).Select(m => Codec.ReadOrderReply(Codec.Body(m))).LastOrDefault();
            check($"a second drone call is refused (\"{benTwice?.Error}\")", benTwice != null && !benTwice.Ok && benTwice.Error.Contains("already"));

            // Ann contests the zone once it is up (order cooldown long over by then at this speed).
            while (!annRun.Frames.Any(f => f.Zone.Active) && !Ended()) await Pump(0.2);
            if (Ended()) { check($"the match lasted until the zone appeared (ended at tick {annRun.Frames.LastOrDefault()?.Tick})", false); return; }
            ann.Send(Codec.PressButton(OrderButton.ZoneContest));
            await Pump(0.3);
            OrdersStateInfo st2 = LastState();
            check($"the zone shows up in everyone's frames and ZONE CONTEST comes back in OrdersState ({st2?.Orders})", st2 != null && st2.Orders.Zone == ZonePolicy.Contest);

            // A watcher joining now.
            await using var late = await TestClient.Connect(url, null);
            late.Send(Codec.Watch(room.Id));
            MatchStartInfo lateStart = Codec.ReadMatchStart(Codec.Body(await late.Expect(MsgType.MatchStart)));
            Frame lateFirst = Codec.ReadFrame(Codec.Body(await late.Expect(MsgType.Frame)));
            var lateMirror = new MatchMirror(lateStart);
            lateMirror.Push(lateFirst);

            await Pump(0.1);
            if (Ended()) annRun.End = Codec.ReadMatchEnd(Codec.Body(annOther.First(m => Codec.TypeOf(m) == MsgType.MatchEnd)));
            else await ann.ReadRest(annRun);
            benMsgs.AddRange(await ben.Collect(0.5));
            watchMsgs.AddRange(await watcher.Collect(0.2));
            byte[] reveal = watchMsgs.FirstOrDefault(m => Codec.TypeOf(m) == MsgType.MatchOrders) ?? await watcher.Expect(MsgType.MatchOrders, 60);
            List<OrderLogEntry> log = Codec.ReadMatchOrders(Codec.Body(reveal));

            // What each side got: Ann's frames vs Ben's vs the watcher's.
            List<Frame> F(List<byte[]> msgs) => msgs.Where(m => Codec.TypeOf(m) == MsgType.Frame).Select(m => Codec.ReadFrame(Codec.Body(m))).ToList();
            List<Frame> benFrames = F(benMsgs), watchFrames = F(watchMsgs);
            int[] teams = annRun.Start.Teams;
            bool MinesOk(List<Frame> frames, int viewer) => frames.All(f => f.Mines.All(k => teams[k.Owner] == viewer || (viewer >= 0 ? (k.RevealedTo & (1 << viewer)) != 0 : k.RevealedTo != 0)));
            bool PrivateOk(List<Frame> frames, int viewer) => frames.All(f => Enumerable.Range(0, teams.Length).All(r => teams[r] == viewer || (f.Tactics[r].Energy == EnergyMode.Even && f.Tactics[r].MinesLeft == -1))
                && !f.Events.Any(e => Frame.TeamPrivate(e) && teams[e.Robot] != viewer));
            int annMinesInBen = benFrames.Sum(f => f.Mines.Count(k => k.Owner == 0)), hiddenFromBen = annRun.Frames.Sum(f => f.Mines.Count(k => k.Owner == 0 && (k.RevealedTo & 2) == 0));
            bool ownSeen = annRun.Frames.Any(f => f.Mines.Any(k => k.Owner == 0)) && annRun.Frames.Any(f => f.Tactics[0].Energy == EnergyMode.Guns && f.Tactics[0].MinesLeft == 2);
            check($"the opponent's and watchers' frames never hold a mine before it is revealed to them, nor the other side's energy routing, mines left, mine drops or energy switches (Ann's mines: {hiddenFromBen} hidden sightings in her frames, {annMinesInBen} revealed ones in Ben's); her own frames show hers",
                MinesOk(benFrames, 1) && MinesOk(watchFrames, -1) && MinesOk(annRun.Frames, 0) && PrivateOk(benFrames, 1) && PrivateOk(watchFrames, -1) && PrivateOk(annRun.Frames, 0) && hiddenFromBen > 0 && ownSeen);
            bool noPress = benMsgs.All(m => Codec.TypeOf(m) != MsgType.OrderReply || Codec.ReadOrderReply(Codec.Body(m)).Robot == 1)
                && benMsgs.All(m => Codec.TypeOf(m) != MsgType.OrdersState || Codec.ReadOrdersState(Codec.Body(m)).Robot == 1)
                && watchMsgs.All(m => Codec.TypeOf(m) != MsgType.OrdersState && Codec.TypeOf(m) != MsgType.OrderReply);
            bool droneVisible = benFrames.Concat(watchFrames).Any(f => f.Drones.Any(d => d.Owner == 1)) && annRun.Frames.Any(f => f.Drones.Any(d => d.Owner == 1));
            check($"nobody else gets your presses (no OrdersState or OrderReply); the called drone and the zone are visible to everyone", noPress && droneVisible && watchFrames.Any(f => f.Zone.Active) && benFrames.Any(f => f.Zone.Active));

            var presses = log.Where(e => e.Kind == OrderLogKind.Button).ToList();
            bool Logged(int robot, OrderButton b, string summary) => presses.Any(e => e.Robot == robot && e.Code == (int)b && e.Summary.Contains(summary));
            check($"after the match the reveal lists every accepted decision press, not the refused ones ({string.Join("; ", presses.Select(e => $"R{e.Robot} {e.Summary}"))})",
                Logged(0, OrderButton.EnergyGuns, "ENERGY GUNS") && Logged(0, OrderButton.RepairTreads, "REPAIR TREADS FIRST") && Logged(0, OrderButton.DropMine, "MINE DROPPED (2 left)")
                && Logged(0, OrderButton.ZoneContest, "CONTEST ZONE") && Logged(1, OrderButton.DropMine, "MINE") && Logged(1, OrderButton.CallDrone, "DRONE CALLED")
                && !presses.Any(e => e.Code == (int)OrderButton.EnergyArmor) && presses.Count(e => e.Code == (int)OrderButton.CallDrone) == 1);

            Replay rep = ReplayWithLog(annRun, log);
            check($"the streamed match with mines, the drone, energy routing and the zone equals a local rebuild replaying the presses at their ticks ({rep.Summary})", rep.Ok && rep.EndMatches);

            // The joiner (a watcher): zone, hold times and drones exact; mines only those revealed to someone.
            Frame truthAt = null;
            {
                MatchSettings s = annRun.Start.Settings.Clone();
                Match local = MatchSetup.Build(s, annRun.Start.Names);
                var acts = presses.OrderBy(e => e.Tick).ToList();
                int n = 0;
                while (local.Tick < lateFirst.Tick && !local.IsOver)
                {
                    while (n < acts.Count && acts[n].Tick == local.Tick) local.PressButton(acts[n].Robot, (OrderButton)acts[n++].Code, out _);
                    local.Step();
                }
                truthAt = Frame.Capture(local, local.Events.Count);
            }
            Match lm = lateMirror.Match;
            bool zoneOk = truthAt.Zone.Active == (lm.Zone != null) && (!truthAt.Zone.Active || (lm.Zone.Center.Equals(truthAt.Zone.Center) && lm.ZoneHolder == truthAt.Zone.Holder
                && Enumerable.Range(0, 2).All(t => lm.ZoneHold(t) == truthAt.Zone.HoldTicks[t] * lm.Config.Dt)));
            bool minesOk = lm.Mines.Count == truthAt.Mines.Count(k => k.RevealedTo != 0) && lm.Mines.All(k => truthAt.Mines.Any(t => t.Id == k.Id && t.Position.Equals(k.Position)));
            bool dronesOk = lm.Drones.Count == truthAt.Drones.Length && lm.Drones.Zip(truthAt.Drones, (a, b) => a.Owner == b.Owner && a.ExpireTick == b.ExpireTick).All(x => x);
            check($"a mid-match joiner gets the zone, hold times and drones right from its first frame, and only revealed mines (tick {lateFirst.Tick}: zone {lm.Zone != null}, {lm.Mines.Count} of {truthAt.Mines.Length} mines; energy routing reads {lm.Robots[0].EnergyMode}, mines left {lm.MinesLeft(0)})",
                zoneOk && minesOk && dronesOk && lm.Robots[0].EnergyMode == EnergyMode.Even && lm.MinesLeft(0) == -1);
            ann.Send(Codec.Leave()); ben.Send(Codec.Leave());

            // A typed order sets energy, zone and repair priority (FakeOrders keywords on the test server).
            await using var cal = await TestClient.Connect(url, await Dev(auth, "CalT"));
            cal.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 1, Speed = 1f }));
            await cal.Room();
            cal.Send(Codec.SetReady(true));
            await cal.Room(s => s.Seats[0].Ready);
            cal.Send(Codec.StartMatch());
            await cal.Expect(MsgType.MatchStart);
            await cal.Collect(0.3);
            cal.Send(Codec.Order("go engine, hold the zone and fix your treads first"));
            List<byte[]> calMsgs = await cal.Collect(1.5);
            OrderReplyInfo typed = calMsgs.Where(m => Codec.TypeOf(m) == MsgType.OrderReply).Select(m => Codec.ReadOrderReply(Codec.Body(m))).FirstOrDefault() ?? new OrderReplyInfo { Summary = "no reply" };
            OrdersStateInfo calState = calMsgs.Where(m => Codec.TypeOf(m) == MsgType.OrdersState).Select(m => Codec.ReadOrdersState(Codec.Body(m))).LastOrDefault();
            check($"a typed order sets the energy routing, the zone policy and the repair priority (\"{typed.Summary}\"; state {calState?.Energy}, {calState?.Orders})",
                typed.Ok && typed.Summary.Contains("ENERGY ENGINE") && typed.Summary.Contains("CONTEST ZONE") && typed.Summary.Contains("REPAIR TREADS FIRST")
                && calState != null && calState.Energy == EnergyMode.Engine && calState.Orders.Zone == ZonePolicy.Contest && calState.Orders.RepairFirst == RepairPriority.Treads);
            cal.Send(Codec.Leave());
        }
    }
}
