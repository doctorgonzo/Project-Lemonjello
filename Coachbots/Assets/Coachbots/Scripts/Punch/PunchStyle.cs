using System;
using System.Collections.Generic;

namespace Coachbots.Punch
{
    /// <summary>
    /// A fighter's body and habits (phase 7): what makes one opponent need different advice from the next. All
    /// multipliers are 1 for an ordinary fighter (<see cref="Standard"/>). The corner's orders still drive everything;
    /// a style only changes how well the body does it, which punches it likes, and how its own corner thinks.
    /// </summary>
    public sealed class PunchStyle
    {
        public string Id = "standard", Name = "RIVAL", Nickname = "";
        /// <summary>What a scout would tell you, one line (shown on the ladder and in the pre-fight corner).</summary>
        public string Scouting = "An honest fighter. No tricks.";
        /// <summary>What your fighter says about it before the bell, with phonemes for its voice.</summary>
        public CornerLine PreFight;

        /// <summary>Damage dealt.</summary>
        public float Power = 1f;
        /// <summary>Damage taken is divided by this.</summary>
        public float Chin = 1f;
        /// <summary>Wind-ups are divided by this (fast hands = shorter tells).</summary>
        public float HandSpeed = 1f;
        /// <summary>Wind-ups are multiplied by this on top: a big, readable tell.</summary>
        public float Tell = 1f;
        /// <summary>Stamina regen.</summary>
        public float Engine = 1f;
        /// <summary>Added to every punch's reach.</summary>
        public float Reach;
        /// <summary>Added to the chance of reacting to a punch at all (defensive instincts).</summary>
        public float React;
        /// <summary>Added to the chance a primed counter is thrown (a counterpuncher's whole game).</summary>
        public float CounterInstinct;
        /// <summary>Added to the chance a block is a perfect one (a parrier's eye for timing; phase 9).</summary>
        public float Timing;
        /// <summary>Right hand leads: every punch comes from the other hand, and an orthodox fighter reads it late.</summary>
        public bool Southpaw;
        /// <summary>How much it likes each punch (jab, cross, lead hook, rear hook, uppercut, lead body, rear body).</summary>
        public float[] PunchBias = { 1f, 1f, 1f, 1f, 1f, 1f, 1f };

        /// <summary>Its corner's plan for each round (the last repeats). Empty: a random plan each round.</summary>
        public PunchOrders[] RoundPlans = Array.Empty<PunchOrders>();
        /// <summary>Its corner adjusts mid-round: elbows in when the ribs go, hands up when an eye goes.</summary>
        public bool Adapts = true;
        /// <summary>The mirror: its corner copies the plan the other corner used last round.</summary>
        public bool Mirror;
        /// <summary>Phase 10: how dirty it fights by nature (its corner can make it dirtier), and the foul it likes.</summary>
        public DirtyLevel Dirty = DirtyLevel.Clean;
        public FoulKind Foul = FoulKind.Any;
        /// <summary>Phase 12: a showman: its corner has it play to the crowd when it's well ahead.</summary>
        public bool Showboat;

        public static PunchStyle Standard => new PunchStyle();

        public override string ToString() => Name;
    }

    /// <summary>The six opponents of the career ladder (all original), in ladder order. Built per call (no static tables).</summary>
    public static class PunchOpponents
    {
        private static PunchOrders O(Guard g = Guard.Normal, Aggression a = Aggression.Steady, Target t = Target.Mixed, RangePref r = RangePref.Mid, Tempo te = Tempo.Normal, Focus f = Focus.None, HeadMove h = HeadMove.Move) =>
            new PunchOrders { Guard = g, Aggression = a, Target = t, Range = r, Tempo = te, Focus = f, Head = h };

        private static CornerLine L(string text, string ph) => new CornerLine { Text = text, Phonemes = ph };

