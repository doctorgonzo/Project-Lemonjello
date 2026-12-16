using System;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Coach;
using Coachbots.Net;

namespace Coachbots.Server
{
    /// <summary>Rewrites a bot from a coaching note (Claude, or a fake for tests).</summary>
    public interface ICoachService
    {
        Task<CoachResult> Rewrite(CoachRequest req, Action<string> progress, CancellationToken ct);
    }

    /// <summary>
    /// The real coach: BotAuthor (as in single-player) with Claude Sonnet 5.5 at medium effort (designer 2026-12-16), run on
    /// the server so the API key, from ANTHROPIC_API_KEY in the server's environment, never reaches a player's machine.
    /// </summary>
    public sealed class ClaudeCoach : ICoachService
    {
        private readonly Lazy<BotAuthor> _author = new Lazy<BotAuthor>(() => new BotAuthor());

        public Task<CoachResult> Rewrite(CoachRequest req, Action<string> progress, CancellationToken ct)
        {
            req.Model = OnlineCoaching.Model;
            req.Effort = OnlineCoaching.Effort;
            return _author.Value.RewriteAsync(req, progress, ct);
        }
    }

    /// <summary>
    /// A stand-in for tests (--fake-coach, only with --dev-auth): never calls Claude. It takes the current code, makes a
    /// harmless real change (a comment carrying the note), compiles it for real in the sandbox and returns a changes line.
    /// A note containing "fail" fails; "slow" takes about 3 s, "glacial" about 30 s. A rewrite that isn't cancelled reports
    /// made-up token use for the daily budget.
    /// </summary>
    public sealed class FakeCoach : ICoachService
    {
        public const long FakeInputTokens = 10000, FakeOutputTokens = 3000, FakeCacheReadTokens = 20000, FakeCacheWriteTokens = 4000;

        public async Task<CoachResult> Rewrite(CoachRequest req, Action<string> progress, CancellationToken ct)
        {
            var result = new CoachResult { Attempts = 1 };
            string note = (req.CoachNote ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            string lower = note.ToLowerInvariant();
            progress?.Invoke("Writing new code");
            try { await Task.Delay(lower.Contains("glacial") ? 30000 : lower.Contains("slow") ? 3000 : 150, ct); }
            catch (OperationCanceledException) { result.Error = "Cancelled."; return result; }
            // Made-up token use (worth $0.062 at Sonnet prices), failed rewrites too, so the daily budget can be checked.
            result.InputTokens = FakeInputTokens; result.OutputTokens = FakeOutputTokens;
            result.CacheReadTokens = FakeCacheReadTokens; result.CacheWriteTokens = FakeCacheWriteTokens;
            if (lower.Contains("fail")) { result.Error = "The fake coach failed on purpose."; return result; }

            string code = (req.Code ?? "").TrimEnd() + "\n// Coached (" + ((req.PreviousNotes?.Count ?? 0) + 1) + "): " + note + "\n";
            progress?.Invoke("Compiling in the sandbox");
            CompileResult cr = await Task.Run(() => BotCompiler.Compile(code), ct);
            result.Code = code;
            result.Changes = "- Noted the coach's request: " + note;
            result.CompileErrors = cr.Errors;
            if (!cr.Success) { result.Error = "The fake coach's code didn't compile."; return result; }
            result.Success = true;
            result.Assembly = cr.Assembly;
            result.BotTypeName = cr.BotTypeName;
            return result;
        }
    }
}
