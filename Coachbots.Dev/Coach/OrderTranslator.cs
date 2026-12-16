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
    /// <summary>Live orders as plain strings and numbers, the way they travel between the game and the helper.</summary>
    public sealed class OrderSet
    {
        public string Stance = "bot_decides";
        public float PreferredRange;
        public string Flank = "bot_decides";
        public string Cover = "bot_decides";
        public float RetreatBelow;
        public string TargetPart = "none";
        public string Pickups = "bot_decides";
        public string RepairFirst = "bot_decides";
        public string Zone = "bot_decides";
        /// <summary>Energy routing: "even", "guns", "engine", "armor", or "keep" (no change). In a request: the routing in force.</summary>
        public string Energy = "keep";
    }

    public sealed class OrderRequest
    {
        /// <summary>The robot's name and chassis, e.g. "Skirmisher v2 (Standard chassis, usual range 450)".</summary>
        public string Robot;
        /// <summary>What the coach said, typed or dictated.</summary>
        public string Note;
        /// <summary>Orders in force now.</summary>
        public OrderSet Current = new OrderSet();
        /// <summary>A few lines on the match right now (time, integrity, distance to the enemy...).</summary>
        public string Situation;
        public string Model = "claude-sonnet-5-5";
        public string Effort = "low";
    }

    public sealed class OrderResult
    {
        public bool Success;
        public OrderSet Orders;
        /// <summary>The robot's spoken acknowledgement.</summary>
        public string Reply;
        public string Error;
        public long Milliseconds;
        public long InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens;
        /// <summary>The model that was asked (for pricing the call).</summary>
        public string Model;
    }

    /// <summary>
    /// Turns a coach's mid-match words into live orders with one quick model call (Claude Sonnet 5.5, thinking off,
    /// low effort, as the designer chose). The answer is validated field by field; anything unrecognized keeps
    /// its current value. Credentials come from the environment, as for BotAuthor.
    /// </summary>
    public sealed class OrderTranslator
    {
        private readonly AnthropicClient _client;
        private readonly string _systemPrompt;

        public OrderTranslator()
        {
            _client = new AnthropicClient { Timeout = TimeSpan.FromSeconds(30) };
            _systemPrompt = BotSources.Resource("Prompts/orders.md");
        }

        public async Task<OrderResult> TranslateAsync(OrderRequest req, CancellationToken ct = default)
        {
            var result = new OrderResult { Model = req.Model };
            var sw = Stopwatch.StartNew();
            string user =
                $"Robot: {req.Robot}\n" +
                $"Current orders: {JsonSerializer.Serialize(req.Current, Json)}\n" +
                (string.IsNullOrWhiteSpace(req.Situation) ? "" : $"Situation:\n{req.Situation.Trim()}\n") +
                $"\nThe coach says: \"{(req.Note ?? "").Trim()}\"";

            BetaMessage resp;
            try
            {
                resp = await _client.Beta.Messages.Create(new MessageCreateParams
                {
                    Model = req.Model,
                    MaxTokens = 400,
                    System = new System.Collections.Generic.List<BetaTextBlockParam>
                    {
                        new() { Text = _systemPrompt, CacheControl = new BetaCacheControlEphemeral() },
                    },
                    Thinking = new BetaThinkingConfigBetweenTools(),
                    OutputConfig = new BetaOutputConfig { Effort = BotAuthor.ParseEffort(req.Effort) },
                    Messages = [new BetaUserMessageParam { Content = user }],
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { result.Error = "Cancelled."; return result; }
            catch (AnthropicUnauthorizedException) { result.Error = "The API key was rejected (401)."; return result; }
            catch (AnthropicRateLimitException) { result.Error = "Rate limited. Try again in a moment."; return result; }
            catch (AnthropicBadRequestException e) { result.Error = "The API refused the request (400): " + e.Message; return result; }
            catch (AnthropicOverloadedException) { result.Error = "The API is overloaded. Try again."; return result; }
            catch (AnthropicServiceException e) { result.Error = "API error: " + e.Message; return result; }
            catch (AnthropicIOException e) { result.Error = "Couldn't reach the API: " + e.Message; return result; }
            catch (TaskCanceledException) { result.Error = "The order call timed out."; return result; }
            catch (InvalidOperationException e) when (e.Message.IndexOf("api key", StringComparison.OrdinalIgnoreCase) >= 0 || e.Message.IndexOf("credential", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                result.Error = "No API credentials found. Set ANTHROPIC_API_KEY, then restart Unity.";
                return result;
            }
            finally { result.Milliseconds = sw.ElapsedMilliseconds; }

            if (resp.Usage != null)
            {
                result.InputTokens = resp.Usage.InputTokens; result.OutputTokens = resp.Usage.OutputTokens;
                result.CacheReadTokens = resp.Usage.CacheReadInputTokens ?? 0; result.CacheWriteTokens = resp.Usage.CacheCreationInputTokens ?? 0;
            }
            if ((resp.StopReason?.ToString() ?? "").Contains("refusal")) { result.Error = "The AI declined that order. Try rewording it."; return result; }

            string text = string.Concat(resp.Content.Select(b => b.TryPickText(out BetaTextBlock t) ? t.Text : ""));
            if (!Parse(text, req.Current, out OrderSet orders, out string reply)) { result.Error = "Couldn't read the AI's answer as orders."; return result; }
            result.Success = true;
            result.Orders = orders;
            result.Reply = reply;
            return result;
        }

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        private static readonly string[] Stances = { "bot_decides", "aggressive", "balanced", "cautious" };
        private static readonly string[] Flanks = { "bot_decides", "left", "right" };
        private static readonly string[] Covers = { "bot_decides", "hug_cover", "fight_in_open", "blast_cover" };
        private static readonly string[] Pickupss = { "bot_decides", "chase", "ignore" };
        private static readonly string[] Parts = { "none", "rear_hull", "front_hull", "tread_left", "tread_right", "main_gun", "machine_gun", "radar" };
        private static readonly string[] Repairs = { "bot_decides", "treads", "hull", "guns" };
        private static readonly string[] Zones = { "bot_decides", "contest", "ignore" };
        private static readonly string[] Energies = { "keep", "even", "guns", "engine", "armor" };

        /// <summary>Reads the model's JSON answer. Unknown or missing values keep the current orders. Public for tests.</summary>
        public static bool Parse(string text, OrderSet current, out OrderSet orders, out string reply)
        {
            orders = null; reply = "";
            if (string.IsNullOrEmpty(text)) return false;
            int a = text.IndexOf('{'), b = text.LastIndexOf('}');
            if (a < 0 || b <= a) return false;
            JsonElement root;
            try { root = JsonDocument.Parse(text.Substring(a, b - a + 1)).RootElement; }
            catch (JsonException) { return false; }
            if (root.ValueKind != JsonValueKind.Object) return false;

            current ??= new OrderSet();
            string Pick(string key, string[] allowed, string keep)
            {
                if (!root.TryGetProperty(key, out JsonElement v) || v.ValueKind != JsonValueKind.String) return keep;
                string s = v.GetString().Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
                return allowed.Contains(s) ? s : keep;
            }
            float Num(string key, float keep, float min, float max)
            {
                if (!root.TryGetProperty(key, out JsonElement v)) return keep;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && !double.IsNaN(d)) return Math.Clamp((float)d, min, max);
                if (v.ValueKind == JsonValueKind.String && float.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f)) return Math.Clamp(f, min, max);
                return keep;
            }

            orders = new OrderSet
            {
                Stance = Pick("stance", Stances, current.Stance),
                PreferredRange = Num("preferredRange", current.PreferredRange, 0f, 1800f),
                Flank = Pick("flank", Flanks, current.Flank),
                Cover = Pick("cover", Covers, current.Cover),
                RetreatBelow = Num("retreatBelow", current.RetreatBelow, 0f, 0.95f),
                TargetPart = Pick("targetPart", Parts, current.TargetPart),
                Pickups = Pick("pickups", Pickupss, current.Pickups),
                RepairFirst = Pick("repairFirst", Repairs, current.RepairFirst ?? "bot_decides"),
                Zone = Pick("zone", Zones, current.Zone ?? "bot_decides"),
                // Energy is a change, not a state: anything but a clear new routing keeps the one in force.
                Energy = Pick("energy", Energies, "keep"),
            };
            if (root.TryGetProperty("reply", out JsonElement r) && r.ValueKind == JsonValueKind.String) reply = r.GetString().Trim();
            if (reply.Length > 120) reply = reply.Substring(0, 120);
            return true;
        }
    }
}
