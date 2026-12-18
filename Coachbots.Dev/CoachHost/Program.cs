using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Coach;

namespace Coachbots.CoachHost
{
    /// <summary>
    /// The helper process the game talks to. One JSON object per line on stdin, one per line on stdout.
    ///
    ///   {"id":"1","op":"coach","botName":"...","code":"...","summary":"...","note":"...","previousNotes":[...],"model":"...","effort":"high"}
    ///   {"id":"2","op":"compile","code":"..."}
    ///   {"id":"3","op":"sample","name":"Skirmisher"}
    ///   {"id":"4","op":"cancel","target":"1"}
    ///   {"id":"5","op":"status"}
    ///   {"id":"6","op":"order","botName":"...","note":"...","summary":"situation","stance":"...","preferredRange":0,...}
    ///
    /// Replies: {"id":..,"type":"progress","text":..} while working, then {"id":..,"type":"result",...}.
    /// It never prints or stores credentials; "status" only says whether any were found.
    /// </summary>
    public static class Program
    {
        private static readonly object WriteLock = new object();
        private static readonly ConcurrentDictionary<string, CancellationTokenSource> Running = new ConcurrentDictionary<string, CancellationTokenSource>();
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, IncludeFields = true };
        private static BotAuthor _author;
        private static OrderTranslator _orders;
        private static SalvoGunnerTranslator _gunner;
        private static PunchCornerTranslator _corner, _between;

        public static async Task<int> Main()
        {
            Console.InputEncoding = new UTF8Encoding(false);
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(stdout);

            var tasks = new List<Task>();
            string line;
            while ((line = await Console.In.ReadLineAsync()) != null)
            {
                line = line.TrimStart((char)0xFEFF); // a byte-order mark some shells prepend when piping
                if (string.IsNullOrWhiteSpace(line)) continue;
                Request req;
                try { req = JsonSerializer.Deserialize<Request>(line, Json); }
                catch (Exception e) { Send(new Reply { Id = "", Type = "result", Ok = false, Error = "Bad request: " + e.Message }); continue; }
                tasks.Add(Task.Run(() => Handle(req)));
                tasks.RemoveAll(t => t.IsCompleted);
            }
            foreach (var cts in Running.Values) cts.Cancel();
            await Task.WhenAll(tasks);
            return 0;
        }

