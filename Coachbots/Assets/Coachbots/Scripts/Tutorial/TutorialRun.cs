using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Sim;

namespace Coachbots.Tutorial
{
    /// <summary>How a step ends.</summary>
    public enum TutorWait
    {
        /// <summary>A caption: the match keeps running under it.</summary>
        None,
        /// <summary>The match stops until the player reads it and continues.</summary>
        Continue,
        /// <summary>The match stops until the player presses <see cref="TutorStep.Button"/> on the order bar.</summary>
        Button,
        /// <summary>The match stops until the player fires the ability.</summary>
        Ability,
    }

    /// <summary>What a step points at on screen.</summary>
    public enum TutorFocus { None, You, Foe, YourPanel, FoePanel, Bar, Button, Ability, Zone, Mines, Drone, Ghost, Split, Pickup }

    public sealed class TutorStep
    {
        public string Title;
        /// <summary>The crew chief's lines (null with <see cref="TutorWait.None"/>: nothing is shown).</summary>
        public string[] Text;
        /// <summary>Shown once this is true (null: as soon as <see cref="After"/> has passed).</summary>
        public Func<TutorialRun, bool> When;
        /// <summary>Match seconds that must pass after the step before it ended (or the match began).</summary>
        public float After;
        public TutorWait Wait = TutorWait.Continue;
        public OrderButton Button;
        public TutorFocus Focus;
        /// <summary>Scripted: the other robot's coach presses this when the step is shown.</summary>
        public OrderButton? FoePress;
    }

    /// <summary>One tutorial match: who fights, where, under which rules, and the steps shown during it.</summary>
    public sealed class TutorLesson
    {
        public string Name;
        public int Arena, Seed;
        public ArenaConfig Config;
        /// <summary>The player's robot. Variant 0 is the rookie; 1 and 2 are its coached versions (KEEP MOVING, FIGHT FROM COVER).</summary>
        public Func<int, IBot> You;
        public Func<IBot> Foe;
        public string FoeName;
        public AbilityType Ability;
        public TutorStep[] Steps;
        /// <summary>The robot the script expects to win (checked in SimRunner).</summary>
        public int Winner;
        /// <summary>Lines for the result card.</summary>
        public string[] Outro;
        /// <summary>A rematch: the rookie's run of this earlier lesson is shown as a ghost.</summary>
        public TutorLesson GhostOf;
        /// <summary>Variants this lesson is played with (the rookie alone before coaching, a coached version after).</summary>
        public int[] Variants = { 0 };
    }

    /// <summary>An earlier run of the player's robot, replayed under the live match as a ghost.</summary>
    public sealed class TutorGhost
    {
        public string Name;
        /// <summary>Position and heading at every tick (index = tick).</summary>
        public readonly List<Vec2> Pos = new List<Vec2>();
        public readonly List<float> Heading = new List<float>();
        public int DeathTick = -1;
        public MatchResult Result;
        public float Integrity;
    }

    /// <summary>
    /// One lesson being played. The game and the checks both drive a lesson only through this class, and the match
    /// only ever advances between the player's scripted presses, so a lesson plays out the same way every time.
    /// </summary>
    public sealed class TutorialRun
    {
        public const int You = 0, Foe = 1;
        /// <summary>The live robot has left the ghost's path once they are this far apart (the viewer's ghost overlay uses the same distance).</summary>
        public const float SplitDistance = 20f;

        public readonly TutorLesson Lesson;
        public readonly int Variant;
        public readonly Match Match;
        public readonly TutorGhost Ghost;
        /// <summary>First tick where the live robot left the ghost's path, or -1.</summary>
        public int SplitTick { get; private set; } = -1;
        /// <summary>Index of the first step not finished yet.</summary>
        public int Next { get; private set; }
        /// <summary>The step at <see cref="Next"/> is on screen and the match waits for the player.</summary>
        public bool Waiting { get; private set; }
        /// <summary>The caption running under the match, if any, and the match time it appeared.</summary>
        public TutorStep Caption { get; private set; }
        public float CaptionSince { get; private set; }
        /// <summary>Match time and tick at which each step was shown (for the checks).</summary>
        public readonly List<float> ShownAt = new List<float>();
        /// <summary>Scripted presses the match refused (there should be none; the checks look).</summary>
        public readonly List<string> Problems = new List<string>();

        private float _mark;

        public TutorialRun(TutorLesson lesson, int variant)
        {
            Lesson = lesson;
            Variant = variant;
            Match = new Match(lesson.Config, lesson.Seed, lesson.You(variant), lesson.Foe(), TutorialScript.RobotName(variant), lesson.FoeName);
            Match.SetAbility(You, lesson.Ability);
            if (lesson.GhostOf != null) Ghost = Record(lesson.GhostOf);
        }

        public TutorStep Current => Waiting ? Lesson.Steps[Next] : null;
        public bool AllShown => Next >= Lesson.Steps.Length;
        public Robot Mine => Match.Robots[You];
        public Robot Theirs => Match.Robots[Foe];
        public float Distance => Vec2.Distance(Mine.Position, Theirs.Position);

