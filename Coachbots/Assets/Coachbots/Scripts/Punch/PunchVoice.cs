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
        // Phase 10.
        GoingLow, UseHead, Rabbit, HoldHit, LateShots, FightDirty, Sneaky, Clean, RefOnMe, TellHim,
        // Combinations (2026-12-18).
        Combos, Singles,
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
        public static readonly string[] Dirties = { "clean", "sneaky", "dirty" };
        public static readonly string[] Fouls = { "none", "low_blow", "headbutt", "rabbit", "hold_hit", "late", "holding", "any" };
        public static readonly string[] Replies =
        {
            "got_it", "hands_up", "elbows_in", "to_the_body", "to_the_head", "going_left", "going_right", "pressure", "patient", "survive", "all_out",
            "jab", "counter", "clinch", "outside", "inside", "busy", "slow_down", "circle", "off_ropes", "knock_him_out", "steady", "say_again",
            "take_the_eight", "getting_up", "too_tired", "cant_see", "ribs",
            "parry", "weave", "plant", "counter_jab", "counter_hook", "counter_any", "legs_gone", "dazed", "fire_back", "get_out",
            "going_low", "use_head", "rabbit", "hold_hit", "late_shots", "fight_dirty", "sneaky", "clean", "ref_on_me", "tell_him",
            "combos", "singles",
        };
        public static readonly string[] Combos = { "mixed", "singles", "combos" };
        /// <summary>The punches of a set combination, in PunchType order.</summary>
        public static readonly string[] PunchNames = { "jab", "cross", "lead_hook", "rear_hook", "uppercut", "lead_body_hook", "rear_body_hook" };

        public static string Wire(ComboStyle c) => Combos[(int)c];

        /// <summary>A set combination as the AI reads and writes it: "jab cross lead_hook", or "" for none.</summary>
        public static string PatternWire(int packed)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < PunchOrders.MaxPattern; i++)
            {
                int code = (packed >> (i * 4)) & 15;
                if (code < 1 || code > PunchNames.Length) break;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(PunchNames[code - 1]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// A combination from the AI's words: punch names or boxing numbers (1 jab, 2 cross, 3 lead hook, 4 rear hook,
        /// 5 and 6 uppercuts), split by spaces, commas or dashes. -1 when it isn't one (keep what he has), 0 for "none".
        /// </summary>
        public static int PatternFromWire(string value)
        {
            if (value == null) return -1;
            string v = value.Trim().ToLowerInvariant();
            if (v == "none" || v == "off") return 0;
            if (v.Length == 0) return -1;
            var punches = new List<PunchType>();
            foreach (string raw in v.Split(new[] { ' ', ',', '-', '>', '/', '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                PunchType t;
                switch (raw)
                {
                    case "1": t = PunchType.Jab; break;
                    case "2": case "right": case "right_hand": case "straight": t = PunchType.Cross; break;
                    case "3": case "hook": case "left_hook": t = PunchType.LeadHook; break;
                    case "4": case "right_hook": t = PunchType.RearHook; break;
                    case "5": case "6": t = PunchType.Uppercut; break;
                    default:
                        int i = Array.IndexOf(PunchNames, raw);
                        if (i < 0) return -1;
                        t = (PunchType)i;
                        break;
                }
                if (punches.Count < PunchOrders.MaxPattern) punches.Add(t);
            }
            return punches.Count >= 2 ? PunchOrders.Pack(punches.ToArray()) : -1;
        }


        public static string Wire(Guard g) => Guards[(int)g];
        public static string Wire(Aggression a) => Aggressions[(int)a];
        public static string Wire(Target t) => Targets[(int)t];
        public static string Wire(RangePref r) => Ranges[(int)r];
        public static string Wire(Tempo t) => Tempos[(int)t];
        public static string Wire(Focus f) => Focuses[(int)f];
        public static string Wire(HeadMove h) => Heads[(int)h];
        public static string Wire(PunchReply r) => Replies[(int)r];
        public static string Wire(DirtyLevel d) => Dirties[(int)d];
        public static string Wire(FoulKind f) => Fouls[(int)f];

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
        /// <param name="complain">What the coach told the ref (phase 10): a foul name, or empty for nothing. Never kept from the current orders.</param>
        public static PunchOrders FromWire(PunchOrders current, string guard, string aggression, string target, string range, string tempo, string focus, int getUpAt, string head = null,
            string dirty = null, string foul = null, string complain = null, string showboat = null, string combo = null, string pattern = null)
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
            if ((i = Find(Dirties, dirty)) >= 0) o.Dirty = (DirtyLevel)i;
            if ((i = Find(Fouls, foul)) >= 0 && i != (int)FoulKind.Holding) o.Foul = i == 0 ? FoulKind.Any : (FoulKind)i;
            o.Complain = (i = Find(Fouls, complain)) > 0 ? (FoulKind)i : FoulKind.None;
            if (getUpAt >= 0) o.GetUpAtCount = Math.Min(getUpAt, 9);
            if (showboat == "on") o.Showboat = true; else if (showboat == "off") o.Showboat = false;
            // Combinations: a set one means in bunches; singles or mixed drops it.
            if ((i = Find(Combos, combo)) >= 0) { o.Combo = (ComboStyle)i; if (o.Combo != ComboStyle.Combos) o.Pattern = 0; }
            int pat = PatternFromWire(pattern);
            if (pat > 0 && (i < 0 || o.Combo == ComboStyle.Combos)) { o.Pattern = pat; o.Combo = ComboStyle.Combos; }
            else if (pat == 0) o.Pattern = 0;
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
            PunchReply.GoingLow => "Going low.",
            PunchReply.UseHead => "Using my head.",
            PunchReply.Rabbit => "Behind the head.",
            PunchReply.HoldHit => "Hold and hit.",
            PunchReply.LateShots => "After the bell.",
            PunchReply.FightDirty => "Whatever it takes.",
            PunchReply.Sneaky => "When he's not looking.",
            PunchReply.Clean => "Keeping it clean.",
            PunchReply.RefOnMe => "Ref's on me, coach.",
            PunchReply.TellHim => "Tell him, coach!",
            PunchReply.Combos => "Punches in bunches.",
            PunchReply.Singles => "One at a time.",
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
            sb.Append($"\"range\": \"{Wire(p.Range)}\", \"tempo\": \"{Wire(p.Tempo)}\", \"focus\": \"{Wire(p.Focus)}\", \"head\": \"{Wire(p.Head)}\", \"combo\": \"{Wire(p.Combo)}\", \"pattern\": \"{PatternWire(p.Pattern)}\", \"dirty\": \"{Wire(p.Dirty)}\", \"foul\": \"{Wire(p.Foul)}\", \"getUpAt\": {p.GetUpAtCount}}}\n");
            sb.Append(RefLine(m, fighter)).Append('\n');
            if (!string.IsNullOrEmpty(cornerNote)) sb.Append(cornerNote.Trim()).Append('\n');
            sb.Append($"\nThe coach shouts: \"{w.Replace('"', '\'')}\"");
            return sb.ToString();
        }

        /// <summary>The ref and the fouls, as the coach sees them from the corner (the coach sees what the ref misses).</summary>
        public static string RefLine(PunchMatch m, int fighter)
        {
            PunchFighter f = m.Fighters[fighter], o = m.Fighters[1 - fighter];
            var sb = new StringBuilder($"Referee: {m.Ref.Name}, {PunchReferee.Describe(m.Ref.Kind).ToLowerInvariant()}.");
            sb.Append($" You: {f.Stats.Warnings} warning(s), {f.Stats.PointsDeducted} point(s) off (disqualified at {m.DqPoints}).");
            if (m.Ref.CornerWarned[fighter]) sb.Append(" The ref has warned YOUR CORNER about complaining.");
            int recent = m.Tick - 10 * m.Config.TickRate;
            for (int k = 1; k <= (int)FoulKind.Holding; k++)
                if (o.LastFoulTick[k] >= recent) sb.Append($" The opponent just fouled you: {Wire((FoulKind)k)}.");
            if (Math.Max(f.Cut[0], f.Cut[1]) > 0f) sb.Append($" You're cut ({Pct(Math.Max(f.Cut[0], f.Cut[1]))}).");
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
            R(PunchReply.Steady, 8, o => { var d = new PunchOrders(); o.Guard = d.Guard; o.Aggression = d.Aggression; o.Target = d.Target; o.Range = d.Range; o.Tempo = d.Tempo; o.Focus = d.Focus; o.Head = d.Head; o.Dirty = d.Dirty; o.Foul = d.Foul; o.Combo = d.Combo; o.Pattern = d.Pattern; },
              "back to basics", "back to the plan", "reset", "start over", "do your thing", "box your fight"),

            // Getting up from a knockdown.
            R(PunchReply.TakeTheEight, 10, o => o.GetUpAtCount = 8, "take the eight", "take eight", "take a knee", "take the count", "take your time getting up", "stay down"),
            R(PunchReply.GettingUp, 10, o => o.GetUpAtCount = 0, "get up now", "get up", "up now", "get off the canvas", "on your feet"),

            // Dirty (phase 10): the fouls by name first, so "use your head" isn't "go to the head".
            R(PunchReply.GoingLow, 8, o => { o.Dirty = Max(o.Dirty, DirtyLevel.Sneaky); o.Foul = FoulKind.LowBlow; },
              "hit him low", "go below the belt", "below the belt", "low blow", "low blows", "hit him in the nuts", "in the nuts", "in the balls", "in the cup", "hit his cup", "in the groin"),
            R(PunchReply.UseHead, 8, o => { o.Dirty = Max(o.Dirty, DirtyLevel.Sneaky); o.Foul = FoulKind.Headbutt; },
              "use your head", "headbutt him", "headbutt", "head butt", "butt him", "give him the head", "give him your head", "nut him", "use the head"),
            R(PunchReply.Rabbit, 8, o => { o.Dirty = Max(o.Dirty, DirtyLevel.Sneaky); o.Foul = FoulKind.Rabbit; },
              "rabbit punch", "rabbit punches", "back of the head", "back of his head", "behind the head", "behind his head"),
            R(PunchReply.HoldHit, 8, o => { o.Dirty = Max(o.Dirty, DirtyLevel.Sneaky); o.Foul = FoulKind.HoldHit; o.Focus = Focus.ClinchWhenHurt; },
              "hold and hit", "hold and punch", "hold him and hit him", "hit him in the clinch", "work in the clinch", "dirty boxing"),
            R(PunchReply.LateShots, 8, o => { o.Dirty = Max(o.Dirty, DirtyLevel.Sneaky); o.Foul = FoulKind.Late; },
              "after the bell", "late shot", "late shots", "hit him on the break", "on the break", "hit him late"),
            // Phase 12: playing to the crowd (the "stop" phrases first, so they're read before the plain ones).
            R(PunchReply.GotIt, 8, o => o.Showboat = false,
              "stop showboating", "no showboating", "no more showboating", "quit showboating", "stop showing off", "quit showing off", "no showing off", "stop playing to the crowd", "stop clowning", "quit clowning around", "stop clowning around", "stop dancing around"),
            R(PunchReply.GotIt, 7, o => o.Showboat = true,
              "showboat", "showboating", "show off", "showing off", "play to the crowd", "work the crowd", "get the crowd going", "get the crowd into it", "get them going", "ham it up", "taunt him", "wave him in", "milk it"),
            R(PunchReply.Clean, 9, o => { o.Dirty = DirtyLevel.Clean; o.Foul = FoulKind.Any; },
              "keep it clean", "fight clean", "clean it up", "no fouls", "no more fouls", "stop fouling", "fight fair", "you're gonna get disqualified", "youre gonna get disqualified", "don't get disqualified", "dont get disqualified", "no cheap shots"),
            R(PunchReply.Sneaky, 8, o => o.Dirty = DirtyLevel.Sneaky,
              "when the ref isn't looking", "when the ref isnt looking", "when the ref's not looking", "when the refs not looking", "be sneaky", "sneaky", "get away with it", "behind the ref's back", "behind the refs back", "where the ref can't see", "where the ref cant see"),
            R(PunchReply.FightDirty, 8, o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.Any; },
              "fight dirty", "dirty it up", "get dirty", "whatever it takes", "any way you can", "cheat", "foul him", "rough house", "roughhouse", "cheap shot", "cheap shots"),

            // Gym talk: whole boxing phrases first, so their words aren't read one at a time (designer, 2026-12-17).
            R(PunchReply.Outside, 7, o => { o.Range = RangePref.Outside; o.Focus = Focus.WorkJab; },
              "get on your bicycle", "get on your bike", "on your bicycle", "on your bike", "box and move", "dance with him", "dance"),
            R(PunchReply.Circle, 6, o => o.Focus = Focus.CircleLeft, "turn him", "get off the line", "find an angle", "angles", "pivot out", "pivot"),
            R(PunchReply.Inside, 6, o => o.Range = RangePref.Inside, "in the pocket", "stay in the pocket", "get in the pocket"),
            R(PunchReply.Jab, 6, o => o.Focus = Focus.WorkJab, "pump the jab", "work behind the jab", "establish the jab", "paw at him"),
            R(PunchReply.CounterJab, 7, o => o.Focus = Focus.CounterJab, "beat him to the jab"),
            R(PunchReply.Busy, 6, o => o.Tempo = Tempo.Busy, "get off first", "steal the round"),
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
              "rough him up", "bang with him", "fight fire with fire", "lean on him", "make it ugly"),
            R(PunchReply.Outside, 7, o => { o.Range = RangePref.Outside; o.Aggression = Aggression.Patient; }, "don't trade with him", "dont trade with him", "don't stand and bang", "dont stand and bang", "don't trade", "dont trade"),
            R(PunchReply.Patient, 7, o => { o.Aggression = Aggression.Patient; o.Guard = Guard.High; }, "bank the round", "coast", "milk the clock", "don't get greedy", "dont get greedy"),
            R(PunchReply.AllOut, 7, o => o.Aggression = Aggression.AllOut, "go to the well", "now or never", "you need this round"),
            R(PunchReply.GettingUp, 10, o => o.GetUpAtCount = 0, "spit it out and get up"),

            // When he's hurt (phase 9): what to do right now.
            R(PunchReply.HandsUp, 8, o => { o.Guard = Guard.High; o.Head = HeadMove.Still; }, "cover up", "shell up", "high and tight", "turtle up"),
            R(PunchReply.GetOut, 8, o => { o.Range = RangePref.Outside; o.Aggression = Aggression.Survive; },
              "get out of there", "get outta there", "get out of dodge", "get away from him"),
            R(PunchReply.FireBack, 8, o => { o.Aggression = Aggression.AllOut; o.Tempo = Tempo.Busy; }, "fire back", "hit him back", "punch back", "fight back", "throw back"),

            // Combinations and single shots (2026-12-18). Called combinations ("one-two", "jab cross hook") are read
            // before the rules, in Keywords: see ReadPattern.
            R(PunchReply.Singles, 7, o => { o.Combo = ComboStyle.Singles; o.Pattern = 0; },
              "one at a time", "one punch at a time", "one shot at a time", "single shots", "single punches", "single shot", "singles", "pot shots", "pot shot", "potshots", "potshot",
              "no combinations", "no combos", "stop flurrying", "quit flurrying", "stop throwing combinations", "one and done", "make every punch count", "make every shot count"),
            R(PunchReply.Singles, 6, o => { o.Combo = ComboStyle.Singles; o.Pattern = 0; o.Aggression = Aggression.Patient; }, "pick your shots", "pick your punches", "pick your spots"),
            R(PunchReply.Combos, 7, o => { o.Combo = ComboStyle.Combos; o.Pattern = 0; },
              "punches in bunches", "in bunches", "bunches", "put your punches together", "put them together", "put em together", "put 'em together", "string them together", "string em together",
              "throw combinations", "throw combos", "combinations", "combination", "combos", "combo", "flurries", "flurry", "double up", "triple up", "threes and fours", "twos and threes",
              "don't stop punching", "dont stop punching", "keep punching", "keep throwing", "don't throw one", "dont throw one", "not just one"),
            R(PunchReply.GotIt, 3, o => { o.Combo = ComboStyle.Mixed; o.Pattern = 0; }, "throw what you want", "throw whatever", "your own punches", "normal punches"),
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
            R(PunchReply.ToTheBody, 5, o => o.Target = Target.Body, "go to the body", "to the body", "work the body", "body", "ribs", "stomach", "guts", "gut", "belly", "breadbasket", "midsection", "liver", "downstairs", "go low", "dig"),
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
            R(PunchReply.Patient, 5, o => o.Aggression = Aggression.Patient, "be patient", "patient", "take your time", "wait for it", "no rush"),
            R(PunchReply.Survive, 6, o => o.Aggression = Aggression.Survive, "survive", "just defend", "defend", "play it safe", "safety first"),
            R(PunchReply.Steady, 3, o => o.Aggression = Aggression.Steady, "steady", "settle down", "settle"),

            // Pace.
            R(PunchReply.Busy, 5, o => o.Tempo = Tempo.Busy, "let your hands go", "throw more", "more punches", "be busy", "busy", "faster", "volume", "work rate", "outwork him"),
            R(PunchReply.SlowDown, 5, o => o.Tempo = Tempo.Slow, "slow down", "slow it down", "breathe", "catch your breath", "save energy", "conserve", "relax", "calm down"),
            R(PunchReply.GotIt, 2, o => o.Tempo = Tempo.Normal, "normal pace", "regular pace"),
        };

        private static DirtyLevel Max(DirtyLevel a, DirtyLevel b) => a > b ? a : b;

        /// <summary>
        /// The coach yelling at the ref (phase 10): any sentence with "ref" or "referee" in it is for the ref, not the
        /// fighter. Returns what the coach says the other man is doing (Any: just "he's fouling") or None, and the rest
        /// of the words for the fighter.
        /// </summary>
        private static readonly string[] Addressing = { "ref", "referee", "reff", "refs", "ref's", "hey", "oi", "yo", "come", "on", "c'mon", "cmon", "mr", "sir" };

        public static FoulKind Complaint(string words, out string rest)
        {
            var keep = new StringBuilder();
            FoulKind said = FoulKind.None;
            bool carry = false; // "Ref!" on its own: the next sentence is for him too
            foreach (string part in (words ?? "").Split('.', '!', '?', ';'))
            {
                string t = Normalize(part);
                bool mentions = t.Contains(" ref ") || t.Contains(" referee ") || t.Contains(" ref's ") || t.Contains(" refs ") || t.Contains(" reff ") || t.Contains(" ref'") || t.Contains(" refer ");
                // Talk ABOUT the ref, to the fighter: "when the ref isn't looking", "behind the ref's back".
                if (mentions && (t.Contains(" when the ref") || t.Contains(" behind the ref") || t.Contains(" where the ref") || t.Contains(" ref isn't") || t.Contains(" ref isnt")
                                 || t.Contains(" ref's not") || t.Contains(" refs not") || t.Contains(" ref can't") || t.Contains(" ref cant") || t.Contains(" ref's blind")))
                    mentions = false;
                bool toRef = mentions || carry;
                carry = false;
                if (!toRef) { keep.Append(part).Append('.'); continue; }
                if (mentions && Array.TrueForAll(t.Trim().Split(' '), w => Array.IndexOf(Addressing, w) >= 0)) { carry = true; if (said == FoulKind.None) said = FoulKind.Any; continue; }
                bool Has(params string[] ps) { foreach (string p in ps) if (t.Contains(" " + p + " ") || t.Contains(" " + p)) return true; return false; }
                if (Has("holding and hitting", "hitting in the clinch", "hold and hit", "holding and punching")) said = FoulKind.HoldHit;
                else if (Has("low", "belt", "nuts", "balls", "cup", "groin", "below")) said = FoulKind.LowBlow;
                else if (Has("headbutt", "head butt", "butting", "butted", "his head", "with the head", "using his head")) said = FoulKind.Headbutt;
                else if (Has("back of the head", "behind the head", "rabbit")) said = FoulKind.Rabbit;
                else if (Has("after the bell", "late", "on the break")) said = FoulKind.Late;
                else if (Has("holding", "holds", "hold", "grabbing", "clinching", "wrestling")) said = FoulKind.Holding;
                else said = FoulKind.Any;
            }
            rest = keep.ToString();
            return said;
        }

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
            o.Complain = Complaint(words, out string forFighter);
            string text = Normalize(forFighter);
            reply = o.Complain != FoulKind.None ? PunchReply.TellHim : PunchReply.SayAgain;
            understood = o.Complain != FoulKind.None;
            int best = -1;
            // A called combination first: it takes its words, so "jab cross hook" isn't also "work the jab".
            int called = ReadPattern(ref text);
            if (called != 0)
            {
                o.Combo = ComboStyle.Combos; o.Pattern = called;
                understood = true; best = 7; reply = PunchReply.Combos;
            }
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
        /// A combination called out in the words: a run of two or more punches by number ("one two", "1-2-3", "two
        /// three two") or by name ("jab cross hook", "double jab right hand", "left hook right hand"). The first run
        /// wins; its words are blanked so no other rule reads them. 0 when there isn't one.
        /// </summary>
        private static int ReadPattern(ref string text)
        {
            string[] w = text.Split(' ');
            var run = new List<PunchType>();
            int from = -1, to = -1;
            for (int i = 0; i < w.Length; i++)
            {
                int used = PunchWord(w, i, run);
                if (used > 0)
                {
                    if (from < 0) from = i;
                    i += used - 1; to = i;
                    continue;
                }
                // Glue words between punches don't break the run: "jab AND a cross", "one, two, THEN the hook".
                if (run.Count > 0 && i + 1 < w.Length && (w[i] == "and" || w[i] == "then" || w[i] == "a" || w[i] == "the" || w[i] == "to")
                    && PunchAhead(w, i + 1)) continue;
                if (run.Count >= 2) break;
                run.Clear(); from = -1;
            }
            if (run.Count < 2) return 0;
            var sb = new StringBuilder();
            for (int i = 0; i < w.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(i >= from && i <= to ? new string('_', w[i].Length) : w[i]);
            }
            text = sb.ToString();
            // Said twice for rhythm ("one two, one two") it's still the one combination.
            while (run.Count >= 4 && run.Count % 2 == 0)
            {
                int half = run.Count / 2;
                bool twice = true;
                for (int i = 0; i < half; i++) twice &= run[i] == run[i + half];
                if (!twice) break;
                run.RemoveRange(half, half);
            }
            while (run.Count > PunchOrders.MaxPattern) run.RemoveAt(run.Count - 1);
            return PunchOrders.Pack(run.ToArray());
        }

        private static bool PunchAhead(string[] w, int i)
        {
            while (i < w.Length && (w[i] == "and" || w[i] == "then" || w[i] == "a" || w[i] == "the")) i++;
            return PunchWord(w, i, null) > 0;
        }

        /// <summary>The punch (or punches: "double jab") that starts at word i, and how many words it took. 0: none.</summary>
        private static int PunchWord(string[] w, int i, List<PunchType> into)
        {
            if (i >= w.Length) return 0;
            string a = w[i], b = i + 1 < w.Length ? w[i + 1] : "", c = i + 2 < w.Length ? w[i + 2] : "";
            void Add(PunchType t, int n = 1) { if (into != null) for (int k = 0; k < n; k++) into.Add(t); }
            if ((a == "double" || a == "triple") && (b == "jab" || b == "jabs")) { Add(PunchType.Jab, a == "double" ? 2 : 3); return 2; }
            if ((a == "left" || a == "lead") && b == "hook") { Add(PunchType.LeadHook); return 2; }
            if ((a == "right" || a == "rear") && b == "hook") { Add(PunchType.RearHook); return 2; }
            if ((a == "left" || a == "right" || a == "lead" || a == "rear") && b == "uppercut") { Add(PunchType.Uppercut); return 2; }
            if ((a == "right" || a == "straight") && b == "hand") { Add(PunchType.Cross); return 2; }
            if (a == "straight" && b == "right") { Add(PunchType.Cross); return 2; }
            if (a == "left" && b == "right" && c != "side") { Add(PunchType.Jab); Add(PunchType.Cross); return 2; } // "left right, left right"
            switch (a)
            {
                case "one": case "1": Add(PunchType.Jab); return 1;
                case "two": case "2": Add(PunchType.Cross); return 1;
                case "three": case "3": Add(PunchType.LeadHook); return 1;
                case "four": case "4": Add(PunchType.RearHook); return 1;
                case "five": case "5": case "six": case "6": Add(PunchType.Uppercut); return 1;
                case "12": Add(PunchType.Jab); Add(PunchType.Cross); return 1;                     // "1-2" heard as a number
                case "123": Add(PunchType.Jab); Add(PunchType.Cross); Add(PunchType.LeadHook); return 1;
                case "jab": Add(PunchType.Jab); return 1;
                case "cross": Add(PunchType.Cross); return 1;
                case "hook": Add(PunchType.LeadHook); return 1;
                case "uppercut": Add(PunchType.Uppercut); return 1;
            }
            return 0;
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
            if (asked.Dirty == DirtyLevel.Dirty && f.Stats.PointsDeducted >= 2) return PunchReply.RefOnMe; // one more and he's out: only where the ref can't see
            return null;
        }
    }
}
