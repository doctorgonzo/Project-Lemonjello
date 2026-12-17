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
    public sealed class SalvoRadioResult
    {
        public bool Success;
        public float Angle, Power;
        /// <summary>The gunner's radio reply.</summary>
        public string Reply = "";
        public string Error;
        public long Milliseconds;
        public long InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens;
        public string Model;
    }

    /// <summary>
    /// SALVO's AI gunner: one quick Claude Sonnet 5.5 call per player per volley (designer 2026-12-17), thinking off, low
    /// effort, like the arena's live orders. The fixed instructions are Prompts/salvo-gunner.md (cached); the message
    /// (gunner, aim, wind, last shot, the words) is written by Coachbots.Salvo.SalvoRadioText. Credentials come from the
    /// environment, as for the other Claude calls.
    /// </summary>
    public sealed class SalvoGunnerTranslator
    {
        private readonly AnthropicClient _client;
        private readonly string _systemPrompt;

        public SalvoGunnerTranslator()
        {
            _client = new AnthropicClient { Timeout = TimeSpan.FromSeconds(20) };
            _systemPrompt = SystemPrompt;
        }

        /// <summary>The fixed gunner instructions.</summary>
        public static string SystemPrompt => BotSources.Resource("Prompts/salvo-gunner.md");

        public async Task<SalvoRadioResult> TranslateAsync(string message, float angle, float power, string model = "claude-sonnet-5-5", string effort = "low", CancellationToken ct = default)
        {
            var result = new SalvoRadioResult { Model = model, Angle = angle, Power = power };
            var sw = Stopwatch.StartNew();
            BetaMessage resp;
            try
            {
                resp = await _client.Beta.Messages.Create(new MessageCreateParams
                {
                    Model = model,
                    MaxTokens = 300,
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
            catch (TaskCanceledException) { result.Error = "The gunner call timed out."; return result; }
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
            if ((resp.StopReason?.ToString() ?? "").Contains("refusal")) { result.Error = "The gunner declined that order. Try rewording it."; return result; }

            string text = string.Concat(resp.Content.Select(b => b.TryPickText(out BetaTextBlock t) ? t.Text : ""));
            if (!Parse(text, angle, power, out float na, out float np, out string reply)) { result.Error = "Couldn't read the gunner's answer."; return result; }
            result.Success = true;
            result.Angle = na; result.Power = np; result.Reply = reply;
            return result;
        }

        /// <summary>
        /// Reads the model's JSON answer. A missing or unreadable angle or power keeps the current one; values are clamped
        /// to 0-180 and 0-100. False if there's no JSON object at all. Public for tests.
        /// </summary>
        public static bool Parse(string text, float angle, float power, out float newAngle, out float newPower, out string reply)
        {
            newAngle = angle; newPower = power; reply = "";
            if (string.IsNullOrEmpty(text)) return false;
            int a = text.IndexOf('{'), b = text.LastIndexOf('}');
            if (a < 0 || b <= a) return false;
            JsonElement root;
            try { root = JsonDocument.Parse(text.Substring(a, b - a + 1)).RootElement; }
            catch (JsonException) { return false; }
            if (root.ValueKind != JsonValueKind.Object) return false;

            float Num(string key, float keep, float min, float max)
            {
                if (!root.TryGetProperty(key, out JsonElement v)) return keep;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && !double.IsNaN(d) && !double.IsInfinity(d)) return Math.Clamp((float)d, min, max);
                if (v.ValueKind == JsonValueKind.String && float.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) && !float.IsNaN(f) && !float.IsInfinity(f))
                    return Math.Clamp(f, min, max);
                return keep;
            }
            newAngle = Num("angle", angle, 0f, 180f);
            newPower = Num("power", power, 0f, 100f);
            if (root.TryGetProperty("reply", out JsonElement r) && r.ValueKind == JsonValueKind.String) reply = r.GetString().Trim();
            if (reply.Length > 140) reply = reply.Substring(0, 140);
            return true;
        }
    }
}
