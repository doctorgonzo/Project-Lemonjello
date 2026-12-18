using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Audio;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s polish (phase 8), engine-free: the order log and the coaching report, the ringside commentary, and the
    /// new sounds (the bell, the punches, the crowd's loop).
    /// </summary>
    internal static class PunchPolishChecks
    {
        private static PunchOrders O(Guard g = Guard.Normal, Aggression a = Aggression.Steady, Target t = Target.Mixed, RangePref r = RangePref.Mid, Focus f = Focus.None) =>
            new PunchOrders { Guard = g, Aggression = a, Target = t, Range = r, Focus = f };

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: polish (coaching report, commentary, sounds) ===");

            // A fight with a planned story: three plans, one a quick correction, one set between rounds.
            var m = new PunchMatch(new PunchConfig(), 21, O(), O(t: Target.Head), false, "YOU", "RIVAL");
            int tr = m.Config.TickRate;
            bool gaveA = false, gaveB = false, gaveC = false;
            while (!m.IsOver)
            {
                if (m.Phase == PunchPhase.BetweenRounds)
                {
                    if (m.Round == 1) m.GiveOrders(0, O(Guard.High, f: Focus.CounterRight), out _);
                    m.StartNextRound();
                    continue;
                }
                if (m.Round == 1 && !gaveA && m.RoundTick == 30 * tr) gaveA = m.GiveOrders(0, O(a: Aggression.Pressure), out _);
                if (m.Round == 1 && gaveA && !gaveB && m.RoundTick == 33 * tr) gaveB = m.GiveOrders(0, O(a: Aggression.Pressure, t: Target.Body), out _);
                if (m.Round == 2 && !gaveC && m.RoundTick == 40 * tr) gaveC = m.GiveOrders(0, O(a: Aggression.AllOut), out _);
                m.Step();
            }
            List<OrderChange> log = m.OrderLog.Where(c => c.Fighter == 0).ToList();
            check($"the order log keeps every plan as it took effect ({log.Count}: {string.Join(", ", log.Select(c => $"R{c.Round} {c.RoundTick / tr}s"))})",
                gaveA && gaveB && log.Count >= 4 && log[0].Tick == 0 && log.Any(c => c.Round == 2 && c.RoundTick == 0 && c.Orders.Focus == Focus.CounterRight));

            List<CoachingRow> rows = PunchCoaching.Build(m, 0);
            bool folded = !rows.Any(r => r.Orders.Aggression == Aggression.Pressure && r.Orders.Target == Target.Mixed);
            bool covers = rows.Count > 0 && rows[0].FromTick == 0 && rows.Zip(rows.Skip(1), (a, b) => a.ToTick == b.FromTick).All(x => x) && rows[^1].ToTick == m.Tick + 1;
            int landed = rows.Sum(r => r.Landed), events = m.Events.Count(e => e.Type == PunchEventType.Landed && e.Fighter == 0);
            check($"the coaching report covers the whole fight, one row per plan, the quick correction folded in ({rows.Count} rows)", covers && folded && landed == events);
            foreach (CoachingRow r in rows) Console.WriteLine($"     {PunchCoaching.When(m, r),-8} {PunchReport.OrdersCard(r.Orders),-50} {r.Note}  [{(r.Verdict > 0 ? "WORKED" : r.Verdict < 0 ? "HURT YOU" : "EVEN")}]");

            // Verdicts mean something: a plan that loses badly reads "hurt you" more often than one that wins.
            int goodWorked = 0, badHurt = 0;
            for (int seed = 1; seed <= 10; seed++)
            {
                var good = new PunchMatch(new PunchConfig(), seed, O(Guard.High, f: Focus.CounterRight), O(a: Aggression.AllOut), false, "YOU", "RIVAL"); // the losing plan's fight, from the other corner
                good.RunToEnd();
                var bad = new PunchMatch(new PunchConfig(), seed, O(a: Aggression.AllOut), O(Guard.High, f: Focus.CounterRight), false, "YOU", "RIVAL");
                bad.RunToEnd();
                if (Environment.GetEnvironmentVariable("CROWD_DEBUG") == "1")
                {
                    CoachingRow g = PunchCoaching.Build(good, 0)[0], b = PunchCoaching.Build(bad, 0)[0];
                    Console.WriteLine($"     good w{good.Result.Winner} {g.Dealt:0}/{g.Received:0} L{g.Landed}/{g.Taken} kd{g.KnockdownsScored}/{g.KnockdownsTaken} | bad w{bad.Result.Winner} {b.Dealt:0}/{b.Received:0} L{b.Landed}/{b.Taken} kd{b.KnockdownsScored}/{b.KnockdownsTaken}");
                }
                if (PunchCoaching.Build(good, 0)[0].Verdict > 0) goodWorked++;
                if (PunchCoaching.Build(bad, 0)[0].Verdict < 0) badHurt++;
            }
            check($"verdicts follow the result (a winning plan WORKED in {goodWorked}/10, a losing one HURT YOU in {badHurt}/10)", goodWorked >= 7 && badHurt >= 7);

            // Commentary: throttled, names right, and big moments always called.
            int lines = 0, knockdowns = 0, called = 0, gapsOk = 0, gaps = 0;
            bool namesOk = true;
            var all = new HashSet<string>();
            for (int seed = 1; seed <= 15; seed++)
            {
                var f = new PunchMatch(new PunchConfig(), seed, O(a: Aggression.Pressure, t: Target.Head, r: RangePref.Inside), O(a: Aggression.AllOut), false, "YOU", "OREN TULL");
                var c = new PunchCommentary(seed);
                var said = new List<(int tick, string line, int priority)>();
                while (!f.IsOver)
                {
                    if (f.Phase == PunchPhase.BetweenRounds) { c.Update(f); f.StartNextRound(); continue; }
                    f.Step();
                    if (c.Update(f)) said.Add((c.LineTick, c.Line, c.Priority));
                }
                c.Update(f);
                if (said.Count == 0 || said[^1].line != c.Line) said.Add((c.LineTick, c.Line, c.Priority));
                lines += said.Count;
                foreach (var s in said) { all.Add(s.line); if (s.line.Contains("YOU ") && !s.line.Contains("YOUR")) namesOk = false; }
                for (int i = 1; i < said.Count; i++) { gaps++; if (said[i].tick - said[i - 1].tick >= (int)(PunchCommentary.MinGap * f.Config.TickRate) || said[i].priority >= 4) gapsOk++; }
                foreach (PunchEvent e in f.Events.Where(e => e.Type == PunchEventType.Knockdown))
                {
                    knockdowns++;
                    if (said.Any(s => s.tick == e.Tick)) called++;
                }
            }
            check($"commentary talks without chattering ({lines} lines over 15 fights, {gapsOk}/{gaps} gaps long enough or for a big moment)", lines >= 15 * 8 && gapsOk == gaps);
            check($"every knockdown is called the moment it happens ({called}/{knockdowns})", knockdowns > 0 && called == knockdowns);
            check($"the commentator names the fighters right ({all.Count} different lines, e.g. \"{all.FirstOrDefault(l => l.Contains("YOUR FIGHTER"))}\")", namesOk && all.Count >= 20 && all.Any(l => l.Contains("OREN TULL")));

            // Sounds.
            const int rate = 44100;
            var bad1 = new List<string>();
            foreach (SfxId id in new[] { SfxId.Bell, SfxId.PunchHead, SfxId.PunchBody, SfxId.PunchBlock })
            {
                float[] x = SfxBank.Render(id, rate);
                float peak = x.Max(v => Math.Abs(v));
                if (x.Any(v => !float.IsFinite(v)) || peak < 0.3f || peak > 1f || x.Length > rate) bad1.Add($"{id} {peak:0.00} {x.Length / (float)rate:0.00}s");
            }
            check($"the bell and the punches render clean and short{(bad1.Count > 0 ? ": " + string.Join(", ", bad1) : "")}", bad1.Count == 0);
            float[] bed = CrowdBed.Make(rate, 6f, 7);
            float seam = Math.Abs(bed[^1] - bed[0]);
            float step = 0f;
            for (int i = 1; i < bed.Length; i++) step = Math.Max(step, Math.Abs(bed[i] - bed[i - 1]));
            float rms = MathF.Sqrt(bed.Average(v => v * v));
            check($"the crowd's murmur loops without a seam (jump {seam:0.000}, biggest step inside {step:0.000}) at a sane level (rms {rms:0.00})",
                bed.All(float.IsFinite) && seam <= step * 1.05f && rms > 0.05f && rms < 0.5f);
        }
    }
}
