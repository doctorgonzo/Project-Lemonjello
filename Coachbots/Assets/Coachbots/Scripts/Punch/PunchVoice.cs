using System;
using System.Collections.Generic;
using System.Text;

namespace Coachbots.Punch
{
    /// <summary>
    /// What the fighter can say back. A fixed set because the fighter speaks through the game's phoneme synthesizer:
    /// the AI translator picks one of these, it never writes free text.
    /// </summary>
    public enum PunchReply
    {
        GotIt, HandsUp, ElbowsIn, ToTheBody, ToTheHead, GoingLeft, GoingRight, Pressure, Patient, Survive, AllOut,
        Jab, Counter, Clinch, Outside, Inside, Busy, SlowDown, Circle, OffRopes, KnockHimOut, Steady, SayAgain,
        TakeTheEight, GettingUp, TooTired, CantSee, Ribs,
        // Phase 9.
        Parry, Weave, Plant, CounterJab, CounterHook, CounterAny, LegsGone, Dazed, FireBack, GetOut,
    }

    /// <summary>
    /// Punch!'s spoken orders (phases 4-5, voice only: designer, 2026-12-17). Two ways from the coach's words to a
    /// <see cref="PunchOrders"/>: <see cref="Keywords"/>, instant and offline, applied the moment the words are heard;
    /// and the AI translator (Coachbots.Dev/Coach, op "punch"), whose answer arrives in the wire format
    /// <see cref="FromWire"/> reads and refines it. Engine-free so SimRunner checks both.
    /// </summary>
    public static class PunchVoice
    {
        // ------------------------------------------------------------ the wire format (the AI's answer)

        public static readonly string[] Guards = { "low", "normal", "high" };
        public static readonly string[] Aggressions = { "survive", "patient", "steady", "pressure", "all_out" };
        public static readonly string[] Targets = { "mixed", "head", "body", "left_side", "right_side" };
        public static readonly string[] Ranges = { "inside", "mid", "outside" };
        public static readonly string[] Tempos = { "slow", "normal", "busy" };
        public static readonly string[] Focuses = { "none", "counter_right", "work_jab", "go_for_ko", "clinch_when_hurt", "circle_left", "circle_right", "stay_off_ropes", "protect_left", "protect_right", "parry", "counter_jab", "counter_hook", "counter_any" };
        public static readonly string[] Heads = { "still", "move", "weave" };
        public static readonly string[] Replies =
        {
            "got_it", "hands_up", "elbows_in", "to_the_body", "to_the_head", "going_left", "going_right", "pressure", "patient", "survive", "all_out",
            "jab", "counter", "clinch", "outside", "inside", "busy", "slow_down", "circle", "off_ropes", "knock_him_out", "steady", "say_again",
            "take_the_eight", "getting_up", "too_tired", "cant_see", "ribs",
            "parry", "weave", "plant", "counter_jab", "counter_hook", "counter_any", "legs_gone", "dazed", "fire_back", "get_out",
        };

        public static string Wire(Guard g) => Guards[(int)g];
        public static string Wire(Aggression a) => Aggressions[(int)a];
        public static string Wire(Target t) => Targets[(int)t];
        public static string Wire(RangePref r) => Ranges[(int)r];
        public static string Wire(Tempo t) => Tempos[(int)t];
        public static string Wire(Focus f) => Focuses[(int)f];
        public static string Wire(HeadMove h) => Heads[(int)h];
        public static string Wire(PunchReply r) => Replies[(int)r];

        private static int Find(string[] names, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return -1;
            string v = value.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            return Array.IndexOf(names, v);
        }

