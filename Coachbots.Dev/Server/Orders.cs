using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;

namespace Coachbots.Server
{
    /// <summary>What the order translator made of a player's words.</summary>
    public sealed class OrderOutcome
    {
        public bool Ok;
        public string Error = "";
        public CoachOrders Orders;
        /// <summary>An energy routing the words asked for, or null to leave it as it is (applied under its own cooldown).</summary>
        public EnergyMode? Energy;
        public string Reply = "";
        public int Milliseconds;
        /// <summary>What the call used, for the server's daily AI budget (SpendTracker).</summary>
        public string Model = AiPricing.FallbackModel;
        public long InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens;
    }

    /// <summary>Turns a player's words into live orders for their robot.</summary>
    public interface IOrderService
    {
        Task<OrderOutcome> Translate(string robot, string words, CoachOrders current, string situation, CancellationToken ct, EnergyMode energy = EnergyMode.Even);
    }

    /// <summary>
    /// The real translator: one quick Claude Sonnet 5.5 call per order (OrderTranslator, as in single-player). Runs on the
    /// server, so the API key never reaches a player's machine; it comes from ANTHROPIC_API_KEY in the server's environment.
    /// </summary>
    public sealed class ClaudeOrders : IOrderService
    {
        private readonly OrderTranslator _translator = new OrderTranslator();

        public async Task<OrderOutcome> Translate(string robot, string words, CoachOrders current, string situation, CancellationToken ct, EnergyMode energy = EnergyMode.Even)
        {
            current ??= CoachOrders.None;
            var req = new OrderRequest
            {
                Robot = robot, Note = words, Situation = situation,
                Current = new OrderSet
                {
                    Stance = OrderKeys.Stance(current.Stance), PreferredRange = current.PreferredRange, Flank = OrderKeys.Flank(current.Flank),
                    Cover = OrderKeys.Cover(current.Cover), RetreatBelow = current.RetreatBelow, TargetPart = OrderKeys.Part(current.TargetPart),
                    Pickups = OrderKeys.Pickups(current.Pickups), RepairFirst = OrderKeys.RepairFirst(current.RepairFirst), Zone = OrderKeys.Zone(current.Zone),
                    Energy = OrderKeys.Energy(energy),
                },
            };
            OrderResult r = await _translator.TranslateAsync(req, ct);
            var o = new OrderOutcome
            {
                Ok = r.Success, Error = r.Error ?? "", Reply = r.Reply ?? "", Milliseconds = (int)r.Milliseconds, Model = r.Model ?? req.Model,
                InputTokens = r.InputTokens, OutputTokens = r.OutputTokens, CacheReadTokens = r.CacheReadTokens, CacheWriteTokens = r.CacheWriteTokens,
            };
            if (r.Success)
            {
                OrderSet s = r.Orders;
                o.Orders = OrderKeys.Make(s.Stance, s.PreferredRange, s.Flank, s.Cover, s.RetreatBelow, s.TargetPart, s.Pickups, s.RepairFirst, s.Zone, words);
                o.Energy = OrderKeys.ParseEnergy(s.Energy);
            }
            return o;
        }
    }

    /// <summary>
    /// A stand-in for tests (--fake-orders, only with --dev-auth): reads a few keywords instead of calling Claude, so the
    /// checks never spend money. "aggressive", "cautious", "balanced", "left", "right", "blast", "cover", "open", "chase",
    /// "ignore"; "hold the zone" contests the zone; "engine", "guns" (as a word), "armor" switch energy; "treads" repairs treads first; "fail" fails; "slow" takes 1.5 s. Every call reports the same made-up token use (worth $0.005 at Sonnet
    /// prices), failed ones too, so the daily budget can be checked without spending anything.
    /// </summary>
    public sealed class FakeOrders : IOrderService
    {
        public const long FakeInputTokens = 1000, FakeOutputTokens = 300;

