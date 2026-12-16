using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Multiplayer phase 1: starts the real server on a free local port, plays matches through it over WebSockets, and
    /// checks that every streamed frame equals the same match run locally.
    /// </summary>
    public static class NetChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== multiplayer client mirror (phase 2)");
            MirrorChecks(check);
            ClockChecks(check);
            Console.WriteLine("== multiplayer server (phase 1)");
            using ServerProcess server = ServerProcess.Start(out string why);
            check($"server starts and answers on localhost{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            try
            {
                RunAll(check, server.WsUrl).GetAwaiter().GetResult();
            }
            catch (Exception e)
            {
                check($"multiplayer checks ran without an exception ({e.GetType().Name}: {e.Message})", false);
            }
        }

        private static async Task RunAll(Action<string, bool> check, string url)
        {
            await StreamMatchesLocal(check, url);
            await RandomPicks(check, url);
            await ManyRooms(check, url);
            await RealTime(check, url);
            await BadInput(check, url);
            await GameClient(check, url);
        }

        // ------------------------------------------------------------------ phase 2: the client's mirror

        /// <summary>Frames as the server sends them: tick 0, then every 3rd tick and the last, each with its new events.</summary>
        private static List<Frame> LocalFrames(MatchSettings s, out Match local)
        {
            local = MatchSetup.Build(s);
            var frames = new List<Frame> { Frame.Capture(local, 0) };
            int sent = local.Events.Count;
            while (!local.IsOver)
            {
                local.Step();
                if (local.Tick % Room3 == 0 || local.IsOver) { frames.Add(Frame.Capture(local, sent)); sent = local.Events.Count; }
            }
            return frames;
        }

        private static MatchStartInfo StartOf(Match m, MatchSettings s) => new MatchStartInfo
        {
            RoomId = "TEST", Settings = s,
            Names = m.Robots.Select(r => r.Name).ToArray(), Chassis = m.Robots.Select(r => r.Chassis).ToArray(), Teams = m.Robots.Select(r => r.Team).ToArray(),
        };

        private static MatchEndInfo EndOf(Match m) => new MatchEndInfo { Winner = m.Result.Winner, Reason = m.Result.Reason ?? "", Ticks = m.Result.Ticks, StateHash = m.StateHash() };

        private static bool Close(float a, float b, float tol) => MathF.Abs(a - b) <= tol;
        private static bool CloseAngle(float a, float b) => MathF.Abs(Api.ArenaMath.NormalizeAngle(a - b)) <= 0.01f;

        /// <summary>The mirror's match, captured, against a server frame: exact except for float rounding in angles.</summary>
        private static bool MirrorEquals(Frame want, Match mirror)
        {
            Frame got = Frame.Capture(mirror, mirror.Events.Count);
            if (got.Tick != want.Tick || got.Robots.Length != want.Robots.Length) return false;
            for (int i = 0; i < want.Robots.Length; i++)
            {
                RobotState a = want.Robots[i], b = got.Robots[i];
                if (!a.Position.Equals(b.Position) || a.Heading != b.Heading || a.Speed != b.Speed || !CloseAngle(a.Turret, b.Turret) || !CloseAngle(a.Radar, b.Radar)
                    || a.Energy != b.Energy || !Close(a.RadarRange, b.RadarRange, 0.01f) || a.Integrity != b.Integrity || a.Alive != b.Alive || a.CanMove != b.CanMove
                    || a.SittingDuck != b.SittingDuck || a.Repairing != b.Repairing || a.StillUpClose != b.StillUpClose) return false;
                for (int p = 0; p < a.PartHealth.Length; p++) if (a.PartHealth[p] != b.PartHealth[p] || a.PartArmor[p] != b.PartArmor[p]) return false;
            }
            Frame wa = new Frame { Projectiles = want.Projectiles, Pickups = want.Pickups, Drones = want.Drones };
            Frame ga = new Frame { Projectiles = got.Projectiles, Pickups = got.Pickups, Drones = got.Drones };
            return Codec.FrameMessage(wa).AsSpan().SequenceEqual(Codec.FrameMessage(ga));
        }

        private static void MirrorChecks(Action<string, bool> check)
        {
            var settings = new[]
            {
                new MatchSettings { Arena = 2, Seed = 1234, Bots = new[] { "Skirmisher", "Dart", "Titan", "Sniper" }, Drones = 3 },
                new MatchSettings { Arena = 0, Seed = 42, Bots = new[] { "Brawler", "Sniper" } },
                new MatchSettings { Arena = 4, Seed = 7, Bots = new[] { "Dart", "Titan", "Skirmisher", "Brawler" }, Teams = true, Drones = 6 },
            };
            bool exact = true, eventsOk = true, endOk = true, built = true;
            float worstGap = 0f, worstMid = 0f;
            int frames = 0;
            foreach (MatchSettings s in settings)
            {
                List<Frame> fs = LocalFrames(s, out Match local);
                var mirror = new MatchMirror(StartOf(local, s));
                built &= mirror.Match.Robots.Select(r => r.Chassis).SequenceEqual(local.Robots.Select(r => r.Chassis)) && mirror.Match.Teams == local.Teams;
                // Replay the local match alongside, to measure how far interpolated ticks are from the truth.
                Match truth = MatchSetup.Build(s);
                foreach (Frame f in fs) mirror.Push(f);
                mirror.PushEnd(EndOf(local));
                int fi = 0;
                exact &= MirrorEquals(fs[0], mirror.Match);
                while (mirror.Advance())
                {
                    truth.Step();
                    int t = mirror.Match.Tick;
                    while (fi + 1 < fs.Count && fs[fi + 1].Tick <= t) fi++;
                    if (fs[fi].Tick == t) { exact &= MirrorEquals(fs[fi], mirror.Match); frames++; }
                    else
                        for (int i = 0; i < truth.Robots.Count; i++)
                            worstGap = MathF.Max(worstGap, Api.Vec2.Distance(truth.Robots[i].Position, mirror.Match.Robots[i].Position));
                }
                eventsOk &= mirror.Match.Events.Select(x => x.ToString()).SequenceEqual(local.Events.Select(x => x.ToString()));
                endOk &= mirror.Match.IsOver && mirror.Match.Result.Winner == local.Result.Winner && mirror.Match.Result.Reason == local.Result.Reason
                    && mirror.Match.Tick == local.Tick;

                // A late watcher: frames from the 60th on.
                var late = new MatchMirror(StartOf(local, s));
                foreach (Frame f in fs.Skip(60)) late.Push(f);
                late.PushEnd(EndOf(local));
                while (late.Advance()) { }
                int lateEvents = fs.Skip(60).Sum(f => f.Events.Length);
                endOk &= late.Match.IsOver && late.Match.Events.Count == lateEvents && MirrorEquals(fs[fs.Count - 1], late.Match);
                worstMid = MathF.Max(worstMid, 0f);
            }
            check($"the client's mirror match builds the same robots, chassis and teams as the server", built);
            check($"the mirror equals the server's state on every frame ({frames} frames over 3 matches; 1v1, 4-robot, 2v2 with 6 drones)", exact);
            check($"between frames, interpolated robots stay close to the true positions (worst {worstGap:0.00} units)", worstGap < 3f);
            check("the mirror plays every event once, in order, on its own tick", eventsOk);
            check("the mirror ends on the right tick with the server's result, also for a late watcher", endOk);
        }

        private static void ClockChecks(Action<string, bool> check)
        {
            // Frames arrive every 50 ms with up to 30 ms of jitter; the game renders at 60 fps. Then a 400 ms stall.
            var clock = new PlaybackClock();
            var rng = new Random(5);
            const float dt = 1f / 60f;
            int received = 0, shown = 0, minBuf = int.MaxValue, maxBuf = 0, stallMax = 0;
            float nextArrival = 0f;
            int shownAt10 = 0;
            for (int frame = 0; frame < 60 * 20; frame++)
            {
                float now = frame * dt;
                bool stall = now > 12f && now < 12.4f;
                while (!stall && nextArrival <= now) { received += 3; nextArrival += 0.05f + (float)(rng.NextDouble() * 0.03 - 0.015); }
                int buffered = received - shown;
                shown += clock.TicksToAdvance(dt, dt, buffered, false);
                buffered = received - shown;
                if (now > 2f && now < 12f) { minBuf = Math.Min(minBuf, buffered); maxBuf = Math.Max(maxBuf, buffered); }
                if (now > 12f && now < 14f) stallMax = Math.Max(stallMax, buffered);
                if (frame == 60 * 10) shownAt10 = shown;
            }
            int finalBuf = received - shown;
            check($"playback runs at match speed about 100 ms behind the newest frame (buffer {minBuf}-{maxBuf} ticks with jitter; {shownAt10} ticks shown in 10 s)",
                minBuf >= 0 && maxBuf <= 14 && shownAt10 > 570 && shownAt10 < 610);
            check($"after a 400 ms network stall, playback catches up (buffer peaked at {stallMax} ticks, back to {finalBuf})", finalBuf <= 12);
        }

        /// <summary>The game's own client class (NetClient) drives a mirror through a whole server match.</summary>
        private static async Task GameClient(Action<string, bool> check, string url)
        {
            var settings = new MatchSettings { Arena = 3, Seed = 99, Bots = new[] { "Titan", "Dart", "Sniper" }, Drones = 2, Speed = 100f };
            using var client = new NetClient(url, "unity");
            MatchMirror mirror = null;
            MatchEndInfo end = null;
            var clock = Stopwatch.StartNew();
            bool created = false, started = false;
            while (clock.Elapsed.TotalSeconds < 60 && (mirror == null || !mirror.Match.IsOver))
            {
                if (client.Connected && !created) { client.Send(Codec.CreateRoom(settings)); created = true; }
                while (client.TryReceive(out byte[] msg))
                {
                    switch (Codec.TypeOf(msg))
                    {
                        case MsgType.RoomJoined: if (!started) { client.Send(Codec.StartMatch()); started = true; } break;
                        case MsgType.MatchStart: mirror = new MatchMirror(Codec.ReadMatchStart(Codec.Body(msg))); break;
                        case MsgType.Frame: mirror?.Push(Codec.ReadFrame(Codec.Body(msg))); break;
                        case MsgType.MatchEnd: end = Codec.ReadMatchEnd(Codec.Body(msg)); mirror?.PushEnd(end); break;
                    }
                }
                while (mirror != null && mirror.Advance()) { }
                if (client.Closed) break;
                await Task.Delay(5);
            }
            Match local = MatchSetup.Build(new MatchSettings { Arena = 3, Seed = 99, Bots = new[] { "Titan", "Dart", "Sniper" }, Drones = 2 });
            local.RunToEnd();
            bool ok = mirror != null && mirror.Match.IsOver && end != null && mirror.Match.Result.Winner == local.Result.Winner
                && mirror.Match.Tick == local.Tick && mirror.Match.Events.Count == local.Events.Count;
            check($"the game's network client plays a server match into a mirror that ends like the local run ({mirror?.Match.Result?.Reason ?? client.Failure ?? "no result"})", ok);

            using var bad = new NetClient("ws://127.0.0.1:1/ws", "nobody");
            var t = Stopwatch.StartNew();
            while (!bad.Closed && t.Elapsed.TotalSeconds < 8) await Task.Delay(20);
            check($"an unreachable server fails cleanly with a reason (\"{bad.Failure}\")", bad.Closed && !string.IsNullOrEmpty(bad.Failure));
        }

        // ------------------------------------------------------------------ checks

        private static async Task StreamMatchesLocal(Action<string, bool> check, string url)
        {
            var settings = new MatchSettings
            {
                RoomName = "four-way", Arena = 2, Seed = 1234, Bots = new[] { "Skirmisher", "Dart", "Titan", "Sniper" }, Drones = 3, Speed = 100f,
            };
            await using var host = await TestClient.Connect(url, "host");
            await using var late = await TestClient.Connect(url, "late");

            host.Send(Codec.CreateRoom(settings));
            RoomInfo room = Codec.ReadRoom(Codec.Body(await host.Expect(MsgType.RoomJoined)));
            late.Send(Codec.ListRooms());
            List<RoomInfo> rooms = Codec.ReadRoomList(Codec.Body(await late.Expect(MsgType.RoomList)));
            RoomInfo listed = rooms.FirstOrDefault(r => r.Id == room.Id);
            check($"a new room shows in the lobby list, waiting ({room.Id} \"{listed?.Name}\", {listed?.Robots} robots, {listed?.Drones} drones)",
                listed != null && listed.State == 0 && listed.Name == "four-way" && listed.Robots == 4 && listed.Drones == 3);

            host.Send(Codec.StartMatch());
            var hostRun = new Stream();
            hostRun.Start = Codec.ReadMatchStart(Codec.Body(await host.Expect(MsgType.MatchStart)));

            // The second client starts watching once the match is under way.
            while (hostRun.Frames.Count < 60) hostRun.Frames.Add(Codec.ReadFrame(Codec.Body(await host.Expect(MsgType.Frame))));
            late.Send(Codec.Watch(room.Id.ToLowerInvariant()));
            Task<Stream> lateTask = late.ReadStream(skipJoin: true);
            await host.ReadRest(hostRun);
            Stream lateRun = await lateTask;

            Replay full = Replay.Verify(hostRun, wholeStream: true);
            check($"the streamed 4-robot match with drones equals the local run frame for frame ({full.Summary})", full.Ok);
            check($"frames arrive every {Room3} ticks with no gaps ({hostRun.Frames.Count} frames over {hostRun.End.Ticks} ticks)", full.Contiguous);
            check("every event arrives once, in order", full.EventsMatch);
            check($"the final state hash and result match ({hostRun.End.Reason})", full.EndMatches);

            Replay mid = Replay.Verify(lateRun, wholeStream: false);
            check($"a watcher who joins mid-match gets the same match from where they joined (first frame at tick {lateRun.Frames.FirstOrDefault()?.Tick})",
                mid.Ok && mid.EndMatches && lateRun.Frames.Count > 0 && lateRun.Frames[0].Tick > 0);

            int bytes = hostRun.FrameBytes / Math.Max(1, hostRun.Frames.Count);
            Console.WriteLine($"    average frame: {bytes} bytes (4 robots, 3 drones) → about {bytes * 20 / 1024.0:0.0} KB/s per watcher at 20 frames/s");
            check($"frames stay small (average {bytes} bytes)", bytes < 2500);
        }

        private const int Room3 = 3;

        private static async Task RandomPicks(Action<string, bool> check, string url)
        {
            bool allOk = true;
            var seen = new List<string>();
            foreach (var s in new[]
            {
                new MatchSettings { Seed = 0, Arena = -1, Bots = new[] { "Brawler", "Skirmisher" }, Speed = 100f },
                new MatchSettings { Seed = 0, Arena = -1, Bots = new[] { "Dart", "Sniper", "Titan", "Brawler" }, Teams = true, Drones = 2, Speed = 100f },
                new MatchSettings { Seed = 77, Arena = 0, Bots = new[] { "Dart", "Sniper", "Titan" }, Drones = 6, RadarThroughCover = false, RadarMoving = 0.5f, Speed = 100f },
            })
            {
                Stream run = await PlayOne(url, s);
                Replay rep = Replay.Verify(run, wholeStream: true);
                allOk &= rep.Ok && rep.EndMatches && run.Start.Settings.Seed != 0 && run.Start.Settings.Arena >= 0;
                seen.Add($"{s.Bots.Length}{(s.Teams ? " 2v2" : "")} seed {run.Start.Settings.Seed} arena {run.Start.Settings.Arena}");
            }
            check($"random seeds and arenas are picked by the server and replay exactly; 1v1, 2v2 and 3-robot with radar settings ({string.Join("; ", seen)})", allOk);
        }

        private static async Task ManyRooms(Action<string, bool> check, string url)
        {
            var clock = Stopwatch.StartNew();
            var tasks = Enumerable.Range(0, 8).Select(i => PlayOne(url, new MatchSettings
            {
                Seed = 500 + i, Arena = i % 5, Bots = new[] { "Skirmisher", "Dart", "Titan", "Sniper" }.Take(2 + i % 3).ToArray(), Drones = i % 4, Speed = 100f,
            })).ToArray();
            Stream[] runs = await Task.WhenAll(tasks);
            int ok = runs.Count(r => { var rep = Replay.Verify(r, true); return rep.Ok && rep.EndMatches; });
            float simSeconds = runs.Sum(r => r.End.Ticks) / 60f;
            check($"8 rooms at once all stream correctly ({ok}/8; {simSeconds:0} match-seconds in {clock.Elapsed.TotalSeconds:0.0} s)", ok == 8);
        }

        private static async Task RealTime(Action<string, bool> check, string url)
        {
            await using var c = await TestClient.Connect(url, "clock");
            c.Send(Codec.CreateRoom(new MatchSettings { Seed = 9, Arena = 1, Bots = new[] { "Sniper", "Titan" } }));
            await c.Expect(MsgType.RoomJoined);
            c.Send(Codec.StartMatch());
            await c.Expect(MsgType.MatchStart);
            Frame first = Codec.ReadFrame(Codec.Body(await c.Expect(MsgType.Frame)));
            var clock = Stopwatch.StartNew();
            Frame last = first;
            int frames = 0;
            while (clock.Elapsed.TotalSeconds < 3.0)
            {
                last = Codec.ReadFrame(Codec.Body(await c.Expect(MsgType.Frame)));
                frames++;
            }
            double secs = clock.Elapsed.TotalSeconds;
            double tickRate = (last.Tick - first.Tick) / secs, frameRate = frames / secs;
            check($"at normal speed the match runs in real time ({tickRate:0} ticks/s, {frameRate:0.0} frames/s)",
                tickRate > 54 && tickRate < 66 && frameRate > 17 && frameRate < 23);
            c.Send(Codec.Leave()); // the match keeps running on the server with nobody watching
        }

        private static async Task BadInput(Action<string, bool> check, string url)
        {
            await using var c = await TestClient.Connect(url, "tester");
            c.Send(Codec.CreateRoom(new MatchSettings { Seed = 1, Arena = 0, Bots = new[] { "Skirmisher", "Nope" } }));
            string e1 = Codec.ReadString(Codec.Body(await c.Expect(MsgType.Error)));
            c.Send(Codec.CreateRoom(new MatchSettings { Seed = 1, Arena = 0, Bots = new[] { "Skirmisher", "Dart", "Titan" }, Teams = true }));
            string e2 = Codec.ReadString(Codec.Body(await c.Expect(MsgType.Error)));
            c.Send(Codec.CreateRoom(new MatchSettings { Seed = 1, Arena = 0, Bots = new[] { "Skirmisher", "Dart" }, Drones = 40 }));
            string e3 = Codec.ReadString(Codec.Body(await c.Expect(MsgType.Error)));
            c.Send(Codec.CreateRoom(new MatchSettings { Seed = 1, Arena = 0, Bots = new[] { "Skirmisher", "Dart" }, Speed = 1000f }));
            string e4 = Codec.ReadString(Codec.Body(await c.Expect(MsgType.Error)));
            check($"bad room settings are refused with a reason (\"{e1}\" · \"{e2}\" · \"{e3}\" · \"{e4}\")",
                e1.Contains("unknown bot") && e2.Contains("2v2") && e3.Contains("drones") && e4.Contains("speed"));

            c.Send(Codec.StartMatch());
            string e5 = Codec.ReadString(Codec.Body(await c.Expect(MsgType.Error)));
            c.Send(Codec.CreateRoom(new MatchSettings { Seed = 3, Arena = 0, Bots = new[] { "Skirmisher", "Dart" } }));
            RoomInfo mine = Codec.ReadRoom(Codec.Body(await c.Expect(MsgType.RoomJoined)));
            c.Send(Codec.StartMatch());
            await c.Expect(MsgType.MatchStart);
            c.Send(Codec.StartMatch());
            string e6 = Codec.ReadString(Codec.Body(await c.Expect(MsgType.Error)));
            check($"starting outside a room or twice is refused (\"{e5}\" · \"{e6}\")", e5.Contains("not in a room") && e6.Contains("already"));

            // A room that never started closes when its last watcher leaves.
            await using var lister = await TestClient.Connect(url, "lister");
            lister.Send(Codec.CreateRoom(new MatchSettings { Seed = 4, Arena = 0, Bots = new[] { "Brawler", "Dart" } }));
            RoomInfo idle = Codec.ReadRoom(Codec.Body(await lister.Expect(MsgType.RoomJoined)));
            lister.Send(Codec.Leave());
            lister.Send(Codec.ListRooms());
            bool gone = Codec.ReadRoomList(Codec.Body(await lister.Expect(MsgType.RoomList))).All(r => r.Id != idle.Id);
            check("an empty room that never started is closed", gone);

            // Garbage: unknown kind, a truncated message, an oversized message. The server must shrug them off.
            await using var g1 = await TestClient.Connect(url, "junk1");
            g1.Send(new byte[] { 200, 1, 2, 3 });
            string e7 = Codec.ReadString(Codec.Body(await g1.Expect(MsgType.Error)));
            await using var g2 = await TestClient.Connect(url, "junk2");
            g2.Send(new byte[] { (byte)MsgType.CreateRoom, 1 });
            string e8 = Codec.ReadString(Codec.Body(await g2.Expect(MsgType.Error)));
            bool closed2 = await g2.WaitClosed(TimeSpan.FromSeconds(3));
            await using var g3 = await TestClient.Connect(url, "junk3");
            g3.Send(new byte[Codec.MaxClientMessage * 2]);
            string e9 = Codec.ReadString(Codec.Body(await g3.Expect(MsgType.Error)));
            bool closed3 = await g3.WaitClosed(TimeSpan.FromSeconds(3));
            await using var after = await TestClient.Connect(url, "after");
            after.Send(Codec.ListRooms());
            bool alive = (await after.Expect(MsgType.RoomList)) != null;
            check($"junk messages are refused and malformed/oversized ones close only that connection (\"{e7}\" · \"{e8}\" · \"{e9}\"); the server keeps serving",
                e7.Contains("unknown") && e8.Contains("malformed") && closed2 && e9.Contains("too large") && closed3 && alive);
        }

        private static async Task<Stream> PlayOne(string url, MatchSettings s)
        {
            await using var c = await TestClient.Connect(url, "player");
            c.Send(Codec.CreateRoom(s));
            await c.Expect(MsgType.RoomJoined);
            c.Send(Codec.StartMatch());
            var run = new Stream { Start = Codec.ReadMatchStart(Codec.Body(await c.Expect(MsgType.MatchStart))) };
            await c.ReadRest(run);
            return run;
        }

        // ------------------------------------------------------------------ replay comparison

        private sealed class Stream
        {
            public MatchStartInfo Start;
            public readonly List<Frame> Frames = new List<Frame>();
            public MatchEndInfo End;
            public int FrameBytes;
        }

        private sealed class Replay
        {
            public bool Ok = true, Contiguous = true, EventsMatch = true, EndMatches;
            public string Summary = "";

            /// <summary>Rebuilds the match locally from the start message and compares every frame to it.</summary>
            public static Replay Verify(Stream run, bool wholeStream)
            {
                var rep = new Replay();
                Match local = MatchSetup.Build(run.Start.Settings);
                var streamedEvents = new List<string>();
                int compared = 0, prevTick = -1;
                foreach (Frame f in run.Frames)
                {
                    while (local.Tick < f.Tick && !local.IsOver) local.Step();
                    if (local.Tick != f.Tick) { rep.Ok = false; break; }
                    if (prevTick >= 0 && f.Tick - prevTick != Room3 && !(local.IsOver && f.Tick - prevTick <= Room3)) rep.Contiguous = false;
                    prevTick = f.Tick;
                    if (!SameState(f, Frame.Capture(local, local.Events.Count))) { rep.Ok = false; rep.Summary = $"differs at tick {f.Tick}"; break; }
                    streamedEvents.AddRange(f.Events.Select(e => e.ToString()));
                    compared++;
                }
                while (!local.IsOver) local.Step();
                if (wholeStream)
                {
                    var localEvents = local.Events.Select(e => e.ToString()).ToList();
                    rep.EventsMatch = streamedEvents.SequenceEqual(localEvents);
                    if (!rep.EventsMatch) rep.Ok = false;
                    if (run.Frames.Count == 0 || run.Frames[0].Tick != 0) rep.Contiguous = false;
                }
                rep.EndMatches = run.End != null && run.End.StateHash == local.StateHash() && run.End.Winner == local.Result.Winner
                    && run.End.Reason == (local.Result.Reason ?? "") && run.End.Ticks == local.Result.Ticks;
                if (rep.Summary == "") rep.Summary = $"{compared} frames, {streamedEvents.Count} events compared";
                return rep;
            }

            private static bool SameState(Frame a, Frame b)
            {
                Frame sa = Strip(a), sb = Strip(b);
                return Codec.FrameMessage(sa).AsSpan().SequenceEqual(Codec.FrameMessage(sb));
            }

            private static Frame Strip(Frame f) => new Frame { Tick = f.Tick, Robots = f.Robots, Projectiles = f.Projectiles, Pickups = f.Pickups, Drones = f.Drones };
        }

        // ------------------------------------------------------------------ test client

        private sealed class TestClient : IAsyncDisposable
        {
            private readonly ClientWebSocket _ws = new ClientWebSocket();
            private readonly Channel<byte[]> _in = Channel.CreateUnbounded<byte[]>();
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private Task _reader;
            private readonly TaskCompletionSource<bool> _closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);

            public static async Task<TestClient> Connect(string url, string name)
            {
                var c = new TestClient();
                await c._ws.ConnectAsync(new Uri(url), CancellationToken.None);
                c._reader = c.ReadLoop();
                await c.Expect(MsgType.Welcome);
                c.Send(Codec.Hello(name));
                return c;
            }

            public void Send(byte[] msg)
            {
                _sendLock.Wait();
                try { _ws.SendAsync(msg, WebSocketMessageType.Binary, true, CancellationToken.None).GetAwaiter().GetResult(); }
                catch (WebSocketException) { }
                finally { _sendLock.Release(); }
            }

            private async Task ReadLoop()
            {
                var buf = new byte[1 << 16];
                try
                {
                    while (true)
                    {
                        using var ms = new MemoryStream();
                        WebSocketReceiveResult r;
                        do
                        {
                            r = await _ws.ReceiveAsync(buf, _cts.Token);
                            if (r.MessageType == WebSocketMessageType.Close) { _closed.TrySetResult(true); return; }
                            ms.Write(buf, 0, r.Count);
                        } while (!r.EndOfMessage);
                        _in.Writer.TryWrite(ms.ToArray());
                    }
                }
                catch (Exception) { _closed.TrySetResult(true); }
                finally { _in.Writer.TryComplete(); }
            }

            /// <summary>The next message of the given kind; frames of other kinds in between are skipped, except errors.</summary>
            public async Task<byte[]> Expect(MsgType type, double timeoutSeconds = 30)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                while (true)
                {
                    byte[] msg = await _in.Reader.ReadAsync(cts.Token);
                    MsgType t = Codec.TypeOf(msg);
                    if (t == type) return msg;
                    if (t == MsgType.Error) throw new InvalidOperationException("server error: " + Codec.ReadString(Codec.Body(msg)));
                }
            }

            /// <summary>Reads frames until the match ends.</summary>
            public async Task ReadRest(Stream run)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                while (true)
                {
                    byte[] msg = await _in.Reader.ReadAsync(cts.Token);
                    switch (Codec.TypeOf(msg))
                    {
                        case MsgType.Frame: run.Frames.Add(Codec.ReadFrame(Codec.Body(msg))); run.FrameBytes += msg.Length; break;
                        case MsgType.MatchEnd: run.End = Codec.ReadMatchEnd(Codec.Body(msg)); return;
                        case MsgType.Error: throw new InvalidOperationException("server error: " + Codec.ReadString(Codec.Body(msg)));
                    }
                }
            }

            public async Task<Stream> ReadStream(bool skipJoin)
            {
                if (skipJoin) await Expect(MsgType.RoomJoined);
                var run = new Stream { Start = Codec.ReadMatchStart(Codec.Body(await Expect(MsgType.MatchStart))) };
                await ReadRest(run);
                return run;
            }

            public async Task<bool> WaitClosed(TimeSpan timeout) => await Task.WhenAny(_closed.Task, Task.Delay(timeout)) == _closed.Task;

            public async ValueTask DisposeAsync()
            {
                try
                {
                    if (_ws.State == WebSocketState.Open)
                        await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
                }
                catch { }
                _cts.Cancel();
                try { await _reader; } catch { }
                _ws.Dispose();
            }
        }

        // ------------------------------------------------------------------ server process

        private sealed class ServerProcess : IDisposable
        {
            private Process _p;
            public string WsUrl { get; private set; }

            public static ServerProcess Start(out string why)
            {
                why = "";
                string dll = FindServer();
                if (dll == null) { why = "Coachbots.Server.dll not built"; return null; }
                int port = FreePort();
                var psi = new ProcessStartInfo("dotnet", $"\"{dll}\" --urls http://127.0.0.1:{port}")
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                };
                var sp = new ServerProcess { _p = Process.Start(psi), WsUrl = $"ws://127.0.0.1:{port}/ws" };
                sp._p.OutputDataReceived += (_, __) => { };
                sp._p.ErrorDataReceived += (_, __) => { };
                sp._p.BeginOutputReadLine();
                sp._p.BeginErrorReadLine();
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 30)
                {
                    if (sp._p.HasExited) { why = "server exited"; return null; }
                    try
                    {
                        string body = http.GetStringAsync($"http://127.0.0.1:{port}/").GetAwaiter().GetResult();
                        if (body.StartsWith("Coachbots server")) return sp;
                    }
                    catch (HttpRequestException) { }
                    catch (TaskCanceledException) { }
                    Thread.Sleep(200);
                }
                why = "no answer within 30 s";
                sp.Dispose();
                return null;
            }

            private static string FindServer()
            {
                string here = AppContext.BaseDirectory;
                string root = Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "Server", "bin"));
                if (!Directory.Exists(root)) return null;
                return Directory.GetFiles(root, "Coachbots.Server.dll", SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            }

            private static int FreePort()
            {
                var l = new TcpListener(IPAddress.Loopback, 0);
                l.Start();
                int port = ((IPEndPoint)l.LocalEndpoint).Port;
                l.Stop();
                return port;
            }

            public void Dispose()
            {
                try { if (_p != null && !_p.HasExited) _p.Kill(true); } catch { }
                _p?.Dispose();
            }
        }
    }
}