        private static async Task Handle(Request req)
        {
            try
            {
                switch (req.Op)
                {
                    case "status":
                        Send(new Reply
                        {
                            Id = req.Id, Type = "result", Ok = true,
                            HasCredentials = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")) ||
                                             !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_AUTH_TOKEN")),
                        });
                        break;

                    case "sample":
                        Send(new Reply { Id = req.Id, Type = "result", Ok = true, Code = BotSources.Sample(req.Name) });
                        break;

                    case "compile":
                    {
                        CompileResult cr = BotCompiler.Compile(req.Code);
                        Send(new Reply
                        {
                            Id = req.Id, Type = "result", Ok = cr.Success, Code = req.Code, CompileErrors = cr.Errors,
                            AssemblyBase64 = cr.Success ? Convert.ToBase64String(cr.Assembly) : null, BotTypeName = cr.BotTypeName,
                            Error = cr.Success ? null : "The code didn't compile.",
                        });
                        break;
                    }

                    case "cancel":
                        if (req.Target != null && Running.TryGetValue(req.Target, out var c)) c.Cancel();
                        break;

                    case "coach":
                    {
                        var cts = new CancellationTokenSource();
                        Running[req.Id] = cts;
                        try
                        {
                            _author ??= new BotAuthor();
                            var cr = new CoachRequest
                            {
                                BotName = req.BotName ?? "Bot", Code = req.Code ?? "", MatchSummary = req.Summary, CoachNote = req.Note,
                                PreviousNotes = req.PreviousNotes ?? new List<string>(),
                            };
                            if (!string.IsNullOrEmpty(req.Model)) cr.Model = req.Model;
                            if (!string.IsNullOrEmpty(req.Effort)) cr.Effort = req.Effort;
                            CoachResult r = await _author.RewriteAsync(cr, text => Send(new Reply { Id = req.Id, Type = "progress", Text = text }), cts.Token);
                            Send(new Reply
                            {
                                Id = req.Id, Type = "result", Ok = r.Success, Code = r.Code, Changes = r.Changes, Error = r.Error,
                                CompileErrors = r.CompileErrors, Attempts = r.Attempts, BotTypeName = r.BotTypeName,
                                AssemblyBase64 = r.Success ? Convert.ToBase64String(r.Assembly) : null,
                                InputTokens = r.InputTokens, OutputTokens = r.OutputTokens, CacheReadTokens = r.CacheReadTokens, CacheWriteTokens = r.CacheWriteTokens,
                            });
                        }
                        finally { Running.TryRemove(req.Id, out _); }
                        break;
                    }

                    case "order":
                    {
                        _orders ??= new OrderTranslator();
                        var or = new OrderRequest
                        {
                            Robot = req.BotName ?? "Robot", Note = req.Note ?? "", Situation = req.Summary,
                            Current = new OrderSet
                            {
                                Stance = req.Stance ?? "bot_decides", PreferredRange = req.PreferredRange, Flank = req.Flank ?? "bot_decides",
                                Cover = req.Cover ?? "bot_decides", RetreatBelow = req.RetreatBelow, TargetPart = req.TargetPart ?? "none",
                                Pickups = req.Pickups ?? "bot_decides",
                                RepairFirst = req.RepairFirst ?? "bot_decides", Zone = req.Zone ?? "bot_decides", Energy = req.Energy ?? "even",
                            },
                        };
                        if (!string.IsNullOrEmpty(req.Model)) or.Model = req.Model;
                        if (!string.IsNullOrEmpty(req.Effort)) or.Effort = req.Effort;
                        OrderResult o = await _orders.TranslateAsync(or);
                        Send(new Reply
                        {
                            Id = req.Id, Type = "result", Ok = o.Success, Error = o.Error, Text = o.Reply,
                            Stance = o.Orders?.Stance, PreferredRange = o.Orders?.PreferredRange ?? 0f, Flank = o.Orders?.Flank,
                            Cover = o.Orders?.Cover, RetreatBelow = o.Orders?.RetreatBelow ?? 0f, TargetPart = o.Orders?.TargetPart,
                            Pickups = o.Orders?.Pickups, RepairFirst = o.Orders?.RepairFirst, Zone = o.Orders?.Zone, Energy = o.Orders?.Energy,
                            Milliseconds = o.Milliseconds,
                            InputTokens = o.InputTokens, OutputTokens = o.OutputTokens,
                        });
                        break;
                    }

                    case "salvo":
                    {
                        // SALVO's AI gunner: note = the radio message the game wrote (SalvoRadioText), angle/power = the aim before it.
                        _gunner ??= new SalvoGunnerTranslator();
                        SalvoRadioResult g = await _gunner.TranslateAsync(req.Note ?? "", req.Angle, req.Power,
                            string.IsNullOrEmpty(req.Model) ? "claude-sonnet-5-5" : req.Model, string.IsNullOrEmpty(req.Effort) ? "low" : req.Effort);
                        Send(new Reply
                        {
                            Id = req.Id, Type = "result", Ok = g.Success, Error = g.Error, Text = g.Reply, Angle = g.Angle, Power = g.Power,
                            Milliseconds = g.Milliseconds, InputTokens = g.InputTokens, OutputTokens = g.OutputTokens,
                            CacheReadTokens = g.CacheReadTokens, CacheWriteTokens = g.CacheWriteTokens,
                        });
                        break;
                    }

                    case "punch":
                    case "punch-break":
                    {
                        // Punch!'s corner: note = the message the game wrote (PunchVoice.Describe, or PunchCorner.DescribeBreak
                        // for the talk on the stool between rounds).
                        bool between = req.Op == "punch-break";
                        PunchCornerTranslator tr = between ? (_between ??= new PunchCornerTranslator(between: true)) : (_corner ??= new PunchCornerTranslator());
                        PunchCornerResult pc = await tr.TranslateAsync(req.Note ?? "",
                            string.IsNullOrEmpty(req.Model) ? "claude-sonnet-5-5" : req.Model, string.IsNullOrEmpty(req.Effort) ? "low" : req.Effort);
                        Send(new Reply
                        {
                            Id = req.Id, Type = "result", Ok = pc.Success, Error = pc.Error,
                            Guard = pc.Guard, Aggression = pc.Aggression, PunchTarget = pc.Target, Range = pc.Range, Tempo = pc.Tempo, Focus = pc.Focus, HeadMove = pc.Head, Dirty = pc.Dirty, Foul = pc.Foul, Complain = pc.Complain, Showboat = pc.Showboat, Combo = pc.Combo, Pattern = pc.Pattern,
                            GetUpAt = pc.GetUpAt, ReplyId = pc.Reply, Say = pc.Say, SayPhonemes = pc.Phonemes,
                            Milliseconds = pc.Milliseconds, InputTokens = pc.InputTokens, OutputTokens = pc.OutputTokens,
                            CacheReadTokens = pc.CacheReadTokens, CacheWriteTokens = pc.CacheWriteTokens,
                        });
                        break;
                    }

                    default:
                        Send(new Reply { Id = req.Id, Type = "result", Ok = false, Error = "Unknown op: " + req.Op });
                        break;
                }
            }
            catch (Exception e)
            {
                Send(new Reply { Id = req.Id, Type = "result", Ok = false, Error = e.GetType().Name + ": " + e.Message });
            }
        }

        private static void Send(Reply r)
        {
            string json = JsonSerializer.Serialize(r, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
            lock (WriteLock) Console.Out.WriteLine(json);
        }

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
            public string Model { get; set; }
            public string Effort { get; set; }
            public string Stance { get; set; }
            public float PreferredRange { get; set; }
            public string Flank { get; set; }
            public string Cover { get; set; }
            public float RetreatBelow { get; set; }
            public string TargetPart { get; set; }
            public string Pickups { get; set; }
            /// <summary>Orders in force: repair priority ("treads"...), zone policy ("contest"...), energy routing ("guns"...).</summary>
            public string RepairFirst { get; set; }
            public string Zone { get; set; }
            public string Energy { get; set; }
            public float Angle { get; set; }
            public float Power { get; set; }
        }

        private sealed class Reply
        {
            public float Angle { get; set; }
            public float Power { get; set; }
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
            /// <summary>New repair priority and zone policy; energy is a routing to switch to, or "keep".</summary>
            public string RepairFirst { get; set; }
            public string Zone { get; set; }
            public string Energy { get; set; }
            public long Milliseconds { get; set; }
        }
    }
}