        /// <summary>
        /// The AI's answer, field by field: a name it doesn't know (or a missing one) keeps the current value, so a
        /// garbled answer can never do more than leave the orders alone. getUpAt: 0-9, or below 0 to keep.
        /// </summary>
        public static PunchOrders FromWire(PunchOrders current, string guard, string aggression, string target, string range, string tempo, string focus, int getUpAt, string head = null)
        {
            PunchOrders o = (current ?? new PunchOrders()).Clone();
            int i;
            if ((i = Find(Guards, guard)) >= 0) o.Guard = (Guard)i;
            if ((i = Find(Aggressions, aggression)) >= 0) o.Aggression = (Aggression)i;
            if ((i = Find(Targets, target)) >= 0) o.Target = (Target)i;
            if ((i = Find(Ranges, range)) >= 0) o.Range = (RangePref)i;
            if ((i = Find(Tempos, tempo)) >= 0) o.Tempo = (Tempo)i;
            if ((i = Find(Focuses, focus)) >= 0) o.Focus = (Focus)i;
            if ((i = Find(Heads, head)) >= 0) o.Head = (HeadMove)i;
            if (getUpAt >= 0) o.GetUpAtCount = Math.Min(getUpAt, 9);
            return o;
        }

        public static PunchReply ReplyFromWire(string name, PunchReply fallback)
        {
            int i = Find(Replies, name);
            return i >= 0 ? (PunchReply)i : fallback;
        }

        /// <summary>The words shown in the fighter's reply bubble (the synthesizer's phonemes live with the view).</summary>
        public static string ReplyText(PunchReply r) => r switch
        {
            PunchReply.GotIt => "Got it.",
            PunchReply.HandsUp => "Hands up. Got it.",
            PunchReply.ElbowsIn => "Elbows in.",
            PunchReply.ToTheBody => "Going to the body.",
            PunchReply.ToTheHead => "Head hunting.",
            PunchReply.GoingLeft => "His left side.",
            PunchReply.GoingRight => "His right side.",
            PunchReply.Pressure => "Walking him down.",
            PunchReply.Patient => "Nice and patient.",
            PunchReply.Survive => "Just surviving.",
            PunchReply.AllOut => "Everything I got!",
            PunchReply.Jab => "Jab. Jab. Jab.",
            PunchReply.Counter => "Waiting on the right.",
            PunchReply.Clinch => "I'll tie him up.",
            PunchReply.Outside => "Staying long.",
            PunchReply.Inside => "Getting inside.",
            PunchReply.Busy => "Letting them go.",
            PunchReply.SlowDown => "Slowing it down.",
            PunchReply.Circle => "Moving.",
            PunchReply.OffRopes => "Off the ropes.",
            PunchReply.KnockHimOut => "Lights out.",
            PunchReply.Steady => "Back to basics.",
            PunchReply.SayAgain => "Say again?",
            PunchReply.TakeTheEight => "Taking the eight.",
            PunchReply.GettingUp => "I'm up!",
            PunchReply.TooTired => "I'm gassed, coach.",
            PunchReply.CantSee => "Can't see out of it.",
            PunchReply.Ribs => "My ribs, coach.",
            PunchReply.Parry => "Picking them off.",
            PunchReply.Weave => "Moving my head.",
            PunchReply.Plant => "Planting my feet.",
            PunchReply.CounterJab => "Waiting on the jab.",
            PunchReply.CounterHook => "Waiting on the hook.",
            PunchReply.CounterAny => "Make him pay.",
            PunchReply.LegsGone => "Legs are gone, coach.",
            PunchReply.Dazed => "What? Yeah... yeah.",
            PunchReply.FireBack => "Firing back!",
            PunchReply.GetOut => "Getting out of here.",
            _ => "Got it.",
        };

        // ------------------------------------------------------------ the message the AI reads

        /// <summary>Longest coach's words sent to the AI (a long dictation is cut, not refused).</summary>
        public const int MaxWords = 240;

