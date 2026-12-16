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
    /// Order buttons and abilities through the real server (designer 2026-12-16): picks hidden from the opponent, presses
    /// free and private, abilities visible once fired, everything revealed after the match, and the streamed match equal
    /// to a local rebuild that replays the presses and abilities at their ticks.
    /// </summary>
    public static partial class NetChecks
    {
        private static async Task AbilityNetChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            Console.WriteLine("== multiplayer order buttons and abilities");
            await using var ann = await TestClient.Connect(url, await Dev(auth, "AnnB"));
            await using var ben = await TestClient.Connect(url, await Dev(auth, "BenB"));
            await using var watcher = await TestClient.Connect(url, null);
            await using var lurker = await TestClient.Connect(url, await Dev(auth, "LurkB")); // signed in, never seated

            ann.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 1, Speed = 2f }));
            RoomStateInfo room = await ann.Room();
            ben.Send(Codec.Watch(room.Id)); await ben.Room();
            watcher.Send(Codec.Watch(room.Id)); await watcher.Room();
            lurker.Send(Codec.Watch(room.Id)); await lurker.Room();
            ben.Send(Codec.TakeSeat(1)); await ann.Room(s => s.Seats[1].Taken);
            // Two Titans: a random pair (a Dart against a Brawler) can be over in 8 s, before the checks below are done.
            ann.Send(Codec.PickBot("Titan")); ben.Send(Codec.PickBot("Titan"));
            await ann.Room(s => s.Seats[0].Bot == "Titan" && s.Seats[1].Bot == "Titan");

            // Picks: each player sees only their own.
            lurker.Send(Codec.PickAbility(AbilityType.Smoke));
            string lurkErr = await lurker.Error();
            ann.Send(Codec.PickAbility((AbilityType)9));
            string badErr = await ann.Error();
            ann.Send(Codec.PickAbility(AbilityType.Overdrive));
            RoomStateInfo annView = await ann.Room(s => s.Seats[0].Ability == AbilityType.Overdrive);
            ben.Send(Codec.PickAbility(AbilityType.Smoke));
            RoomStateInfo benView = await ben.Room(s => s.Seats[1].Ability == AbilityType.Smoke);
            annView = await ann.Room(s => s.Seats[1].Taken);
            RoomStateInfo watchView = await watcher.Room();
            check($"ability picks: each player's room view shows only their own pick (Ann sees {annView.Seats[0].Ability}/{annView.Seats[1].Ability}, Ben {benView.Seats[0].Ability}/{benView.Seats[1].Ability}, watcher {watchView.Seats[0].Ability}/{watchView.Seats[1].Ability}); unseated and unknown picks are refused (\"{lurkErr}\" · \"{badErr}\")",
                annView.Seats[0].Ability == AbilityType.Overdrive && annView.Seats[1].Ability == AbilityType.None && benView.Seats[0].Ability == AbilityType.None
                && benView.Seats[1].Ability == AbilityType.Smoke && watchView.Seats.All(x => x.Ability == AbilityType.None) && lurkErr.Contains("seat") && badErr.Contains("unknown"));

            // Before the match: presses and abilities are refused.
            ann.Send(Codec.PressButton(OrderButton.Aggressive));
            string earlyPress = await ann.Error();
            ann.Send(Codec.UseAbility());
            string earlyUse = await ann.Error();

            ann.Send(Codec.SetReady(true)); ben.Send(Codec.SetReady(true));
            await ann.Room(s => s.Seats.All(x => x.Ready));
            ann.Send(Codec.StartMatch());
            MatchStartInfo annStart = Codec.ReadMatchStart(Codec.Body(await ann.Expect(MsgType.MatchStart)));
            MatchStartInfo benStart = Codec.ReadMatchStart(Codec.Body(await ben.Expect(MsgType.MatchStart)));
            MatchStartInfo watchStart = Codec.ReadMatchStart(Codec.Body(await watcher.Expect(MsgType.MatchStart)));
            check($"the match start tells each player only their own ability (Ann {annStart.Settings.AbilityOf(0)}/{annStart.Settings.AbilityOf(1)}, Ben {benStart.Settings.AbilityOf(0)}/{benStart.Settings.AbilityOf(1)}, watcher {watchStart.Settings.AbilityOf(0)}/{watchStart.Settings.AbilityOf(1)}); no CPU coaches with two players; before it, presses and abilities are refused (\"{earlyPress}\" · \"{earlyUse}\")",
                annStart.Settings.AbilityOf(0) == AbilityType.Overdrive && annStart.Settings.AbilityOf(1) == AbilityType.None && benStart.Settings.AbilityOf(0) == AbilityType.None
                && benStart.Settings.AbilityOf(1) == AbilityType.Smoke && watchStart.Settings.AbilityOf(0) == AbilityType.None && watchStart.Settings.AbilityOf(1) == AbilityType.None
                && !annStart.Settings.CpuOf(0) && !annStart.Settings.CpuOf(1) && earlyPress.Contains("during a match") && earlyUse.Contains("during a match"));

            var annRun = new Stream { Start = annStart };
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
                benMsgs.AddRange(await ben.Collect(0.05));
                watchMsgs.AddRange(await watcher.Collect(0.05));
            }

            // A press: OrdersState back to Ann only; frames carry the event with no words.
            await Pump(0.5);
            ann.Send(Codec.PressButton(OrderButton.Aggressive));
            await Pump(0.6);
            OrdersStateInfo os = annOther.Where(m => Codec.TypeOf(m) == MsgType.OrdersState).Select(m => Codec.ReadOrdersState(Codec.Body(m))).LastOrDefault();
            ann.Send(Codec.PressButton(OrderButton.TargetRear));
            await Pump(0.4);
            OrderReplyInfo tooSoon = annOther.Where(m => Codec.TypeOf(m) == MsgType.OrderReply).Select(m => Codec.ReadOrderReply(Codec.Body(m))).LastOrDefault();
            check($"a button press is applied for free: OrdersState comes back to the presser ({os?.Orders}); a second press inside the cooldown is refused with the wait (\"{tooSoon?.Error}\")",
                os != null && os.Robot == 0 && os.Orders.Stance == Stance.Aggressive && os.LastOrderTime >= 0f && tooSoon != null && !tooSoon.Ok && tooSoon.Cooldown > 0f && tooSoon.Error.Contains("next order"));

            // Ben fires Smoke, Ann fires Overdrive (and tries twice).
            await Pump(0.3);
            ben.Send(Codec.UseAbility());
            await Pump(0.3);
            ben.Send(Codec.PressButton(OrderButton.BlastCover));
            await Pump(0.7);
            ann.Send(Codec.UseAbility());
            await Pump(0.3);
            ann.Send(Codec.UseAbility());
            string twice = await ann.Error();
            await Pump(0.5);

            // What Ben and the watcher saw so far: no OrdersState or OrderReply, blank order events, no pick before it fired.
            bool benPrivate = benMsgs.All(m => Codec.TypeOf(m) != MsgType.OrderReply && (Codec.TypeOf(m) != MsgType.OrdersState || Codec.ReadOrdersState(Codec.Body(m)).Robot == 1))
                && annOther.All(m => Codec.TypeOf(m) != MsgType.OrdersState || Codec.ReadOrdersState(Codec.Body(m)).Robot == 0);
            List<Frame> benFrames = benMsgs.Where(m => Codec.TypeOf(m) == MsgType.Frame).Select(m => Codec.ReadFrame(Codec.Body(m))).ToList();
            List<SimEvent> benEvents = benFrames.SelectMany(f => f.Events).ToList();
            bool blank = benEvents.Where(e => e.Type == SimEventType.OrdersGiven).All(e => e.Text == "" && e.Text2 == "") && benEvents.Any(e => e.Type == SimEventType.OrdersGiven);
            SimEvent annUse = benEvents.FirstOrDefault(e => e.Type == SimEventType.AbilityUsed && e.Robot == 0);
            bool hiddenUntilFired = annUse != null && benFrames.Where(f => f.Tick < annUse.Tick).All(f => f.Robots[0].Ability == AbilityType.None && !f.Robots[0].AbilityUsed)
                && benFrames.Where(f => f.Tick > annUse.Tick).All(f => f.Robots[0].Ability == AbilityType.Overdrive && f.Robots[0].AbilityUsed);
            check($"the opponent and watchers never get your press (no OrdersState or OrderReply, order events with no words) nor your ability until it fires; then everyone sees it (Ann's Overdrive at tick {annUse?.Tick})",
                benPrivate && blank && hiddenUntilFired && watchMsgs.All(m => Codec.TypeOf(m) != MsgType.OrdersState && Codec.TypeOf(m) != MsgType.OrderReply));
            string endedEarly = string.Join(" · ", annOther.Where(m => Codec.TypeOf(m) == MsgType.MatchEnd || Codec.TypeOf(m) == MsgType.Error)
                .Select(m => Codec.TypeOf(m) == MsgType.MatchEnd ? "ended: " + Codec.ReadMatchEnd(Codec.Body(m)).Reason + " at tick " + Codec.ReadMatchEnd(Codec.Body(m)).Ticks : "error: " + Codec.ReadString(Codec.Body(m))));
            check($"an ability fires once per match (\"{twice}\"{(endedEarly.Length > 0 ? "; " + endedEarly : "")}; bots {string.Join("/", annStart.Settings.Bots)})", twice.Contains("already used"));

            // A watcher joining now sees both abilities as used.
            await using var late = await TestClient.Connect(url, null);
            late.Send(Codec.Watch(room.Id));
            MatchStartInfo lateStart = Codec.ReadMatchStart(Codec.Body(await late.Expect(MsgType.MatchStart)));
            Frame lateFirst = Codec.ReadFrame(Codec.Body(await late.Expect(MsgType.Frame)));
            var lateMirror = new MatchMirror(lateStart);
            lateMirror.Push(lateFirst);
            check($"a mid-match joiner sees the ability state from its first frame (R0 {lateMirror.Match.AbilityOf(0)} used {lateMirror.Match.AbilityUsed(0)}, R1 {lateMirror.Match.AbilityOf(1)} used {lateMirror.Match.AbilityUsed(1)})",
                lateMirror.Match.AbilityOf(0) == AbilityType.Overdrive && lateMirror.Match.AbilityUsed(0) && lateMirror.Match.AbilityOf(1) == AbilityType.Smoke && lateMirror.Match.AbilityUsed(1));

            // Watchers and the unseated can't press or fire; Ann can't re-pick mid-match.
            watcher.Send(Codec.PressButton(OrderButton.Timid));
            string wPress = await watcher.Error();
            lurker.Send(Codec.UseAbility());
            string lUse = await lurker.Error();
            ann.Send(Codec.PickAbility(AbilityType.Smoke));
            string midPick = await ann.Error();
            ben.Send(Codec.PressButton((OrderButton)200));
            string badButton = await ben.Error();
            check($"presses and abilities from watchers and unseated people, unknown buttons, and picks mid-match are refused (\"{wPress}\" · \"{lUse}\" · \"{badButton}\" · \"{midPick}\")",
                (wPress.Contains("sign in") || wPress.Contains("only players")) && lUse.Contains("only players") && badButton.Contains("unknown") && midPick.Contains("before the match"));

            // The rest of the match, and the reveal.
            await ann.ReadRest(annRun);
            List<OrderLogEntry> log = Codec.ReadMatchOrders(Codec.Body(await watcher.Expect(MsgType.MatchOrders, 60)));
            var picks = log.Where(e => e.Kind == OrderLogKind.AbilityPick).ToList();
            var presses = log.Where(e => e.Kind == OrderLogKind.Button).ToList();
            var uses = log.Where(e => e.Kind == OrderLogKind.Ability).ToList();
            check($"after the match the reveal lists both picks, the press and both ability uses ({string.Join("; ", log.Select(e => $"{e.Kind} R{e.Robot} {e.Words} t{e.Tick}"))})",
                picks.Count == 2 && picks.Any(e => e.Robot == 0 && e.Code == (int)AbilityType.Overdrive) && picks.Any(e => e.Robot == 1 && e.Code == (int)AbilityType.Smoke)
                && presses.Count == 2 && presses.Any(e => e.Robot == 0 && e.Code == (int)OrderButton.Aggressive && e.Summary.Contains("AGGRESSIVE"))
                && presses.Any(e => e.Robot == 1 && e.Code == (int)OrderButton.BlastCover && e.Summary.Contains("BLAST COVER"))
                && uses.Count == 2 && uses.Any(e => e.Robot == 0) && uses.Any(e => e.Robot == 1));

            // Rebuild locally with the revealed picks, replaying presses and abilities at their ticks.
            Replay rep = ReplayWithLog(annRun, log);
            check($"the streamed match with presses and abilities from both players equals a local rebuild that replays them at their ticks ({rep.Summary})", rep.Ok && rep.EndMatches);

            // Rematch: picks are kept, the ability works again.
            await ann.Room(s => s.State == 0);
            ann.Send(Codec.VoteRematch(true)); ben.Send(Codec.VoteRematch(true));
            MatchStartInfo again = Codec.ReadMatchStart(Codec.Body(await ann.Expect(MsgType.MatchStart)));
            await ann.Collect(0.3);
            ann.Send(Codec.UseAbility());
            List<SimEvent> evs = (await ann.Collect(1.0)).Where(m => Codec.TypeOf(m) == MsgType.Frame).SelectMany(m => Codec.ReadFrame(Codec.Body(m)).Events).ToList();
            check($"a rematch keeps each player's pick ({again.Settings.AbilityOf(0)}) and the ability can be used again in the new match",
                again.Settings.AbilityOf(0) == AbilityType.Overdrive && evs.Any(e => e.Type == SimEventType.AbilityUsed && e.Robot == 0));
            ann.Send(Codec.Leave()); ben.Send(Codec.Leave());

            // Seats with no human get a CPU coach (and its streamed match still replays exactly).
            Stream cpuRun = await PlayOne(url, await Dev(auth, "SoloB"), Cfg(2, arena: 0));
            Replay cpuRep = Replay.Verify(cpuRun, wholeStream: true);
            int cpuPresses = cpuRun.Frames.SelectMany(f => f.Events).Count(e => e.Type == SimEventType.OrdersGiven && e.Robot == 1);
            check($"an AI seat online is CPU-coached ({cpuPresses} presses by it; settings say {string.Join("/", Enumerable.Range(0, 2).Select(i => cpuRun.Start.Settings.CpuOf(i)))}) and the match equals the local rebuild ({cpuRep.Summary})",
                !cpuRun.Start.Settings.CpuOf(0) && cpuRun.Start.Settings.CpuOf(1) && cpuRep.Ok && cpuRep.EndMatches);
        }

        /// <summary>Replays a match from its start with the revealed ability picks, applying presses and ability uses at their logged ticks.</summary>
        private static Replay ReplayWithLog(Stream run, List<OrderLogEntry> log)
        {
            var rep = new Replay();
            MatchSettings s = run.Start.Settings.Clone();
            s.Abilities = new AbilityType[s.Bots.Length];
            foreach (OrderLogEntry e in log.Where(e => e.Kind == OrderLogKind.AbilityPick)) s.Abilities[e.Robot] = (AbilityType)e.Code;
            Match local = MatchSetup.Build(s, run.Start.Names);
            var actions = log.Where(e => e.Kind == OrderLogKind.Button || e.Kind == OrderLogKind.Ability).OrderBy(e => e.Tick).ToList();
            int next = 0, compared = 0;
            void StepTo(int tick)
            {
                while (local.Tick < tick && !local.IsOver)
                {
                    while (next < actions.Count && actions[next].Tick == local.Tick)
                    {
                        OrderLogEntry a = actions[next++];
                        if (a.Kind == OrderLogKind.Button) local.PressButton(a.Robot, (OrderButton)a.Code, out _);
                        else local.UseAbility(a.Robot, out _);
                    }
                    local.Step();
                }
            }
            foreach (Frame f in run.Frames)
            {
                StepTo(f.Tick);
                if (local.Tick != f.Tick || !Codec.FrameMessage(new Frame { Tick = f.Tick, Robots = f.Robots, Projectiles = f.Projectiles, Pickups = f.Pickups, Drones = f.Drones, Cover = f.Cover, CoverFull = f.CoverFull })
                        .AsSpan().SequenceEqual(Codec.FrameMessage(StripLocal(Frame.Capture(local, local.Events.Count)))))
                { rep.Ok = false; rep.Summary = $"differs at tick {f.Tick}"; break; }
                compared++;
            }
            StepTo(int.MaxValue);
            rep.EndMatches = run.End != null && run.End.StateHash == local.StateHash() && run.End.Winner == local.Result.Winner && run.End.Ticks == local.Result.Ticks;
            if (rep.Summary == "") rep.Summary = $"{compared} frames compared, {actions.Count} presses and abilities replayed";
            return rep;
        }

        private static Frame StripLocal(Frame f) => new Frame { Tick = f.Tick, Robots = f.Robots, Projectiles = f.Projectiles, Pickups = f.Pickups, Drones = f.Drones, Cover = f.Cover, CoverFull = f.CoverFull };
    }
}
