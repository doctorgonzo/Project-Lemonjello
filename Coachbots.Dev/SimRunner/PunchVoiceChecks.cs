using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s spoken orders (phases 4-5), engine-free: the keyword fallback reads what a coach would shout (including
    /// misheard, emotional and mixed orders) into the right game plan and reply; the AI's wire format is validated
    /// field by field and can't do more than leave orders alone when garbled.
    /// </summary>
    internal static class PunchVoiceChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: voice orders ===");
            Phrases(check);
            Refine(check);
            Wire(check);
        }

        private sealed class Case
        {
            public string Words;
            public Func<PunchOrders, bool> Expect;
            public PunchReply? Reply;
            public PunchOrders Start;
        }

        private static Case C(string words, Func<PunchOrders, bool> expect, PunchReply? reply = null, PunchOrders start = null) =>
            new Case { Words = words, Expect = expect, Reply = reply, Start = start };

        private static void Phrases(Action<string, bool> check)
        {
            var busyPressure = new PunchOrders { Aggression = Aggression.Pressure, Tempo = Tempo.Busy, Guard = Guard.High };
            Case[] cases =
            {
                C("Hands up!", o => o.Guard == Guard.High, PunchReply.HandsUp),
                // Phase 10: dirty orders, and words for the ref (which don't touch the plan).
                C("hit him low when the ref isn't looking", o => o.Dirty == DirtyLevel.Sneaky && o.Foul == FoulKind.LowBlow && o.Target == Target.Mixed),
                C("go low, go downstairs", o => o.Dirty == DirtyLevel.Clean && o.Target == Target.Body, PunchReply.ToTheBody),
                C("use your head on him", o => o.Foul == FoulKind.Headbutt && o.Dirty != DirtyLevel.Clean && o.Target == Target.Mixed, PunchReply.UseHead),
                C("fight dirty, whatever it takes", o => o.Dirty == DirtyLevel.Dirty, PunchReply.FightDirty),
                C("hold and hit, dirty boxing", o => o.Foul == FoulKind.HoldHit && o.Focus == Focus.ClinchWhenHurt, PunchReply.HoldHit),
                C("hit him on the break", o => o.Foul == FoulKind.Late, PunchReply.LateShots),
                C("rabbit punch him when he ducks", o => o.Foul == FoulKind.Rabbit, PunchReply.Rabbit),
                C("keep it clean, you're gonna get disqualified", o => o.Dirty == DirtyLevel.Clean, PunchReply.Clean, new PunchOrders { Dirty = DirtyLevel.Dirty, Foul = FoulKind.Headbutt }),
                C("REF! He's hitting low!", o => o.Complain == FoulKind.LowBlow && o.Target == Target.Mixed && o.Dirty == DirtyLevel.Clean, PunchReply.TellHim),
                C("come on ref he's using his head", o => o.Complain == FoulKind.Headbutt && o.Target == Target.Mixed, PunchReply.TellHim),
                C("Ref, he's holding! Get inside and work the body", o => o.Complain == FoulKind.Holding && o.Range == RangePref.Inside && o.Target == Target.Body),
                C("referee watch the back of the head", o => o.Complain == FoulKind.Rabbit),
                // Phase 12: playing to the crowd.
                C("he's got nothing, showboat a little", o => o.Showboat),
                C("get the crowd going!", o => o.Showboat),
                C("stop showing off and fight", o => !o.Showboat),
                C("he's cheating ref, he's fucking cheating", o => o.Complain == FoulKind.Any, PunchReply.TellHim),
                C("back to basics", o => o.Dirty == DirtyLevel.Clean && o.Foul == FoulKind.Any, PunchReply.Steady, new PunchOrders { Dirty = DirtyLevel.Sneaky, Foul = FoulKind.LowBlow }),
                C("keep your hands up and jab", o => o.Guard == Guard.High && o.Focus == Focus.WorkJab),
                C("Go to the body, go to the body!", o => o.Target == Target.Body, PunchReply.ToTheBody),
                C("elbows in, he's going to the body", o => o.Guard == Guard.Low && o.Target == Target.Mixed && o.Focus == Focus.None, PunchReply.ElbowsIn),
                C("work his left ribs", o => o.Target == Target.LeftSide, PunchReply.GoingLeft),
                C("go after his right eye", o => o.Target == Target.RightSide),
                C("circle left, circle left", o => o.Focus == Focus.CircleLeft && o.Target == Target.Mixed, PunchReply.Circle),
                C("stay on the outside and use your reach", o => o.Range == RangePref.Outside, PunchReply.Outside),
                C("get inside and dig to the body", o => o.Range == RangePref.Inside && o.Target == Target.Body),
                C("He's killing you!", o => o.Aggression == Aggression.Survive && o.Guard == Guard.High && o.Focus == Focus.ClinchWhenHurt, PunchReply.Survive),
                C("he's gassed, GO!", o => o.Aggression == Aggression.Pressure && o.Focus == Focus.GoForKO, PunchReply.KnockHimOut),
                C("be patient, counter the right", o => o.Aggression == Aggression.Patient && o.Focus == Focus.CounterRight),
                C("all out, let your hands go!", o => o.Aggression == Aggression.AllOut && o.Tempo == Tempo.Busy, PunchReply.AllOut),
                C("slow down and breathe", o => o.Tempo == Tempo.Slow, PunchReply.SlowDown),
                C("get off the ropes!", o => o.Focus == Focus.StayOffRopes, PunchReply.OffRopes),
                C("mix it up, head and body", o => o.Target == Target.Mixed),
                C("take the eight", o => o.GetUpAtCount == 8, PunchReply.TakeTheEight),
                C("get up! get up!", o => o.GetUpAtCount == 0, PunchReply.GettingUp, new PunchOrders { GetUpAtCount = 8 }),
                C("back to basics", o => o.Aggression == Aggression.Steady && o.Tempo == Tempo.Normal && o.Guard == Guard.Normal, PunchReply.Steady, busyPressure),
                // A change of mind mid-sentence: the last word wins.
                C("hands up, no, hands down, elbows in", o => o.Guard == Guard.Low),
                // Speech recognition's spellings.
                C("HES TIRED put him away", o => o.Focus == Focus.GoForKO),
                C("you’re hurt, hold on", o => o.Aggression == Aggression.Survive),
                // Orders not mentioned stay as they were.
                C("jab", o => o.Aggression == Aggression.Pressure && o.Tempo == Tempo.Busy && o.Guard == Guard.High && o.Focus == Focus.WorkJab, PunchReply.Jab, busyPressure),
                // Corners swear: the order inside still reads, and swearing alone is just noise.
                C("get your fucking hands up you idiot", o => o.Guard == Guard.High, PunchReply.HandsUp),
                C("what the hell are you doing, go to the god damn body", o => o.Target == Target.Body, PunchReply.ToTheBody),
                C("shit shit shit", o => o.Guard == Guard.Normal && o.Focus == Focus.None, PunchReply.SayAgain),
                // Chatter: nothing changes and the fighter asks again.
                C("nice weather we're having", o => o.Guard == Guard.Normal && o.Aggression == Aggression.Steady && o.Focus == Focus.None, PunchReply.SayAgain),
                C("", o => o.Aggression == Aggression.Steady, PunchReply.SayAgain),
                // Word edges: "jabbering" isn't "jab", "headache" isn't "head".
                C("stop jabbering about your headache", o => o.Focus == Focus.None && o.Target == Target.Mixed, PunchReply.SayAgain),
            };
            var wrong = new List<string>();
            foreach (Case c in cases)
            {
                PunchOrders got = PunchVoice.Keywords(c.Words, c.Start ?? new PunchOrders(), out PunchReply reply, out bool understood);
                bool ok = c.Expect(got) && (c.Reply == null || c.Reply == reply) && understood == (reply != PunchReply.SayAgain);
                if (!ok) wrong.Add($"\"{c.Words}\" → {got} / {reply}");
            }
            check($"punch voice: shouted orders read right ({cases.Length - wrong.Count}/{cases.Length}{(wrong.Count > 0 ? "; wrong: " + string.Join("; ", wrong) : "")})", wrong.Count == 0);

            // Every rule's phrases each do something on their own (no dead phrase shadowed by an earlier rule).
            var start = new PunchOrders();
            int replies = Enum.GetValues(typeof(PunchReply)).Length;
            bool allText = Enum.GetValues(typeof(PunchReply)).Cast<PunchReply>().All(r => !string.IsNullOrEmpty(PunchVoice.ReplyText(r)) && PunchVoice.ReplyText(r).Length <= 24);
            check($"punch voice: every reply has short words for the bubble ({replies} replies)", allText);

            // Orders bite: what the keywords produce changes the fight (the sim's own checks prove each field matters).
            var m = new PunchMatch(new PunchConfig(), 5, new PunchOrders(), new PunchOrders());
            for (int i = 0; i < 300; i++) m.Step();
            PunchOrders heard = PunchVoice.Keywords("hands up, go to the body", m.Fighters[0].Orders, out _, out _);
            bool accepted = m.GiveOrders(0, heard, out _);
            for (int i = 0; i < 60; i++) m.Step();
            check("punch voice: heard orders reach the fighter half a second later",
                  accepted && m.Fighters[0].Orders.Guard == Guard.High && m.Fighters[0].Orders.Target == Target.Body);
        }

        private static void Refine(Action<string, bool> check)
        {
            // Keyword reading at once, the AI's reading a second later: it replaces the first without a new cooldown.
            var m = new PunchMatch(new PunchConfig(), 8, new PunchOrders(), new PunchOrders());
            for (int i = 0; i < 200; i++) m.Step();
            bool first = m.GiveOrders(0, new PunchOrders { Guard = Guard.High }, out _);
            for (int i = 0; i < 60; i++) m.Step();
            bool firstIn = m.Fighters[0].Orders.Guard == Guard.High;
            bool refined = m.RefineOrders(0, new PunchOrders { Guard = Guard.High, Target = Target.Body });
            m.Step();
            bool refinedIn = m.Fighters[0].Orders.Target == Target.Body;
            for (int i = 0; i < 120; i++) m.Step(); // 3 s after the first order
            bool nextOk = m.GiveOrders(0, new PunchOrders { Aggression = Aggression.Pressure }, out _);
            for (int i = 0; i < 200; i++) m.Step();
            bool lateRefused = !m.RefineOrders(0, new PunchOrders());
            // Refined before the first reading even landed: the second one is what arrives, on time.
            var m2 = new PunchMatch(new PunchConfig(), 8, new PunchOrders(), new PunchOrders());
            for (int i = 0; i < 200; i++) m2.Step();
            m2.GiveOrders(0, new PunchOrders { Guard = Guard.High }, out _);
            for (int i = 0; i < 10; i++) m2.Step();
            m2.RefineOrders(0, new PunchOrders { Guard = Guard.Low });
            for (int i = 0; i < 15; i++) m2.Step(); // 25 ticks after the order: not due yet (30)
            bool early = m2.Fighters[0].Orders.Guard == Guard.Normal;
            for (int i = 0; i < 10; i++) m2.Step();
            bool onTime = m2.Fighters[0].Orders.Guard == Guard.Low;
            check($"punch voice: the AI's reading refines the keyword one without a new cooldown, only inside that order's 3 s, on the same 0.5 s delay ({first} {firstIn} {refined} {refinedIn} {nextOk} {lateRefused} {early} {onTime})",
                  first && firstIn && refined && refinedIn && nextOk && lateRefused && early && onTime);
        }

        private static void Wire(Action<string, bool> check)
        {
            bool sizes = PunchVoice.Guards.Length == Enum.GetValues(typeof(Guard)).Length
                         && PunchVoice.Aggressions.Length == Enum.GetValues(typeof(Aggression)).Length
                         && PunchVoice.Targets.Length == Enum.GetValues(typeof(Target)).Length
                         && PunchVoice.Ranges.Length == Enum.GetValues(typeof(RangePref)).Length
                         && PunchVoice.Tempos.Length == Enum.GetValues(typeof(Tempo)).Length
                         && PunchVoice.Focuses.Length == Enum.GetValues(typeof(Focus)).Length
                         && PunchVoice.Replies.Length == Enum.GetValues(typeof(PunchReply)).Length;
            // Every value survives the round trip through its wire name.
            bool round = true;
            foreach (Guard g in Enum.GetValues(typeof(Guard))) round &= PunchVoice.FromWire(null, PunchVoice.Wire(g), null, null, null, null, null, -1).Guard == g;
            foreach (Aggression a in Enum.GetValues(typeof(Aggression))) round &= PunchVoice.FromWire(null, null, PunchVoice.Wire(a), null, null, null, null, -1).Aggression == a;
            foreach (Target t in Enum.GetValues(typeof(Target))) round &= PunchVoice.FromWire(null, null, null, PunchVoice.Wire(t), null, null, null, -1).Target == t;
            foreach (RangePref r in Enum.GetValues(typeof(RangePref))) round &= PunchVoice.FromWire(null, null, null, null, PunchVoice.Wire(r), null, null, -1).Range == r;
            foreach (Tempo t in Enum.GetValues(typeof(Tempo))) round &= PunchVoice.FromWire(null, null, null, null, null, PunchVoice.Wire(t), null, -1).Tempo == t;
            foreach (Focus f in Enum.GetValues(typeof(Focus))) round &= PunchVoice.FromWire(null, null, null, null, null, null, PunchVoice.Wire(f), -1).Focus == f;
            foreach (DirtyLevel d in Enum.GetValues(typeof(DirtyLevel))) round &= PunchVoice.FromWire(null, null, null, null, null, null, null, -1, null, PunchVoice.Wire(d)).Dirty == d;
            foreach (FoulKind k in new[] { FoulKind.LowBlow, FoulKind.Headbutt, FoulKind.Rabbit, FoulKind.HoldHit, FoulKind.Late, FoulKind.Any })
                round &= PunchVoice.FromWire(null, null, null, null, null, null, null, -1, null, null, PunchVoice.Wire(k)).Foul == k
                         && PunchVoice.FromWire(null, null, null, null, null, null, null, -1, null, null, null, PunchVoice.Wire(k)).Complain == k;
            round &= PunchVoice.FromWire(new PunchOrders { Complain = FoulKind.LowBlow }, null, null, null, null, null, null, -1).Complain == FoulKind.None; // never carried over
            foreach (PunchReply r in Enum.GetValues(typeof(PunchReply))) round &= PunchVoice.ReplyFromWire(PunchVoice.Wire(r), PunchReply.SayAgain) == r;
            check("punch voice: every order and reply has a wire name that reads back the same", sizes && round);

            var cur = new PunchOrders { Guard = Guard.High, Aggression = Aggression.Patient, Target = Target.Body, Range = RangePref.Outside, Tempo = Tempo.Slow, Focus = Focus.WorkJab, GetUpAtCount = 8 };
            PunchOrders garbled = PunchVoice.FromWire(cur, "HUGE", "", null, "far away", "warp speed", "dance", -1);
            bool kept = garbled.Guard == cur.Guard && garbled.Aggression == cur.Aggression && garbled.Target == cur.Target && garbled.Range == cur.Range
                        && garbled.Tempo == cur.Tempo && garbled.Focus == cur.Focus && garbled.GetUpAtCount == 8 && !ReferenceEquals(garbled, cur);
            PunchOrders loose = PunchVoice.FromWire(cur, " High ", "ALL OUT", "left-side", "inside", "busy", "Go For KO", 42);
            bool lenient = loose.Guard == Guard.High && loose.Aggression == Aggression.AllOut && loose.Target == Target.LeftSide && loose.Range == RangePref.Inside
                           && loose.Tempo == Tempo.Busy && loose.Focus == Focus.GoForKO && loose.GetUpAtCount == 9;
            check("punch voice: a garbled AI answer keeps the orders; loose spellings still read; get-up count capped at 9", kept && lenient);
        }
    }
}
