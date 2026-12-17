using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// The real server, started on a free local port with test sign-in, a fake Google/Discord, and a throwaway accounts
    /// folder. Matches are played through it over WebSockets and compared frame for frame with local runs.
    /// </summary>
    public static partial class NetChecks
    {
        private const int Room3 = 3;

        /// <summary>
        /// The server checks in independent groups. Each group gets its own fresh server (own port, own data folder,
        /// own fake sign-in provider) and the groups run at the same time; each group's results are held and printed
        /// in order once every group is done. Set COACHBOTS_NET_SERIAL=1 to run the groups one after another.
        /// </summary>
        private static void ServerChecks(Action<string, bool> check)
        {
            Console.WriteLine("== multiplayer server, rooms and sign-in (phases 1 and 3)");
            var groups = new (string name, Func<Action<string, bool>, ServerProcess, FakeOAuth, AuthClient, Task> run)[]
            {
                // The hosting checks read what this server saw earlier (a Google sign-in, coached bots loaded and
                // unloaded), so rooms and sign-in, code coaching and hosting share one server, in this order.
                ("rooms, sign-in, code coaching and hosting", async (c, server, oauth, auth) =>
                {
                    string url = server.WsUrl;
                    await SignInChecks(c, server, auth);
                    await StreamMatchesLocal(c, url, auth);
                    await RandomPicks(c, url, auth);
                    await SeatChecks(c, url, auth);
                    await DropChecks(c, url, auth);
                    await ManyRooms(c, url, auth);
                    await RealTime(c, url, auth);
                    await BadInput(c, url, auth);
                    await GameClient(c, url, auth);
                    await CoachChecks(c, url, auth);
                    await HostingChecks(c, server, auth, oauth);
                }),
                ("live orders", (c, server, oauth, auth) => OrderChecks(c, server.WsUrl, auth)),
                ("rematch, SALVO and Punch! rooms", async (c, server, oauth, auth) =>
                {
                    await RematchChecks(c, server.WsUrl, auth);
                    await SalvoNetChecks(c, server, oauth, auth);
                    await PunchNetChecks(c, server, auth);
                }),
                // Player decisions run after the buttons on the same server: a fifth server at once crowds the real-time checks.
                ("buttons, abilities and player decisions", async (c, server, oauth, auth) =>
                {
                    await AbilityNetChecks(c, server.WsUrl, auth);
                    await TacticsNetChecks(c, server.WsUrl, auth);
                }),
            };

            var results = new List<(string name, bool ok)>[groups.Length];
            Task RunGroup(int i)
            {
                var list = results[i] = new List<(string, bool)>();
                Action<string, bool> c = (name, ok) => { lock (list) list.Add((name, ok)); };
                return Task.Run(async () =>
                {
                    using var oauth = new FakeOAuth();
                    string data = Path.Combine(Path.GetTempPath(), "coachbots-test-" + Guid.NewGuid().ToString("N"));
                    ServerProcess server = ServerProcess.Start(oauth, data, out string why);
                    c($"server for the {groups[i].name} checks starts and answers on localhost{(server == null ? ": " + why : "")}", server != null);
                    if (server == null) return;
                    try
                    {
                        using var auth = new AuthClient(server.HttpBase);
                        await groups[i].run(c, server, oauth, auth);
                    }
                    catch (Exception e)
                    {
                        c($"{groups[i].name} checks ran without an exception ({e.GetType().Name}: {e.Message})", false);
                    }
                    finally
                    {
                        server.Dispose();
                        try { Directory.Delete(data, true); } catch { }
                    }
                });
            }

            var clock = Stopwatch.StartNew();
            if (Environment.GetEnvironmentVariable("COACHBOTS_NET_SERIAL") == "1")
                for (int i = 0; i < groups.Length; i++) RunGroup(i).GetAwaiter().GetResult();
            else
                Task.WaitAll(Enumerable.Range(0, groups.Length).Select(RunGroup).ToArray());

            for (int i = 0; i < groups.Length; i++)
            {
                Console.WriteLine($"-- server group: {groups[i].name}");
                foreach (var (name, ok) in results[i]) check(name, ok);
            }
            Console.WriteLine($"    (server checks took {clock.Elapsed.TotalSeconds:0} s)");
        }

        /// <summary>Every session token handed out in this run, so the hosting checks can prove none reached a log file.</summary>
        private static readonly List<string> IssuedTokens = new List<string>();

        private static async Task<string> Dev(AuthClient auth, string name)
        {
            SignInResult r = await auth.DevSignIn(name);
            if (!r.Ok) throw new InvalidOperationException("dev sign-in failed: " + r.Error);
            lock (IssuedTokens) IssuedTokens.Add(r.Token);
            return r.Token;
        }

        // ------------------------------------------------------------------ sign-in

        private static async Task SignInChecks(Action<string, bool> check, ServerProcess server, AuthClient auth)
        {
            string[] providers = await auth.GetProviders();
            check($"the server offers the sign-in methods that are set up ({string.Join(", ", providers)})",
                providers.Contains("google") && providers.Contains("discord") && providers.Contains("dev"));

            // The whole browser round trip: game → server → provider → server → back to the game's loopback port.
            using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 }) { Timeout = TimeSpan.FromSeconds(15) };
            var results = new List<SignInResult>();
            foreach (string provider in new[] { "google", "discord" })
            {
                string start = auth.BeginBrowserSignIn(provider, out Task<SignInResult> done);
                string page = await browser.GetStringAsync(start);
                SignInResult r = await done;
                results.Add(r);
                if (!page.Contains("Signed in as")) r.Error = (r.Error ?? "") + " (no confirmation page)";
            }
            SignInResult g = results[0], d = results[1];
            lock (IssuedTokens) IssuedTokens.AddRange(results.Where(r => r.Ok).Select(r => r.Token));
            check($"Google sign-in completes in the browser and returns to the game (\"{g.Name}\", {g.UserId})", g.Ok && g.UserId == "google:123" && g.Name == "Grace" && g.Error == null);
            check($"Discord sign-in completes the same way (\"{d.Name}\", {d.UserId})", d.Ok && d.UserId == "discord:456" && d.Name == "Ada" && d.Error == null);

            await using (var c = await TestClient.Connect(server.WsUrl, g.Token))
                check($"a session token signs the game in over the WebSocket (welcome as \"{c.Welcome.Name}\")", c.Welcome.SignedIn && c.Welcome.UserId == "google:123");
            await using (var c = await TestClient.Connect(server.WsUrl, "not-a-real-token"))
                check("a made-up token is treated as not signed in (watching only)", !c.Welcome.SignedIn && c.Welcome.UserId == null);

            // A ticket only works with the secret of the game that started the sign-in, and only once.
            using var http = new HttpClient();
            string ticket = AuthClient.ParseLines(await (await http.PostAsync(server.HttpBase + "/auth/dev",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "Mallory", ["challenge"] = AuthClient.Challenge("the-real-secret-the-real-secret-1234567") }))).Content.ReadAsStringAsync())["ticket"];
            var wrong = AuthClient.ParseLines(await (await http.PostAsync(server.HttpBase + "/auth/redeem",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["ticket"] = ticket, ["verifier"] = "someone-elses-guess" }))).Content.ReadAsStringAsync());
            var again = AuthClient.ParseLines(await (await http.PostAsync(server.HttpBase + "/auth/redeem",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["ticket"] = ticket, ["verifier"] = "the-real-secret-the-real-secret-1234567" }))).Content.ReadAsStringAsync());
            check($"a sign-in ticket is useless without the game's secret, and can't be reused (\"{wrong.GetValueOrDefault("error")}\" · \"{again.GetValueOrDefault("error")}\")",
                !wrong.ContainsKey("token") && !again.ContainsKey("token"));

            var noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
            var bogus = await noRedirect.GetAsync(server.HttpBase + "/auth/start?provider=myspace&port=5000&challenge=" + AuthClient.Challenge("x"));
            var badPort = await noRedirect.GetAsync(server.HttpBase + "/auth/start?provider=google&port=80&challenge=" + AuthClient.Challenge("x"));
            check("sign-in refuses unknown providers and bad return ports", (int)bogus.StatusCode == 400 && (int)badPort.StatusCode == 400);

            // The player cancels at the provider: the game hears about it instead of waiting forever.
            string cancelStart = auth.BeginBrowserSignIn("google", out Task<SignInResult> cancelled);
            int port = int.Parse(cancelStart.Split("port=")[1].Split('&')[0]);
            await browser.GetStringAsync($"http://127.0.0.1:{port}{AuthClient.LoopbackPath}?error=access_denied");
            SignInResult cr = await cancelled;
            check($"cancelling at the provider ends the game's sign-in with a reason (\"{cr.Error}\")", !cr.Ok && cr.Error == "access_denied");

            string token = await Dev(auth, "Leaver");
            await auth.SignOut(token);
            await using (var c = await TestClient.Connect(server.WsUrl, token))
                check("signing out ends the session", !c.Welcome.SignedIn);
            check("accounts are saved in the server's data folder, not the repo", File.Exists(Path.Combine(server.DataDir, "accounts.json")));
        }

        // ------------------------------------------------------------------ streaming

        private static RoomConfig Cfg(int robots, int drones = 0, bool teams = false, int arena = -1, float speed = 100f, string name = "") =>
            new RoomConfig { Name = name, Robots = robots, Drones = drones, Teams = teams, Arena = arena, Speed = speed };

        private static async Task StreamMatchesLocal(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var host = await TestClient.Connect(url, await Dev(auth, "Host"));
            await using var late = await TestClient.Connect(url, null);

            host.Send(Codec.CreateRoom(Cfg(4, 3, arena: 2, name: "four-way")));
            RoomStateInfo room = await host.Room();
            late.Send(Codec.ListRooms());
            List<RoomInfo> rooms = Codec.ReadRoomList(Codec.Body(await late.Expect(MsgType.RoomList)));
            RoomInfo listed = rooms.FirstOrDefault(r => r.Id == room.Id);
            check($"a new room shows in the lobby list, waiting ({room.Id} \"{listed?.Name}\", host {listed?.HostName}, {listed?.Humans}/{listed?.Robots} people, {listed?.Drones} drones)",
                listed != null && listed.State == 0 && listed.Name == "four-way" && listed.Robots == 4 && listed.Humans == 1 && listed.HostName == "Host" && listed.Drones == 3);
            check("the room's creator is its host, in the first seat", room.HostUserId == "dev:host" && room.Seats[0].UserId == "dev:host" && room.Seats.Skip(1).All(s => !s.Taken));

            host.Send(Codec.SetReady(true));
            await host.Room(r => r.Seats[0].Ready);
            host.Send(Codec.StartMatch());
            var hostRun = new Stream { Start = Codec.ReadMatchStart(Codec.Body(await host.Expect(MsgType.MatchStart))) };

            // The second client starts watching once the match is under way.
            while (hostRun.Frames.Count < 60) hostRun.Frames.Add(Codec.ReadFrame(Codec.Body(await host.Expect(MsgType.Frame))));
            late.Send(Codec.Watch(room.Id.ToLowerInvariant()));
            Task<Stream> lateTask = late.ReadStream();
            await host.ReadRest(hostRun);
            Stream lateRun = await lateTask;

            Replay full = Replay.Verify(hostRun, wholeStream: true);
            check($"the streamed 4-robot match with drones equals the local run frame for frame ({full.Summary})", full.Ok);
            check($"frames arrive every {Room3} ticks with no gaps ({hostRun.Frames.Count} frames over {hostRun.End.Ticks} ticks)", full.Contiguous);
            check("every event arrives once, in order", full.EventsMatch);
            check($"the final state hash and result match ({hostRun.End.Reason})", full.EndMatches);
            check($"empty seats get random sample bots; the host's robot carries the host's name ({string.Join(", ", hostRun.Start.Names)})",
                hostRun.Start.Names[0] == "Host" && hostRun.Start.Owners[0] == "dev:host" && hostRun.Start.Owners.Skip(1).All(o => o == null)
                && hostRun.Start.Names.Skip(1).All(n => MatchSetup.MakeSample(n) != null));

            Replay mid = Replay.Verify(lateRun, wholeStream: false);
            check($"a watcher who joins mid-match without signing in gets the same match from where they joined (first frame at tick {lateRun.Frames.FirstOrDefault()?.Tick})",
                mid.Ok && mid.EndMatches && lateRun.Frames.Count > 0 && lateRun.Frames[0].Tick > 0);

            // Destructible cover: the late watcher's very first frame carries the whole cover state.
            bool coverOk = lateRun.Frames.Count > 0;
            int hurtAtJoin = 0, goneAtEnd = 0;
            if (coverOk)
            {
                var mirror = new MatchMirror(lateRun.Start);
                mirror.Push(lateRun.Frames[0]);
                Match truth = MatchSetup.Build(lateRun.Start.Settings, lateRun.Start.Names);
                while (truth.Tick < lateRun.Frames[0].Tick && !truth.IsOver) truth.Step();
                coverOk = mirror.Match.CoverChunks.Count > 0 && mirror.Match.CoverChunks.Select(c => c.Health).SequenceEqual(truth.CoverChunks.Select(c => c.Health))
                    && mirror.Match.Cover.SequenceEqual(truth.Cover);
                hurtAtJoin = truth.CoverChunks.Count(c => c.Health < c.MaxHealth);
                foreach (Frame f in lateRun.Frames.Skip(1)) mirror.Push(f);
                mirror.PushEnd(lateRun.End);
                while (mirror.Advance()) { }
                truth.RunToEnd();
                coverOk &= mirror.Match.CoverChunks.Select(c => c.Health).SequenceEqual(truth.CoverChunks.Select(c => c.Health)) && mirror.Match.Cover.SequenceEqual(truth.Cover);
                goneAtEnd = truth.CoverChunksDestroyed;
            }
            check($"the mid-match watcher's mirror has the server's cover, chunk for chunk, from its first frame to the end ({hurtAtJoin} chunks damaged when it joined, {goneAtEnd} destroyed by the end)", coverOk);

            RoomStateInfo after = await host.Room(r => r.State == 0);
            check($"after the match the room goes back to waiting with the result shown and everyone un-ready (\"{after.LastWinnerName}\" · {after.LastReason})",
                after.LastWinner != -2 && after.LastReason.Length > 0 && after.Seats.All(s => !s.Ready));

            int bytes = hostRun.FrameBytes / Math.Max(1, hostRun.Frames.Count);
            Console.WriteLine($"    average frame: {bytes} bytes (4 robots, 3 drones) → about {bytes * 20 / 1024.0:0.0} KB/s per watcher at 20 frames/s");
            check($"frames stay small (average {bytes} bytes)", bytes < 2500);
        }

        private static async Task RandomPicks(Action<string, bool> check, string url, AuthClient auth)
        {
            bool allOk = true;
            var seen = new List<string>();
            string token = await Dev(auth, "Picker");
            foreach (RoomConfig c in new[]
            {
                Cfg(2),
                Cfg(4, 2, teams: true),
                new RoomConfig { Robots = 3, Drones = 6, Arena = 0, RadarThroughCover = false, RadarMoving = 0.5f, Speed = 100f },
            })
            {
                Stream run = await PlayOne(url, token, c);
                Replay rep = Replay.Verify(run, wholeStream: true);
                allOk &= rep.Ok && rep.EndMatches && run.Start.Settings.Seed != 0 && run.Start.Settings.Arena >= 0;
                seen.Add($"{c.Robots}{(c.Teams ? " 2v2" : "")} seed {run.Start.Settings.Seed} arena {run.Start.Settings.Arena}");
            }
            check($"the server picks seeds, arenas and AI bots, and they replay exactly: 1v1, 2v2, 3-robot with radar settings ({string.Join("; ", seen)})", allOk);
        }

        // ------------------------------------------------------------------ seats, ready, host

        private static async Task SeatChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var a = await TestClient.Connect(url, await Dev(auth, "Ann"));
            await using var b = await TestClient.Connect(url, await Dev(auth, "Ben"));
            await using var w = await TestClient.Connect(url, null);

            a.Send(Codec.CreateRoom(Cfg(4, teams: true)));
            RoomStateInfo r = await a.Room();
            b.Send(Codec.Watch(r.Id)); await b.Room();
            w.Send(Codec.Watch(r.Id)); await w.Room();

            b.Send(Codec.TakeSeat(0));
            string taken = await b.Error();
            w.Send(Codec.TakeSeat(2));
            string anon = await w.Error();
            b.Send(Codec.TakeSeat(1));
            r = await a.Room(s => s.Seats[1].UserId == "dev:ben");
            check($"players pick a free seat; taken seats and watchers who aren't signed in are refused (\"{taken}\" · \"{anon}\")",
                taken.Contains("taken") && anon.Contains("sign in") && r.Seats[1].Name == "Ben" && r.Watchers == 1);

            b.Send(Codec.PickBot("Titan"));
            await a.Room(s => s.Seats[1].Bot == "Titan");
            b.Send(Codec.PickBot("Nope"));
            string badBot = await b.Error();
            a.Send(Codec.SetReady(true));
            await a.Room(s => s.Seats[0].Ready);
            a.Send(Codec.StartMatch());
            string notReady = await a.Error();
            b.Send(Codec.SetReady(true));
            await a.Room(s => s.Seats[1].Ready);
            b.Send(Codec.StartMatch());
            string notHost = await b.Error();
            check($"the host can only start once every seated player is ready, and only the host can (\"{notReady}\" · \"{notHost}\" · \"{badBot}\")",
                notReady.Contains("ready") && notHost.Contains("host") && badBot.Contains("unknown bot"));

            a.Send(Codec.StartMatch());
            MatchStartInfo ms = Codec.ReadMatchStart(Codec.Body(await b.Expect(MsgType.MatchStart)));
            check($"in 2v2 the seat picks the team: robots carry their players and bots ({string.Join(", ", ms.Names)}; teams {string.Join("", ms.Teams)})",
                ms.Owners[0] == "dev:ann" && ms.Owners[1] == "dev:ben" && ms.Owners[2] == null && ms.Owners[3] == null && ms.Settings.Bots[1] == "Titan"
                && ms.Teams[0] == 0 && ms.Teams[1] == 1 && ms.Teams[2] == 0 && ms.Teams[3] == 1);
            b.Send(Codec.LeaveSeat());
            string midSeat = await b.Error();
            check($"seats can't change during a match (\"{midSeat}\")", midSeat.Contains("wait"));
            await a.Room(s => s.State == 0);

            // Host shrinks the room: people in removed seats become watchers; everyone re-confirms.
            b.Send(Codec.TakeSeat(3));
            await a.Room(s => s.Seats[3].UserId == "dev:ben");
            b.Send(Codec.SetReady(true));
            await a.Room(s => s.Seats[3].Ready);
            b.Send(Codec.UpdateConfig(Cfg(3)));
            string notHostCfg = await b.Error();
            a.Send(Codec.UpdateConfig(Cfg(2)));
            r = await a.Room(s => s.Config.Robots == 2);
            check($"only the host changes the rules; shrinking the room moves people from removed seats to watching (\"{notHostCfg}\")",
                notHostCfg.Contains("host") && r.Seats.Length == 2 && r.Seats.All(s => s.UserId != "dev:ben") && r.Watchers == 2 && r.Seats.All(s => !s.Ready));

            // Host leaves: the host role passes to someone seated (or a signed-in watcher).
            b.Send(Codec.TakeSeat(1));
            await a.Room(s => s.Seats[1].UserId == "dev:ben");
            a.Send(Codec.Leave());
            r = await b.Room(s => s.HostUserId != "dev:ann");
            check($"when the host leaves, a seated player becomes host and the host's seat opens (new host {r.HostUserId})",
                r.HostUserId == "dev:ben" && r.Seats[0].UserId == null);
        }

        private static async Task DropChecks(Action<string, bool> check, string url, AuthClient auth)
        {
            string benToken = await Dev(auth, "Cat");
            await using var host = await TestClient.Connect(url, await Dev(auth, "Dan"));
            host.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 1, Speed = 4f }));
            RoomStateInfo r = await host.Room();
            var cat = await TestClient.Connect(url, benToken);
            cat.Send(Codec.Watch(r.Id)); await cat.Room();
            cat.Send(Codec.TakeSeat(1)); await host.Room(s => s.Seats[1].Taken);
            cat.Send(Codec.SetReady(true)); host.Send(Codec.SetReady(true));
            await host.Room(s => s.Seats.All(x => x.Ready));
            host.Send(Codec.StartMatch());
            await host.Expect(MsgType.MatchStart);
            await cat.Expect(MsgType.Frame);
            await cat.DisposeAsync(); // drops mid-match

            RoomStateInfo dropped = await host.Room(s => s.Seats[1].Taken && !s.Seats[1].Connected);
            await using var back = await TestClient.Connect(url, benToken);
            back.Send(Codec.Watch(r.Id));
            RoomStateInfo rejoined = await back.Room();
            MatchStartInfo ms = Codec.ReadMatchStart(Codec.Body(await back.Expect(MsgType.MatchStart)));
            await back.Expect(MsgType.Frame);
            check("a player who drops mid-match keeps their seat while their robot fights on, and gets the match back on rejoining",
                dropped.State == 1 && rejoined.Seats[1].UserId == "dev:cat" && rejoined.Seats[1].Connected && ms.Owners[1] == "dev:cat");

            // While waiting, dropping out frees the seat.
            RoomStateInfo done = await host.Room(s => s.State == 0, 120);
            await back.DisposeAsync();
            RoomStateInfo freed = await host.Room(s => !s.Seats[1].Taken);
            check("while waiting, a player who disconnects frees their seat", done.Seats[1].UserId == "dev:cat" && !freed.Seats[1].Taken);
        }

        private static async Task ManyRooms(Action<string, bool> check, string url, AuthClient auth)
        {
            var clock = Stopwatch.StartNew();
            var tasks = Enumerable.Range(0, 8).Select(async i => await PlayOne(url, await Dev(auth, "Many" + i), Cfg(2 + i % 3, i % 4, arena: i % 5))).ToArray();
            Stream[] runs = await Task.WhenAll(tasks);
            int ok = runs.Count(r => { var rep = Replay.Verify(r, true); return rep.Ok && rep.EndMatches; });
            float simSeconds = runs.Sum(r => r.End.Ticks) / 60f;
            check($"8 rooms at once all stream correctly ({ok}/8; {simSeconds:0} match-seconds in {clock.Elapsed.TotalSeconds:0.0} s)", ok == 8);
        }

        private static async Task RealTime(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var c = await TestClient.Connect(url, await Dev(auth, "Clock"));
            c.Send(Codec.CreateRoom(Cfg(2, arena: 1, speed: 1f)));
            await c.Room();
            c.Send(Codec.SetReady(true));
            await c.Room(r => r.Seats[0].Ready);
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

        private static async Task BadInput(Action<string, bool> check, string url, AuthClient auth)
        {
            await using var anon = await TestClient.Connect(url, null);
            anon.Send(Codec.CreateRoom(Cfg(2)));
            string e0 = await anon.Error();
            await using var c = await TestClient.Connect(url, await Dev(auth, "Tester"));
            c.Send(Codec.CreateRoom(Cfg(3, teams: true)));
            string e2 = await c.Error();
            c.Send(Codec.CreateRoom(Cfg(2, drones: 40)));
            string e3 = await c.Error();
            c.Send(Codec.CreateRoom(Cfg(2, speed: 1000f)));
            string e4 = await c.Error();
            c.Send(Codec.CreateRoom(Cfg(5)));
            string e5 = await c.Error();
            check($"rooms need a signed-in host and sensible rules (\"{e0}\" · \"{e2}\" · \"{e3}\" · \"{e4}\" · \"{e5}\")",
                e0.Contains("sign in") && e2.Contains("2v2") && e3.Contains("drones") && e4.Contains("speed") && e5.Contains("2 to 4"));

            c.Send(Codec.StartMatch());
            string e6 = await c.Error();
            c.Send(Codec.CreateRoom(Cfg(2)));
            await c.Room();
            c.Send(Codec.SetReady(true));
            await c.Room(r => r.Seats[0].Ready);
            c.Send(Codec.StartMatch());
            await c.Expect(MsgType.MatchStart);
            c.Send(Codec.StartMatch());
            string e7 = await c.Error();
            check($"starting outside a room or twice is refused (\"{e6}\" · \"{e7}\")", e6.Contains("not in a room") && e7.Contains("already"));

            // A room that never started closes when its last person leaves.
            await using var lister = await TestClient.Connect(url, await Dev(auth, "Lister"));
            lister.Send(Codec.CreateRoom(Cfg(2)));
            RoomStateInfo idle = await lister.Room();
            lister.Send(Codec.Leave());
            lister.Send(Codec.ListRooms());
            bool gone = Codec.ReadRoomList(Codec.Body(await lister.Expect(MsgType.RoomList))).All(r => r.Id != idle.Id);
            check("an empty room that isn't playing is closed", gone);

            // Garbage: no hello, unknown kind, a truncated message, an oversized message.
            await using var g0 = await TestClient.ConnectRaw(url);
            g0.Send(Codec.ListRooms());
            string e8 = Codec.ReadString(Codec.Body(await g0.Expect(MsgType.Error, allowError: true)));
            bool closed0 = await g0.WaitClosed(TimeSpan.FromSeconds(3));
            await using var g1 = await TestClient.Connect(url, null);
            g1.Send(new byte[] { 200, 1, 2, 3 });
            string e9 = await g1.Error();
            await using var g2 = await TestClient.Connect(url, null);
            g2.Send(new byte[] { (byte)MsgType.CreateRoom, 1 });
            string e10 = await g2.Error();
            bool closed2 = await g2.WaitClosed(TimeSpan.FromSeconds(3));
            await using var g3 = await TestClient.Connect(url, null);
            g3.Send(new byte[Codec.MaxClientMessage * 2]);
            string e11 = await g3.Error();
            bool closed3 = await g3.WaitClosed(TimeSpan.FromSeconds(3));
            await using var after = await TestClient.Connect(url, null);
            after.Send(Codec.ListRooms());
            bool alive = (await after.Expect(MsgType.RoomList)) != null;
            check($"junk is refused and broken messages close only that connection (\"{e8}\" · \"{e9}\" · \"{e10}\" · \"{e11}\"); the server keeps serving",
                e8.Contains("hello") && closed0 && e9.Contains("unknown") && e10.Contains("malformed") && closed2 && e11.Contains("too large") && closed3 && alive);
        }

        /// <summary>The game's own client class (NetClient) drives a mirror through a whole server match.</summary>
        private static async Task GameClient(Action<string, bool> check, string url, AuthClient auth)
        {
            using var client = new NetClient(url, await Dev(auth, "Unity"));
            MatchMirror mirror = null;
            MatchEndInfo end = null;
            var clock = Stopwatch.StartNew();
            bool created = false, readied = false, started = false;
            while (clock.Elapsed.TotalSeconds < 60 && (mirror == null || !mirror.Match.IsOver))
            {
                if (client.Connected && !created) { client.Send(Codec.CreateRoom(Cfg(3, 2, arena: 3))); created = true; }
                while (client.TryReceive(out byte[] msg))
                {
                    switch (Codec.TypeOf(msg))
                    {
                        case MsgType.RoomState:
                        {
                            RoomStateInfo r = Codec.ReadRoomState(Codec.Body(msg));
                            if (!readied) { client.Send(Codec.SetReady(true)); readied = true; }
                            else if (r.Seats[0].Ready && !started) { client.Send(Codec.StartMatch()); started = true; }
                            break;
                        }
                        case MsgType.MatchStart: mirror = new MatchMirror(Codec.ReadMatchStart(Codec.Body(msg))); break;
                        case MsgType.Frame: mirror?.Push(Codec.ReadFrame(Codec.Body(msg))); break;
                        case MsgType.MatchEnd: end = Codec.ReadMatchEnd(Codec.Body(msg)); mirror?.PushEnd(end); break;
                    }
                }
                while (mirror != null && mirror.Advance()) { }
                if (client.Closed) break;
                await Task.Delay(5);
            }
            Match local = mirror == null ? null : MatchSetup.Build(mirror.Start.Settings, mirror.Start.Names);
            local?.RunToEnd();
            bool ok = mirror != null && local != null && mirror.Match.IsOver && end != null && mirror.Match.Result.Winner == local.Result.Winner
                && mirror.Match.Tick == local.Tick && mirror.Match.Events.Count(e => !Frame.TeamPrivate(e)) == local.Events.Count(e => !Frame.TeamPrivate(e));
            check($"the game's network client plays a server match into a mirror that ends like the local run ({mirror?.Match.Result?.Reason ?? client.Failure ?? "no result"})", ok);

            using var bad = new NetClient("ws://127.0.0.1:1/ws", null);
            var t = Stopwatch.StartNew();
            while (!bad.Closed && t.Elapsed.TotalSeconds < 8) await Task.Delay(20);
            check($"an unreachable server fails cleanly with a reason (\"{bad.Failure}\")", bad.Closed && !string.IsNullOrEmpty(bad.Failure));
        }

        private static async Task<Stream> PlayOne(string url, string token, RoomConfig c)
        {
            await using var cl = await TestClient.Connect(url, token);
            cl.Send(Codec.CreateRoom(c));
            await cl.Room();
            cl.Send(Codec.SetReady(true));
            await cl.Room(r => r.Seats[0].Ready);
            cl.Send(Codec.StartMatch());
            var run = new Stream { Start = Codec.ReadMatchStart(Codec.Body(await cl.Expect(MsgType.MatchStart))) };
            await cl.ReadRest(run);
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
            public static Replay Verify(Stream run, bool wholeStream, Func<string, Api.IBot> resolve = null)
            {
                var rep = new Replay();
                Match local = MatchSetup.Build(run.Start.Settings, run.Start.Names, resolve);
                var streamedEvents = new List<string>();
                int compared = 0, prevTick = -1;
                foreach (Frame f in run.Frames)
                {
                    while (local.Tick < f.Tick && !local.IsOver) local.Step();
                    if (local.Tick != f.Tick) { rep.Ok = false; break; }
                    if (prevTick >= 0 && f.Tick - prevTick != Room3 && !(local.IsOver && f.Tick - prevTick <= Room3)) rep.Contiguous = false;
                    prevTick = f.Tick;
                    if (!SameState(f, Frame.Capture(local, local.Events.Count))) { rep.Ok = false; rep.Summary = $"differs at tick {f.Tick}"; break; }
                    // Team-private events (mine drops, energy switches) reach only their own team: compared in the tactics checks.
                    streamedEvents.AddRange(f.Events.Where(e => !Frame.TeamPrivate(e)).Select(e => e.ToString()));
                    compared++;
                }
                while (!local.IsOver) local.Step();
                if (wholeStream)
                {
                    // Order events travel with their words blanked (Room.Redact), CPU coaches' presses included.
                    var localEvents = local.Events.Where(e => !Frame.TeamPrivate(e)).Select(e => e.Type == SimEventType.OrdersGiven ? new SimEvent { Tick = e.Tick, Type = e.Type, Robot = e.Robot, Text = "", Text2 = "" }.ToString() : e.ToString()).ToList();
                    rep.EventsMatch = streamedEvents.SequenceEqual(localEvents);
                    if (!rep.EventsMatch) rep.Ok = false;
                    if (run.Frames.Count == 0 || run.Frames[0].Tick != 0) rep.Contiguous = false;
                }
                rep.EndMatches = run.End != null && run.End.StateHash == local.StateHash() && run.End.Winner == local.Result.Winner
                    && run.End.Reason == (local.Result.Reason ?? "") && run.End.Ticks == local.Result.Ticks;
                if (rep.Summary == "") rep.Summary = $"{compared} frames, {streamedEvents.Count} events compared";
                return rep;
            }

            private static bool SameState(Frame a, Frame b) =>
                Codec.FrameMessage(Strip(a)).AsSpan().SequenceEqual(Codec.FrameMessage(Strip(b)));

            private static Frame Strip(Frame f) => new Frame
            {
                Tick = f.Tick, Robots = f.Robots, Projectiles = f.Projectiles, Pickups = f.Pickups, Drones = f.Drones, Cover = f.Cover, CoverFull = f.CoverFull,
            };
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
            private bool _disposed;
            public Codec.WelcomeInfo Welcome;

            /// <summary>Connects without saying hello (for the "hello first" check).</summary>
            public static async Task<TestClient> ConnectRaw(string url, params (string name, string value)[] headers)
            {
                var c = new TestClient();
                foreach ((string name, string value) in headers) c._ws.Options.SetRequestHeader(name, value);
                await c._ws.ConnectAsync(new Uri(url), CancellationToken.None);
                c._reader = c.ReadLoop();
                return c;
            }

            public static async Task<TestClient> Connect(string url, string token, params (string name, string value)[] headers)
            {
                TestClient c = await ConnectRaw(url, headers);
                c.Send(Codec.Hello(token));
                c.Welcome = Codec.ReadWelcome(Codec.Body(await c.Expect(MsgType.Welcome)));
                return c;
            }

            public void Send(byte[] msg)
            {
                _sendLock.Wait();
                try { _ws.SendAsync(msg, WebSocketMessageType.Binary, true, CancellationToken.None).GetAwaiter().GetResult(); }
                catch (WebSocketException) { }
                catch (ObjectDisposedException) { }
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

            /// <summary>The next message of the given kind; other kinds in between are skipped. A server error throws, unless expected.</summary>
            public async Task<byte[]> Expect(MsgType type, double timeoutSeconds = 30, bool allowError = false)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                while (true)
                {
                    byte[] msg = await _in.Reader.ReadAsync(cts.Token);
                    MsgType t = Codec.TypeOf(msg);
                    if (t == type) return msg;
                    if (t == MsgType.Error && !allowError) throw new InvalidOperationException("server error: " + Codec.ReadString(Codec.Body(msg)));
                }
            }

            /// <summary>The next message of any kind (errors included), or null after the timeout.</summary>
            public async Task<byte[]> Next(double timeoutSeconds)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                try { return await _in.Reader.ReadAsync(cts.Token); }
                catch (OperationCanceledException) { return null; }
                catch (ChannelClosedException) { return null; }
            }

            /// <summary>The next error message's text.</summary>
            public async Task<string> Error() => Codec.ReadString(Codec.Body(await Expect(MsgType.Error, allowError: true))) ?? "";

            /// <summary>The next room state that satisfies a condition (any, by default).</summary>
            public async Task<RoomStateInfo> Room(Func<RoomStateInfo, bool> until = null, double timeoutSeconds = 30)
            {
                var clock = Stopwatch.StartNew();
                while (true)
                {
                    double left = timeoutSeconds - clock.Elapsed.TotalSeconds;
                    if (left <= 0) throw new TimeoutException("room state never matched");
                    RoomStateInfo r = Codec.ReadRoomState(Codec.Body(await Expect(MsgType.RoomState, left)));
                    if (until == null || until(r)) return r;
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

            public async Task<Stream> ReadStream()
            {
                var run = new Stream { Start = Codec.ReadMatchStart(Codec.Body(await Expect(MsgType.MatchStart))) };
                await ReadRest(run);
                return run;
            }

            /// <summary>Everything that arrives in the next few seconds (errors included).</summary>
            public async Task<List<byte[]>> Collect(double seconds)
            {
                var list = new List<byte[]>();
                var until = DateTime.UtcNow.AddSeconds(seconds);
                while (true)
                {
                    TimeSpan left = until - DateTime.UtcNow;
                    if (left <= TimeSpan.Zero) break;
                    using var cts = new CancellationTokenSource(left);
                    try { list.Add(await _in.Reader.ReadAsync(cts.Token)); }
                    catch (OperationCanceledException) { break; }
                    catch (ChannelClosedException) { break; }
                }
                return list;
            }

            public async Task<bool> WaitClosed(TimeSpan timeout) => await Task.WhenAny(_closed.Task, Task.Delay(timeout)) == _closed.Task;

            public async ValueTask DisposeAsync()
            {
                if (_disposed) return;
                _disposed = true;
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

        // ------------------------------------------------------------------ a fake Google and Discord

        /// <summary>
        /// Stands in for Google and Discord: an authorize page that approves at once, a token endpoint and a user endpoint,
        /// so the server's whole sign-in exchange runs without real accounts. Plain HTTP over a loopback TcpListener.
        /// </summary>
        private sealed class FakeOAuth : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            public int Port { get; }
            /// <summary>The redirect_uri the server last sent to a token endpoint (what it believes its public address is).</summary>
            public static string LastTokenRedirect => _lastTokenRedirect;
            private static volatile string _lastTokenRedirect = "";
            public string Base => $"http://127.0.0.1:{Port}";

            public FakeOAuth()
            {
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _ = Task.Run(Loop);
            }

            private async Task Loop()
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient client;
                    try { client = await _listener.AcceptTcpClientAsync(_cts.Token); } catch { return; }
                    _ = Task.Run(() => Serve(client));
                }
            }

            private static async Task Serve(TcpClient client)
            {
                using (client)
                {
                    NetworkStream s = client.GetStream();
                    var reader = new StreamReader(s, Encoding.ASCII, false, 1024, true);
                    string requestLine = await reader.ReadLineAsync() ?? "";
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    string line;
                    while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                    {
                        int c = line.IndexOf(':');
                        if (c > 0) headers[line.Substring(0, c).Trim()] = line.Substring(c + 1).Trim();
                    }
                    string body = "";
                    if (headers.TryGetValue("Content-Length", out string len) && int.TryParse(len, out int n) && n > 0)
                    {
                        var buf = new char[n];
                        int read = 0;
                        while (read < n) { int k = await reader.ReadAsync(buf, read, n - read); if (k <= 0) break; read += k; }
                        body = new string(buf, 0, read);
                    }
                    string[] parts = requestLine.Split(' ');
                    string target = parts.Length > 1 ? parts[1] : "/";
                    string path = target.Split('?')[0];
                    Dictionary<string, string> q = Form(target.Contains('?') ? target.Split('?', 2)[1] : "");
                    Dictionary<string, string> f = Form(body);
                    headers.TryGetValue("Authorization", out string authz);

                    string status = "200 OK", type = "application/json", content = "", location = null;
                    switch (path)
                    {
                        case "/google/authorize":
                        case "/discord/authorize":
                        {
                            string who = path.Split('/')[1];
                            bool good = q.GetValueOrDefault("client_id") == "test-" + who && q.GetValueOrDefault("response_type") == "code";
                            location = $"{q.GetValueOrDefault("redirect_uri")}?{(good ? "code=code-" + who : "error=bad_client")}&state={q.GetValueOrDefault("state")}";
                            status = "302 Found";
                            break;
                        }
                        case "/google/token":
                        case "/discord/token":
                        {
                            string who = path.Split('/')[1];
                            _lastTokenRedirect = f.GetValueOrDefault("redirect_uri", "");
                            bool good = f.GetValueOrDefault("client_secret") == "secret-" + who && f.GetValueOrDefault("code") == "code-" + who
                                && f.GetValueOrDefault("grant_type") == "authorization_code" && f.GetValueOrDefault("redirect_uri", "").EndsWith("/auth/callback/" + who);
                            if (good) content = "{\"access_token\":\"at-" + who + "\",\"token_type\":\"Bearer\"}";
                            else { status = "400 Bad Request"; content = "{\"error\":\"invalid_grant\"}"; }
                            break;
                        }
                        case "/google/user":
                            if (authz == "Bearer at-google") content = "{\"sub\":\"123\",\"given_name\":\"Grace\",\"name\":\"Grace Hopper\"}";
                            else { status = "401 Unauthorized"; content = "{}"; }
                            break;
                        case "/discord/user":
                            if (authz == "Bearer at-discord") content = "{\"id\":\"456\",\"username\":\"ada\",\"global_name\":\"Ada\"}";
                            else { status = "401 Unauthorized"; content = "{}"; }
                            break;
                        default:
                            status = "404 Not Found";
                            break;
                    }
                    byte[] bytes = Encoding.UTF8.GetBytes(content);
                    string head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n" +
                                  (location != null ? $"Location: {location}\r\n" : "") + "\r\n";
                    byte[] h = Encoding.ASCII.GetBytes(head);
                    await s.WriteAsync(h);
                    await s.WriteAsync(bytes);
                }
            }

            private static Dictionary<string, string> Form(string s)
            {
                var d = new Dictionary<string, string>();
                foreach (string p in s.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = p.IndexOf('=');
                    if (eq > 0) d[Uri.UnescapeDataString(p.Substring(0, eq))] = Uri.UnescapeDataString(p.Substring(eq + 1).Replace('+', ' '));
                }
                return d;
            }

            public void Dispose()
            {
                _cts.Cancel();
                try { _listener.Stop(); } catch { }
            }
        }

        // ------------------------------------------------------------------ server process

        private sealed class ServerProcess : IDisposable
        {
            private Process _p;
            public string WsUrl { get; private set; }
            public string HttpBase { get; private set; }
            public string DataDir { get; private set; }

            /// <summary>
            /// The shared test server's flags. The hosting limits are raised because these checks open many connections and
            /// rooms from one machine, and make many (fake) AI calls; the limits themselves are checked on servers of their own.
            /// </summary>
            public static string SharedFlags =>
                $"--dev-auth --fake-orders --orders-per-hour {TestOrdersPerHour} {CoachFlags} --daily-cap 1000 --max-connections-per-ip 150 --rooms-per-user-hour 500 {SalvoFlags} {PunchFlags}";

            public static ServerProcess Start(FakeOAuth oauth, string dataDir, out string why, string flags = null, string publicUrl = null)
            {
                why = "";
                string dll = FindServer();
                if (dll == null) { why = "Coachbots.Server.dll not built"; return null; }
                int port = FreePort();
                string http = $"http://127.0.0.1:{port}";
                string Provider(string who) =>
                    $"--Auth:{who}:ClientId=test-{who} --Auth:{who}:ClientSecret=secret-{who} " +
                    $"--Auth:{who}:AuthorizeUrl={oauth.Base}/{who}/authorize --Auth:{who}:TokenUrl={oauth.Base}/{who}/token --Auth:{who}:UserUrl={oauth.Base}/{who}/user";
                var psi = new ProcessStartInfo("dotnet",
                    $"\"{dll}\" --urls {http} --public-url {publicUrl ?? http} --data \"{dataDir}\" {flags ?? SharedFlags} {Provider("google")} {Provider("discord")}")
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                };
                // Real provider credentials from the environment must not leak into the test server.
                foreach (string v in new[] { "GOOGLE_CLIENT_ID", "GOOGLE_CLIENT_SECRET", "DISCORD_CLIENT_ID", "DISCORD_CLIENT_SECRET" }) psi.Environment.Remove(v);
                // Nor the API key: test servers only ever run the fake order translator and the fake coach.
                psi.Environment.Remove("ANTHROPIC_API_KEY");
                psi.Environment.Remove("ANTHROPIC_AUTH_TOKEN");
                var sp = new ServerProcess { _p = Process.Start(psi), WsUrl = $"ws://127.0.0.1:{port}/ws", HttpBase = http, DataDir = dataDir };
                sp._p.OutputDataReceived += (_, __) => { };
                sp._p.ErrorDataReceived += (_, __) => { };
                sp._p.BeginOutputReadLine();
                sp._p.BeginErrorReadLine();
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed.TotalSeconds < 30)
                {
                    if (sp._p.HasExited) { why = "server exited"; return null; }
                    try
                    {
                        string body = client.GetStringAsync(http + "/").GetAwaiter().GetResult();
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

            /// <summary>
            /// The server build to start: COACHBOTS_SERVER_DLL if set, otherwise the one built in the same configuration
            /// as this runner (a Debug run starts the Debug server, and never touches a Release server that may be live),
            /// otherwise the newest build there is.
            /// </summary>
            private static string FindServer()
            {
                string env = Environment.GetEnvironmentVariable("COACHBOTS_SERVER_DLL");
                if (!string.IsNullOrWhiteSpace(env)) return File.Exists(env) ? env : null;
                string here = AppContext.BaseDirectory;
                string root = Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "Server", "bin"));
                if (!Directory.Exists(root)) return null;
                // This runner lives in SimRunner/bin/<configuration>/<framework>/.
                string config = new DirectoryInfo(here.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)).Parent?.Name;
                string mine = config == null ? null : Path.Combine(root, config);
                if (mine != null && Directory.Exists(mine))
                {
                    string same = Directory.GetFiles(mine, "Coachbots.Server.dll", SearchOption.AllDirectories)
                        .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                    if (same != null) return same;
                }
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
                _p = null;
            }
        }
    }
}