        /// <summary>Plays one tick, unless a step is waiting for the player or the match is over. True if a tick was played.</summary>
        public bool Step()
        {
            Arm();
            if (Waiting || Match.IsOver) return false;
            Match.Step();
            if (Ghost != null && SplitTick < 0 && Match.Tick < Ghost.Pos.Count && Vec2.Distance(Mine.Position, Ghost.Pos[Match.Tick]) > SplitDistance)
                SplitTick = Match.Tick;
            Arm();
            return true;
        }

        /// <summary>The player read the card and moved on.</summary>
        public bool Continue()
        {
            if (Current == null || Current.Wait != TutorWait.Continue) return false;
            Finish();
            return true;
        }

        /// <summary>The player pressed an order-bar button. Only the button the step asks for does anything.</summary>
        public bool Press(OrderButton b)
        {
            if (Current == null || Current.Wait != TutorWait.Button || Current.Button != b) return false;
            if (!Match.PressButton(You, b, out _)) { Problems.Add($"{Lesson.Name}: {b} was refused ({Match.LastRefusal(You)})"); return false; }
            Finish();
            return true;
        }

        /// <summary>The player fired the ability.</summary>
        public bool UseAbility()
        {
            if (Current == null || Current.Wait != TutorWait.Ability) return false;
            if (!Match.UseAbility(You, out string why)) { Problems.Add($"{Lesson.Name}: the ability was refused ({why})"); return false; }
            Finish();
            return true;
        }

        /// <summary>Does what the waiting step asks for, as a player following the tutorial would.</summary>
        public bool Answer()
        {
            TutorStep s = Current;
            if (s == null) return false;
            return s.Wait == TutorWait.Button ? Press(s.Button) : s.Wait == TutorWait.Ability ? UseAbility() : Continue();
        }

        /// <summary>Plays the whole lesson, answering every step at once (the checks, and the ghost recording).</summary>
        public void PlayThrough(Action<TutorialRun> eachTick = null)
        {
            int guard = Lesson.Config.MaxTicks + 100 + Lesson.Steps.Length;
            while (guard-- > 0)
            {
                if (Waiting) { if (!Answer()) return; continue; }
                eachTick?.Invoke(this);
                if (!Step() && !Waiting) return;
            }
        }

        private void Finish()
        {
            Waiting = false;
            Next++;
            _mark = Match.Time;
            Caption = null;
        }

        /// <summary>Shows every step that is due now, up to the first one that waits for the player.</summary>
        private void Arm()
        {
            while (!Waiting && Next < Lesson.Steps.Length && !Match.IsOver)
            {
                TutorStep s = Lesson.Steps[Next];
                if (Match.Time < _mark + s.After - 0.0001f) return;
                if (s.When != null && !s.When(this)) return;
                if (s.Wait == TutorWait.Button && !CanPress(s.Button)) return;
                if (s.Wait == TutorWait.Ability && (Match.AbilityUsed(You) || !Mine.Alive)) return;
                if (s.FoePress != null && !Match.PressButton(Foe, s.FoePress.Value, out _))
                    Problems.Add($"{Lesson.Name}: the other coach's {s.FoePress} was refused ({Match.LastRefusal(Foe)})");
                ShownAt.Add(Match.Time);
                if (s.Wait == TutorWait.None)
                {
                    if (s.Text != null) { Caption = s; CaptionSince = Match.Time; }
                    Next++;
                    _mark = Match.Time;
                    continue;
                }
                Waiting = true;
            }
        }

        /// <summary>True when the match would take this press right now (cooldowns, mines left, energy for the drone).</summary>
        public bool CanPress(OrderButton b)
        {
            if (!Mine.Alive || Match.IsOver) return false;
            switch (OrderButtons.KindOf(b))
            {
                case ButtonKind.Energy: return Match.EnergyCooldownLeft(You) <= 0f;
                case ButtonKind.Repair: return Match.RepairCooldownLeft(You) <= 0f;
                case ButtonKind.Mine: return Match.MinesLeft(You) > 0;
                case ButtonKind.Drone: return !Match.DroneCalled(You) && Mine.Energy >= Match.Config.CallDroneEnergy;
                default: return Match.OrderCooldownLeft(You) <= 0f;
            }
        }

        /// <summary>The rookie's whole run of an earlier lesson, as the player saw it.</summary>
        private static TutorGhost Record(TutorLesson lesson)
        {
            var run = new TutorialRun(lesson, 0);
            var g = new TutorGhost { Name = TutorialScript.RobotName(0) };
            void Note(TutorialRun r)
            {
                Robot me = r.Mine;
                if (g.Pos.Count > r.Match.Tick) return;
                g.Pos.Add(me.Position);
                g.Heading.Add(me.Heading);
                if (!me.Alive && g.DeathTick < 0) g.DeathTick = r.Match.Tick;
            }
            run.PlayThrough(Note);
            Note(run);
            g.Result = run.Match.Result;
            g.Integrity = run.Mine.Integrity;
            return g;
        }
    }
}
