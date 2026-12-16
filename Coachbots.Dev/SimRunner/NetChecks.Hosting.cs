using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;

namespace Coachbots.Dev
{
    /// <summary>
    /// Multiplayer phase 8: hosting. The daily AI budget, the operator's status page, running behind a tunnel, connection
    /// and room limits, unloading of bot assemblies, and the log file. Part runs on the shared test server; the budget and
    /// the limits need servers of their own with small numbers. No check ever calls Claude: the fake translator and fake
    /// coach report made-up token counts ($0.005 an order, $0.062 a rewrite at Sonnet prices).
    /// </summary>
    public static partial class NetChecks
    {
        private const string BudgetText = "the server's AI budget for today is used up, back tomorrow";
        private const decimal FakeOrderCost = 0.005m, FakeRewriteCost = 0.062m;

        private static async Task HostingChecks(Action<string, bool> check, ServerProcess server, AuthClient auth, FakeOAuth oauth)
        {
            Console.WriteLine("== multiplayer hosting: AI budget, status, tunnel, limits, bot unloading, logs (phase 8)");
            PriceChecks(check);
            await SharedServerHosting(check, server, auth);
            await BudgetChecks(check, oauth);
            await LimitChecks(check, oauth);
        }

        // ------------------------------------------------------------------ prices

        private static void PriceChecks(Action<string, bool> check)
        {
            decimal sonnet = AiPricing.Cost("claude-sonnet-5-5", 1_000_000, 100_000, 2_000_000, 400_000);
            decimal opus = AiPricing.Cost("claude-opus-5-5", 1_000_000, 100_000, 2_000_000, 400_000);
            decimal order = AiPricing.Cost("claude-sonnet-5-5", 1000, 300, 0, 0);
            decimal rewrite = AiPricing.Cost("claude-sonnet-5-5", 10000, 3000, 20000, 4000);
            decimal unknown = AiPricing.Cost("claude-something-new", 1_000_000, 100_000, 2_000_000, 400_000);
            check($"a call's cost comes from its tokens at each model's prices (1M in + 100k out + 2M cache read + 400k cache write: Sonnet ${sonnet}, Opus ${opus})",
                sonnet == 4.20m && opus == 8.40m);
            check($"the fake services' token counts are worth ${order} an order and ${rewrite} a rewrite; an unlisted model is priced as Sonnet (${unknown})",
                order == FakeOrderCost && rewrite == FakeRewriteCost && unknown == sonnet && !AiPricing.Knows("claude-something-new") && AiPricing.Knows("claude-opus-5-5"));
        }

        // ------------------------------------------------------------------ helpers

        private static async Task<(int code, string body)> Get(HttpClient http, string url, params (string name, string value)[] headers)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            foreach ((string name, string value) in headers) req.Headers.TryAddWithoutValidation(name, value);
            using HttpResponseMessage resp = await http.SendAsync(req);
            return ((int)resp.StatusCode, await resp.Content.ReadAsStringAsync());
        }

        /// <summary>The operator's status page, asked from this machine.</summary>
        private static async Task<JsonElement> AdminStatus(HttpClient http, ServerProcess server, bool gc = false)
        {
            (int code, string body) = await Get(http, server.HttpBase + "/admin/status" + (gc ? "?gc=1" : ""));
            if (code != 200) throw new InvalidOperationException("/admin/status answered " + code);
            return JsonDocument.Parse(body).RootElement.Clone();
        }

        private static decimal Dollars(JsonElement status) => status.GetProperty("spend").GetProperty("dollars").GetDecimal();

        private static (int calls, decimal dollars) Kind(JsonElement status, string kind) =>
            status.GetProperty("spend").GetProperty("byKind").TryGetProperty(kind, out JsonElement k)
                ? (k.GetProperty("calls").GetInt32(), k.GetProperty("dollars").GetDecimal()) : (0, 0m);

