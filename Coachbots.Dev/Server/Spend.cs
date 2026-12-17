using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Coachbots.Coach;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// What the server has spent on Claude today, for all players together, and the daily cap (designer 2026-12-16: $5).
    /// Every order translation and code rewrite asks <see cref="TryBegin"/> first: when today's spend, plus an estimate
    /// for the calls still running, has reached the cap, it is refused until the next day. A call's real cost is added by
    /// <see cref="Finish"/> from its token counts (AiPricing). Totals per day are kept in data/spend.json, so a restart
    /// doesn't reset the day. My call: the day changes at local midnight of the server machine, and a call that finishes
    /// after midnight counts in the new day.
    /// </summary>
    public sealed class SpendTracker
    {
        public const string Order = "order", Rewrite = "rewrite", Gunner = "gunner", Corner = "corner";
        /// <summary>What players are told when the cap is reached.</summary>
        public const string UsedUp = "the server's AI budget for today is used up, back tomorrow";
        /// <summary>Held against the cap while a call is running (its real cost is only known afterwards).</summary>
        public const decimal OrderEstimate = 0.01m, RewriteEstimate = 0.15m;
        private const int DaysKept = 90;
        private static readonly int[] WarnAt = { 50, 80, 100 };
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };

        public sealed class KindTotal
        {
            public int Calls { get; set; }
            public decimal Dollars { get; set; }
        }

        public sealed class Day
        {
            public string Date { get; set; } = "";
            public decimal Dollars { get; set; }
            public int Calls { get; set; }
            /// <summary>Requests turned away because the cap was reached.</summary>
            public int Refused { get; set; }
            public Dictionary<string, KindTotal> ByKind { get; set; } = new Dictionary<string, KindTotal>();
            /// <summary>The cap warnings (percent) already logged this day.</summary>
            public List<int> Warned { get; set; } = new List<int>();
        }

        private sealed class Saved
        {
            public Dictionary<string, Day> Days { get; set; } = new Dictionary<string, Day>();
        }

        private readonly object _lock = new object();
        private readonly string _file;
        private readonly ILogger _log;
        private readonly Func<DateTime> _now;
        private readonly Saved _saved;
        private readonly HashSet<string> _unknownModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _refusedUsers = new HashSet<string>();
        private string _refusedDate = "";
        private decimal _held;

        /// <summary>Dollars per day for everyone together. Zero or less refuses everything.</summary>
        public decimal Cap { get; }

        public SpendTracker(string dataDir, decimal cap, ILogger log, Func<DateTime> now = null)
        {
            Cap = cap; _log = log; _now = now ?? (() => DateTime.Now);
            Directory.CreateDirectory(dataDir);
            _file = Path.Combine(dataDir, "spend.json");
            try { _saved = File.Exists(_file) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file), Json) ?? new Saved() : new Saved(); }
            catch (Exception e) when (e is JsonException || e is IOException)
            {
                // My call: an unreadable file is set aside and the day starts from zero, rather than the server not starting.
                _log.LogError("Couldn't read {File} ({Message}); starting today's AI spend from zero", _file, e.Message);
                try { File.Move(_file, _file + ".bad", true); } catch (IOException) { }
                _saved = new Saved();
            }
            Day d = Today();
            _log.LogInformation("AI budget: ${Cap} a day for all players; ${Spent} spent so far today ({Date}, {Calls} calls)", Money(Cap), Money(d.Dollars), d.Date, d.Calls);
            if (Cap <= 0) _log.LogWarning("The daily AI cap is {Cap}: every live order and code rewrite will be refused", Money(Cap));
        }

        public static string Money(decimal d) => d.ToString("0.00##", CultureInfo.InvariantCulture);

        /// <summary>Under the lock: today's totals, starting a new day when the date has changed.</summary>
        private Day Today()
        {
            string date = _now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!_saved.Days.TryGetValue(date, out Day d))
            {
                _saved.Days[date] = d = new Day { Date = date };
                foreach (string old in _saved.Days.Keys.OrderByDescending(k => k, StringComparer.Ordinal).Skip(DaysKept).ToList()) _saved.Days.Remove(old);
            }
            return d;
        }

        private static decimal EstimateOf(string kind) => kind == Rewrite ? RewriteEstimate : OrderEstimate;

        /// <summary>
        /// Asks to make one call. False when today's budget is used up (say <see cref="UsedUp"/> to the player). When true,
        /// <paramref name="held"/> is kept against the cap until <see cref="Finish"/> or <see cref="Cancel"/>.
        /// </summary>
        public bool TryBegin(string kind, string user, out decimal held)
        {
            lock (_lock)
            {
                Day d = Today();
                if (d.Dollars + _held >= Cap)
                {
                    held = 0m;
                    d.Refused++; // saved with the next call that is made
                    // One log line per player and kind per day (the count is in the status), so a player who keeps trying can't flood the log.
                    if (_refusedDate != d.Date) { _refusedDate = d.Date; _refusedUsers.Clear(); }
                    if (_refusedUsers.Add(kind + "|" + user))
                        _log.LogInformation("AI {Kind} refused for {User}: today's budget is used up (${Spent} of ${Cap})", kind, user, Money(d.Dollars), Money(Cap));
                    return false;
                }
                held = EstimateOf(kind);
                _held += held;
                return true;
            }
        }

        /// <summary>The call wasn't made after all.</summary>
        public void Cancel(decimal held)
        {
            lock (_lock) _held = Math.Max(0m, _held - held);
        }

        /// <summary>The call is over: its estimate is released and its real cost added to today. Returns the cost.</summary>
        public decimal Finish(string kind, decimal held, string model, long inputTokens, long outputTokens, long cacheReadTokens, long cacheWriteTokens,
            string user, string room, long milliseconds, bool ok)
        {
            lock (_lock)
            {
                _held = Math.Max(0m, _held - held);
                if (!AiPricing.Knows(model) && _unknownModels.Add(model ?? ""))
                    _log.LogWarning("No prices for model '{Model}': counting its calls at {Fallback} prices", model, AiPricing.FallbackModel);
                decimal cost = AiPricing.Cost(model, inputTokens, outputTokens, cacheReadTokens, cacheWriteTokens);
                Day d = Today();
                d.Dollars += cost;
                d.Calls++;
                if (!d.ByKind.TryGetValue(kind, out KindTotal k)) d.ByKind[kind] = k = new KindTotal();
                k.Calls++;
                k.Dollars += cost;
                _log.LogInformation("AI {Kind} for {User} in room {Room}: ${Cost} in {Ms} ms, {Result} ({In} in, {Out} out, {CacheRead} cache read, {CacheWrite} cache write, {Model}); today ${Spent} of ${Cap}",
                    kind, user, room, Money(cost), milliseconds, ok ? "ok" : "failed", inputTokens, outputTokens, cacheReadTokens, cacheWriteTokens, model, Money(d.Dollars), Money(Cap));
                if (Cap > 0)
                    foreach (int percent in WarnAt)
                        if (d.Dollars * 100m >= Cap * percent && !d.Warned.Contains(percent))
                        {
                            d.Warned.Add(percent);
                            _log.LogWarning(percent >= 100
                                    ? "AI spend today has reached the daily cap (${Spent} of ${Cap}, {Percent}%): live orders and rewrites are refused until tomorrow"
                                    : "AI spend today is ${Spent} of the ${Cap} daily cap (past {Percent}%)",
                                Money(d.Dollars), Money(Cap), percent);
                        }
                Save();
                return cost;
            }
        }

        private void Save()
        {
            try
            {
                string tmp = _file + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_saved, Json));
                File.Move(tmp, _file, true);
            }
            catch (IOException e) { _log.LogError("Couldn't save {File}: {Message}", _file, e.Message); }
        }

        /// <summary>Today's totals (a copy) and what is held for running calls.</summary>
        public (Day day, decimal held) Status()
        {
            lock (_lock)
            {
                Day d = Today();
                return (new Day
                {
                    Date = d.Date, Dollars = d.Dollars, Calls = d.Calls, Refused = d.Refused, Warned = d.Warned.ToList(),
                    ByKind = d.ByKind.ToDictionary(kv => kv.Key, kv => new KindTotal { Calls = kv.Value.Calls, Dollars = kv.Value.Dollars }),
                }, _held);
            }
        }
    }
}
