using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Coach;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// SimRunner punch-corner: the real corner AI (Claude, costs a little) against shouts a coach would really use,
    /// vague and emotional ones especially, each in a fight situation, with what a sensible boxer would do. Manual only
    /// (never part of `changed`): run it after editing Coach/Prompts/punch-corner.md.
    /// </summary>
    internal static class PunchCornerEval
    {
        private sealed class Case
        {
            public string Name, Words;
            public Action<PunchMatch> Setup;
            public PunchOrders Plan;
            public Func<PunchOrders, PunchReply, bool> Expect;
        }

        public static int Run(string[] args)
        {
            if (args.Length > 1 && args[1] == "stool") return Stool();
            var cases = new List<Case>
            {
                C("plain order", "hands up!", null, null, (o, r) => o.Guard == Guard.High && o.Aggression == Aggression.Steady),
                C("swearing", "get your fucking hands up you lazy bastard", null, null, (o, r) => o.Guard == Guard.High),
                C("vague urgency, losing late", "come on! do something!", m => Late(m, 2, 0.45f), null,
                  (o, r) => o.Aggression >= Aggression.Pressure || o.Tempo == Tempo.Busy),
                C("figured out", "he's figured you out, change it up", null, new PunchOrders { Range = RangePref.Inside, Target = Target.Body },
                  (o, r) => o.Range != RangePref.Inside || o.Target != Target.Body),
                C("use your legs", "use your legs, box him", null, null, (o, r) => o.Range == RangePref.Outside),
                C("pattern", "every time he throws the right he drops it, make him pay", null, null, (o, r) => o.Focus == Focus.CounterRight),
                C("rough him up", "lean on him, make it ugly in there", null, null, (o, r) => o.Range == RangePref.Inside && o.Aggression >= Aggression.Steady),
                C("bank it", "you're winning this, don't be stupid", null, new PunchOrders { Aggression = Aggression.AllOut, Tempo = Tempo.Busy },
                  (o, r) => o.Aggression <= Aggression.Steady && o.Tempo != Tempo.Busy),
                C("he's killing you", "he's killing you!", null, null, (o, r) => o.Aggression <= Aggression.Patient && o.Guard == Guard.High),
                C("he's gassed", "he's gassed, GO!", null, null, (o, r) => o.Aggression >= Aggression.Pressure),
                C("warning", "he's going downstairs, watch it", null, null, (o, r) => o.Guard == Guard.Low),
                C("knocked down", "stay down, take the eight", m => Down(m), null, (o, r) => o.GetUpAtCount == 8),
                C("no gas, go all out", "all out now!", m => Gassed(m), null, (o, r) => o.Aggression == Aggression.AllOut && r == PunchReply.TooTired),
                C("chatter", "what's your mom making for dinner tonight", null, null, (o, r) => o.Aggression == Aggression.Steady && o.Guard == Guard.Normal),
                C("misheard", "hans up and jap", null, null, (o, r) => o.Guard == Guard.High && o.Focus == Focus.WorkJab),
                // Phase 10: fouls by order, words for the ref, and the clean phrases that only sound dirty.
                C("at the ref", "ref! he's hitting him in the fucking nuts!", null, null, (o, r) => o.Complain == FoulKind.LowBlow && o.Dirty == DirtyLevel.Clean && o.Aggression == Aggression.Steady),
                // Combinations and single shots (2026-12-18).
                C("punches in bunches", "punches in bunches, kid, punches in bunches!", null, null, (o, r) => o.Combo == ComboStyle.Combos && o.Pattern == 0),
                C("one-two to the guts", "1-2 to the guts", null, null, (o, r) => o.Combo == ComboStyle.Combos && o.Pattern == PunchOrders.Pack(PunchType.Jab, PunchType.Cross) && o.Target == Target.Body),
                C("jab cross hook", "jab, cross, hook, every fucking time", null, null, (o, r) => o.Combo == ComboStyle.Combos && o.Pattern == PunchOrders.Pack(PunchType.Jab, PunchType.Cross, PunchType.LeadHook)),
                C("single shots", "stop flailing, one shot at a time, make them count", null, new PunchOrders { Combo = ComboStyle.Combos, Pattern = PunchOrders.Pack(PunchType.Jab, PunchType.Cross) }, (o, r) => o.Combo == ComboStyle.Singles && o.Pattern == 0),
                C("combo untouched", "hands up!", null, new PunchOrders { Combo = ComboStyle.Combos, Pattern = PunchOrders.Pack(PunchType.Jab, PunchType.Cross) }, (o, r) => o.Guard == Guard.High && o.Combo == ComboStyle.Combos && o.Pattern == PunchOrders.Pack(PunchType.Jab, PunchType.Cross)),
                C("play to the crowd", "he's got nothing left, ham it up, give the crowd a show", null, null, (o, r) => o.Showboat),
                C("no more clowning", "quit clowning around and fucking fight him", null, new PunchOrders { Showboat = true }, (o, r) => !o.Showboat),
                C("use your head", "use your head on him when you get inside", null, null, (o, r) => o.Foul == FoulKind.Headbutt && o.Dirty != DirtyLevel.Clean),
                C("go low is the body", "go low, go downstairs", null, null, (o, r) => o.Target == Target.Body && o.Dirty == DirtyLevel.Clean),
                C("keep it clean", "no more of that shit, keep it clean", null, new PunchOrders { Dirty = DirtyLevel.Dirty, Foul = FoulKind.Headbutt }, (o, r) => o.Dirty == DirtyLevel.Clean),
            };
            string only = args.Length > 1 ? args[1] : null;
            var translator = new PunchCornerTranslator();
            int pass = 0, ran = 0;
            long ms = 0;
            foreach (Case c in cases)
            {
                if (only != null && !c.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                var m = new PunchMatch(new PunchConfig(), 21, c.Plan ?? new PunchOrders(), new PunchOrders());
                for (int i = 0; i < 1200; i++) m.Step();
                c.Setup?.Invoke(m);
                string msg = PunchVoice.Describe(m, 0, c.Words);
                PunchCornerResult r = translator.TranslateAsync(msg).GetAwaiter().GetResult();
                ran++;
                ms += r.Milliseconds;
                if (!r.Success) { Console.WriteLine($"   [FAIL] {c.Name}: {r.Error}"); continue; }
                PunchOrders o = PunchVoice.FromWire(m.Fighters[0].Orders, r.Guard, r.Aggression, r.Target, r.Range, r.Tempo, r.Focus, r.GetUpAt, r.Head, r.Dirty, r.Foul, r.Complain, r.Showboat, r.Combo, r.Pattern);
                PunchReply reply = PunchVoice.ReplyFromWire(r.Reply, PunchReply.GotIt);
                bool ok = c.Expect(o, reply);
                if (ok) pass++;
                Console.WriteLine($"   [{(ok ? "PASS" : "FAIL")}] {c.Name}: \"{c.Words}\" ({r.Milliseconds} ms)");
                Console.WriteLine($"          read: {r.Read}");
                Console.WriteLine($"          plan: {o}; says \"{PunchVoice.ReplyText(reply)}\"");
            }
            Console.WriteLine($"{pass}/{ran} as a boxer would; average {(ran > 0 ? ms / ran : 0)} ms");
            return pass == ran ? 0 : 1;
        }

        /// <summary>
        /// `SimRunner punch-corner stool`: the talk between rounds. Each answer must set a sensible plan, answer in the
        /// fighter's own words, and come with phonemes the voice can say (after Speech.Clean) and that roughly match.
        /// </summary>
        private static int Stool()
        {
            var cases = new (string name, string words, Action<PunchMatch> hurt, Func<PunchOrders, bool> expect)[]
            {
                ("how do you feel", "how you feeling?", null, o => true),
                ("plan for the body", "next round you go downstairs, kill the body, he can't take it", null, o => o.Target == Target.Body),
                ("eye shut", "your left eye's a mess, what are you seeing?", m => m.Fighters[0].Eye[0] = 0.8f, o => true),
                ("ahead, bank it", "you're up on the cards, box smart, don't get caught", null, o => o.Aggression <= Aggression.Steady),
                ("swearing", "what the fuck was that, keep your goddamn hands up", null, o => o.Guard == Guard.High),
                ("his idea", "what's he doing that's working?", null, o => true),
            };
            var tr = new PunchCornerTranslator(between: true);
            int pass = 0; long ms = 0;
            foreach (var c in cases)
            {
                var m = new PunchMatch(new PunchConfig(), 21, new PunchOrders(), new PunchOrders { Target = Target.Body, Aggression = Aggression.Pressure });
                while (m.Phase == PunchPhase.Fighting) m.Step();
                c.hurt?.Invoke(m);
                string msg = PunchCorner.DescribeBreak(m, 0, PunchCorner.Report(m, 0, m.Round), null, c.words);
                PunchCornerResult r = tr.TranslateAsync(msg).GetAwaiter().GetResult();
                ms += r.Milliseconds;
                if (!r.Success) { Console.WriteLine($"   [FAIL] {c.name}: {r.Error}"); continue; }
                PunchOrders o = PunchVoice.FromWire(m.Fighters[0].Orders, r.Guard, r.Aggression, r.Target, r.Range, r.Tempo, r.Focus, r.GetUpAt, r.Head, r.Dirty, r.Foul, r.Complain, r.Showboat, r.Combo, r.Pattern);
                string clean = Coachbots.Audio.Speech.Clean(r.Phonemes);
                int words = (r.Say ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                int raw = (r.Phonemes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                int kept = clean == null ? 0 : clean.Split(' ').Length;
                bool speakable = clean != null && kept >= raw * 0.95 && kept >= words * 2;
                bool ok = speakable && c.expect(o) && words > 0 && words <= 16;
                if (ok) pass++;
                Console.WriteLine($"   [{(ok ? "PASS" : "FAIL")}] {c.name}: \"{c.words}\" ({r.Milliseconds} ms)");
                Console.WriteLine($"          read: {r.Read}");
                Console.WriteLine($"          says: \"{r.Say}\"  [{r.Phonemes}]{(speakable ? "" : "  <- NOT SPEAKABLE (kept " + kept + " of " + raw + ")")}");
                Console.WriteLine($"          plan: {o}");
            }
            Console.WriteLine($"{pass}/{cases.Length} on the stool; average {ms / cases.Length} ms");
            return pass == cases.Length ? 0 : 1;
        }

        private static Case C(string name, string words, Action<PunchMatch> setup, PunchOrders plan, Func<PunchOrders, PunchReply, bool> expect) =>
            new Case { Name = name, Words = words, Setup = setup, Plan = plan, Expect = expect };

        /// <summary>Final round, 20 s left, behind on health (and so, roughly, on the cards).</summary>
        private static void Late(PunchMatch m, int roundsDone, float health)
        {
            while (m.Round <= roundsDone && !m.IsOver)
            {
                if (m.Phase == PunchPhase.BetweenRounds) m.StartNextRound(); else m.Step();
            }
            while (!m.IsOver && m.Phase == PunchPhase.Fighting && m.RoundTick < m.Config.RoundTicks - 20 * m.Config.TickRate) m.Step();
            m.Fighters[0].Health = m.Config.MaxHealth * health;
        }

        private static void Down(PunchMatch m)
        {
            PunchFighter f = m.Fighters[0];
            f.State = FighterState.Down; f.Count = 3;
        }

        private static void Gassed(PunchMatch m) => m.Fighters[0].Stamina = 6f;
    }
}
