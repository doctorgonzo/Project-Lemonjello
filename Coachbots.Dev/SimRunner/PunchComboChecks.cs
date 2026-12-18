using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Coachbots.Net;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch! combinations and single shots (2026-12-18): "punches in bunches" really comes in bunches, a called
    /// combination ("one-two", "jab cross hook") is thrown in that order, "to the body" takes it downstairs, single
    /// shots come one at a time, and none of the three is simply the best way to fight.
    /// </summary>
    internal static class PunchComboChecks
    {
        private const int Seeds = 60;

        private static PunchOrders O(Action<PunchOrders> set = null) { var o = new PunchOrders(); set?.Invoke(o); return o; }

        private static List<PunchMatch> Fights(PunchOrders mine, PunchOrders theirs = null, int seeds = Seeds)
        {
            var list = new List<PunchMatch>();
            for (int s = 1; s <= seeds; s++)
            {
                var m = new PunchMatch(Tuned(), s * 104729, mine, theirs ?? O());
                var mine0 = new List<List<PunchType>>();
                while (!m.IsOver)
                {
                    if (m.Phase == PunchPhase.BetweenRounds) m.StartNextRound();
                    int n = m.Events.Count;
                    m.Step();
                    for (int i = n; i < m.Events.Count; i++)
                    {
                        PunchEvent e = m.Events[i];
                        if (e.Type != PunchEventType.Thrown || e.Fighter != 0) continue;
                        PunchFighter f = m.Fighters[0];
                        if (f.PunchIsCounter) continue; // a counter is its own punch, not part of the plan
                        if (f.ComboStep == 0 || mine0.Count == 0) mine0.Add(new List<PunchType>());
                        mine0[mine0.Count - 1].Add(e.Punch);
                    }
                }
                _bunches[m] = mine0;
                list.Add(m);
            }
            return list;
        }

        private static readonly Dictionary<PunchMatch, List<List<PunchType>>> _bunches = new Dictionary<PunchMatch, List<List<PunchType>>>();

        /// <summary>Fighter 0's attacks, each a list of the punches thrown without a break (counters left out).</summary>
        private static List<List<PunchType>> Bunches(PunchMatch m) => _bunches[m];

        /// <summary>The fight numbers, with "Field=value;Field=value" from PUNCH_TUNE laid over them (for tuning).</summary>
        private static PunchConfig Tuned()
        {
            var c = new PunchConfig();
            foreach (string kv in (Environment.GetEnvironmentVariable("PUNCH_TUNE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = kv.Split('=');
                var f = typeof(PunchConfig).GetField(p[0]);
                if (f == null) { Console.WriteLine("no setting " + p[0]); continue; }
                f.SetValue(c, Convert.ChangeType(p[1], f.FieldType, System.Globalization.CultureInfo.InvariantCulture));
            }
            return c;
        }

        private static float Share(IEnumerable<PunchMatch> ms, Func<List<PunchType>, bool> ok, Func<List<PunchType>, bool> of = null)
        {
            int n = 0, yes = 0;
            foreach (PunchMatch m in ms)
                foreach (List<PunchType> b in Bunches(m))
                {
                    if (of != null && !of(b)) continue;
                    n++; if (ok(b)) yes++;
                }
            return n == 0 ? 0f : (float)yes / n;
        }

        /// <summary>Fighter 0's share of the fights that had a winner, both corners (the same plans, swapped).</summary>
        private static float WinRate(PunchOrders a, PunchOrders b, out int fights)
        {
            int wins = 0; fights = 0;
            foreach (PunchMatch m in Fights(a, b)) { if (m.Result.Winner < 0) continue; fights++; if (m.Result.Winner == 0) wins++; }
            foreach (PunchMatch m in Fights(b, a)) { if (m.Result.Winner < 0) continue; fights++; if (m.Result.Winner == 1) wins++; }
            return fights == 0 ? 0.5f : (float)wins / fights;
        }

        public static void Run(Action<string, bool> check)
        {
            PunchOrders mixed = O(), singles = O(o => o.Combo = ComboStyle.Singles), bunches = O(o => o.Combo = ComboStyle.Combos);
            PunchOrders oneTwo = O(o => { o.Combo = ComboStyle.Combos; o.Pattern = PunchOrders.Pack(PunchType.Jab, PunchType.Cross); });
            PunchOrders oneTwoThree = O(o => { o.Combo = ComboStyle.Combos; o.Pattern = PunchOrders.Pack(PunchType.Jab, PunchType.Cross, PunchType.LeadHook); });
            PunchOrders gut = oneTwo.Clone(); gut.Target = Target.Body;

            if (Environment.GetEnvironmentVariable("PUNCH_COMBO_BALANCE") == "1")
            {
                float q1 = WinRate(bunches, mixed, out _), q2 = WinRate(singles, mixed, out _), q3 = WinRate(bunches, singles, out _), q4 = WinRate(oneTwo, mixed, out _), q5 = WinRate(oneTwoThree, mixed, out _), q6 = WinRate(gut, mixed, out _);
                Console.WriteLine($"TUNE {Environment.GetEnvironmentVariable("PUNCH_TUNE")}: bunches/mixed {q1:P0}  singles/mixed {q2:P0}  bunches/singles {q3:P0}  one-two/mixed {q4:P0}  1-2-3/mixed {q5:P0}  gut 1-2/mixed {q6:P0}  plain body/mixed {WinRate(O(o => o.Target = Target.Body), mixed, out _):P0}");
                return;
            }
            List<PunchMatch> fm = Fights(mixed), fs = Fights(singles), fb = Fights(bunches), f12 = Fights(oneTwo), f123 = Fights(oneTwoThree), fg = Fights(gut);

            float multiMixed = Share(fm, b => b.Count >= 2), multiSingles = Share(fs, b => b.Count >= 2), multiBunch = Share(fb, b => b.Count >= 2);
            check($"punches in bunches come in bunches: {multiBunch:P0} of his attacks are two or more punches (mixed {multiMixed:P0}, single shots {multiSingles:P0})",
                multiBunch >= 0.6f && multiMixed == 0f && multiSingles == 0f);
            float size = (float)fb.Average(m => Bunches(m).Where(b => b.Count >= 2).Select(b => (float)b.Count).DefaultIfEmpty(0f).Average());
            check($"a bunch is two to four punches (average {size:0.0})", size >= 2.2f && size <= 4.2f);

            // A called combination: the punches, in order. One cut short (he got hit, he fell out of range) still starts right.
            bool Starts(List<PunchType> b, params PunchType[] want) { for (int i = 0; i < b.Count && i < want.Length; i++) if (b[i] != want[i]) return false; return true; }
            float right12 = Share(f12, b => Starts(b, PunchType.Jab, PunchType.Cross)), full12 = Share(f12, b => b.Count >= 2 && Starts(b, PunchType.Jab, PunchType.Cross));
            check($"\"one-two\": {right12:P0} of his attacks open jab then cross, and {full12:P0} get both punches off", right12 >= 0.85f && full12 >= 0.55f);
            float right123 = Share(f123, b => Starts(b, PunchType.Jab, PunchType.Cross, PunchType.LeadHook)), full123 = Share(f123, b => b.Count >= 3 && Starts(b, PunchType.Jab, PunchType.Cross, PunchType.LeadHook));
            check($"\"jab, cross, hook\": {right123:P0} open in that order, {full123:P0} get all three off", right123 >= 0.85f && full123 >= 0.35f);
            float low = Share(fg, b => Starts(b, PunchType.LeadBodyHook, PunchType.RearBodyHook));
            float bodyShare = (float)fg.Average(m => { FighterStats s = m.Fighters[0].Stats; float t = s.DamageDealtHead + s.DamageDealtBody; return t <= 0f ? 0f : s.DamageDealtBody / t; });
            check($"\"one-two to the guts\": {low:P0} of his attacks are left then right to the body, and {bodyShare:P0} of his damage is body damage", low >= 0.85f && bodyShare >= 0.7f);

            // What each costs and buys.
            float Thrown(List<PunchMatch> l) => (float)l.Average(m => (float)m.Fighters[0].Stats.Thrown);
            float Landed(List<PunchMatch> l) => (float)l.Average(m => (float)m.Fighters[0].Stats.Landed);
            float PerLanded(List<PunchMatch> l) => (float)l.Average(m => { FighterStats s = m.Fighters[0].Stats; return s.Landed == 0 ? 0f : (s.DamageDealtHead + s.DamageDealtBody) / s.Landed; });
            float Spent(List<PunchMatch> l) => (float)l.Average(m => m.Fighters[0].Stats.StaminaSpent);
            float CounteredOn(List<PunchMatch> l) => (float)l.Average(m => (float)m.Fighters[1].Stats.Countered);
            Console.WriteLine($"    per fight        thrown  landed  dmg/landed  gas spent  countered");
            foreach (var (name, l) in new[] { ("mixed", fm), ("single shots", fs), ("in bunches", fb), ("one-two", f12) })
                Console.WriteLine($"    {name,-14} {Thrown(l),7:0} {Landed(l),7:0} {PerLanded(l),11:0.00} {Spent(l),10:0} {CounteredOn(l),10:0.0}");
            check($"single shots hit harder than bunches, punch for punch ({PerLanded(fs):0.00} against {PerLanded(fb):0.00} a landed punch)", PerLanded(fs) > PerLanded(fb) * 1.1f);
            check($"bunches throw more and burn more gas than single shots ({Thrown(fb):0} punches and {Spent(fb):0} gas against {Thrown(fs):0} and {Spent(fs):0})",
                Thrown(fb) > Thrown(fs) * 1.15f && Spent(fb) > Spent(fs));

            // Neither is simply better: against the old way of fighting, and against each other, both win their share.
            float wb = WinRate(bunches, mixed, out int nb), ws = WinRate(singles, mixed, out int ns), wbs = WinRate(bunches, singles, out int nbs), w12 = WinRate(oneTwo, mixed, out int n12);
            float w123 = WinRate(oneTwoThree, mixed, out _);
            check($"no best way to punch: bunches beat mixed {wb:P0} of {nb}, single shots beat mixed {ws:P0} of {ns}, bunches beat single shots {wbs:P0} of {nbs}, the one-two beats mixed {w12:P0} of {n12}, jab-cross-hook {w123:P0}",
                wb >= 0.33f && wb <= 0.67f && ws >= 0.33f && ws <= 0.67f && wbs >= 0.33f && wbs <= 0.67f && w12 >= 0.33f && w12 <= 0.7f && w123 >= 0.33f && w123 <= 0.7f);
            // Told to stay outside as well: he still throws what he was told, coming in as far as its first punch needs.
            // (Review 2026-12-18: a hook to open, or a one-two to the body, called from the outside never started.)
            PunchOrders farHook = O(o => { o.Combo = ComboStyle.Combos; o.Pattern = PunchOrders.Pack(PunchType.LeadHook, PunchType.Cross); o.Range = RangePref.Outside; });
            PunchOrders farGut = gut.Clone(); farGut.Range = RangePref.Outside;
            List<PunchMatch> ffh = Fights(farHook, null, 12), ffg = Fights(farGut, null, 12), fnear = Fights(gut, null, 12);
            float PerFight(List<PunchMatch> l) => (float)l.Average(m => (float)Bunches(m).Count(x => x.Count >= 2));
            check($"called from the outside, a combination still gets thrown: hook-cross {PerFight(ffh):0} times a fight, the one-two to the body {PerFight(ffg):0} (from mid range {PerFight(fnear):0})",
                PerFight(ffh) >= 10f && PerFight(ffg) >= PerFight(fnear) * 0.85f && PerFight(ffg) >= 10f);

            // Working the body was already the slower road to a win; a combination to the body is no worse a road than that.
            PunchOrders body = O(o => o.Target = Target.Body);
            float wg = WinRate(gut, mixed, out _), wbody = WinRate(body, mixed, out _), wgb = WinRate(gut, body, out _);
            check($"the one-two to the body holds up beside plain body work: it beats mixed {wg:P0} (plain body work {wbody:P0}), and beats plain body work {wgb:P0}", wg >= wbody - 0.12f && wgb >= 0.3f && wgb <= 0.7f);

            // A fight saved in the middle of a combination carries on the same.
            {
                var a = new PunchMatch(new PunchConfig(), 7 * 104729, oneTwoThree.Clone(), O());
                int guard = 0;
                while (!a.IsOver && a.Fighters[0].ComboLeft == 0 && guard++ < 20000) a.Step();
                bool mid = a.Fighters[0].ComboLeft > 0;
                var b = new PunchMatch(new PunchConfig(), 7 * 104729, oneTwoThree.Clone(), O());
                var ms = new MemoryStream();
                var bw = new BinaryWriter(ms); a.WriteState(bw); bw.Flush(); ms.Position = 0; b.ReadState(new BinaryReader(ms));
                bool same = b.Fighters[0].ComboLeft == a.Fighters[0].ComboLeft && b.Fighters[0].ComboStep == a.Fighters[0].ComboStep
                    && b.Fighters[0].Orders.Pattern == oneTwoThree.Pattern && b.Fighters[0].Orders.Combo == ComboStyle.Combos;
                int steps = 0;
                for (; steps < 6000 && !a.IsOver; steps++)
                {
                    if (a.Phase == PunchPhase.BetweenRounds) { a.StartNextRound(); b.StartNextRound(); }
                    a.Step(); b.Step();
                    same &= a.StateHash() == b.StateHash() && a.Fighters[0].ComboLeft == b.Fighters[0].ComboLeft && a.Fighters[0].ComboStep == b.Fighters[0].ComboStep;
                }
                check($"a fight saved mid-combination carries on the same, tick for tick ({steps} ticks)", mid && same);
            }

            // Over the network.
            {
                var info = new PunchOrdersInfo { Fighter = 1, Orders = gut.Clone() };
                PunchOrders back = PunchCodec.ReadOrders(Codec.Body(PunchCodec.Orders(info))).Orders;
                check("orders carry the combination over the network", back.Combo == ComboStyle.Combos && back.Pattern == gut.Pattern && back.Target == Target.Body);
                check("a bad combination from the wire is dropped, not thrown", PunchOrders.CleanPattern(0x7FFFFFFF) == 0 && PunchOrders.CleanPattern(PunchOrders.Pack(PunchType.Jab)) == 0
                    && PunchOrders.CleanPattern(PunchOrders.Pack(PunchType.Jab, PunchType.Cross) | (15 << 8)) == PunchOrders.Pack(PunchType.Jab, PunchType.Cross));
            }

            Words(check);
        }

        private static void Words(Action<string, bool> check)
        {
            int P(params PunchType[] p) => PunchOrders.Pack(p);
            var cases = new (string words, Func<PunchOrders, bool> expect, PunchReply? reply)[]
            {
                ("punches in bunches!", o => o.Combo == ComboStyle.Combos && o.Pattern == 0, PunchReply.Combos),
                ("put your punches together", o => o.Combo == ComboStyle.Combos && o.Pattern == 0, PunchReply.Combos),
                ("throw some fucking combinations", o => o.Combo == ComboStyle.Combos, PunchReply.Combos),
                ("1-2 to the guts", o => o.Combo == ComboStyle.Combos && o.Pattern == P(PunchType.Jab, PunchType.Cross) && o.Target == Target.Body && o.Focus == Focus.None, null),
                ("one two, one two", o => o.Pattern == P(PunchType.Jab, PunchType.Cross) && o.Combo == ComboStyle.Combos, PunchReply.Combos),
                ("give him the old one-two", o => o.Pattern == P(PunchType.Jab, PunchType.Cross), PunchReply.Combos),
                ("jab, cross, hook!", o => o.Pattern == P(PunchType.Jab, PunchType.Cross, PunchType.LeadHook) && o.Focus == Focus.None, PunchReply.Combos),
                ("one two three two", o => o.Pattern == P(PunchType.Jab, PunchType.Cross, PunchType.LeadHook, PunchType.Cross), null),
                ("double jab then the right hand", o => o.Pattern == P(PunchType.Jab, PunchType.Jab, PunchType.Cross), null),
                ("left hook, right hand", o => o.Pattern == P(PunchType.LeadHook, PunchType.Cross), null),
                ("jab and a cross to the head", o => o.Pattern == P(PunchType.Jab, PunchType.Cross) && o.Target == Target.Head, null),
                ("one at a time, single shots", o => o.Combo == ComboStyle.Singles && o.Pattern == 0, PunchReply.Singles),
                ("pick your shots", o => o.Combo == ComboStyle.Singles && o.Aggression == Aggression.Patient, null),
                ("no more combos, pot shot him", o => o.Combo == ComboStyle.Singles && o.Pattern == 0, PunchReply.Singles),
                // Words that only sound like combinations.
                ("work the jab", o => o.Combo == ComboStyle.Mixed && o.Focus == Focus.WorkJab, PunchReply.Jab),
                ("counter the hook", o => o.Combo == ComboStyle.Mixed && o.Focus == Focus.CounterHook, null),
                ("you got one minute left", o => o.Combo == ComboStyle.Mixed && o.Pattern == 0, null),
                ("protect your left side", o => o.Combo == ComboStyle.Mixed && o.Focus == Focus.ProtectLeft, null),
                ("go to his left side", o => o.Combo == ComboStyle.Mixed && o.Target == Target.LeftSide, null),
                ("back to basics", o => o.Combo == ComboStyle.Mixed && o.Pattern == 0, null),
            };
            var bad = new List<string>();
            foreach (var c in cases)
            {
                PunchOrders start = c.words == "back to basics" || c.words.StartsWith("one at") || c.words.StartsWith("no more")
                    ? new PunchOrders { Combo = ComboStyle.Combos, Pattern = P(PunchType.Jab, PunchType.Cross) } : new PunchOrders();
                PunchOrders o = PunchVoice.Keywords(c.words, start, out PunchReply reply, out bool understood);
                if (!c.expect(o) || (c.reply.HasValue && reply != c.reply.Value)) bad.Add($"\"{c.words}\" -> {o} ({reply}{(understood ? "" : ", not understood")})");
            }
            check($"the corner's combination words are understood without the AI ({cases.Length} phrases){(bad.Count > 0 ? ": " + string.Join("; ", bad) : "")}", bad.Count == 0);

            // The AI's answer.
            PunchOrders ai = PunchVoice.FromWire(new PunchOrders(), null, null, "body", null, null, null, -1, combo: "combos", pattern: "jab cross");
            PunchOrders nums = PunchVoice.FromWire(new PunchOrders(), null, null, null, null, null, null, -1, pattern: "1-2-3");
            PunchOrders off = PunchVoice.FromWire(ai, null, null, null, null, null, null, -1, combo: "singles", pattern: "jab cross");
            PunchOrders keep = PunchVoice.FromWire(ai, "high", null, null, null, null, null, -1, combo: "combos", pattern: "nonsense words");
            PunchOrders none = PunchVoice.FromWire(ai, null, null, null, null, null, null, -1, combo: "combos", pattern: "none");
            check("the AI's answer sets the combination: names or numbers; singles drops it; rubbish keeps the one he has; \"none\" clears it",
                ai.Combo == ComboStyle.Combos && ai.Pattern == P(PunchType.Jab, PunchType.Cross) && ai.Target == Target.Body
                && nums.Combo == ComboStyle.Combos && nums.Pattern == P(PunchType.Jab, PunchType.Cross, PunchType.LeadHook)
                && off.Combo == ComboStyle.Singles && off.Pattern == 0
                && keep.Pattern == ai.Pattern && keep.Guard == Guard.High
                && none.Combo == ComboStyle.Combos && none.Pattern == 0);
            bool names = true;
            foreach (PunchReply r in Enum.GetValues(typeof(PunchReply))) names &= PunchVoice.ReplyFromWire(PunchVoice.Wire(r), PunchReply.SayAgain) == r && !string.IsNullOrEmpty(PunchVoice.ReplyText(r));
            check("every reply, the two new ones included, has a wire name and words", names && PunchVoice.PatternWire(P(PunchType.Jab, PunchType.Cross, PunchType.LeadHook)) == "jab cross lead_hook");
        }
    }
}