        /// <summary>
        /// What the AI translator reads: the fighter's state (so "I'm gassed" replies are grounded), its current plan in
        /// wire names, and the coach's words. The game builds this; the translator just sends it.
        /// </summary>
        public static string Describe(PunchMatch m, int fighter, string words, string cornerNote = null)
        {
            PunchFighter f = m.Fighters[fighter], o = m.Fighters[1 - fighter];
            PunchConfig c = m.Config;
            PunchOrders p = f.PendingOrders ?? f.Orders;
            string w = (words ?? "").Trim();
            if (w.Length > MaxWords) w = w.Substring(0, MaxWords);
            int left = Math.Max(0, c.RoundTicks - m.RoundTick) / c.TickRate;
            var sb = new StringBuilder();
            sb.Append($"Round {m.Round} of {m.RoundsTotal}, {left / 60}:{left % 60:00} left");
            sb.Append(m.Phase == PunchPhase.BetweenRounds ? " (between rounds, in the corner)\n" : "\n");
            sb.Append(PunchCorner.Scouting(o));
            sb.Append($"You: health {Pct(f.Health / c.MaxHealth)}, gas {Pct(f.Stamina / c.MaxStamina)}");
            sb.Append($", left eye {Pct(f.Eye[0])} shut, right eye {Pct(f.Eye[1])} shut, ribs left {Pct(f.Ribs[0])} right {Pct(f.Ribs[1])} hurt");
            if (f.Down) sb.Append($", KNOCKED DOWN (count {f.Count})");
            else if (f.Stunned) sb.Append(", STUNNED (legs wobbly, head ringing)");
            else if (m.OnRopes(f)) sb.Append(", on the ropes");
            sb.Append("\n");
            sb.Append($"Opponent: health {Pct(o.Health / c.MaxHealth)}, gas {Pct(o.Stamina / c.MaxStamina)}{(o.Down ? ", KNOCKED DOWN" : o.Stunned ? ", STUNNED (hurt, wobbling)" : "")}\n");
            sb.Append($"Current plan: {{\"guard\": \"{Wire(p.Guard)}\", \"aggression\": \"{Wire(p.Aggression)}\", \"target\": \"{Wire(p.Target)}\", ");
            sb.Append($"\"range\": \"{Wire(p.Range)}\", \"tempo\": \"{Wire(p.Tempo)}\", \"focus\": \"{Wire(p.Focus)}\", \"head\": \"{Wire(p.Head)}\", \"getUpAt\": {p.GetUpAtCount}}}\n");
            if (!string.IsNullOrEmpty(cornerNote)) sb.Append(cornerNote.Trim()).Append('\n');
            sb.Append($"\nThe coach shouts: \"{w.Replace('"', '\'')}\"");
            return sb.ToString();
        }

        private static string Pct(float v) => $"{(int)Math.Round(Math.Clamp(v, 0f, 1f) * 100f)}%";

        // ------------------------------------------------------------ the keyword fallback

        /// <summary>One phrase rule: any of the phrases (whole words) makes the change and votes for a reply.</summary>
        private sealed class Rule
        {
            public string[] Phrases;
            public Action<PunchOrders> Apply;
            public PunchReply Reply;
            /// <summary>Higher wins the reply when several rules match.</summary>
            public int Weight;
        }

        private static Rule R(PunchReply reply, int weight, Action<PunchOrders> apply, params string[] phrases) =>
            new Rule { Phrases = phrases, Apply = apply, Reply = reply, Weight = weight };

        // Order matters only where phrases overlap: the longer, more specific rules come first and consume their words,
        // so "circle left" never also reads as "his left", and "head and body" means mix it up, not two targets.
        // Built per call (a shout is rare): a static table of delegates trips Unity 6's statics-cleanup rule.
        private static Rule[] Rules() => new[]
        {
            // Whole moods first: a coach shouting about the fight, not giving one order.
            R(PunchReply.Survive, 9, o => { o.Aggression = Aggression.Survive; o.Guard = Guard.High; o.Focus = Focus.ClinchWhenHurt; },
              "he's killing you", "hes killing you", "you're getting killed", "youre getting killed", "you're hurt", "youre hurt", "you're in trouble", "youre in trouble", "hang on", "hold on", "just survive", "stay alive"),
            R(PunchReply.KnockHimOut, 9, o => { o.Aggression = Aggression.Pressure; o.Focus = Focus.GoForKO; },
              "he's gassed", "hes gassed", "he's tired", "hes tired", "he's hurt", "hes hurt", "he's done", "hes done", "he's wobbly", "hes wobbly", "finish him", "finish it"),
            // What the opponent is doing, said as a warning: cover the spot he's going after.
            R(PunchReply.ElbowsIn, 8, o => o.Guard = Guard.Low,
              "he's going to the body", "hes going to the body", "he's working the body", "hes working the body", "he's going downstairs", "hes going downstairs", "watch the body"),
            R(PunchReply.HandsUp, 8, o => o.Guard = Guard.High,
              "he's head hunting", "hes head hunting", "he's going upstairs", "hes going upstairs", "watch the hook", "watch the right hand", "watch his right hand"),
            R(PunchReply.Steady, 8, o => { var d = new PunchOrders(); o.Guard = d.Guard; o.Aggression = d.Aggression; o.Target = d.Target; o.Range = d.Range; o.Tempo = d.Tempo; o.Focus = d.Focus; o.Head = d.Head; },
              "back to basics", "back to the plan", "reset", "start over", "do your thing", "box your fight"),

            // Getting up from a knockdown.
            R(PunchReply.TakeTheEight, 10, o => o.GetUpAtCount = 8, "take the eight", "take eight", "take a knee", "take the count", "take your time getting up", "stay down"),
            R(PunchReply.GettingUp, 10, o => o.GetUpAtCount = 0, "get up now", "get up", "up now", "get off the canvas", "on your feet"),

            // Gym talk: whole boxing phrases first, so their words aren't read one at a time (designer, 2026-12-17).
            R(PunchReply.Outside, 7, o => { o.Range = RangePref.Outside; o.Focus = Focus.WorkJab; },
              "get on your bicycle", "get on your bike", "on your bicycle", "on your bike", "box and move", "dance with him", "dance"),
            R(PunchReply.Circle, 6, o => o.Focus = Focus.CircleLeft, "turn him", "get off the line", "find an angle", "angles", "pivot out", "pivot"),
            R(PunchReply.Inside, 6, o => o.Range = RangePref.Inside, "in the pocket", "stay in the pocket", "get in the pocket"),
            R(PunchReply.Jab, 6, o => o.Focus = Focus.WorkJab, "pump the jab", "work behind the jab", "establish the jab", "paw at him"),
            R(PunchReply.CounterJab, 7, o => o.Focus = Focus.CounterJab, "beat him to the jab"),
            R(PunchReply.Busy, 6, o => o.Tempo = Tempo.Busy, "put your punches together", "throw combinations", "combinations", "one two", "1 2", "double up", "get off first", "steal the round"),
            R(PunchReply.KnockHimOut, 7, o => o.Focus = Focus.GoForKO, "plant and throw", "close the show"),
            R(PunchReply.Counter, 6, o => o.Focus = Focus.CounterRight, "over the top", "right hand over the top", "throw the right over"),
            R(PunchReply.ToTheBody, 6, o => o.Target = Target.Body, "kill the body", "go to the basement", "rip to the body", "break him down", "dig to the body"),
            R(PunchReply.GotIt, 4, o => o.Target = Target.Mixed, "up and down"),
            R(PunchReply.HandsUp, 6, o => o.Guard = Guard.High, "tuck your chin", "chin tucked"),
            R(PunchReply.ElbowsIn, 6, o => o.Guard = Guard.Low, "elbows tight", "protect the liver", "cover the liver"),
            R(PunchReply.Weave, 6, o => { o.Head = HeadMove.Weave; o.Focus = Focus.CounterAny; }, "slip and rip", "roll with it"),
            R(PunchReply.Plant, 6, o => { o.Head = HeadMove.Still; o.Focus = Focus.Parry; }, "shoulder roll", "philly shell"),
            R(PunchReply.CounterHook, 7, o => o.Focus = Focus.CounterHook, "check hook"),
            R(PunchReply.CounterAny, 7, o => o.Focus = Focus.CounterAny, "pull counter", "make him pay for that"),
            R(PunchReply.Inside, 7, o => { o.Range = RangePref.Inside; o.Aggression = Aggression.Pressure; o.Target = Target.Body; },
              "rough him up", "bang with him", "fight fire with fire", "lean on him", "make it ugly", "dirty boxing", "hold and hit"),
            R(PunchReply.Outside, 7, o => { o.Range = RangePref.Outside; o.Aggression = Aggression.Patient; }, "don't trade with him", "dont trade with him", "don't stand and bang", "dont stand and bang", "don't trade", "dont trade"),
            R(PunchReply.Patient, 7, o => { o.Aggression = Aggression.Patient; o.Guard = Guard.High; }, "bank the round", "coast", "milk the clock", "don't get greedy", "dont get greedy"),
            R(PunchReply.AllOut, 7, o => o.Aggression = Aggression.AllOut, "go to the well", "now or never", "you need this round"),
            R(PunchReply.GettingUp, 10, o => o.GetUpAtCount = 0, "spit it out and get up"),

            // When he's hurt (phase 9): what to do right now.
            R(PunchReply.HandsUp, 8, o => { o.Guard = Guard.High; o.Head = HeadMove.Still; }, "cover up", "shell up", "high and tight", "turtle up"),
            R(PunchReply.GetOut, 8, o => { o.Range = RangePref.Outside; o.Aggression = Aggression.Survive; },
              "get out of there", "get outta there", "get out of dodge", "get away from him"),
            R(PunchReply.FireBack, 8, o => { o.Aggression = Aggression.AllOut; o.Tempo = Tempo.Busy; }, "fire back", "hit him back", "punch back", "fight back", "throw back"),

            // Counters on one punch (phase 9): before the plain "counter" and "jab" so they claim their words.
            R(PunchReply.CounterJab, 7, o => o.Focus = Focus.CounterJab, "counter the jab", "counter his jab", "counter off the jab", "time the jab", "time his jab", "beat the jab"),
            R(PunchReply.CounterHook, 7, o => o.Focus = Focus.CounterHook, "counter the hook", "counter his hook", "counter the left hook", "counter his left hook", "under the hook and counter", "roll and counter"),
            R(PunchReply.CounterAny, 7, o => o.Focus = Focus.CounterAny, "make him miss and make him pay", "make him miss make him pay", "make him pay", "counter everything", "counter punch", "counterpunch"),
            R(PunchReply.Parry, 6, o => o.Focus = Focus.Parry, "catch and shoot", "catch and counter", "pick it off", "pick them off", "parry", "parry it", "catch it"),
            R(PunchReply.KnockHimOut, 7, o => o.Focus = Focus.GoForKO, "throw bombs", "throw a bomb", "haymaker", "haymakers", "sit down on it", "sit down on your punches", "load up"),

            // Head movement (phase 9).
            R(PunchReply.Weave, 6, o => o.Head = HeadMove.Weave, "bob and weave", "move your head", "head movement", "get under it", "roll under", "weave", "stay low", "slip slide"),
            R(PunchReply.Plant, 6, o => o.Head = HeadMove.Still, "plant your feet", "stand your ground", "sit down", "set your feet", "stay planted"),
            R(PunchReply.GotIt, 2, o => o.Head = HeadMove.Move, "normal head movement", "regular head movement"),

            // Focus (one at a time).
            R(PunchReply.Circle, 6, o => o.Focus = Focus.CircleLeft, "circle left", "move left", "go left", "step left", "slide left"),
            R(PunchReply.Circle, 6, o => o.Focus = Focus.CircleRight, "circle right", "move right", "go right", "step right", "slide right"),
            R(PunchReply.OffRopes, 7, o => o.Focus = Focus.StayOffRopes, "off the ropes", "get off the ropes", "out of the corner", "get out of the corner", "away from the ropes", "stay off the ropes"),
            R(PunchReply.HandsUp, 6, o => { o.Focus = Focus.ProtectLeft; }, "protect your left", "cover your left", "watch your left", "protect the left side", "protect your left side"),
            R(PunchReply.HandsUp, 6, o => { o.Focus = Focus.ProtectRight; }, "protect your right", "cover your right", "watch your right", "protect the right side", "protect your right side"),
            R(PunchReply.Counter, 6, o => o.Focus = Focus.CounterRight, "counter the right", "counter his right", "counter", "counters", "make him miss", "slip and counter"),
            R(PunchReply.Jab, 5, o => o.Focus = Focus.WorkJab, "work the jab", "use the jab", "double the jab", "stick and move", "jab", "jabs"),
            R(PunchReply.KnockHimOut, 7, o => o.Focus = Focus.GoForKO, "knock him out", "knockout", "ko", "put him down", "put him away", "go for the kill", "take him out", "lights out"),
            R(PunchReply.Clinch, 6, o => o.Focus = Focus.ClinchWhenHurt, "clinch", "hold him", "tie him up", "grab him", "smother him"),

            // Where to hit. Sides are the opponent's, from his point of view.
            R(PunchReply.GotIt, 3, o => o.Target = Target.Mixed, "mix it up", "mix them up", "change levels", "head and body"),
            R(PunchReply.GoingLeft, 5, o => o.Target = Target.LeftSide, "his left side", "his left cheek", "his left eye", "his left ribs", "left side", "left cheek", "left eye", "left ribs", "his left"),
            R(PunchReply.GoingRight, 5, o => o.Target = Target.RightSide, "his right side", "his right cheek", "his right eye", "his right ribs", "right side", "right cheek", "right eye", "right ribs", "his right"),
            R(PunchReply.ToTheBody, 5, o => o.Target = Target.Body, "go to the body", "to the body", "work the body", "body", "ribs", "stomach", "gut", "belly", "downstairs", "go low", "dig"),
            R(PunchReply.ToTheHead, 5, o => o.Target = Target.Head, "head hunt", "go upstairs", "upstairs", "the head", "head", "face", "chin", "jaw"),

            // Guard.
            R(PunchReply.HandsUp, 6, o => o.Guard = Guard.High, "hands up", "guard up", "keep your hands up", "get your hands up", "chin down", "high guard", "protect your head", "tight guard"),
            R(PunchReply.ElbowsIn, 6, o => o.Guard = Guard.Low, "elbows in", "elbows down", "protect the body", "cover the body", "protect your body", "low guard", "hands down"),
            R(PunchReply.GotIt, 3, o => o.Guard = Guard.Normal, "normal guard", "regular guard"),

            // Distance.
            R(PunchReply.Inside, 5, o => o.Range = RangePref.Inside, "get inside", "go inside", "get close", "get in close", "close the distance", "in close", "inside", "get on his chest", "phone booth"),
            R(PunchReply.Outside, 5, o => o.Range = RangePref.Outside, "stay outside", "on the outside", "stay long", "keep your distance", "keep him away", "stay away", "use your reach", "outside", "long range"),
            R(PunchReply.GotIt, 3, o => o.Range = RangePref.Mid, "mid range", "middle distance"),

            // How hard to go.
            R(PunchReply.AllOut, 7, o => o.Aggression = Aggression.AllOut, "all out", "everything you got", "everything you've got", "empty the tank", "leave it all", "go go go", "now now now"),
            R(PunchReply.Pressure, 5, o => o.Aggression = Aggression.Pressure, "pressure", "press him", "push him", "walk him down", "go forward", "get on him", "cut off the ring", "back him up", "attack", "go to work", "jump on him", "take it to him"),
            R(PunchReply.Patient, 5, o => o.Aggression = Aggression.Patient, "be patient", "patient", "take your time", "wait for it", "pick your shots", "no rush"),
            R(PunchReply.Survive, 6, o => o.Aggression = Aggression.Survive, "survive", "just defend", "defend", "play it safe", "safety first"),
            R(PunchReply.Steady, 3, o => o.Aggression = Aggression.Steady, "steady", "settle down", "settle"),

            // Pace.
            R(PunchReply.Busy, 5, o => o.Tempo = Tempo.Busy, "let your hands go", "throw more", "more punches", "be busy", "busy", "faster", "volume", "work rate", "outwork him"),
            R(PunchReply.SlowDown, 5, o => o.Tempo = Tempo.Slow, "slow down", "slow it down", "breathe", "catch your breath", "save energy", "conserve", "relax", "calm down"),
            R(PunchReply.GotIt, 2, o => o.Tempo = Tempo.Normal, "normal pace", "regular pace"),
        };

        /// <summary>Lower-case words only, apostrophes kept, everything else a space, so phrases match on word edges.</summary>
        public static string Normalize(string words)
        {
            var sb = new StringBuilder(" ");
            foreach (char ch in (words ?? "").ToLowerInvariant())
                sb.Append(char.IsLetterOrDigit(ch) || ch == '\'' ? (ch == '’' ? '\'' : ch) : ' ');
            sb.Append(' ');
            string s = sb.ToString();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            return s;
        }

        /// <summary>
        /// The instant reading: every rule whose phrase appears changes the orders (later words win a clash), and the
        /// strongest match picks the reply. understood is false when nothing matched: the orders are returned unchanged
        /// and the fighter asks "Say again?".
        /// </summary>
        public static PunchOrders Keywords(string words, PunchOrders current, out PunchReply reply, out bool understood)
        {
            PunchOrders o = (current ?? new PunchOrders()).Clone();
            string text = Normalize(words);
            reply = PunchReply.SayAgain;
            understood = false;
            int best = -1;
            // Matches in the order they're said, so "hands up... no, elbows in" ends on elbows in.
            var hits = new List<(int at, Rule rule)>();
            foreach (Rule rule in Rules())
                foreach (string phrase in rule.Phrases)
                {
                    string p = " " + phrase + " ";
                    int at;
                    while ((at = text.IndexOf(p, StringComparison.Ordinal)) >= 0)
                    {
                        hits.Add((at, rule));
                        // Consume the words (same length, so positions hold) so a later, shorter rule can't read them again.
                        text = text.Substring(0, at) + " " + new string('_', phrase.Length) + " " + text.Substring(at + p.Length);
                    }
                }
            hits.Sort((a, b) => a.at.CompareTo(b.at));
            foreach (var (_, rule) in hits)
            {
                rule.Apply(o);
                understood = true;
                if (rule.Weight >= best) { best = rule.Weight; reply = rule.Reply; }
            }
            return o;
        }

        /// <summary>
        /// When the order is heard but the body can't do it fully, the fighter says so instead (the design: replies
        /// name the physical limit). Null when nothing is in the way.
        /// </summary>
        public static PunchReply? Limit(PunchOrders asked, PunchFighter f, PunchConfig c)
        {
            bool hard = asked.Aggression >= Aggression.Pressure || asked.Tempo == Tempo.Busy;
            if (hard && f.Stamina < c.MaxStamina * 0.2f) return PunchReply.TooTired;
            if (asked.Tempo == Tempo.Busy && Math.Max(f.Ribs[0], f.Ribs[1]) > 0.6f) return PunchReply.Ribs;
            if ((PunchMatch.IsCounterFocus(asked.Focus) || asked.Focus == Focus.Parry) && Math.Max(f.Eye[0], f.Eye[1]) > 0.7f) return PunchReply.CantSee;
            if (asked.Head == HeadMove.Weave && f.Stamina < c.WeaveMinStamina + 5f) return PunchReply.LegsGone;
            return null;
        }
    }
}
