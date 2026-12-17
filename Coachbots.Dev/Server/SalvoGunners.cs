using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Coach;
using Coachbots.Salvo;

namespace Coachbots.Server
{
    /// <summary>
    /// The real SALVO gunner: one quick Claude Sonnet 5.5 call per player order (SalvoGunnerTranslator, cached system
    /// prompt, thinking off, low effort). Runs on the server with ANTHROPIC_API_KEY from its environment.
    /// </summary>
    public sealed class ClaudeGunners : ISalvoTranslator
    {
        private readonly SalvoGunnerTranslator _inner = new SalvoGunnerTranslator();

        public async Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
        {
            SalvoRadioResult r = await _inner.TranslateAsync(SalvoRadioText.Describe(req), req.Aim.Angle, req.Aim.Power, req.Model, req.Effort, ct);
            return new SalvoTranslation
            {
                Ok = r.Success, Aim = new SalvoAim(r.Angle, r.Power), Reply = r.Reply ?? "", Error = r.Error, Milliseconds = r.Milliseconds,
                InputTokens = r.InputTokens, OutputTokens = r.OutputTokens, CacheReadTokens = r.CacheReadTokens, CacheWriteTokens = r.CacheWriteTokens,
                Model = r.Model ?? req.Model,
            };
        }
    }

    /// <summary>
    /// A stand-in for tests (--fake-orders, only with --dev-auth): FakeSalvoTranslator's keyword reading, never Claude.
    /// Answers in about 50 ms; words with "delay=N" wait N seconds first (to check the grace window). Every call reports
    /// FakeSalvoTranslator's made-up token use at Sonnet prices, so the daily budget can be checked without spending.
    /// </summary>
    public sealed class FakeGunners : ISalvoTranslator
    {
        public async Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();
            Match m = Regex.Match(req.Words ?? "", @"delay=(\d+(?:\.\d+)?)");
            double delay = m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0.05;
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(delay, 30)), ct);
            SalvoTranslation t = FakeSalvoTranslator.Translate(req);
            t.Model = AiPricing.FallbackModel;
            t.Milliseconds = sw.ElapsedMilliseconds;
            return t;
        }
    }
}
