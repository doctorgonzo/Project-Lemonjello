using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Salvo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>A SALVO gunner that reads the radio message local play writes (SalvoRadioText), as text.</summary>
    public interface IGunnerText
    {
        Task<SalvoTranslation> Translate(string message, float angle, float power, CancellationToken ct);
    }

    /// <summary>The real one: the same Claude Sonnet 5.5 call as an online SALVO room's gunner.</summary>
    public sealed class ClaudeGunnerText : IGunnerText
    {
        private readonly SalvoGunnerTranslator _inner = new SalvoGunnerTranslator();

        public async Task<SalvoTranslation> Translate(string message, float angle, float power, CancellationToken ct)
        {
            var defaults = new SalvoTranslationRequest(); // the server's model and effort, never the caller's
            SalvoRadioResult r = await _inner.TranslateAsync(message, angle, power, defaults.Model, defaults.Effort, ct);
            return new SalvoTranslation
            {
                Ok = r.Success, Aim = new SalvoAim(r.Angle, r.Power), Reply = r.Reply ?? "", Error = r.Error, Milliseconds = r.Milliseconds,
                InputTokens = r.InputTokens, OutputTokens = r.OutputTokens, CacheReadTokens = r.CacheReadTokens, CacheWriteTokens = r.CacheWriteTokens,
                Model = r.Model ?? defaults.Model,
            };
        }
    }

    /// <summary>Punch!'s corner, from the message the game wrote (PunchVoice.Describe).</summary>
    public interface ICornerText
    {
        Task<PunchCornerResult> Translate(string message, bool between, CancellationToken ct);
    }

    /// <summary>The real one: one Claude Sonnet 5.5 call (the server's model and effort, never the caller's).</summary>
    public sealed class ClaudeCornerText : ICornerText
    {
        private readonly PunchCornerTranslator _inner = new PunchCornerTranslator(), _between = new PunchCornerTranslator(between: true);
        public Task<PunchCornerResult> Translate(string message, bool between, CancellationToken ct) =>
            (between ? _between : _inner).TranslateAsync(message, "claude-sonnet-5-5", "low", ct);
    }

    /// <summary>For tests (--fake-orders): the game's own keyword reading of the coach's words, from default orders.</summary>
    public sealed class FakeCornerText : ICornerText
    {
        public async Task<PunchCornerResult> Translate(string message, bool between, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            await Task.Delay(50, ct);
            string says = between ? "The coach says: \"" : "The coach shouts: \"";
            int i = (message ?? "").LastIndexOf(says, StringComparison.Ordinal);
            string words = i < 0 ? message ?? "" : message.Substring(i + says.Length).TrimEnd('"');
            Coachbots.Punch.PunchOrders o = Coachbots.Punch.PunchVoice.Keywords(words, new Coachbots.Punch.PunchOrders(), out Coachbots.Punch.PunchReply reply, out _);
            return new PunchCornerResult
            {
                Success = true, Guard = Coachbots.Punch.PunchVoice.Wire(o.Guard), Aggression = Coachbots.Punch.PunchVoice.Wire(o.Aggression),
                Target = Coachbots.Punch.PunchVoice.Wire(o.Target), Range = Coachbots.Punch.PunchVoice.Wire(o.Range), Tempo = Coachbots.Punch.PunchVoice.Wire(o.Tempo),
                Focus = Coachbots.Punch.PunchVoice.Wire(o.Focus), Head = Coachbots.Punch.PunchVoice.Wire(o.Head), GetUpAt = -1,
                Dirty = Coachbots.Punch.PunchVoice.Wire(o.Dirty), Foul = Coachbots.Punch.PunchVoice.Wire(o.Foul), Complain = Coachbots.Punch.PunchVoice.Wire(o.Complain), Showboat = o.Showboat ? "on" : "", Combo = Coachbots.Punch.PunchVoice.Wire(o.Combo), Pattern = Coachbots.Punch.PunchVoice.PatternWire(o.Pattern), Reply = Coachbots.Punch.PunchVoice.Wire(reply),
                Say = between ? "Got it, coach." : null, Phonemes = between ? "G AA1 T _ IH1 T _ K OW1 CH" : null,
                Model = AiPricing.FallbackModel, Milliseconds = sw.ElapsedMilliseconds,
            };
        }
    }

    /// <summary>For tests (--fake-orders): the keyword stand-in, reading the commander's words out of the message.</summary>
    public sealed class FakeGunnerText : IGunnerText
    {
        public async Task<SalvoTranslation> Translate(string message, float angle, float power, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            await Task.Delay(50, ct);
            const string says = "The commander says: \"";
            int i = (message ?? "").LastIndexOf(says, StringComparison.Ordinal);
            string words = i < 0 ? message ?? "" : message.Substring(i + says.Length).TrimEnd('"');
            SalvoTranslation t = FakeSalvoTranslator.Translate(new SalvoTranslationRequest { Words = words, Aim = new SalvoAim(angle, power) });
            t.Model = AiPricing.FallbackModel;
            t.Milliseconds = sw.ElapsedMilliseconds;
            return t;
        }
    }

    /// <summary>
    /// The AI for local play (designer 2026-12-17: "playing in offline mode still uses the real ai"). A friend's build has
    /// no coach helper and no API key, so its local matches ask here instead: POST /ai with the helper's own JSON (see
    /// CoachHost) and the player's session token as a Bearer token. Everything is charged exactly like online play: the
    /// same sign-in, the same hourly counts per player (orders, rewrites, gunner orders), the same daily budget, and the
    /// server's models whatever the request asks for.
    /// A sample's source, a live order and a gunner order are answered at once. A rewrite takes minutes: it starts a job
    /// (its id in the X-Coachbots-Job header) that GET /ai/job/ID reports on, so no request stays open long enough for a
    /// proxy to drop it. The rewritten bot comes back compiled in the sandbox, as it does from the helper.
    /// </summary>
    public sealed class LocalAi
    {
        /// <summary>My calls: room for the largest bot the compiler takes plus a long match report, and sane sizes for the rest.</summary>
        public const int MaxBodyBytes = 512 * 1024, MaxSummaryChars = 24_000, MaxSituationChars = 6_000, MaxRadioChars = 6_000, MaxCornerChars = 2_000, MaxBreakChars = 6_000,
            MaxPreviousNotes = 30, MaxNameChars = 60;
        /// <summary>Rewrites one player may have running at once (my call: a local match coaches up to four robots).</summary>
        public const int MaxRewritesAtOnce = 4;
        private static readonly TimeSpan RewriteLimit = TimeSpan.FromMinutes(10), KeepFinished = TimeSpan.FromMinutes(5);

        private static readonly JsonSerializerOptions In = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        private static readonly JsonSerializerOptions Out = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly Auth _auth;
        private readonly Lobby _lobby;
        private readonly IGunnerText _gunner;
        private readonly ICornerText _corner;
        private readonly ILogger _log;
        private readonly object _lock = new object();
        private readonly Dictionary<string, Job> _jobs = new Dictionary<string, Job>();

        private sealed class Job
        {
            public string Id, UserId, RequestId;
            public string Progress = "Starting";
            public Reply Result;
            public DateTime FinishedAt;
            public CancellationTokenSource Cts;
        }

        public LocalAi(Auth auth, Lobby lobby, IGunnerText gunner, ICornerText corner, ILogger log)
        {
            _auth = auth; _lobby = lobby; _gunner = gunner; _corner = corner; _log = log;
        }

        public void Map(WebApplication app)
        {
            app.MapPost(LocalAiClient.Path, Post);
            app.MapGet(LocalAiClient.JobPath + "{id}", (string id, HttpContext ctx) => Ask(id, ctx));
        }

        // ------------------------------------------------------------------ requests

        private async Task Post(HttpContext ctx)
        {
            User user = SignedIn(ctx);
            if (user == null) { await Write(ctx, Refuse(null, LocalAiClient.SignInAgain), 401); return; }
            string body = await ReadBody(ctx);
            if (body == null) { await Write(ctx, Refuse(null, "that request is too big"), 413); return; }
            Request req;
            try { req = JsonSerializer.Deserialize<Request>(body, In); }
            catch (JsonException) { req = null; }
            if (req == null) { await Write(ctx, Refuse(null, "the server couldn't read that request"), 400); return; }

            string who = $"{user.Name} ({user.Id})";
            try
            {
                switch (req.Op)
                {
                    case "status": await Write(ctx, new Reply { Id = req.Id, Type = "result", Ok = true, HasCredentials = true }); break;
                    case "sample": await Write(ctx, Sample(req)); break;
                    case "order": await Write(ctx, await Order(req, user, who, ctx.RequestAborted)); break;
                    case "salvo": await Write(ctx, await Gunner(req, user, who, ctx.RequestAborted)); break;
                    case "punch": await Write(ctx, await Corner(req, user, who, false, ctx.RequestAborted)); break;
                    case "punch-break": await Write(ctx, await Corner(req, user, who, true, ctx.RequestAborted)); break;
                    case "coach":
                    {
                        Reply r = StartRewrite(req, user, who, out Job job);
                        if (job != null) ctx.Response.Headers[LocalAiClient.JobHeader] = job.Id;
                        await Write(ctx, r);
                        break;
                    }
                    case "cancel":
                        lock (_lock)
                            if (req.Target != null && _jobs.TryGetValue(req.Target, out Job j) && j.UserId == user.Id && j.Result == null) j.Cts.Cancel();
                        await Write(ctx, new Reply { Id = req.Id, Type = "result", Ok = true });
                        break;
                    default: await Write(ctx, Refuse(req.Id, "the server doesn't know that request")); break;
                }
            }
            catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { /* the player left */ }
        }

        /// <summary>How a rewrite is doing: its latest progress line, or its result once it is over.</summary>
        private async Task Ask(string id, HttpContext ctx)
        {
            User user = SignedIn(ctx);
            if (user == null) { await Write(ctx, Refuse(null, LocalAiClient.SignInAgain), 401); return; }
            Reply r;
            bool running;
            lock (_lock)
            {
                Sweep();
                if (id == null || !_jobs.TryGetValue(id, out Job job) || job.UserId != user.Id)
                {
                    r = Refuse(null, "the server lost track of that rewrite (it may have restarted): send the note again");
                    running = false;
                }
                else
                {
                    running = job.Result == null;
                    r = job.Result ?? new Reply { Id = job.RequestId, Type = "progress", Text = job.Progress };
                }
            }
            ctx.Response.Headers[LocalAiClient.StateHeader] = running ? LocalAiClient.Progress : LocalAiClient.Result;
            await Write(ctx, r);
        }

        private User SignedIn(HttpContext ctx)
        {
            string h = ctx.Request.Headers.Authorization.ToString();
            const string bearer = "Bearer ";
            if (!h.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)) return null;
            string token = h.Substring(bearer.Length).Trim();
            return token.Length == 0 || token.Length > 200 ? null : _auth.UserForToken(token);
        }

        private static async Task<string> ReadBody(HttpContext ctx)
        {
            if (ctx.Request.ContentLength > MaxBodyBytes) return null;
            var buffer = new byte[MaxBodyBytes + 1];
            int total = 0;
            while (total < buffer.Length)
            {
                int n = await ctx.Request.Body.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ctx.RequestAborted);
                if (n == 0) break;
                total += n;
            }
            return total > MaxBodyBytes ? null : Encoding.UTF8.GetString(buffer, 0, total);
        }

        private static Task Write(HttpContext ctx, Reply r, int status = 200)
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-store";
            return ctx.Response.WriteAsync(JsonSerializer.Serialize(r, Out));
        }

        private static Reply Refuse(string id, string error) => new Reply { Id = id, Type = "result", Ok = false, Error = error };

        private static string Cut(string s, int max) => s == null ? "" : s.Length <= max ? s : s.Substring(0, max);

        // ------------------------------------------------------------------ a sample's source

        private static Reply Sample(Request req)
        {
            string name = req.Name ?? "";
            if (MatchSetup.MakeSample(name) == null) return Refuse(req.Id, "there is no built-in bot called that");
            try { return new Reply { Id = req.Id, Type = "result", Ok = true, Code = BotSources.Sample(name) }; }
            catch (Exception) { return Refuse(req.Id, "the server has no source for that bot"); }
        }

        // ------------------------------------------------------------------ live orders

        private async Task<Reply> Order(Request req, User user, string who, CancellationToken gone)
        {
            string words = (req.Note ?? "").Trim();
            if (words.Length == 0) return Refuse(req.Id, "say something first");
            if (words.Length > Room.MaxOrderChars) return Refuse(req.Id, $"orders are {Room.MaxOrderChars} characters at most");
            // The server's daily AI budget comes before the player's own hourly count, so a refusal here doesn't use one up.
            if (!_lobby.Spend.TryBegin(SpendTracker.Order, who, out decimal held)) return Refuse(req.Id, SpendTracker.UsedUp);
            if (!_lobby.Limiter.TryTake(user.Id, out _, out int minutes))
            {
                _lobby.Spend.Cancel(held);
                return Refuse(req.Id, $"out of orders this hour, back in {minutes} min");
            }
            _log.LogInformation("Local play: {User} orders \"{Words}\"", who, HostInfo.Clip(words));
            CoachOrders current = OrderKeys.Make(req.Stance, req.PreferredRange, req.Flank, req.Cover, req.RetreatBelow, req.TargetPart, req.Pickups,
                req.RepairFirst, req.Zone, "");
            EnergyMode energy = OrderKeys.ParseEnergy(req.Energy) ?? EnergyMode.Even;

            OrderOutcome o;
            var clock = Stopwatch.StartNew();
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(gone);
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                o = await _lobby.Orders.Translate(Cut(req.BotName, MaxNameChars * 2), words, current, Cut(req.Summary, MaxSituationChars), cts.Token, energy);
            }
            catch (Exception e)
            {
                if (!(e is OperationCanceledException)) _log.LogWarning(e, "Order translation failed for local play");
                o = new OrderOutcome { Ok = false, Error = "the order couldn't be translated" };
            }
            _lobby.Spend.Finish(SpendTracker.Order, held, o.Model, o.InputTokens, o.OutputTokens, o.CacheReadTokens, o.CacheWriteTokens,
                who, "local", clock.ElapsedMilliseconds, o.Ok);
            if (!o.Ok || o.Orders == null) return Refuse(req.Id, string.IsNullOrEmpty(o.Error) ? "the order couldn't be translated" : o.Error);
            CoachOrders n = o.Orders;
            return new Reply
            {
                Id = req.Id, Type = "result", Ok = true, Text = o.Reply, Milliseconds = o.Milliseconds,
                Stance = OrderKeys.Stance(n.Stance), PreferredRange = n.PreferredRange, Flank = OrderKeys.Flank(n.Flank), Cover = OrderKeys.Cover(n.Cover),
                RetreatBelow = n.RetreatBelow, TargetPart = OrderKeys.Part(n.TargetPart), Pickups = OrderKeys.Pickups(n.Pickups),
                RepairFirst = OrderKeys.RepairFirst(n.RepairFirst), Zone = OrderKeys.Zone(n.Zone),
                Energy = o.Energy.HasValue ? OrderKeys.Energy(o.Energy.Value) : "keep",
                InputTokens = o.InputTokens, OutputTokens = o.OutputTokens,
            };
        }

        // ------------------------------------------------------------------ SALVO's gunner

        private async Task<Reply> Gunner(Request req, User user, string who, CancellationToken gone)
        {
            string message = (req.Note ?? "").Trim();
            if (message.Length == 0) return Refuse(req.Id, "say something first");
            if (message.Length > MaxRadioChars) return Refuse(req.Id, "that radio message is too long");
            if (float.IsNaN(req.Angle) || float.IsInfinity(req.Angle) || float.IsNaN(req.Power) || float.IsInfinity(req.Power))
                return Refuse(req.Id, "the gunner's aim isn't a number");
            if (!_lobby.Spend.TryBegin(SpendTracker.Gunner, who, out decimal held)) return Refuse(req.Id, SpendTracker.UsedUp);
            if (!_lobby.GunnerOrders.TryTake(user.Id, out _, out int minutes))
            {
                _lobby.Spend.Cancel(held);
                return Refuse(req.Id, $"out of gunner orders this hour, back in {minutes} min");
            }

            SalvoTranslation t;
            var clock = Stopwatch.StartNew();
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(gone);
                cts.CancelAfter(TimeSpan.FromSeconds(20));
                t = await _gunner.Translate(message, req.Angle, req.Power, cts.Token);
            }
            catch (Exception e)
            {
                if (!(e is OperationCanceledException)) _log.LogWarning(e, "Gunner translation failed for local play");
                t = null;
            }
            t ??= SalvoTranslation.Failed("the gunner didn't answer");
            _lobby.Spend.Finish(SpendTracker.Gunner, held, t.Model ?? AiPricing.FallbackModel, t.InputTokens, t.OutputTokens, t.CacheReadTokens, t.CacheWriteTokens,
                who, "local", clock.ElapsedMilliseconds, t.Ok);
            return new Reply
            {
                Id = req.Id, Type = "result", Ok = t.Ok, Error = t.Ok ? null : t.Error ?? "the gunner didn't answer", Text = t.Reply,
                Angle = t.Aim.Angle, Power = t.Aim.Power, Milliseconds = t.Milliseconds,
                InputTokens = t.InputTokens, OutputTokens = t.OutputTokens, CacheReadTokens = t.CacheReadTokens, CacheWriteTokens = t.CacheWriteTokens,
            };
        }

        /// <summary>Punch!'s corner: the boxer reads the coach's shout (the game wrote the message: PunchVoice.Describe).</summary>
        private async Task<Reply> Corner(Request req, User user, string who, bool between, CancellationToken gone)
        {
            string message = (req.Note ?? "").Trim();
            if (message.Length == 0) return Refuse(req.Id, "say something first");
            if (message.Length > (between ? MaxBreakChars : MaxCornerChars)) return Refuse(req.Id, "that's too much to shout at once");
            if (!_lobby.Spend.TryBegin(SpendTracker.Corner, who, out decimal held)) return Refuse(req.Id, SpendTracker.UsedUp);
            if (!_lobby.CornerOrders.TryTake(user.Id, out _, out int minutes))
            {
                _lobby.Spend.Cancel(held);
                return Refuse(req.Id, $"out of corner calls this hour, back in {minutes} min");
            }

            PunchCornerResult c;
            var clock = Stopwatch.StartNew();
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(gone);
                cts.CancelAfter(TimeSpan.FromSeconds(15));
                c = await _corner.Translate(message, between, cts.Token);
            }
            catch (Exception e)
            {
                if (!(e is OperationCanceledException)) _log.LogWarning(e, "Corner translation failed for local play");
                c = null;
            }
            c ??= new PunchCornerResult { Error = "the fighter didn't answer" };
            _lobby.Spend.Finish(SpendTracker.Corner, held, c.Model ?? AiPricing.FallbackModel, c.InputTokens, c.OutputTokens, c.CacheReadTokens, c.CacheWriteTokens,
                who, "local", clock.ElapsedMilliseconds, c.Success);
            return new Reply
            {
                Id = req.Id, Type = "result", Ok = c.Success, Error = c.Success ? null : c.Error ?? "the fighter didn't answer",
                Guard = c.Guard, Aggression = c.Aggression, PunchTarget = c.Target, Range = c.Range, Tempo = c.Tempo, Focus = c.Focus, HeadMove = c.Head, Dirty = c.Dirty, Foul = c.Foul, Complain = c.Complain, Showboat = c.Showboat, Combo = c.Combo, Pattern = c.Pattern,
                GetUpAt = c.GetUpAt, ReplyId = c.Reply, Say = c.Say, SayPhonemes = c.Phonemes, Milliseconds = c.Milliseconds,
                InputTokens = c.InputTokens, OutputTokens = c.OutputTokens, CacheReadTokens = c.CacheReadTokens, CacheWriteTokens = c.CacheWriteTokens,
            };
        }

        // ------------------------------------------------------------------ rewrites

        private Reply StartRewrite(Request req, User user, string who, out Job job)
        {
            job = null;
            string note = (req.Note ?? "").Trim();
            if (note.Length == 0) return Refuse(req.Id, "write a note first");
            if (note.Length > OnlineCoaching.MaxNoteChars) return Refuse(req.Id, $"notes are {OnlineCoaching.MaxNoteChars} characters at most");
            string code = req.Code ?? "";
            if (string.IsNullOrWhiteSpace(code)) return Refuse(req.Id, "there is no bot code to coach");
            if (code.Length > OnlineCoaching.MaxCodeChars) return Refuse(req.Id, $"that bot's code is too long ({code.Length} characters, limit {OnlineCoaching.MaxCodeChars})");

            decimal held;
            lock (_lock)
            {
                Sweep();
                if (_jobs.Values.Count(j => j.UserId == user.Id && j.Result == null) >= MaxRewritesAtOnce)
                    return Refuse(req.Id, "your earlier rewrites are still running");
                // The server's daily AI budget comes before the player's own hourly count, so a refusal here doesn't use one up.
                if (!_lobby.Spend.TryBegin(SpendTracker.Rewrite, who, out held)) return Refuse(req.Id, SpendTracker.UsedUp);
                if (!_lobby.Rewrites.TryTake(user.Id, out _, out int minutes))
                {
                    _lobby.Spend.Cancel(held);
                    return Refuse(req.Id, $"out of rewrites this hour, back in {minutes} min");
                }
                job = new Job
                {
                    Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(), UserId = user.Id, RequestId = req.Id,
                    Cts = new CancellationTokenSource(RewriteLimit),
                };
                _jobs[job.Id] = job;
            }

            var ask = new CoachRequest
            {
                BotName = Cut(string.IsNullOrWhiteSpace(req.BotName) ? "Bot" : req.BotName.Trim(), MaxNameChars), Code = code, CoachNote = note,
                MatchSummary = Cut(req.Summary, MaxSummaryChars),
                PreviousNotes = (req.PreviousNotes ?? new List<string>()).Where(n => !string.IsNullOrWhiteSpace(n))
                    .Select(n => Cut(n.Trim(), OnlineCoaching.MaxNoteChars)).TakeLast(MaxPreviousNotes).ToList(),
                Model = OnlineCoaching.Model, Effort = OnlineCoaching.Effort,
            };
            _log.LogInformation("Local play: {User} coaches {Bot}: \"{Note}\"", who, HostInfo.Clip(ask.BotName), HostInfo.Clip(note));
            Job mine = job;
            _ = Task.Run(() => RunRewrite(mine, ask, who, held));
            return new Reply { Id = req.Id, Type = "progress", Text = mine.Progress };
        }

        private async Task RunRewrite(Job job, CoachRequest ask, string who, decimal held)
        {
            var clock = Stopwatch.StartNew();
            CoachResult res;
            try
            {
                res = await _lobby.Coach.Rewrite(ask, p => { lock (_lock) job.Progress = p ?? ""; }, job.Cts.Token);
            }
            catch (Exception e)
            {
                if (!(e is OperationCanceledException)) _log.LogWarning(e, "Rewrite failed for local play");
                res = new CoachResult { Error = e is OperationCanceledException ? "Cancelled." : "the rewrite failed on the server" };
            }
            _lobby.Spend.Finish(SpendTracker.Rewrite, held, ask.Model, res.InputTokens, res.OutputTokens, res.CacheReadTokens, res.CacheWriteTokens,
                who, "local", clock.ElapsedMilliseconds, res.Success);
            var reply = new Reply
            {
                Id = job.RequestId, Type = "result", Ok = res.Success, Code = res.Code, Changes = res.Changes,
                Error = res.Success ? null : res.Error ?? "the rewrite failed", CompileErrors = res.CompileErrors, Attempts = res.Attempts,
                BotTypeName = res.BotTypeName, AssemblyBase64 = res.Success && res.Assembly != null ? Convert.ToBase64String(res.Assembly) : null,
                InputTokens = res.InputTokens, OutputTokens = res.OutputTokens, CacheReadTokens = res.CacheReadTokens, CacheWriteTokens = res.CacheWriteTokens,
                Milliseconds = clock.ElapsedMilliseconds,
            };
            lock (_lock)
            {
                job.Result = reply;
                job.FinishedAt = DateTime.UtcNow;
            }
            job.Cts.Dispose();
            _log.LogInformation("Local play: {User}'s rewrite of {Bot} {Outcome} after {Seconds:0} s", who, HostInfo.Clip(ask.BotName),
                res.Success ? "worked" : "failed (" + HostInfo.Clip(reply.Error) + ")", clock.Elapsed.TotalSeconds);
        }

        /// <summary>Forgets rewrites that finished a while ago (their result has long been fetched, or nobody is asking). Call under the lock.</summary>
        private void Sweep()
        {
            DateTime cutoff = DateTime.UtcNow - KeepFinished;
            List<string> old = null;
            foreach (Job j in _jobs.Values)
                if (j.Result != null && j.FinishedAt < cutoff) (old ??= new List<string>()).Add(j.Id);
            if (old != null) foreach (string id in old) _jobs.Remove(id);
        }

        // ------------------------------------------------------------------ the helper's JSON (see CoachHost)

        private sealed class Request
        {
            public string Id { get; set; } = "";
            public string Op { get; set; } = "";
            public string Target { get; set; }
            public string Name { get; set; }
            public string BotName { get; set; }
            public string Code { get; set; }
            public string Summary { get; set; }
            public string Note { get; set; }
            public List<string> PreviousNotes { get; set; }
            public string Stance { get; set; }
            public float PreferredRange { get; set; }
            public string Flank { get; set; }
            public string Cover { get; set; }
            public float RetreatBelow { get; set; }
            public string TargetPart { get; set; }
            public string Pickups { get; set; }
            public string RepairFirst { get; set; }
            public string Zone { get; set; }
            public string Energy { get; set; }
            public float Angle { get; set; }
            public float Power { get; set; }
        }

        private sealed class Reply
        {
            // Punch! (op "punch"): the boxer's new plan as wire names, and the reply it picked.
            public string Guard { get; set; }
            public string Aggression { get; set; }
            public string PunchTarget { get; set; }
            public string Range { get; set; }
            public string Tempo { get; set; }
            public string HeadMove { get; set; }
            public string Dirty { get; set; }
            public string Foul { get; set; }
            public string Complain { get; set; }
            public string Showboat { get; set; }
            public string Combo { get; set; }
            public string Pattern { get; set; }
            public string Focus { get; set; }
            public int GetUpAt { get; set; } = -1;
            public string ReplyId { get; set; }
            // Punch! between rounds (op "punch-break"): the fighter's answer in its own words, and as phonemes.
            public string Say { get; set; }
            public string SayPhonemes { get; set; }
            public string Id { get; set; }
            public string Type { get; set; }
            public bool Ok { get; set; }
            public string Text { get; set; }
            public string Code { get; set; }
            public string Changes { get; set; }
            public string Error { get; set; }
            public List<string> CompileErrors { get; set; }
            public string AssemblyBase64 { get; set; }
            public string BotTypeName { get; set; }
            public int Attempts { get; set; }
            public bool HasCredentials { get; set; }
            public long InputTokens { get; set; }
            public long OutputTokens { get; set; }
            public long CacheReadTokens { get; set; }
            public long CacheWriteTokens { get; set; }
            public string Stance { get; set; }
            public float PreferredRange { get; set; }
            public string Flank { get; set; }
            public string Cover { get; set; }
            public float RetreatBelow { get; set; }
            public string TargetPart { get; set; }
            public string Pickups { get; set; }
            public string RepairFirst { get; set; }
            public string Zone { get; set; }
            public string Energy { get; set; }
            public float Angle { get; set; }
            public float Power { get; set; }
            public long Milliseconds { get; set; }
        }
    }
}