        public async Task<OrderOutcome> Translate(string robot, string words, CoachOrders current, string situation, CancellationToken ct, EnergyMode energy = EnergyMode.Even)
        {
            var sw = Stopwatch.StartNew();
            string w = (words ?? "").ToLowerInvariant();
            await Task.Delay(w.Contains("slow") ? 1500 : 60, ct);
            if (w.Contains("fail"))
                return new OrderOutcome
                {
                    Ok = false, Error = "fake translator failed on purpose", Milliseconds = (int)sw.ElapsedMilliseconds,
                    InputTokens = FakeInputTokens, OutputTokens = FakeOutputTokens,
                };
            current ??= CoachOrders.None;
            string stance = w.Contains("aggressive") ? "aggressive" : w.Contains("cautious") ? "cautious" : w.Contains("balanced") ? "balanced" : OrderKeys.Stance(current.Stance);
            string flank = w.Contains("left") ? "left" : w.Contains("right") ? "right" : OrderKeys.Flank(current.Flank);
            string cover = w.Contains("blast") ? "blast_cover" : w.Contains("cover") ? "hug_cover" : w.Contains("open") ? "fight_in_open" : OrderKeys.Cover(current.Cover);
            string pickups = w.Contains("chase") ? "chase" : w.Contains("ignore") ? "ignore" : OrderKeys.Pickups(current.Pickups);
            string zone = w.Contains("hold the zone") ? "contest" : OrderKeys.Zone(current.Zone);
            string repair = w.Contains("treads") ? "treads" : OrderKeys.RepairFirst(current.RepairFirst);
            EnergyMode? power = w.Contains("engine") ? EnergyMode.Engine : w.Contains("armor") ? EnergyMode.Armor : System.Text.RegularExpressions.Regex.IsMatch(w, @"\bguns\b") ? EnergyMode.Guns : (EnergyMode?)null;
            CoachOrders o = OrderKeys.Make(stance, current.PreferredRange, flank, cover, current.RetreatBelow, OrderKeys.Part(current.TargetPart), pickups, repair, zone, words);
            return new OrderOutcome
            {
                Ok = true, Orders = o, Energy = power, Reply = "Copy, " + o, Milliseconds = (int)sw.ElapsedMilliseconds,
                InputTokens = FakeInputTokens, OutputTokens = FakeOutputTokens,
            };
        }
    }

    /// <summary>
    /// Live orders per player per rolling hour (designer 2026-12-16: about 60), counted across all rooms. Each order sent to
    /// the translator counts, whether or not it worked.
    /// </summary>
    public sealed class OrderLimiter
    {
        private readonly Dictionary<string, Queue<DateTime>> _used = new Dictionary<string, Queue<DateTime>>();
        public int PerHour { get; }

        public OrderLimiter(int perHour) { PerHour = perHour; }

        private Queue<DateTime> Recent(string userId)
        {
            if (!_used.TryGetValue(userId, out Queue<DateTime> q)) _used[userId] = q = new Queue<DateTime>();
            DateTime cutoff = DateTime.UtcNow.AddHours(-1);
            while (q.Count > 0 && q.Peek() < cutoff) q.Dequeue();
            return q;
        }

        public int Left(string userId)
        {
            lock (_used) return Math.Max(0, PerHour - Recent(userId).Count);
        }

        /// <summary>Uses one order. False when none are left; <paramref name="minutes"/> says when the next frees up.</summary>
        public bool TryTake(string userId, out int left, out int minutes)
        {
            lock (_used)
            {
                Queue<DateTime> q = Recent(userId);
                minutes = 0;
                if (q.Count >= PerHour)
                {
                    left = 0;
                    minutes = Math.Max(1, (int)Math.Ceiling((q.Peek().AddHours(1) - DateTime.UtcNow).TotalMinutes));
                    return false;
                }
                q.Enqueue(DateTime.UtcNow);
                left = PerHour - q.Count;
                return true;
            }
        }
    }
}
