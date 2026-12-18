using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace Coachbots.Coach
{
    /// <summary>The boxer's reading of the coach's words, as plain wire names (the game validates them: PunchVoice.FromWire).</summary>
    public sealed class PunchCornerResult
    {
        public bool Success;
        public string Guard, Aggression, Target, Range, Tempo, Focus, Reply;
        /// <summary>Head movement (phase 9): still, move or weave.</summary>
        public string Head;
        /// <summary>Phase 10: how dirty (clean, sneaky, dirty), the foul to go for, and what the coach told the ref (empty: nothing).</summary>
        public string Dirty, Foul, Complain, Showboat;
        /// <summary>Combinations: mixed, singles or combos, and a called combination as punch names ("jab cross").</summary>
        public string Combo, Pattern;
        /// <summary>The fighter's one-sentence reading of the coach (its think-out-loud step; logged, not used).</summary>
        public string Read;
        /// <summary>Between rounds only: what the fighter answers out loud, and the same words as phonemes for its voice.</summary>
        public string Say, Phonemes;
        /// <summary>0-9, or -1 to leave it alone.</summary>
        public int GetUpAt = -1;
        public string Error;
        public long Milliseconds;
        public long InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens;
        public string Model;
    }

    /// <summary>
    /// Punch!'s corner: one quick Claude Sonnet 5.5 call (thinking off, low effort) turns what the coach shouted into
    /// the boxer's game plan and a reply picked from a fixed list. The game writes the whole message (PunchVoice.Describe:
    /// the fighter's state, its current plan and the words), so this class knows nothing about boxing. Credentials come
    /// from the environment.
    /// </summary>
    public sealed class PunchCornerTranslator
    {
        private readonly AnthropicClient _client;
        private readonly string _systemPrompt;

        private readonly bool _between;

        /// <param name="between">The between-rounds talk on the stool (op "punch-break": a spoken answer in its own words)
        /// rather than an order shouted in the round.</param>
        public PunchCornerTranslator(bool between = false)
        {
            _between = between;
            _client = new AnthropicClient { Timeout = TimeSpan.FromSeconds(15) };
            _systemPrompt = between ? BetweenPrompt : SystemPrompt;
        }

        public static string SystemPrompt => BotSources.Resource("Prompts/punch-corner.md");
        public static string BetweenPrompt => BotSources.Resource("Prompts/punch-between.md");

        public async Task<PunchCornerResult> TranslateAsync(string message, string model = "claude-sonnet-5-5", string effort = "low", CancellationToken ct = default)
        {
            var result = new PunchCornerResult { Model = model };
            var sw = Stopwatch.StartNew();
            BetaMessage resp;
            try
            {
                resp = await _client.Beta.Messages.Create(new MessageCreateParams
                {
                    Model = model,
                    MaxTokens = _between ? 600 : 350,
                    System = new System.Collections.Generic.List<BetaTextBlockParam>
                    {
                        new() { Text = _systemPrompt, CacheControl = new BetaCacheControlEphemeral() },
                    },
                    Thinking = new BetaThinkingConfigBetweenTools(),
                    OutputConfig = new BetaOutputConfig { Effort = BotAuthor.ParseEffort(effort) },
                    Messages = [new BetaUserMessageParam { Content = message }],
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { result.Error = "Cancelled."; return result; }
            catch (AnthropicUnauthorizedException) { result.Error = "The API key was rejected (401)."; return result; }
            catch (AnthropicRateLimitException) { result.Error = "Rate limited. Try again in a moment."; return result; }
            catch (AnthropicBadRequestException e) { result.Error = "The API refused the request (400): " + e.Message; return result; }
            catch (AnthropicOverloadedException) { result.Error = "The API is overloaded. Try again."; return result; }
            catch (AnthropicServiceException e) { result.Error = "API error: " + e.Message; return result; }
            catch (AnthropicIOException e) { result.Error = "Couldn't reach the API: " + e.Message; return result; }
            catch (TaskCanceledException) { result.Error = "The corner call timed out."; return result; }
            catch (InvalidOperationException e) when (e.Message.IndexOf("api key", StringComparison.OrdinalIgnoreCase) >= 0 || e.Message.IndexOf("credential", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                result.Error = "No API credentials found. Set ANTHROPIC_API_KEY.";
                return result;
            }
            finally { result.Milliseconds = sw.ElapsedMilliseconds; }

            if (resp.Usage != null)
            {
                result.InputTokens = resp.Usage.InputTokens; result.OutputTokens = resp.Usage.OutputTokens;
                result.CacheReadTokens = resp.Usage.CacheReadInputTokens ?? 0; result.CacheWriteTokens = resp.Usage.CacheCreationInputTokens ?? 0;
            }
            if ((resp.StopReason?.ToString() ?? "").Contains("refusal")) { result.Error = "The fighter didn't take that. Try rewording it."; return result; }

            string text = string.Concat(resp.Content.Select(b => b.TryPickText(out BetaTextBlock t) ? t.Text : ""));
            if (!Parse(text, result)) { result.Error = "Couldn't read the fighter's answer."; return result; }
            result.Success = true;
            return result;
        }

        /// <summary>
        /// Reads the model's JSON answer into wire names, unchecked (the game validates each against its own list, and
        /// anything unknown keeps the current plan). False if there's no JSON object at all. Public for tests.
        /// </summary>
        public static bool Parse(string text, PunchCornerResult into)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int a = text.IndexOf('{'), b = text.LastIndexOf('}');
            if (a < 0 || b <= a) return false;
            JsonElement root;
            try { root = JsonDocument.Parse(text.Substring(a, b - a + 1)).RootElement; }
            catch (JsonException) { return false; }
            if (root.ValueKind != JsonValueKind.Object) return false;

            string Str(string key)
            {
                if (!root.TryGetProperty(key, out JsonElement v) || v.ValueKind != JsonValueKind.String) return null;
                string s = v.GetString().Trim();
                return s.Length > 64 ? s.Substring(0, 64) : s;
            }
            into.Guard = Str("guard"); into.Aggression = Str("aggression"); into.Target = Str("target");
            into.Range = Str("range"); into.Tempo = Str("tempo"); into.Focus = Str("focus"); into.Reply = Str("reply"); into.Head = Str("head");
            into.Dirty = Str("dirty"); into.Foul = Str("foul"); into.Complain = Str("complain"); into.Showboat = Str("showboat");
            into.Combo = Str("combo"); into.Pattern = Str("pattern");
            string Long(string key, int max)
            {
                if (!root.TryGetProperty(key, out JsonElement v) || v.ValueKind != JsonValueKind.String) return null;
                string s = v.GetString().Trim();
                return s.Length > max ? s.Substring(0, max) : s;
            }
            into.Read = Long("read", 400);
            into.Say = Long("say", 160);
            into.Phonemes = Long("phonemes", 800);
            into.GetUpAt = -1;
            if (root.TryGetProperty("getUpAt", out JsonElement g))
            {
                if (g.ValueKind == JsonValueKind.Number && g.TryGetInt32(out int n)) into.GetUpAt = Math.Clamp(n, -1, 9);
                else if (g.ValueKind == JsonValueKind.String && int.TryParse(g.GetString(), out int m)) into.GetUpAt = Math.Clamp(m, -1, 9);
            }
            return true;
        }
    }
}