        private static int BotsAlive(JsonElement status) => status.GetProperty("botAssemblies").GetProperty("alive").GetInt32();
        private static long BotsLoaded(JsonElement status) => status.GetProperty("botAssemblies").GetProperty("loadedEver").GetInt64();

        private static string ReadLogs(string dataDir)
        {
            string dir = Path.Combine(dataDir, "logs");
            if (!Directory.Exists(dir)) return "";
            var all = new System.Text.StringBuilder();
            foreach (string f in Directory.GetFiles(dir, "server-*.log"))
            {
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                all.Append(reader.ReadToEnd());
            }
            return all.ToString();
        }

        /// <summary>Polls until a condition holds (things like a closed connection reach the server a moment later).</summary>
        private static async Task<bool> Eventually(Func<Task<bool>> condition, double seconds = 10)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                if (await condition()) return true;
                if (clock.Elapsed.TotalSeconds > seconds) return false;
                await Task.Delay(150);
            }
        }

        /// <summary>Creates a room, readies and starts it; returns once the match has started.</summary>
        private static async Task StartQuickMatch(TestClient c, float speed, int bestOf = 1)
        {
            c.Send(Codec.CreateRoom(new RoomConfig { Robots = 2, Arena = 2, Speed = speed, BestOf = bestOf }));
            await c.Room();
            c.Send(Codec.SetReady(true));
            await c.Room(s => s.Seats[0].Ready);
            c.Send(Codec.StartMatch());
            await c.Expect(MsgType.MatchStart);
        }

        private static async Task<OrderReplyInfo> SendOrder(TestClient c, string words)
        {
            c.Send(Codec.Order(words));
            return Codec.ReadOrderReply(Codec.Body(await c.Expect(MsgType.OrderReply)));
        }

        // ------------------------------------------------------------------ on the shared test server

        private static async Task SharedServerHosting(Action<string, bool> check, ServerProcess server, AuthClient auth)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            string url = server.WsUrl;

            // ---- the status page: this machine only
            (int localCode, string localBody) = await Get(http, server.HttpBase + "/admin/status");
            (int cfCode, _) = await Get(http, server.HttpBase + "/admin/status", ("CF-Connecting-IP", "203.0.113.9"));
            (int xffCode, _) = await Get(http, server.HttpBase + "/admin/status", ("X-Forwarded-For", "203.0.113.9"));
            (int missingCode, _) = await Get(http, server.HttpBase + "/admin/nothing-here");
            JsonElement st0 = localCode == 200 ? JsonDocument.Parse(localBody).RootElement.Clone() : default;
            bool fields = localCode == 200 && st0.TryGetProperty("spend", out JsonElement sp) && sp.TryGetProperty("cap", out _) && sp.TryGetProperty("byKind", out _)
                && st0.TryGetProperty("rooms", out _) && st0.TryGetProperty("connections", out _) && st0.TryGetProperty("signedInUsers", out _)
                && st0.TryGetProperty("botAssemblies", out _) && st0.TryGetProperty("uptimeSeconds", out JsonElement up) && up.GetInt64() >= 0;
            check($"GET /admin/status answers on this machine with spend, cap, calls by kind, rooms, connections, signed-in users, loaded bots and uptime ({localBody.Length} bytes of JSON)", fields);
            check($"/admin/status is a plain 404 for anything that came through the tunnel or a proxy (CF-Connecting-IP: {cfCode}, X-Forwarded-For: {xffCode}; a page that doesn't exist: {missingCode})",
                cfCode == 404 && xffCode == 404 && missingCode == 404);
            List<string> tokens;
            lock (IssuedTokens) tokens = IssuedTokens.ToList();
            check($"the status page carries no session tokens or sign-in secrets ({tokens.Count} tokens looked for)",
                localCode == 200 && tokens.Count > 10 && !tokens.Any(localBody.Contains) && !localBody.Contains("secret-google") && !localBody.Contains("secret-discord"));

            // ---- a connection that came through the tunnel: public Origin, the player's address in CF-Connecting-IP
            await using (var tunnel = await TestClient.Connect(url, await Dev(auth, "Tunnel8"),
                ("CF-Connecting-IP", "203.0.113.77"), ("Origin", "https://play.example.test"), ("X-Forwarded-Proto", "https"), ("X-Forwarded-For", "203.0.113.77")))
            {
                tunnel.Send(Codec.ListRooms());
                byte[] list = await tunnel.Expect(MsgType.RoomList);
                check($"a WebSocket that arrives through a proxy (public Origin, forwarding headers) is accepted and works (welcome as \"{tunnel.Welcome.Name}\")",
                    tunnel.Welcome.SignedIn && list != null);
            }
            bool realIp = await Eventually(() => Task.FromResult(ReadLogs(server.DataDir).Contains("from 203.0.113.77: signed in as Tunnel8")), 5);
            check("behind the tunnel, logs show the player's real address from CF-Connecting-IP, not the tunnel's", realIp);

            // ---- spend and bot unloading: one coached series, then one live order
            bool quiet = await Eventually(async () => BotsAlive(await AdminStatus(http, server, gc: true)) == 0, 30);
            JsonElement before = await AdminStatus(http, server, gc: true);
            int baseline = BotsAlive(before);

            string tail = "TAILMARK8";
            string note = "keep your distance " + new string('z', 120) + " " + tail;
            decimal afterRewriteDollars = -1m;
            (int calls, decimal dollars) rw0 = Kind(before, "rewrite"), rw1 = (0, 0m);
            CoachStatusInfo done;
            Replay rep2;
            int aliveInBreak, aliveInRound;
            string round2Bot;
            await using (var c1 = await TestClient.Connect(url, await Dev(auth, "Hana8")))
            {
                var hana = new Inbox(c1);
                c1.Send(Codec.CreateRoom(SeriesCfg(7)));
                await hana.Room(_ => true);
                c1.Send(Codec.PickBot("Skirmisher"));
                await hana.Room(s => s.Seats[0].Bot == "Skirmisher");
                c1.Send(Codec.SetReady(true));
                await hana.Room(s => s.Seats[0].Ready);
                int mark = hana.Mark;
                c1.Send(Codec.StartMatch());
                await hana.Run();
                await hana.Room(s => s.State == 2, 30, mark);
                c1.Send(Codec.CoachNote(note));
                done = await hana.Status(s => s.Phase == CoachPhase.Ready || s.Phase == CoachPhase.Failed, 30);
                JsonElement afterRewrite = await AdminStatus(http, server);
                afterRewriteDollars = Dollars(afterRewrite);
                rw1 = Kind(afterRewrite, "rewrite");

                // Round 2 fights with the coached (library) bot. With everyone ready the break ends at once.
                int mark2 = hana.Mark;
                c1.Send(Codec.SetReady(true));
                Stream r2 = await hana.Run(60, mark2);
                round2Bot = r2?.Start.Settings.Bots[0] ?? "";
                Func<string, IBot> resolve = await Resolver(r2?.Start.Settings.Bots ?? Array.Empty<string>(), hana);
                rep2 = r2 == null ? null : Replay.Verify(r2, wholeStream: true, resolve);
                // The room is still open, in its next break: the finished round's bot must already be gone from memory.
                await hana.Room(s => s.State == 2 && s.Series.Round == 3, 30, mark2);
                aliveInBreak = -1;
                await Eventually(async () => (aliveInBreak = BotsAlive(await AdminStatus(http, server, gc: true))) <= baseline, 10);
                // And while a round with it is running, it is loaded: slow the next round down by not being there to see it end.
                int mark3 = hana.Mark;
                c1.Send(Codec.SetReady(true));
                await hana.Next(MsgType.MatchStart, 30, mark3);
                aliveInRound = BotsAlive(await AdminStatus(http, server));
            }
            int aliveAfter = -1;
            long loadedAfter = 0;
            bool unloaded = await Eventually(async () =>
            {
                JsonElement s = await AdminStatus(http, server, gc: true);
                aliveAfter = BotsAlive(s); loadedAfter = BotsLoaded(s);
                return aliveAfter <= baseline;
            }, 40);
            check($"a rewrite adds its cost to today's spend, by kind (${FakeRewriteCost} more: ${Dollars(before)} → ${afterRewriteDollars}; rewrites {rw0.calls} → {rw1.calls})",
                done != null && done.Phase == CoachPhase.Ready && afterRewriteDollars - Dollars(before) == FakeRewriteCost && rw1.calls == rw0.calls + 1 && rw1.dollars - rw0.dollars == FakeRewriteCost);
            check($"a round fought by a library bot loaded for that match alone still equals a local rebuild from its code ({round2Bot}; {rep2?.Summary})",
                rep2 != null && rep2.Ok && rep2.EndMatches && OnlineCoaching.IsLibrary(round2Bot));
            check($"bot assemblies are unloaded when their match ends, with the room still open (in memory before {baseline}, in the break after the round {aliveInBreak}; {BotsLoaded(before)} loaded before these checks)",
                quiet && baseline == 0 && aliveInBreak == 0 && BotsLoaded(before) > 0);
            check($"after a series with library bots the count is back where it started (during a round {aliveInRound}, afterwards {aliveAfter}; {loadedAfter - BotsLoaded(before)} more loaded on the way)",
                unloaded && aliveAfter == baseline && loadedAfter - BotsLoaded(before) >= 2 && aliveInRound >= 1);

            JsonElement beforeOrder = await AdminStatus(http, server);
            OrderReplyInfo reply;
            await using (var c2 = await TestClient.Connect(url, await Dev(auth, "Hana8")))
            {
                await StartQuickMatch(c2, 4f);
                reply = await SendOrder(c2, "aggressive, flank left");
            }
            JsonElement afterOrder = await AdminStatus(http, server);
            (int calls, decimal dollars) o0 = Kind(beforeOrder, "order"), o1 = Kind(afterOrder, "order");
            check($"a live order adds its cost too (${FakeOrderCost} more; orders {o0.calls} → {o1.calls}; today ${Dollars(afterOrder)} of ${afterOrder.GetProperty("spend").GetProperty("cap").GetDecimal()})",
                reply.Ok && o1.calls == o0.calls + 1 && o1.dollars - o0.dollars == FakeOrderCost && Dollars(afterOrder) - Dollars(beforeOrder) == FakeOrderCost);

            // ---- the log file
            lock (IssuedTokens) tokens = IssuedTokens.ToList();
            string log = ReadLogs(server.DataDir);
            string[] wanted = { "signed in with google", "signed in with the dev sign-in", "created by", "started round", "finished in", "AI rewrite for Hana8", "AI order for Hana8", "closed" };
            string[] missing = wanted.Where(w => !log.Contains(w)).ToArray();
            check($"the server writes a daily log file under its data folder with sign-ins, rooms and each AI call's cost ({log.Length / 1024} KB{(missing.Length > 0 ? "; missing: " + string.Join(", ", missing) : "")})",
                Directory.GetFiles(Path.Combine(server.DataDir, "logs"), "server-????????.log").Length >= 1 && missing.Length == 0);
            check($"no session token, sign-in secret or sign-in code is in the log ({tokens.Count} tokens looked for)",
                log.Length > 0 && tokens.Count > 10 && !tokens.Any(log.Contains) && !log.Contains("secret-google") && !log.Contains("secret-discord")
                && !log.Contains("code-google") && !log.Contains("at-google"));
            check("players' words are cut to their first 80 characters in the log",
                log.Contains("\"keep your distance zzzz") && !log.Contains(tail));
        }

        // ------------------------------------------------------------------ the daily budget (its own server, $0.02 a day)

        private const string BudgetFlags = "--dev-auth --fake-orders --fake-coach --orders-per-hour 10 --rewrites-per-hour 4 --break-seconds 30 --max-connections-per-ip 50";

        private static async Task BudgetChecks(Action<string, bool> check, FakeOAuth oauth)
        {
            string data = Path.Combine(Path.GetTempPath(), "coachbots-test-budget-" + Guid.NewGuid().ToString("N"));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            try
            {
                // ---- day one: four orders reach the cap
                decimal atStart, afterFour;
                using (ServerProcess server = ServerProcess.Start(oauth, data, out string why, BudgetFlags + " --daily-cap 0.02 --spend-date 2026-03-01"))
                {
                    check($"a server with a $0.02 daily cap starts{(server == null ? ": " + why : "")}", server != null);
                    if (server == null) return;
                    using var auth = new AuthClient(server.HttpBase);
                    JsonElement s0 = await AdminStatus(http, server);
                    atStart = Dollars(s0);
                    string token = await Dev(auth, "Bud8");
                    await using var bud = await TestClient.Connect(server.WsUrl, token);
                    var inbox = new Inbox(bud);
                    await StartQuickMatch(bud, 10f, bestOf: 7);

                    // Failed translations set no cooldown and are paid for like any other call.
                    var lefts = new List<int>();
                    for (int i = 0; i < 4; i++) lefts.Add((await SendOrder(bud, "fail on purpose")).OrdersLeft);
                    JsonElement s4 = await AdminStatus(http, server);
                    afterFour = Dollars(s4);
                    OrderReplyInfo refused = await SendOrder(bud, "aggressive");
                    OrderReplyInfo refusedAgain = await SendOrder(bud, "cautious");
                    JsonElement s5 = await AdminStatus(http, server);
                    check($"fake calls add up in today's spend until the cap (${atStart} → ${afterFour} of ${s4.GetProperty("spend").GetProperty("cap").GetDecimal()} after 4 orders; warnings logged at {string.Join(", ", s4.GetProperty("spend").GetProperty("warned").EnumerateArray().Select(w => w.GetInt32() + "%"))})",
                        atStart == 0m && afterFour == 0.02m && Kind(s4, "order").calls == 4 && s4.GetProperty("spend").GetProperty("usedUp").GetBoolean()
                        && s4.GetProperty("spend").GetProperty("warned").EnumerateArray().Select(w => w.GetInt32()).SequenceEqual(new[] { 50, 80, 100 }));
                    check($"at the cap a live order is refused with the budget message and doesn't use up one of the player's orders (\"{refused.Error}\"; orders left {string.Join(" → ", lefts)} → {refused.OrdersLeft} → {refusedAgain.OrdersLeft})",
                        !refused.Ok && refused.Error == BudgetText && lefts.SequenceEqual(new[] { 9, 8, 7, 6 }) && refused.OrdersLeft == 6 && refusedAgain.OrdersLeft == 6
                        && refusedAgain.Error == BudgetText && Dollars(s5) == 0.02m && s5.GetProperty("spend").GetProperty("calls").GetInt32() == 4
                        && s5.GetProperty("spend").GetProperty("refused").GetInt32() == 2);

                    // The break after round 1: a coaching note is refused the same way.
                    RoomStateInfo brk = await inbox.Room(s => s.State == 2, 120);
                    CoachStatusInfo atBreak = await inbox.Status(_ => true, 5, 0);
                    bud.Send(Codec.CoachNote("be braver"));
                    string noteError = await inbox.Error();
                    // A second window of the same player joins the room and is told where their rewrites stand.
                    await using var second = await TestClient.Connect(server.WsUrl, token);
                    second.Send(Codec.Watch(brk?.Id ?? ""));
                    CoachStatusInfo afterRefusal = Codec.ReadCoachStatus(Codec.Body(await second.Expect(MsgType.CoachStatus, 10)));
                    JsonElement s6 = await AdminStatus(http, server);
                    check($"at the cap a coaching note is refused with the budget message and doesn't use up a rewrite (\"{noteError}\"; rewrites left {atBreak?.RewritesLeft} → {afterRefusal.RewritesLeft})",
                        brk != null && noteError == BudgetText && atBreak != null && atBreak.RewritesLeft == 4 && afterRefusal.RewritesLeft == 4 && afterRefusal.Phase == CoachPhase.None
                        && Kind(s6, "rewrite").calls == 0 && Dollars(s6) == 0.02m);

                    string log = ReadLogs(data);
                    check("the log has the cap warnings (50%, 80%, reached) and the refusals",
                        log.Contains("past 50%") && log.Contains("past 80%") && log.Contains("has reached the daily cap") && log.Contains("AI order refused for Bud8")
                        && log.Contains("AI rewrite refused for Bud8"));
                }

                // ---- the same day after a restart
                using (ServerProcess again = ServerProcess.Start(oauth, data, out string why2, BudgetFlags + " --daily-cap 0.02 --spend-date 2026-03-01"))
                {
                    JsonElement s = again == null ? default : await AdminStatus(http, again);
                    check($"today's spend survives a server restart (${(again == null ? -1 : Dollars(s))} and still used up{(again == null ? "; " + why2 : "")})",
                        again != null && Dollars(s) == 0.02m && Kind(s, "order").calls == 4 && s.GetProperty("spend").GetProperty("usedUp").GetBoolean()
                        && s.GetProperty("spend").GetProperty("date").GetString() == "2026-03-01");
                }

                // ---- the next day starts from zero; and a cap of 0 refuses everything
                using (ServerProcess next = ServerProcess.Start(oauth, data, out string why3, BudgetFlags + " --daily-cap 0 --spend-date 2026-03-02"))
                {
                    if (next == null) { check("the budget server restarts for the next day: " + why3, false); return; }
                    JsonElement s = await AdminStatus(http, next);
                    string saved = File.ReadAllText(Path.Combine(data, "spend.json"));
                    using var auth = new AuthClient(next.HttpBase);
                    await using var zed = await TestClient.Connect(next.WsUrl, await Dev(auth, "Zed8"));
                    await StartQuickMatch(zed, 10f);
                    OrderReplyInfo refused = await SendOrder(zed, "aggressive");
                    JsonElement after = await AdminStatus(http, next);
                    check($"the next day starts from zero and the day before stays in spend.json (today {s.GetProperty("spend").GetProperty("date").GetString()}: ${Dollars(s)})",
                        Dollars(s) == 0m && s.GetProperty("spend").GetProperty("calls").GetInt32() == 0 && saved.Contains("2026-03-01") && saved.Contains("0.02"));
                    check($"a daily cap of 0 refuses every order from the start (\"{refused.Error}\", ${Dollars(after)} spent)",
                        !refused.Ok && refused.Error == BudgetText && refused.OrdersLeft == 10 && Dollars(after) == 0m);
                }
            }
            catch (Exception e)
            {
                check($"budget checks ran without an exception ({e.GetType().Name}: {e.Message})", false);
            }
            finally
            {
                try { Directory.Delete(data, true); } catch { }
            }
        }

        // ------------------------------------------------------------------ limits and the public address (its own server)

        private const string PublicUrl = "https://play.example.test";
        private const string LimitFlags = "--dev-auth --fake-orders --fake-coach --max-connections 6 --max-connections-per-ip 3 --max-rooms 2 --rooms-per-user-hour 3";

        private static async Task LimitChecks(Action<string, bool> check, FakeOAuth oauth)
        {
            string data = Path.Combine(Path.GetTempPath(), "coachbots-test-limits-" + Guid.NewGuid().ToString("N"));
            using ServerProcess server = ServerProcess.Start(oauth, data, out string why, LimitFlags, PublicUrl);
            check($"a server with small limits and a public https address starts, listening on plain http on this machine{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            var open = new List<TestClient>();
            try
            {
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
                using var auth = new AuthClient(server.HttpBase);
                string url = server.WsUrl;

                // ---- sign-in behind the tunnel: every address handed to the browser or the provider is the public one
                string want = PublicUrl + "/auth/callback/google";
                using var startReq = new HttpRequestMessage(HttpMethod.Get, server.HttpBase + "/auth/start?provider=google&port=5000&challenge=" + AuthClient.Challenge("a-secret-only-this-game-knows-0123456789"));
                startReq.Headers.TryAddWithoutValidation("X-Forwarded-Host", "evil.example.test");
                startReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "http");
                startReq.Headers.TryAddWithoutValidation("CF-Connecting-IP", "203.0.113.50");
                using HttpResponseMessage startResp = await http.SendAsync(startReq);
                string location = startResp.Headers.Location?.ToString() ?? "";
                string sentRedirect = Uri.UnescapeDataString(location.Split("redirect_uri=").Skip(1).FirstOrDefault()?.Split('&')[0] ?? "");
                string state = location.Split("state=").Skip(1).FirstOrDefault()?.Split('&')[0] ?? "";
                check($"sign-in sends the browser to the provider with the public https callback, though the server listens on http ({sentRedirect})",
                    (int)startResp.StatusCode == 302 && sentRedirect == want && !location.Contains("evil") && !location.Contains("127.0.0.1:" + new Uri(server.HttpBase).Port));
                using HttpResponseMessage backResp = await http.GetAsync($"{server.HttpBase}/auth/callback/google?state={state}&code=code-google");
                string back = backResp.Headers.Location?.ToString() ?? "";
                check($"the callback exchanges the code naming the same public address, then returns to the game on the player's own machine ({FakeOAuth.LastTokenRedirect} → {back.Split('?')[0]})",
                    (int)backResp.StatusCode == 302 && FakeOAuth.LastTokenRedirect == want && back.StartsWith("http://127.0.0.1:5000/") && back.Contains("ticket="));

                // ---- connections: 3 per address, 6 in all
                (string, string) From(string ip) => ("CF-Connecting-IP", ip);
                async Task<string> Refusal(string ip)
                {
                    await using TestClient c = await TestClient.ConnectRaw(url, From(ip));
                    string e = await c.Error();
                    bool closed = await c.WaitClosed(TimeSpan.FromSeconds(5));
                    return e + (closed ? "" : " (left open)");
                }
                string tokenA = await Dev(auth, "Ada8"), tokenB = await Dev(auth, "Bea8");
                for (int i = 0; i < 3; i++) open.Add(await TestClient.Connect(url, i == 0 ? tokenA : null, From("198.51.100.1")));
                string perIp = await Refusal("198.51.100.1");
                open.Add(await TestClient.Connect(url, tokenB, From("198.51.100.2")));
                JsonElement st = await AdminStatus(http, server);
                check($"a fourth connection from one address is refused in plain words and closed, while another address still gets in (\"{perIp}\"; {st.GetProperty("connections").GetInt32()} connected from {st.GetProperty("addresses").GetInt32()} addresses)",
                    perIp.StartsWith("too many connections from your network") && st.GetProperty("connections").GetInt32() == 4 && st.GetProperty("addresses").GetInt32() == 2);
                check($"the status page counts who is connected ({st.GetProperty("connections").GetInt32()} connections, {st.GetProperty("signedInUsers").GetInt32()} signed in, {st.GetProperty("connectionsRefused").GetInt32()} refused; public address {st.GetProperty("publicUrl").GetString()})",
                    st.GetProperty("signedInUsers").GetInt32() == 2 && st.GetProperty("connectionsRefused").GetInt32() == 1 && st.GetProperty("publicUrl").GetString() == PublicUrl
                    && st.GetProperty("maxConnections").GetInt32() == 6 && st.GetProperty("maxConnectionsPerIp").GetInt32() == 3);

                await open[2].DisposeAsync();
                open.RemoveAt(2);
                bool perIpRecovered = await Eventually(async () => (await AdminStatus(http, server)).GetProperty("connections").GetInt32() == 3);
                open.Add(await TestClient.Connect(url, null, From("198.51.100.1")));
                check("once one of that address's connections closes, it can connect again", perIpRecovered && open[open.Count - 1].Welcome != null);

                open.Add(await TestClient.Connect(url, null, From("198.51.100.2")));
                open.Add(await TestClient.Connect(url, null, From("198.51.100.2")));
                string full = await Refusal("198.51.100.3");
                await open[open.Count - 1].DisposeAsync();
                open.RemoveAt(open.Count - 1);
                bool totalRecovered = await Eventually(async () => (await AdminStatus(http, server)).GetProperty("connections").GetInt32() == 5);
                TestClient third = await TestClient.Connect(url, await Dev(auth, "Cyd8"), From("198.51.100.3"));
                open.Add(third);
                check($"with the server full a new player is refused in plain words, and gets in once someone leaves (\"{full}\")",
                    full == "the server is full right now, try again in a few minutes" && totalRecovered && third.Welcome.SignedIn);

                // ---- rooms: 2 at once
                TestClient ada = open[0], bea = open[2];
                ada.Send(Codec.CreateRoom(Cfg(2)));
                await ada.Room();
                bea.Send(Codec.CreateRoom(Cfg(2)));
                await bea.Room();
                third.Send(Codec.CreateRoom(Cfg(2)));
                string noRoom = await third.Error();
                JsonElement stRooms = await AdminStatus(http, server);
                ada.Send(Codec.Leave());
                bool roomFreed = await Eventually(async () => (await AdminStatus(http, server)).GetProperty("rooms").GetInt32() == 1);
                third.Send(Codec.CreateRoom(Cfg(2)));
                RoomStateInfo made = await third.Room();
                check($"with every room taken a new one is refused in plain words, and allowed once a room closes (\"{noRoom}\"; {stRooms.GetProperty("rooms").GetInt32()} of {stRooms.GetProperty("maxRooms").GetInt32()} rooms)",
                    noRoom.StartsWith("the server has no space for another room right now") && stRooms.GetProperty("rooms").GetInt32() == 2 && roomFreed && made != null);

                // ---- rooms: 3 new ones per player per hour (Bea made one above; each new room replaces her last)
                third.Send(Codec.Leave());
                await Eventually(async () => (await AdminStatus(http, server)).GetProperty("rooms").GetInt32() == 1);
                bea.Send(Codec.CreateRoom(Cfg(2)));
                await bea.Room(s => s.Seats[0].Taken);
                bea.Send(Codec.CreateRoom(Cfg(2)));
                await bea.Room(s => s.Seats[0].Taken);
                bea.Send(Codec.CreateRoom(Cfg(2)));
                string tooMany = await bea.Error();
                ada.Send(Codec.CreateRoom(Cfg(2)));
                RoomStateInfo adaRoom = await ada.Room();
                check($"a player who has created 3 rooms this hour is asked to wait; other players aren't affected (\"{tooMany}\")",
                    tooMany.StartsWith("you've created a lot of rooms this hour, try again in ") && tooMany.EndsWith(" min") && adaRoom != null);

                string log = ReadLogs(data);
                check("refused connections and rooms are in the log, with the address they came from",
                    log.Contains("Connection from 198.51.100.1 refused") && log.Contains("Connection from 198.51.100.3 refused") && log.Contains("Room refused for Cyd8") && log.Contains("Room refused for Bea8"));
            }
            catch (Exception e)
            {
                check($"limit checks ran without an exception ({e.GetType().Name}: {e.Message})", false);
            }
            finally
            {
                foreach (TestClient c in open) await c.DisposeAsync();
                server.Dispose();
                try { Directory.Delete(data, true); } catch { }
            }
        }
    }
}
