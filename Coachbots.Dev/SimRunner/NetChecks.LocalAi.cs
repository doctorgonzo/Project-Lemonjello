using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    public static partial class NetChecks
    {
        /// <summary>
        /// The AI for local play: a build with no coach helper asks the server (POST /ai) with the player's sign-in.
        /// Test servers run the fake translators and the fake coach, so nothing here calls Claude.
        /// </summary>
        public static void RunLocalAi(Action<string, bool> check)
        {
            Console.WriteLine("== The AI for local play (the server's /ai)");
            using var oauth = new FakeOAuth();
            try { LocalAiOnline(check, oauth).GetAwaiter().GetResult(); }
            catch (Exception e) { check($"the local-AI checks ran without an exception ({e.GetType().Name}: {e.Message})", false); }
        }

        private const string LocalAiFlags =
            "--dev-auth --fake-orders --fake-coach --orders-per-hour 3 --rewrites-per-hour 5 --gunner-orders-per-hour 2 --daily-cap 1000";

        private static string AiJson(object request) => JsonSerializer.Serialize(request);

        private static JsonElement AiParse(string json) => JsonDocument.Parse(json).RootElement.Clone();

        private static bool AiOk(JsonElement r) => r.TryGetProperty("ok", out JsonElement ok) && ok.ValueKind == JsonValueKind.True;

        private static string AiText(JsonElement r, string name) =>
            r.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

        /// <summary>One raw request, for what the client class hides: the status code and the job header.</summary>
        private static async Task<(int code, string job, string state, JsonElement body)> AiRaw(HttpClient http, HttpMethod method, string url, string token, string json = null)
        {
            using var req = new HttpRequestMessage(method, url);
            if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using HttpResponseMessage resp = await http.SendAsync(req);
            string text = await resp.Content.ReadAsStringAsync();
            string Head(string name) => resp.Headers.TryGetValues(name, out IEnumerable<string> v) ? v.FirstOrDefault() : null;
            JsonElement body = text.TrimStart().StartsWith("{") ? AiParse(text) : default;
            return ((int)resp.StatusCode, Head(LocalAiClient.JobHeader), Head(LocalAiClient.StateHeader), body);
        }

        private static async Task LocalAiOnline(Action<string, bool> check, FakeOAuth oauth)
        {
            using var data = new TempDir();
            ServerProcess server = ServerProcess.Start(oauth, data.Path, out string why, LocalAiFlags);
            check($"a test server starts{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            try
            {
                using var http = new HttpClient();
                using var auth = new AuthClient(server.HttpBase);
                using var ai = new LocalAiClient(server.HttpBase) { PollSeconds = 0.1f };
                string ann = await Dev(auth, "Ann"), bob = await Dev(auth, "Bob"), cy = await Dev(auth, "Cy");
                string url = server.HttpBase + LocalAiClient.Path;

                // ---- sign-in
                (int code, _, _, JsonElement body) = await AiRaw(http, HttpMethod.Post, url, null, AiJson(new { op = "sample", name = "Dart" }));
                check($"without a sign-in the server refuses (401) and says to sign in (got {code})", code == 401 && !AiOk(body) && AiText(body, "error").Contains("sign in"));
                JsonElement stranger = AiParse(await ai.Send("not-a-token", AiJson(new { op = "sample", name = "Dart" }), null));
                check("a made-up token gets the same answer through the game's client", !AiOk(stranger) && AiText(stranger, "error") == LocalAiClient.SignInAgain);

                // ---- a sample's source
                JsonElement sample = AiParse(await ai.Send(ann, AiJson(new { id = "7", op = "sample", name = "Dart" }), null));
                string dart = AiText(sample, "code");
                check("a built-in bot's source comes back, the same as the helper's", AiOk(sample) && dart == BotSources.Sample("Dart") && AiText(sample, "id") == "7");
                JsonElement noSuch = AiParse(await ai.Send(ann, AiJson(new { op = "sample", name = "../../secrets" }), null));
                check("an unknown bot name is refused", !AiOk(noSuch));
                JsonElement odd = AiParse(await ai.Send(ann, AiJson(new { op = "format-disk" }), null));
                check("an unknown request is refused", !AiOk(odd));

                // ---- live orders: translated, counted per player and against the daily budget
                object Order(string words) => new
                {
                    op = "order", botName = "Dart (Dart chassis)", note = words, summary = "Enemy 400 away.", stance = "cautious", preferredRange = 350f,
                    flank = "bot_decides", cover = "hug_cover", retreatBelow = 0.3f, targetPart = "none", pickups = "bot_decides", repairFirst = "bot_decides",
                    zone = "bot_decides", energy = "even",
                };
                JsonElement o1 = AiParse(await ai.Send(ann, AiJson(Order("go aggressive, flank left, engine")), null));
                check($"a typed order is translated: aggressive, left, the cover order kept, energy to engine ({AiText(o1, "stance")}, {AiText(o1, "flank")}, {AiText(o1, "cover")}, {AiText(o1, "energy")})",
                    AiOk(o1) && AiText(o1, "stance") == "aggressive" && AiText(o1, "flank") == "left" && AiText(o1, "cover") == "hug_cover"
                    && AiText(o1, "energy") == "engine" && Math.Abs(o1.GetProperty("preferredRange").GetSingle() - 350f) < 0.01f && AiText(o1, "text").Length > 0);
                JsonElement keep = AiParse(await ai.Send(ann, AiJson(Order("cautious")), null));
                check("an order that doesn't mention energy leaves it alone", AiOk(keep) && AiText(keep, "energy") == "keep");
                JsonElement empty = AiParse(await ai.Send(ann, AiJson(Order("   ")), null));
                JsonElement longOrder = AiParse(await ai.Send(ann, AiJson(Order(new string('x', 161))), null));
                check("empty and over-long orders are refused without using one up", !AiOk(empty) && !AiOk(longOrder) && AiText(longOrder, "error").Contains("160"));
                JsonElement failed = AiParse(await ai.Send(ann, AiJson(Order("fail")), null));
                JsonElement fourth = AiParse(await ai.Send(ann, AiJson(Order("balanced")), null));
                check($"the hourly order count is the online one: the fourth order this hour is refused ({AiText(fourth, "error")})",
                    !AiOk(failed) && !AiOk(fourth) && AiText(fourth, "error").Contains("out of orders this hour"));
                JsonElement bobs = AiParse(await ai.Send(bob, AiJson(Order("aggressive")), null));
                check("another player still has theirs", AiOk(bobs));
                JsonElement status = await AdminStatus(http, server);
                check($"each order sent to the translator is on the server's AI bill ({Kind(status, "order").calls} calls)", Kind(status, "order").calls == 4);

                // ---- SALVO's gunner
                string radio = SalvoRadioText.Describe(new SalvoTranslationRequest { Words = "power 70", CannonName = "Ann", Aim = new SalvoAim(45f, 50f), MyX = 300f });
                JsonElement g1 = AiParse(await ai.Send(ann, AiJson(new { op = "salvo", note = radio, angle = 45f, power = 50f }), null));
                check($"a gunner order comes back as a new aim (angle {(AiOk(g1) ? g1.GetProperty("angle").GetSingle() : -1f):0}, power {(AiOk(g1) ? g1.GetProperty("power").GetSingle() : -1f):0})",
                    AiOk(g1) && Math.Abs(g1.GetProperty("power").GetSingle() - 70f) < 0.01f && Math.Abs(g1.GetProperty("angle").GetSingle() - 45f) < 0.01f && AiText(g1, "text").Length > 0);
                JsonElement g2 = AiParse(await ai.Send(ann, AiJson(new { op = "salvo", note = radio, angle = 45f, power = 70f }), null));
                JsonElement g3 = AiParse(await ai.Send(ann, AiJson(new { op = "salvo", note = radio, angle = 45f, power = 70f }), null));
                check($"gunner orders have their own hourly count ({AiText(g3, "error")})", AiOk(g2) && !AiOk(g3) && AiText(g3, "error").Contains("out of gunner orders"));
                status = await AdminStatus(http, server);
                check($"and are on the bill as gunner calls ({Kind(status, "gunner").calls})", Kind(status, "gunner").calls == 2);

                // ---- Punch!'s corner
                var bout = new Coachbots.Punch.PunchMatch(new Coachbots.Punch.PunchConfig(), 4, new Coachbots.Punch.PunchOrders(), new Coachbots.Punch.PunchOrders());
                string shout = Coachbots.Punch.PunchVoice.Describe(bout, 0, "hands up and go to the body");
                JsonElement p1 = AiParse(await ai.Send(ann, AiJson(new { op = "punch", note = shout }), null));
                Coachbots.Punch.PunchOrders read = Coachbots.Punch.PunchVoice.FromWire(new Coachbots.Punch.PunchOrders(), AiText(p1, "guard"), AiText(p1, "aggression"),
                    AiText(p1, "punchTarget"), AiText(p1, "range"), AiText(p1, "tempo"), AiText(p1, "focus"), AiOk(p1) ? p1.GetProperty("getUpAt").GetInt32() : -1);
                check($"a corner shout comes back as a game plan and a reply ({read}; reply {AiText(p1, "replyId")})",
                    AiOk(p1) && read.Guard == Coachbots.Punch.Guard.High && read.Target == Coachbots.Punch.Target.Body && AiText(p1, "replyId").Length > 0);
                status = await AdminStatus(http, server);
                check($"and is on the bill as a corner call ({Kind(status, "corner").calls})", Kind(status, "corner").calls == 1);

                // ---- Punch! between rounds: the talk on the stool comes back as a plan and words to speak
                var stool = new Coachbots.Punch.PunchMatch(new Coachbots.Punch.PunchConfig(), 4, new Coachbots.Punch.PunchOrders(), new Coachbots.Punch.PunchOrders());
                while (stool.Phase == Coachbots.Punch.PunchPhase.Fighting) stool.Step();
                string talk = Coachbots.Punch.PunchCorner.DescribeBreak(stool, 0, Coachbots.Punch.PunchCorner.Report(stool, 0, stool.Round), null, "work the body next round");
                JsonElement b1 = AiParse(await ai.Send(ann, AiJson(new { op = "punch-break", note = talk }), null));
                check($"a word on the stool comes back with a plan and a spoken answer (\"{AiText(b1, "say")}\" / {AiText(b1, "sayPhonemes")})",
                    AiOk(b1) && AiText(b1, "punchTarget") == "body" && AiText(b1, "say").Length > 0 && AiText(b1, "sayPhonemes").Length > 0);
                status = await AdminStatus(http, server);
                check($"and is billed as a corner call too ({Kind(status, "corner").calls})", Kind(status, "corner").calls == 2);

                // ---- a rewrite: a job the game asks about until it is done
                object Coach(string note, string code = null) => new
                {
                    id = "12", op = "coach", botName = "Dart", code = code ?? dart, summary = "Lost at 0:41.", note, previousNotes = new[] { "stay back" },
                    model = "claude-opus-5-5", effort = "max",
                };
                var progress = new List<string>();
                JsonElement c1 = AiParse(await ai.Send(ann, AiJson(Coach("slow: keep moving")), p => { lock (progress) progress.Add(p); }));
                bool loads = false;
                string newCode = AiText(c1, "code");
                if (AiOk(c1))
                {
                    try { loads = LoadedBot.Load(Convert.FromBase64String(AiText(c1, "assemblyBase64")), AiText(c1, "botTypeName")).Create() != null; }
                    catch (Exception) { loads = false; }
                }
                check($"a coaching note comes back as a rewritten bot, compiled in the sandbox, that loads ({progress.Count} progress lines on the way)",
                    AiOk(c1) && loads && newCode.Contains("keep moving") && newCode.Contains("(2)") && AiText(c1, "changes").Length > 0 && AiText(c1, "id") == "12" && progress.Count >= 1);
                check("progress lines say what the AI is doing", progress.Count > 0 && progress.All(p => AiText(AiParse(p), "text").Length > 0));
                JsonElement c2 = AiParse(await ai.Send(ann, AiJson(Coach("fail on purpose")), null));
                check("a rewrite that fails says so", !AiOk(c2) && AiText(c2, "error").Length > 0);

                JsonElement noNote = AiParse(await ai.Send(ann, AiJson(Coach("  ")), null));
                JsonElement longNote = AiParse(await ai.Send(ann, AiJson(Coach(new string('n', OnlineCoaching.MaxNoteChars + 1))), null));
                JsonElement noCode = AiParse(await ai.Send(ann, AiJson(Coach("keep moving", "  ")), null));
                JsonElement bigCode = AiParse(await ai.Send(ann, AiJson(Coach("keep moving", new string('/', OnlineCoaching.MaxCodeChars + 1))), null));
                check("no note, an over-long note, no code and over-long code are all refused before anything is spent",
                    !AiOk(noNote) && !AiOk(longNote) && !AiOk(noCode) && !AiOk(bigCode) && AiText(longNote, "error").Contains(OnlineCoaching.MaxNoteChars.ToString()));
                (int bigStatus, _, _, JsonElement bigBody) = await AiRaw(http, HttpMethod.Post, url, ann, AiJson(Coach("keep moving", new string('/', 600_000))));
                check($"a request over the size limit is turned away ({bigStatus})", bigStatus == 413 && !AiOk(bigBody));
                status = await AdminStatus(http, server);
                check($"only the two rewrites that ran are on the bill ({Kind(status, "rewrite").calls})", Kind(status, "rewrite").calls == 2);

                // ---- stopping a rewrite, and other players' rewrites
                (_, string job, _, _) = await AiRaw(http, HttpMethod.Post, url, ann, AiJson(Coach("glacial: keep moving")));
                (_, _, string running, JsonElement runningBody) = await AiRaw(http, HttpMethod.Get, server.HttpBase + LocalAiClient.JobPath + job, ann);
                (_, _, string bobState, JsonElement bobBody) = await AiRaw(http, HttpMethod.Get, server.HttpBase + LocalAiClient.JobPath + job, bob);
                check("a rewrite starts a job the player can ask about", !string.IsNullOrEmpty(job) && running == LocalAiClient.Progress && AiText(runningBody, "text").Length > 0);
                check("another player can't see it", bobState == LocalAiClient.Result && !AiOk(bobBody) && AiText(bobBody, "code").Length == 0);
                await AiRaw(http, HttpMethod.Post, url, bob, AiJson(new { op = "cancel", target = job }));
                await Task.Delay(300);
                (_, _, string still, _) = await AiRaw(http, HttpMethod.Get, server.HttpBase + LocalAiClient.JobPath + job, ann);
                await AiRaw(http, HttpMethod.Post, url, ann, AiJson(new { op = "cancel", target = job }));
                string ended = null;
                JsonElement endedBody = default;
                for (int i = 0; i < 30 && ended != LocalAiClient.Result; i++)
                {
                    await Task.Delay(100);
                    (_, _, ended, endedBody) = await AiRaw(http, HttpMethod.Get, server.HttpBase + LocalAiClient.JobPath + job, ann);
                }
                check("nor stop it; its owner can, and it ends within seconds", still == LocalAiClient.Progress && ended == LocalAiClient.Result && !AiOk(endedBody));

                using (var stop = new CancellationTokenSource())
                {
                    Task<string> waiting = ai.Send(ann, AiJson(Coach("glacial: keep moving")), null, stop.Token);
                    await Task.Delay(500);
                    stop.Cancel();
                    Task first = await Task.WhenAny(waiting, Task.Delay(3000));
                    check("the game can give up waiting at once", first == waiting && !AiOk(AiParse(await waiting)));
                }
                JsonElement fifth = AiParse(await ai.Send(ann, AiJson(Coach("keep moving")), null));
                JsonElement sixth = AiParse(await ai.Send(ann, AiJson(Coach("keep moving")), null));
                check($"the hourly rewrite count is the online one: the sixth this hour is refused ({AiText(sixth, "error")})",
                    AiOk(fifth) && !AiOk(sixth) && AiText(sixth, "error").Contains("out of rewrites this hour"));

                var jobs = new List<string>();
                for (int i = 0; i < LocalAi_MaxAtOnce; i++)
                {
                    (_, string j, _, _) = await AiRaw(http, HttpMethod.Post, url, cy, AiJson(Coach("glacial: keep moving")));
                    if (!string.IsNullOrEmpty(j)) jobs.Add(j);
                }
                (_, string extraJob, _, JsonElement extra) = await AiRaw(http, HttpMethod.Post, url, cy, AiJson(Coach("glacial: keep moving")));
                check($"one player can have {LocalAi_MaxAtOnce} rewrites running, not more ({AiText(extra, "error")})",
                    jobs.Count == LocalAi_MaxAtOnce && extraJob == null && !AiOk(extra) && AiText(extra, "error").Contains("still running"));
                foreach (string j in jobs) await AiRaw(http, HttpMethod.Post, url, cy, AiJson(new { op = "cancel", target = j }));
                (_, _, string lostState, JsonElement lost) = await AiRaw(http, HttpMethod.Get, server.HttpBase + LocalAiClient.JobPath + "0123456789abcdef0123456789abcdef", ann);
                check("asking about a rewrite the server doesn't have gets a plain answer, not a hang", lostState == LocalAiClient.Result && !AiOk(lost));
            }
            finally { server.Dispose(); }

            // ---- the daily budget: with none left, nothing is sent to the AI
            using var brokeData = new TempDir();
            ServerProcess broke = ServerProcess.Start(oauth, brokeData.Path, out string whyBroke, "--dev-auth --fake-orders --fake-coach --daily-cap 0");
            check($"a server with no AI budget starts{(broke == null ? ": " + whyBroke : "")}", broke != null);
            if (broke == null) return;
            try
            {
                using var http = new HttpClient();
                using var auth = new AuthClient(broke.HttpBase);
                using var ai = new LocalAiClient(broke.HttpBase) { PollSeconds = 0.1f };
                string dee = await Dev(auth, "Dee");
                JsonElement order = AiParse(await ai.Send(dee, AiJson(new { op = "order", botName = "Dart", note = "aggressive" }), null));
                JsonElement gunner = AiParse(await ai.Send(dee, AiJson(new { op = "salvo", note = "The commander says: \"power 70\"", angle = 45f, power = 50f }), null));
                JsonElement coach = AiParse(await ai.Send(dee, AiJson(new { op = "coach", botName = "Dart", code = BotSources.Sample("Dart"), note = "keep moving" }), null));
                JsonElement sample = AiParse(await ai.Send(dee, AiJson(new { op = "sample", name = "Dart" }), null));
                bool allSay = new[] { order, gunner, coach }.All(r => !AiOk(r) && AiText(r, "error").Contains("budget for today is used up"));
                JsonElement status = await AdminStatus(http, broke);
                check("with today's AI budget used up, orders, gunner orders and rewrites all say so, and nothing is billed",
                    allSay && Dollars(status) == 0m && Kind(status, "order").calls + Kind(status, "gunner").calls + Kind(status, "rewrite").calls == 0);
                check("reading a sample's source costs nothing, so it still works", AiOk(sample));
            }
            finally { broke.Dispose(); }
        }

        /// <summary>The server's limit on one player's rewrites at once (Coachbots.Server.LocalAi.MaxRewritesAtOnce; the runner doesn't reference the server).</summary>
        private const int LocalAi_MaxAtOnce = 4;
    }
}
