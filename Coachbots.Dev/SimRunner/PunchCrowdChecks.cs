using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;
using Coachbots.PunchWire;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s crowd (phase 8), engine-free: sides picked at the start, reactions to the fight, colours that follow
    /// sentiment, the winner's fans more animated than the loser's, signs that match what happened, and the meeples drawn.
    /// </summary>
    internal static class PunchCrowdChecks
    {
        private static PunchOrders O(Guard g = Guard.Normal, Aggression a = Aggression.Steady, Target t = Target.Mixed, RangePref r = RangePref.Mid) =>
            new PunchOrders { Guard = g, Aggression = a, Target = t, Range = r };

        /// <summary>A fight watched by a crowd, updated every tick. Returns the crowd, and every sign raised (with the tick).</summary>
        private static WireCrowd Watch(int seed, PunchOrders a, PunchOrders b, out PunchMatch m, out List<(int tick, string text, int side)> signs, Action<PunchMatch, WireCrowd> each = null)
        {
            m = new PunchMatch(new PunchConfig(), seed, a, b, false, "YOU", "RIVAL");
            var crowd = new WireCrowd(seed, null, "RIVAL");
            signs = new List<(int, string, int)>();
            var up = new HashSet<int>();
            while (!m.IsOver)
            {
                if (m.Phase == PunchPhase.BetweenRounds) { m.StartNextRound(); continue; }
                m.Step();
                crowd.Update(m, m.Config.Dt);
                for (int i = 0; i < WireCrowd.Count; i++)
                {
                    Spectator s = crowd.People[i];
                    if (s.Sign != null && up.Add(i)) signs.Add((m.Tick, s.Sign, s.Side));
                    else if (s.Sign == null) up.Remove(i);
                }
                each?.Invoke(m, crowd);
            }
            return crowd;
        }

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: the crowd ===");

            var fresh = new WireCrowd(11);
            int f0 = fresh.Fans(0), f1 = fresh.Fans(1), neutral = fresh.Fans(-1);
            check($"the crowd splits into fans of each fighter and neutrals ({f0} / {f1} / {neutral} of {WireCrowd.Count})",
                f0 > WireCrowd.Count / 4 && f1 > WireCrowd.Count / 4 && neutral > WireCrowd.Count / 6 && f0 + f1 + neutral == WireCrowd.Count);

            // A one-sided fight: body work against an ordinary plan (the fight sim's strongest), several seeds.
            int moodOk = 0, gained = 0, clear = 0, fights = 0, maxSigns = 0, signTotal = 0;
            bool timber = true, knockdownSeen = false, hurtSign = false;
            var texts = new HashSet<string>();
            for (int seed = 1; seed <= 12; seed++)
            {
                float winnerMood = 0f, loserMood = 0f;
                int samples = 0, startWinnerFans = 0;
                int peak = 0;
                WireCrowd crowd = Watch(seed, O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside), O(), out PunchMatch m, out var signs,
                    (mm, c) => { peak = Math.Max(peak, c.SignsUp); });
                if (m.Result.Winner < 0) continue;
                int w = m.Result.Winner;
                fights++;
                startWinnerFans = new WireCrowd(seed).Fans(w);
                // Moods over the fight's last stretch: replay and sample from the halfway point.
                Watch(seed, O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside), O(), out PunchMatch m2, out _,
                    (mm, c) => { if (mm.Tick > m.Tick / 2) { winnerMood += c.AverageMood(w); loserMood += c.AverageMood(1 - w); samples++; } });
                if (Environment.GetEnvironmentVariable("CROWD_DEBUG") == "1")
                {
                    var landed = m.Events.Where(e => e.Type == PunchEventType.Landed).Select(e => e.Value).ToList();
                    Console.WriteLine($"   seed {seed}: winner {w} {m.Result.Ending} r{m.Round}, dom {crowd.Dominance:0.00}, fans {startWinnerFans}->{crowd.Fans(w)}, mood w {winnerMood / Math.Max(1, samples):0.00} l {loserMood / Math.Max(1, samples):0.00}, landed avg {landed.DefaultIfEmpty(0).Average():0.0} max {landed.DefaultIfEmpty(0).Max():0.0}");
                }
                if (samples > 0 && winnerMood > loserMood) moodOk++;
                if (MathF.Abs(crowd.Dominance) > 0.3f) { clear++; if (crowd.Fans(w) > startWinnerFans) gained++; }
                maxSigns = Math.Max(maxSigns, peak);
                signTotal += signs.Count;
                foreach (var s in signs) texts.Add(s.text);
                foreach (PunchEvent e in m.Events.Where(e => e.Type == PunchEventType.Knockdown))
                {
                    knockdownSeen = true;
                    bool cheered = signs.Any(s => s.tick >= e.Tick && s.tick <= e.Tick + 2 && s.side == 1 - e.Fighter);
                    if (!cheered) timber = false;
                }
                if (signs.Any(s => s.text == "HANDS UP!" || s.text == "COVER UP!" || s.text == "HOLD ON!")) hurtSign = true;
            }
            check($"the winner's fans are happier than the loser's over the second half ({moodOk} of {fights} fights)", fights >= 6 && moodOk >= fights - 1);
            check($"a dominant fighter wins fans over ({gained} of {clear} clear fights)", clear >= fights / 2 && gained >= clear - 1);
            check($"signs go up ({signTotal} over {fights} fights) and never more than {WireCrowd.MaxSigns} at once (peak {maxSigns})", signTotal >= fights * 3 && maxSigns <= WireCrowd.MaxSigns);
            check($"the signs say what happened ({string.Join(", ", texts.OrderBy(t => t).Take(12))})", texts.Contains("BODY!") && texts.All(t => t.Length <= 16 && t == t.ToUpperInvariant()));
            check("a knockdown gets signs from the other fighter's fans at once", !knockdownSeen || timber);
            check("a hurt fighter's fans hold up signs for the guard", hurtSign);

            // Watching is deterministic, and the crowd never changes the fight.
            WireCrowd a1 = Watch(3, O(), O(t: Target.Head), out PunchMatch ma, out var sa);
            WireCrowd a2 = Watch(3, O(), O(t: Target.Head), out PunchMatch mb, out var sb);
            var plain = new PunchMatch(new PunchConfig(), 3, O(), O(t: Target.Head), false, "YOU", "RIVAL");
            while (!plain.IsOver) { if (plain.Phase == PunchPhase.BetweenRounds) plain.StartNextRound(); else plain.Step(); }
            check("the crowd is the same every time for the same fight, and watching never changes it",
                sa.Count == sb.Count && a1.Fans(0) == a2.Fans(0) && Math.Abs(a1.AverageMood(0) - a2.AverageMood(0)) < 1e-5f
                && plain.Result.Winner == ma.Result.Winner && plain.Tick == ma.Tick);

            // Drawn: meeples in the fighters' colours, solid near the camera, signs as labels.
            var scene = new WireScene();
            var match = new PunchMatch(new PunchConfig(), 5, O(), O(), false, "YOU", "RIVAL");
            var rigs = new[] { new WireRig(0), new WireRig(1) };
            var people = new WireCrowd(5, null, "RIVAL");
            for (int i = 0; i < WireCrowd.Count; i++) if (i % 40 == 0) { people.People[i].Sign = "LEFT HOOK!"; people.People[i].SignLeft = 5f; }
            scene.People = people;
            var list = new DrawList();
            for (int k = 0; k < 30; k++) { foreach (WireRig r in rigs) r.Update(match, 1f / 30f, 0f); scene.Build(match, rigs, 1f / 30f, list); }
            List<DrawItem> crowdItems = list.Items.Where(it => it.NoGlow).ToList();
            bool teamColours = crowdItems.Any(it => Close(it.Stroke, scene.Style.Fighters[0])) && crowdItems.Any(it => Close(it.Stroke, scene.Style.Fighters[1]));
            check($"the crowd is drawn as meeples ({crowdItems.Count} faces), tinted by who they root for, with {list.Labels.Count} signs readable",
                crowdItems.Count > 150 && teamColours && list.Labels.Count > 0 && list.Labels.All(l => l.Text == "LEFT HOOK!"));
            check("meeples are drawn far to near, before the ring and fighters", Ordered(list));
        }

        /// <summary>Same hue as the team colour (scaled by distance and mood).</summary>
        private static bool Close(Rgba c, Rgba team)
        {
            float k = team.R + team.G + team.B, kc = c.R + c.G + c.B;
            if (kc < 0.05f) return false;
            return MathF.Abs(c.R / kc - team.R / k) < 0.08f && MathF.Abs(c.G / kc - team.G / k) < 0.08f && MathF.Abs(c.B / kc - team.B / k) < 0.08f;
        }

        private static bool Ordered(DrawList list)
        {
            float last = float.MaxValue;
            bool inCrowd = true;
            foreach (DrawItem it in list.Items)
            {
                if (!it.NoGlow) { inCrowd = false; continue; }
                if (!inCrowd) return false;          // a meeple after the ring
                if (it.Depth > last + 1f) return false; // nearer first
                last = it.Depth;
            }
            return true;
        }
    }
}
