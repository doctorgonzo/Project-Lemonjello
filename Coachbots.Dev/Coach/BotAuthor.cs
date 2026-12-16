using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace Coachbots.Coach
{
    public sealed class CoachRequest
    {
        /// <summary>Display name of the bot being coached, e.g. "Skirmisher v2".</summary>
        public string BotName;
        /// <summary>The bot's current source, one complete file.</summary>
        public string Code;
        /// <summary>Report on the last match from this bot's point of view (MatchSummary.Build). May be empty.</summary>
        public string MatchSummary;
        /// <summary>What the coach typed.</summary>
        public string CoachNote;
        /// <summary>Earlier notes for this bot, oldest first, for context.</summary>
        public List<string> PreviousNotes = new List<string>();
        public string Model = "claude-opus-5-5";
        /// <summary>low, medium, high, xhigh or max.</summary>
        public string Effort = "medium";
    }

    public sealed class CoachResult
    {
        public bool Success;
        /// <summary>The new source. Set whenever the AI answered, even if it didn't compile.</summary>
        public string Code;
        /// <summary>The AI's plain-language list of changes for the coach.</summary>
        public string Changes;
        public byte[] Assembly;
        public string BotTypeName;
        /// <summary>What went wrong, for the coach, when Success is false.</summary>
        public string Error;
        /// <summary>Compiler and sandbox messages from the last attempt.</summary>
        public List<string> CompileErrors = new List<string>();
        public int Attempts;
        public long InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens;
    }

    /// <summary>
    /// Asks Claude to rewrite a bot from a coach's note, compiles the answer in the sandbox, and
    /// sends compile errors back for a fix (a few rounds at most). Credentials come from the
    /// environment (ANTHROPIC_API_KEY, or a profile from `ant auth login`); nothing is stored here.
    /// </summary>
    public sealed class BotAuthor
    {
        public const int MaxAttempts = 3;
        private const int MaxTokens = 32000;

        private readonly AnthropicClient _client;
        private readonly string _systemPrompt;

        public BotAuthor()
        {
            _client = new AnthropicClient { Timeout = TimeSpan.FromMinutes(10) };
            _systemPrompt = BotSources.Resource("Prompts/system.md").Replace("{{API}}", BotSources.ApiReference().TrimEnd());
        }

        public async Task<CoachResult> RewriteAsync(CoachRequest req, Action<string> progress, CancellationToken ct = default)
        {
            var result = new CoachResult();
            var messages = new List<BetaMessageParam> { new BetaUserMessageParam { Content = FirstMessage(req) } };

            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                result.Attempts = attempt;
                progress?.Invoke(attempt == 1 ? "Writing new code" : $"Fixing compile errors (try {attempt} of {MaxAttempts})");

                BetaMessage resp;
                try
                {
                    resp = await _client.Beta.Messages.Create(new MessageCreateParams
                    {
                        Model = req.Model,
                        MaxTokens = MaxTokens,
                        Betas = ["server-side-fallback-2026-07-01"],
                        Fallbacks = new Default(),
                        System = new List<BetaTextBlockParam>
                        {
                            new() { Text = _systemPrompt, CacheControl = new BetaCacheControlEphemeral() },
                        },
                        Thinking = new BetaThinkingConfigAdaptive(),
                        OutputConfig = new BetaOutputConfig { Effort = ParseEffort(req.Effort) },
                        Messages = messages,
                    }, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { result.Error = "Cancelled."; return result; }
                catch (AnthropicUnauthorizedException) { result.Error = "The API key was rejected (401). Check ANTHROPIC_API_KEY, then restart Unity."; return result; }
                catch (AnthropicForbiddenException e) { result.Error = "The API key isn't allowed to do this (403): " + e.Message; return result; }
                catch (AnthropicRateLimitException) { result.Error = "Rate limited by the API. Wait a moment and try again."; return result; }
                catch (AnthropicBadRequestException e) { result.Error = "The API refused the request (400): " + e.Message; return result; }
                catch (AnthropicOverloadedException) { result.Error = "The API is overloaded right now. Try again shortly."; return result; }
                catch (AnthropicServiceException e) { result.Error = "API error: " + e.Message; return result; }
                catch (AnthropicIOException e) { result.Error = "Couldn't reach the API: " + e.Message; return result; }
                catch (TaskCanceledException) { result.Error = "The API call timed out."; return result; }
                catch (InvalidOperationException e) when (e.Message.IndexOf("api key", StringComparison.OrdinalIgnoreCase) >= 0 || e.Message.IndexOf("credential", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    result.Error = "No API credentials found. Set ANTHROPIC_API_KEY (or run `ant auth login`), then restart Unity.";
                    return result;
                }

                if (resp.Usage != null)
                {
                    result.InputTokens += resp.Usage.InputTokens;
                    result.OutputTokens += resp.Usage.OutputTokens;
                    result.CacheReadTokens += resp.Usage.CacheReadInputTokens ?? 0;
                    result.CacheWriteTokens += resp.Usage.CacheCreationInputTokens ?? 0;
                }

                string stop = resp.StopReason?.ToString() ?? "";
                if (stop.Contains("refusal"))
                {
                    result.Error = "The AI declined to write this code. Try rewording the note.";
                    return result;
                }

                string text = string.Concat(resp.Content.Select(b => b.TryPickText(out BetaTextBlock t) ? t.Text : ""));
                messages.Add(new BetaAssistantMessageParam { Content = resp.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList() });

                string code = ExtractCode(text);
                string changes = ExtractChanges(text);
                if (changes != null) result.Changes = changes;

                if (code == null)
                {
                    bool cutOff = stop.Contains("max_tokens");
                    result.CompileErrors = new List<string> { cutOff ? "The reply was cut off before the code block ended." : "The reply had no ```csharp code block." };
                    messages.Add(new BetaUserMessageParam
                    {
                        Content = cutOff
                            ? "Your reply was cut off. Send the complete file again in one ```csharp block, more compact if needed, with a short <changes> block first."
                            : "Your reply had no ```csharp code block. Reply again in the required format: a <changes> block, then the complete file in one ```csharp block.",
                    });
                    continue;
                }

                result.Code = code;
                progress?.Invoke("Compiling in the sandbox");
                CompileResult cr = BotCompiler.Compile(code);
                result.CompileErrors = cr.Errors;
                string chassisProblem = cr.Success ? ChassisProblem(req.Code, code) : null;
                if (chassisProblem != null)
                {
                    result.CompileErrors = new List<string> { chassisProblem };
                    messages.Add(new BetaUserMessageParam
                    {
                        Content = chassisProblem + "\n\nSend the complete corrected file, in the same format (<changes> block, then one ```csharp block). Keep the coach's requested behavior.",
                    });
                    continue;
                }
                if (cr.Success)
                {
                    result.Success = true;
                    result.Assembly = cr.Assembly;
                    result.BotTypeName = cr.BotTypeName;
                    return result;
                }

                messages.Add(new BetaUserMessageParam
                {
                    Content = "The game couldn't use that code. The compiler and sandbox said:\n\n" +
                              string.Join("\n", cr.Errors) +
                              "\n\nFix these and send the complete corrected file, in the same format (<changes> block, then one ```csharp block). Keep the coach's requested behavior.",
                });
            }

            result.Error = $"The AI's code still didn't compile after {MaxAttempts} tries.";
            return result;
        }

        private static string FirstMessage(CoachRequest req)
        {
            var sb = new StringBuilder();
            sb.Append("<chassis>").Append(DeclaredChassis(req.Code)).Append("</chassis>\n\n");
            sb.Append("<current_code bot=\"").Append(req.BotName).Append("\">\n").Append(req.Code.Trim()).Append("\n</current_code>\n\n");
            if (!string.IsNullOrWhiteSpace(req.MatchSummary))
                sb.Append("<last_match>\n").Append(req.MatchSummary.Trim()).Append("\n</last_match>\n\n");
            if (req.PreviousNotes != null && req.PreviousNotes.Count > 0)
            {
                sb.Append("<earlier_notes>\n");
                foreach (string n in req.PreviousNotes) sb.Append("- ").Append(n.Trim()).Append('\n');
                sb.Append("</earlier_notes>\n\n");
            }
            sb.Append("<coach_note>\n").Append(string.IsNullOrWhiteSpace(req.CoachNote) ? "(No note. Improve the robot based on the last match.)" : req.CoachNote.Trim()).Append("\n</coach_note>\n\n");
            sb.Append("Rewrite the bot to follow the coach's note.");
            return sb.ToString();
        }

        private static readonly Regex ChassisDecl = new Regex(@"ChassisType\s+Chassis\b[^;]*?ChassisType\.(\w+)", RegexOptions.Singleline);

        /// <summary>The chassis a bot's source declares (its IChassisChoice.Chassis), or "Standard" if none.</summary>
        public static string DeclaredChassis(string code)
        {
            Match m = ChassisDecl.Match(code ?? "");
            return m.Success ? m.Groups[1].Value : "Standard";
        }

        /// <summary>
        /// A robot keeps the chassis it was built on. Returns what's wrong if the new code declares a
        /// different one (or drops the declaration), else null.
        /// </summary>
        public static string ChassisProblem(string oldCode, string newCode)
        {
            string was = DeclaredChassis(oldCode), now = DeclaredChassis(newCode);
            if (was == now) return null;
            return was == "Standard"
                ? $"This robot is built on the Standard chassis, but the new code declares ChassisType.{now}. The chassis can't change: remove the IChassisChoice declaration."
                : $"This robot is built on the {was} chassis, but the new code declares {now}. The chassis can't change: keep `IChassisChoice` with `public ChassisType Chassis => ChassisType.{was};` and write the code for that chassis.";
        }

        private static readonly Regex CodeBlock = new Regex(@"```(?:csharp|cs|c#)?[ \t]*\r?\n(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        private static readonly Regex ChangesBlock = new Regex(@"<changes>(.*?)</changes>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        /// <summary>The longest fenced code block (the full file), or null.</summary>
        public static string ExtractCode(string text)
        {
            var blocks = CodeBlock.Matches(text).Select(m => m.Groups[1].Value).Where(c => c.Contains("IBot")).ToList();
            return blocks.Count == 0 ? null : blocks.OrderByDescending(b => b.Length).First().Trim() + "\n";
        }

        public static string ExtractChanges(string text)
        {
            Match m = ChangesBlock.Match(text);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        internal static Effort ParseEffort(string effort)
        {
            switch ((effort ?? "").ToLowerInvariant())
            {
                case "low": return Effort.Low;
                case "medium": return Effort.Medium;
                case "xhigh": return Effort.Xhigh;
                case "max": return Effort.Max;
                default: return Effort.High;
            }
        }
    }
}