        public static List<PunchStyle> Ladder() => new List<PunchStyle>
        {
            new PunchStyle
            {
                Id = "marrow", Name = "SILAS MARROW", Nickname = "THE WAIT",
                Scouting = "A patient counterpuncher who catches everything on the gloves. Lead lazy and he makes you pay.",
                PreFight = L("He waits for me to miss. He can't slip what goes to the body.", "HH IY _ W EY1 T S _ F ER _ M IY _ T UW _ M IH1 S _ _ HH IY _ K AE1 N T _ S L IH1 P _ W AH T _ G OW1 Z _ T UW _ DH AH _ B AA1 D IY"),
                React = 0.16f, CounterInstinct = 0.3f, HandSpeed = 1.1f, Adapts = false, Timing = 0.12f,
                PunchBias = new[] { 0.8f, 1.3f, 1f, 1f, 0.8f, 0.6f, 0.6f },
                RoundPlans = new[] { O(Guard.High, Aggression.Patient, r: RangePref.Outside, f: Focus.CounterRight) },
            },
            new PunchStyle
            {
                Id = "kettle", Name = "MO KETTLE", Nickname = "GUT CHECK",
                Scouting = "A body-snatcher who bobs and weaves his way in. Hooks roll off him; uppercuts don't. Strays low and uses his head when the ref's blind: tell the ref.",
                PreFight = L("He lives downstairs. Keep my elbows tight.", "HH IY _ L IH1 V Z _ D AW1 N S T EH1 R Z _ _ K IY1 P _ M AY _ EH1 L B OW Z _ T AY1 T"),
                Engine = 0.96f, Dirty = DirtyLevel.Sneaky, // phase 12: a touch less gas, so staying outside still beats him with the crowd's lift in
                PunchBias = new[] { 0.7f, 0.7f, 0.8f, 0.8f, 0.7f, 2.4f, 2.2f },
                RoundPlans = new[] { O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside, te: Tempo.Busy, h: HeadMove.Weave) },
            },
            new PunchStyle
            {
                Id = "tull", Name = "OREN TULL", Nickname = "BIG",
                Scouting = "A slow giant who swings for the fences. You'll see the haymaker coming.",
                PreFight = L("He's huge. But that right hand takes forever. I can make it miss.", "HH IY Z _ HH Y UW1 JH _ _ B AH T _ DH AE T _ R AY1 T _ HH AE1 N D _ T EY1 K S _ F ER EH1 V ER _ _ AY _ K AE N _ M EY1 K _ IH T _ M IH1 S"),
                Power = 1.4f, Chin = 1.2f, HandSpeed = 0.76f, Tell = 1.9f, Engine = 0.7f, Reach = 15f, Adapts = false, // retuned for heavy hands (2026-12-17): seen from further off, less gas; 2026-12-18: was 1.45 / 0.8, before his corner kept him on its plan after a stun
                PunchBias = new[] { 0.6f, 1.2f, 0.8f, 3.2f, 1.6f, 0.6f, 0.8f },
                RoundPlans = new[] { O(Guard.Low, Aggression.Pressure, Target.Head, f: Focus.GoForKO) },
            },
            new PunchStyle
            {
                Id = "duarte", Name = "LEFTY DUARTE", Nickname = "",
                Scouting = "A southpaw. His left comes from where you don't look. Circle away from it.",
                PreFight = L("A lefty. Everything's backwards. Keep me moving left.", "AH _ L EH1 F T IY _ _ EH1 V R IY TH IH NG Z _ B AE1 K W ER D Z _ _ K IY1 P _ M IY _ M UW1 V IH NG _ L EH1 F T"),
                Southpaw = true, Power = 1.0f, Showboat = true, // was 1.15: with heavy hands his angle is edge enough
                PunchBias = new[] { 1.2f, 1.4f, 1f, 1f, 0.8f, 0.8f, 0.8f },
                RoundPlans = new[] { O(Guard.Low), O(Guard.Low, Aggression.Pressure), O(Guard.Low, r: RangePref.Inside) },
            },
            new PunchStyle
            {
                Id = "sato", Name = "KIT SATO", Nickname = "CHAMELEON",
                Scouting = "Changes style every round. Read him again in the corner.",
                PreFight = L("He changes it up every round. Tell me what you see.", "HH IY _ CH EY1 N JH IH Z _ IH T _ AH1 P _ EH1 V R IY _ R AW1 N D _ _ T EH1 L _ M IY _ W AH T _ Y UW _ S IY1"),
                Power = 1.0f, Chin = 1.06f, Engine = 0.86f, HandSpeed = 0.94f, // retuned for heavy hands (2026-12-17), and for a corner that keeps to its plan (2026-12-18: chin was 1, engine 0.9)
                RoundPlans = new[]
                {
                    O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside, te: Tempo.Busy),
                    O(Guard.High, Aggression.Patient, r: RangePref.Outside, f: Focus.Parry, h: HeadMove.Still),
                    O(a: Aggression.Pressure, r: RangePref.Outside, te: Tempo.Busy, f: Focus.WorkJab, h: HeadMove.Weave),
                    O(Guard.Low, Aggression.AllOut, Target.Head, RangePref.Inside, f: Focus.GoForKO),
                    O(Guard.High, Aggression.Patient, Target.Body, RangePref.Mid),
                },
            },
            new PunchStyle
            {
                Id = "echo", Name = "THE ECHO", Nickname = "CHAMPION",
                Scouting = "The champion. He fights your plan back at you, one round late.",
                PreFight = L("Whatever we did last round, he'll do to us. Keep changing.", "W AH T EH1 V ER _ W IY _ D IH1 D _ L AE1 S T _ R AW1 N D _ _ HH IY L _ D UW1 _ T UW _ AH1 S _ _ K IY1 P _ CH EY1 N JH IH NG"),
                Power = 1.05f, Chin = 1.17f, Engine = 1.0f, // was 1.15 / 1.15 / 1.05 before heavy hands (2026-12-17)
                Mirror = true,
                RoundPlans = new[] { O() },
            },
        };

        /// <summary>The style by id ("standard" or unknown: the ordinary rival).</summary>
        public static PunchStyle ById(string id)
        {
            foreach (PunchStyle s in Ladder()) if (s.Id == id) return s;
            return PunchStyle.Standard;
        }
    }
}
