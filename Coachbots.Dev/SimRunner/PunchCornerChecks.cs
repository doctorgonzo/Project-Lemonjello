using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Audio;
using Coachbots.Coach;
using Coachbots.Punch;
using Coachbots.PunchWire;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s corner between rounds (phase 6), engine-free: the fighter's report says only what the numbers back up,
    /// worst news first; every line it can say is speakable; the AI's message carries the round, the report and the talk
    /// and stays inside the server's limit; the agreed plan rides into the next round's messages; the AI's phonemes get
    /// tidied into something the synthesizer takes; the stool pose keeps the bones whole and the hips over the seat.
    /// </summary>
    internal static class PunchCornerChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: the corner between rounds ===");
            Speakable(check);
            Grounded(check);
            Variety(check);
            Messages(check);
            Phonemes(check);
            Sitting(check);
        }

        private static void Speakable(Action<string, bool> check)
        {
            var bad = new List<string>();
            int n = 0;
            foreach (CornerLine l in PunchCorner.AllLines())
            {
                n++;
                try { Speech.Check(l.Phonemes); } catch (FormatException e) { bad.Add(e.Message); }
                if (l.Text.Length > 60) bad.Add("too long: " + l.Text);
            }
            check($"every report line ({n}) can be spoken{(bad.Count > 0 ? ": " + bad[0] : "")}", bad.Count == 0 && n >= 30);
        }

        /// <summary>A fight stopped at the end of round 1, then hurt by hand.</summary>
        private static PunchMatch AfterRound(int seed, Action<PunchMatch> hurt = null)
        {
            var m = new PunchMatch(new PunchConfig(), seed, new PunchOrders(), new PunchOrders());
            while (m.Phase == PunchPhase.Fighting) m.Step();
            hurt?.Invoke(m);
            return m;
        }

        private static string Said(PunchMatch m) => string.Join(" | ", PunchCorner.Report(m, 0, m.Round).Select(l => l.Text));

        private static void Grounded(Action<string, bool> check)
        {
            static void Fresh(PunchFighter f)
            {
                f.Health = 100f; f.Stamina = 100f;
                for (int s = 0; s < 2; s++) { f.Eye[s] = 0f; f.Ribs[s] = 0f; f.Cheek[s] = 0f; }
            }
            PunchMatch eye = AfterRound(3, m => { Fresh(m.Fighters[0]); m.Fighters[0].Eye[1] = 0.8f; });
            string s1 = Said(eye);
            check($"a shut right eye is the first thing it says ({s1})", s1.StartsWith("My right eye's closing"));

            PunchMatch ribs = AfterRound(3, m => { Fresh(m.Fighters[0]); m.Fighters[0].Ribs[0] = 0.7f; m.Fighters[0].Stamina = 20f; });
            string s2 = Said(ribs);
            check($"hurt left ribs and no gas both get said ({s2})", s2.Contains("left ribs are killing me") && s2.Contains("gassed"));

            PunchMatch fine = AfterRound(5, m => { Fresh(m.Fighters[0]); Fresh(m.Fighters[1]); });
            string s3 = Said(fine);
            bool claimsHurt = s3.Contains("eye") || s3.Contains("ribs") || s3.Contains("gassed") || s3.Contains("tired") || s3.Contains("legs") || s3.Contains("hurt");
            check($"a fresh fighter claims no injury ({s3})", !claimsHurt);

            PunchMatch his = AfterRound(5, m => { Fresh(m.Fighters[0]); m.Fighters[1].Eye[0] = 0.7f; });
            check($"it notices the opponent's damage ({Said(his)})", Said(his).Contains("His left eye's going"));

            // Every line any of 40 real fights produces is backed by the numbers.
            int lies = 0, total = 0;
            string lie = "";
            for (int seed = 1; seed <= 40; seed++)
            {
                var m = new PunchMatch(new PunchConfig(), seed, new PunchOrders(), new PunchOrders());
                while (!m.IsOver)
                {
                    if (m.Phase == PunchPhase.Fighting) { m.Step(); continue; }
                    PunchFighter f = m.Fighters[0];
                    List<CornerLine> r = PunchCorner.Report(m, 0, m.Round);
                    foreach (CornerLine l in r)
                    {
                        total++;
                        bool ok = true;
                        for (int s = 0; s < 2; s++)
                        {
                            string w = s == 0 ? "left" : "right";
                            if (l.Text.Contains($"{w} eye's closing")) ok &= f.Eye[s] >= 0.55f;
                            if (l.Text.StartsWith(char.ToUpperInvariant(w[0]) + w.Substring(1) + " eye's swelling")) ok &= f.Eye[s] >= 0.3f;
                            if (l.Text.Contains($"{w} ribs are killing")) ok &= f.Ribs[s] >= 0.5f;
                        }
                        if (l.Text.Contains("gassed")) ok &= f.Stamina < 30f;
                        if (l.Text.Contains("legs are gone")) ok &= f.Health < 35f;
                        if (l.Text.Contains("put me down")) ok &= PunchReport.Lines(m.Events, m.Round)[1].KnockdownsScored > 0;
                        if (!ok) { lies++; lie = l.Text; }
                    }
                    if (r.Count < 1 || r.Count > PunchCorner.MaxReport || r.Select(l => l.Text).Distinct().Count() != r.Count) { lies++; lie = "bad count"; }
                    m.StartNextRound();
                }
            }
            check($"over 40 fights every corner report is backed by the numbers ({total} lines{(lies > 0 ? ", wrong: " + lie : "")})", lies == 0 && total > 60);
        }

        private static void Variety(Action<string, bool> check)
        {
            var seen = new HashSet<string>();
            for (int seed = 1; seed <= 60; seed++)
            {
                var m = new PunchMatch(new PunchConfig(), seed, Plan(seed), Plan(seed * 7 + 1));
                while (!m.IsOver)
                {
                    if (m.Phase == PunchPhase.Fighting) { m.Step(); continue; }
                    foreach (CornerLine l in PunchCorner.Report(m, 0, m.Round)) seen.Add(l.Text);
                    m.StartNextRound();
                }
            }
            check($"the reports vary with the fight ({seen.Count} different lines over 60 fights)", seen.Count >= 12);
        }

        /// <summary>A random but legal game plan, so the fights differ.</summary>
        private static PunchOrders Plan(int seed)
        {
            var r = new Random(seed);
            return new PunchOrders
            {
                Guard = (Guard)r.Next(3), Aggression = (Aggression)r.Next(5), Target = (Target)r.Next(5),
                Range = (RangePref)r.Next(3), Tempo = (Tempo)r.Next(3), Focus = (Focus)r.Next(10),
            };
        }

        private static void Messages(Action<string, bool> check)
        {
            PunchMatch m = AfterRound(8);
            List<CornerLine> report = PunchCorner.Report(m, 0, m.Round);
            var talk = new List<CornerTurn>
            {
                new CornerTurn { Coach = true, Text = "how's the eye" },
                new CornerTurn { Coach = false, Text = "Can't see his right coming." },
            };
            string msg = PunchCorner.DescribeBreak(m, 0, report, talk, "then stay on his left side and work the body");
            check("the stool message carries the round, the report, the talk and the words",
                msg.Contains("Between rounds 1 and 2") && msg.Contains(report[0].Text) && msg.Contains("Coach: how's the eye")
                && msg.Contains("You: Can't see his right coming.") && msg.Contains("work the body") && msg.Contains("Plan for next round so far"));

            var longTalk = new List<CornerTurn>();
            string rant = string.Concat(Enumerable.Repeat("listen to me you idiot ", 30));
            for (int i = 0; i < 40; i++) longTalk.Add(new CornerTurn { Coach = i % 2 == 0, Text = rant });
            string big = PunchCorner.DescribeBreak(m, 0, report, longTalk, rant);
            check($"even a long rant stays inside the server's limit ({big.Length} of 6000 chars)", big.Length < 6000);

            var agreed = new PunchOrders { Target = Target.Body, Range = RangePref.Inside };
            string note = PunchCorner.AgreedNote(talk, agreed);
            string inRound = PunchVoice.Describe(m, 0, "like we said!", note);
            check("the plan agreed on the stool rides into the next round's messages",
                note != null && note.Contains("\"target\": \"body\"") && inRound.Contains("In the corner before this round") && PunchCorner.AgreedNote(null, agreed) == null);

            var parsed = new PunchCornerResult();
            bool ok = PunchCornerTranslator.Parse("{\"read\":\"x\",\"guard\":\"high\",\"say\":\"Body it is, coach.\",\"phonemes\":\"B AA1 D IY _ IH1 T _ IH Z\"}", parsed);
            check("the stool answer's words and phonemes are read", ok && parsed.Say == "Body it is, coach." && parsed.Phonemes.StartsWith("B AA1"));
        }

        private static void Phonemes(Action<string, bool> check)
        {
            string a = Speech.Clean("hh ah0 l ow1, k ow2 ch!");
            bool aOk = a == "HH AH L OW1 K OW CH";
            string b = Speech.Clean("G AA1 T _ IH1 T _ XX K OW1 CH.");
            bool bOk = b == "G AA1 T _ IH1 T _ K OW1 CH";
            bool cOk = Speech.Clean("") == null && Speech.Clean("_ _ ??") == null && Speech.Clean("hello there") == null;
            bool all = true;
            foreach (string s in new[] { a, b }) { try { if (s != null) Speech.Check(s); } catch (FormatException) { all = false; } }
            check($"the AI's phonemes are tidied into what the voice takes ({a} / {b})", aOk && bOk && cOk && all);
        }

        private static void Sitting(Action<string, bool> check)
        {
            var j = new V3[(int)Joint.Count];
            WireSkeleton.Solve(WirePoses.Sit, j);
            float Len(Joint x, Joint y) => (j[(int)x] - j[(int)y]).Length;
            bool bones = MathF.Abs(Len(Joint.HipL, Joint.KneeL) - WireSkeleton.Thigh) < 0.6f && MathF.Abs(Len(Joint.KneeL, Joint.FootL) - WireSkeleton.Shin) < 0.6f
                && MathF.Abs(Len(Joint.HipR, Joint.KneeR) - WireSkeleton.Thigh) < 0.6f && MathF.Abs(Len(Joint.KneeR, Joint.FootR) - WireSkeleton.Shin) < 0.6f
                && MathF.Abs(Len(Joint.ShoulderL, Joint.ElbowL) - WireSkeleton.UpperArm) < 0.6f && MathF.Abs(Len(Joint.ElbowL, Joint.GloveL) - WireSkeleton.Forearm) < 0.6f;
            float hip = j[(int)Joint.Pelvis].Y;
            bool seat = hip > WirePoses.StoolHeight && hip < WirePoses.StoolHeight + 14f;
            bool kneesForward = j[(int)Joint.KneeL].Z > j[(int)Joint.Pelvis].Z + 20f && j[(int)Joint.KneeR].Z > j[(int)Joint.Pelvis].Z + 20f;
            bool feetDown = MathF.Abs(j[(int)Joint.FootL].Y) < 1f && MathF.Abs(j[(int)Joint.FootR].Y) < 1f;
            bool glovesLow = j[(int)Joint.GloveL].Y < hip + 30f && j[(int)Joint.GloveR].Y < hip + 30f;
            check($"on the stool: bones whole, hips on the seat ({hip:0}), knees forward, feet down, gloves resting", bones && seat && kneesForward && feetDown && glovesLow);
        }
    }
}
