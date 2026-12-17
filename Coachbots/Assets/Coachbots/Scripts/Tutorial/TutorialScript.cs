using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;

namespace Coachbots.Tutorial
{
    /// <summary>
    /// The arena tutorial (HOW TO PLAY): six short scripted matches. No AI is called anywhere: the "coached" robots are
    /// ready-made, the opponents have no computer coach, and the match only moves between the presses the script asks
    /// for, so every lesson plays out the same way each time. SimRunner's tutorial checks play all of them through.
    /// The words are the crew chief's (text only).
    /// </summary>
    public static class TutorialScript
    {
        public const int Rookie = 0, Moving = 1, Cover = 2;

        /// <summary>Lessons 4 to 6: robots this many times as tough as normal, so there is time to press things (my call, flagged).</summary>
        public const float LaterToughness = 2.5f;

        /// <summary>Lesson indexes with something special around them.</summary>
        public const int RealFightLesson = 1, RematchLesson = 2, LessonCount = 6;

        public static string RobotName(int variant) => variant == Rookie ? "Rookie" : "Rookie v2";

        public static IBot MakeYou(int variant) =>
            variant == Moving ? new RookieMoving() : variant == Cover ? (IBot)new RookieCover() : new Rookie();

        // ------------------------------------------------------------ the coaching break (between lessons 2 and 3)

        public static readonly string[] NoteNames = { "", "KEEP MOVING", "FIGHT FROM COVER" };

        public static readonly string[] NoteText =
        {
            "",
            "NEVER SIT STILL WHEN THE ENEMY IS CLOSE. KEEP CIRCLING IT.",
            "STOP CHARGING IN. SHOOT FROM COVER AND DUCK BACK BEHIND IT WHILE THE GUN RELOADS.",
        };

        public static string[] WhatChanged(int variant) => variant == Cover
            ? new[]
            {
                "IT NO LONGER CHARGES STRAIGHT AT THE ENEMY.",
                "IT TAKES ITS SHOT FROM A SPOT WITH A CLEAR LINE, THEN DUCKS BEHIND COVER WHILE THE MAIN GUN RELOADS.",
                "IT BACKS OFF WHEN THE ENEMY GETS CLOSE.",
            }
            : new[]
            {
                "IT STILL CLOSES IN LIKE A BRAWLER.",
                "UP CLOSE IT NOW CIRCLES THE ENEMY AT FULL SPEED INSTEAD OF STOPPING.",
                "CIRCLING PUTS ITS SHOTS INTO THE ENEMY'S SIDES AND REAR.",
            };

        // ------------------------------------------------------------ lessons

        /// <summary>Every lesson, for a player whose coached robot is <paramref name="variant"/> (Moving or Cover).</summary>
        public static List<TutorLesson> Lessons(int variant) => new List<TutorLesson>
        {
            Basics(), RealFight(), Rematch(variant), Power(), Tricks(), Zone(),
        };

        public static TutorLesson Lesson(int index, int variant) => Lessons(variant)[index];

        /// <summary>1: the robot, the order bar, the ability. Against a practice target that barely fights back.</summary>
        public static TutorLesson Basics(int seed = 3, int arena = 0)
        {
            ArenaConfig cfg = TutorialRules.Config(arena, c => TutorialRules.Tough(c, 2f));
            return new TutorLesson
            {
                Name = "1 · YOUR ROBOT", Arena = arena, Seed = seed, Config = cfg,
                You = MakeYou, Foe = () => new PracticeTarget(), FoeName = "Target",
                Ability = AbilityType.Overdrive, Winner = TutorialRun.You,
                Steps = new[]
                {
                    new TutorStep
                    {
                        Title = "YOUR ROBOT", Focus = TutorFocus.You,
                        Text = new[]
                        {
                            "I'M YOUR CREW CHIEF. THE CYAN ROBOT IS YOURS. WE CALL IT ROOKIE.",
                            "YOU DON'T DRIVE IT. ITS CODE DOES THE DRIVING, THE AIMING AND THE SHOOTING. YOUR JOB IS TO COACH IT.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "THE OTHER ONE", Focus = TutorFocus.Foe,
                        Text = new[]
                        {
                            "THAT'S A PRACTICE TARGET. IT BARELY FIGHTS BACK.",
                            "A ROBOT IS OUT WHEN BOTH ITS HULLS ARE WRECKED, FRONT AND REAR. KNOCK IT OUT AND YOU WIN.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "DAMAGE", Focus = TutorFocus.YourPanel,
                        Text = new[]
                        {
                            "THIS PANEL IS ROOKIE, PART BY PART: GUNS, HULLS, TREADS, RADAR. EACH HAS ARMOR AND HEALTH.",
                            "LOSE A TREAD AND IT LIMPS. LOSE A GUN AND THAT GUN IS DONE.",
                            "ENERGY PAYS FOR MAIN GUN SHOTS AND FOR REPAIRS.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "WATCH",
                        Text = new[] { "LET IT RUN FOR A FEW SECONDS AND SEE WHAT ROOKIE DOES ON ITS OWN." },
                    },
                    new TutorStep
                    {
                        Title = "ORDERS", After = 4f, Wait = TutorWait.Button, Button = OrderButton.Aggressive, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "THE BAR DOWN HERE IS HOW YOU TALK TO IT DURING A FIGHT.",
                            "PRESS 1, OR CLICK AGGRESSIVE. IT WILL CLOSE IN AND BRAWL.",
                        },
                    },
                    new TutorStep
                    {
                        Wait = TutorWait.None,
                        Text = new[] { $"EVERY ORDER STARTS A {cfg.OrderCooldownSeconds:0} S COOLDOWN. THE RING ON THE LEFT OF THE BAR COUNTS IT DOWN." },
                    },
                    new TutorStep
                    {
                        Title = "TARGETS", After = 5.5f, Wait = TutorWait.Button, Button = OrderButton.TargetRear, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "REAR ARMOR IS THE THINNEST ARMOR ON ANY ROBOT.",
                            "PRESS 7, OR CLICK REAR. ROOKIE WILL WORK ITS WAY ROUND BEHIND THE TARGET.",
                        },
                    },
                    new TutorStep
                    {
                        Wait = TutorWait.None,
                        Text = new[] { "ORDERS STICK UNTIL YOU CHANGE THEM. THE LIT BUTTONS ARE THE ONES IN FORCE." },
                    },
                    new TutorStep
                    {
                        Title = "ABILITY", After = 4f, Wait = TutorWait.Ability, Focus = TutorFocus.Ability,
                        Text = new[]
                        {
                            "ONE BIG BUTTON, ONE USE PER MATCH. YOU PICK IT BEFORE THE FIGHT.",
                            $"THIS TIME IT'S OVERDRIVE: {cfg.OverdriveSeconds:0} S OF +{(cfg.OverdriveSpeedMultiplier - 1f) * 100f:0}% SPEED AND FIRE RATE.",
                            "PRESS F AND FINISH IT.",
                        },
                    },
                },
                Outro = new[]
                {
                    "THAT'S THE JOB DURING A FIGHT: WATCH, THEN NUDGE IT WITH ORDERS.",
                    "NEXT UP: AN OPPONENT THAT HITS BACK.",
                },
            };
        }

        /// <summary>2: the rookie loses to a Brawler by parking up close (SITTING DUCK). Nothing to press: watch for the habit.</summary>
        public static TutorLesson RealFight(int seed = 7, int arena = 0)
        {
            ArenaConfig cfg = TutorialRules.Config(arena);
            return new TutorLesson
            {
                Name = "2 · A REAL FIGHT", Arena = arena, Seed = seed, Config = cfg,
                You = MakeYou, Foe = () => new Brawler(), FoeName = "Brawler",
                Ability = AbilityType.None, Winner = TutorialRun.Foe,
                Steps = new[]
                {
                    new TutorStep
                    {
                        Title = "A REAL OPPONENT", Focus = TutorFocus.Foe,
                        Text = new[]
                        {
                            "THAT'S A BRAWLER. IT HITS BACK.",
                            "NO ORDERS THIS TIME. JUST WATCH HOW ROOKIE FIGHTS. YOU'RE LOOKING FOR A BAD HABIT.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "SITTING DUCK", Focus = TutorFocus.You, When = r => r.Mine.SittingDuck,
                        Text = new[]
                        {
                            "THERE IT IS. ROOKIE GOT CLOSE AND PARKED.",
                            $"A ROBOT THAT SITS STILL WITHIN {cfg.SittingDuckRange:0} OF AN ENEMY FOR {cfg.SittingDuckGraceSeconds:0.##} S IS A SITTING DUCK. IT TAKES {cfg.SittingDuckDamageMultiplier:0.#}× DAMAGE UNTIL IT MOVES.",
                            "THE BRAWLER NEVER STOPS MOVING. ROOKIE DOES.",
                        },
                    },
                    new TutorStep
                    {
                        Wait = TutorWait.None,
                        Text = new[] { "WATCH ROOKIE'S PANEL. IT'S TAKING HITS IT DIDN'T HAVE TO TAKE." },
                    },
                },
                Outro = new[]
                {
                    "ROOKIE LOST, AND NO ORDER WOULD HAVE SAVED IT. THE HABIT IS IN ITS CODE.",
                    "SO WE CHANGE THE CODE. YOU DON'T WRITE CODE. YOU WRITE A NOTE, AND THE AI REWRITES THE ROBOT.",
                },
            };
        }

        /// <summary>3: the same fight again with the coached robot, the rookie's losing run shown as a ghost.</summary>
        public static TutorLesson Rematch(int variant, int seed = 7, int arena = 0)
        {
            TutorLesson before = RealFight(seed, arena);
            return new TutorLesson
            {
                Name = "3 · THE REMATCH", Arena = arena, Seed = seed, Config = TutorialRules.Config(arena),
                You = MakeYou, Foe = () => new Brawler(), FoeName = "Brawler",
                Ability = AbilityType.None, Winner = TutorialRun.You, GhostOf = before, Variants = new[] { Moving, Cover },
                Steps = new[]
                {
                    new TutorStep
                    {
                        Title = "THE REMATCH", Focus = TutorFocus.You,
                        Text = new[]
                        {
                            "SAME ARENA, SAME START, SAME BRAWLER. ONLY ROOKIE'S CODE IS NEW.",
                            "THE FAINT DASHED ROBOT IS THE OLD ROOKIE, REPLAYING THE FIGHT IT JUST LOST. IT SHOWS YOU WHAT YOUR NOTE CHANGED.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "PATHS SPLIT", Focus = TutorFocus.Split, When = r => r.SplitTick >= 0, After = 0.6f,
                        Text = new[]
                        {
                            "RIGHT HERE THE NEW CODE DOES SOMETHING THE OLD CODE DIDN'T.",
                            variant == Cover ? "THE OLD ROOKIE CHARGED. THIS ONE HEADS FOR COVER." : "THE OLD ROOKIE DROVE IN AND STOPPED. THIS ONE KEEPS CIRCLING.",
                        },
                    },
                    new TutorStep
                    {
                        Wait = TutorWait.None,
                        Text = new[] { "G HIDES OR SHOWS THE GHOST. THE LINE UP TOP SAYS HOW THE OLD ROOKIE'S FIGHT ENDED." },
                    },
                },
                Outro = new[]
                {
                    "SAME FIGHT, DIFFERENT ROBOT. THAT'S THE GAME: WATCH, SPOT THE HABIT, WRITE THE NOTE.",
                    "IN A REAL MATCH YOU TYPE THE NOTE YOURSELF AND THE AI WRITES THE NEW CODE.",
                    "THE REST IS TOOLS. FIRST: POWER AND REPAIRS.",
                },
            };
        }

        /// <summary>4: energy routing, retreating to repair, repair priority.</summary>
        public static TutorLesson Power(int seed = 2, int arena = 1)
        {
            ArenaConfig cfg = TutorialRules.Config(arena, c => TutorialRules.Tough(c, LaterToughness));
            return new TutorLesson
            {
                Name = "4 · POWER AND REPAIRS", Arena = arena, Seed = seed, Config = cfg,
                You = MakeYou, Foe = () => new Brawler(), FoeName = "Brawler",
                Ability = AbilityType.None, Winner = TutorialRun.You, Variants = new[] { Moving, Cover },
                Steps = new[]
                {
                    new TutorStep
                    {
                        Title = "POWER", Focus = TutorFocus.YourPanel,
                        Text = new[]
                        {
                            "ENERGY IS THE GREEN BAR ON YOUR PANEL. MAIN GUN SHOTS AND REPAIRS SPEND IT.",
                            "THE GREEN PICKUPS THAT SHOW UP ON THE FLOOR REFILL IT.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "ROUTE POWER", After = 1.5f, Wait = TutorWait.Button, Button = OrderButton.EnergyGuns, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "THE SECOND ROW STARTS WITH WHERE THE POWER GOES.",
                            $"PRESS U, OR CLICK GUNS: {(cfg.EnergyFavouredMultiplier - 1f) * 100f:0}% FASTER FIRE. THE PRICE: IT DRIVES {(1f - cfg.EnergyWeakMultiplier) * 100f:0}% SLOWER AND TAKES {(cfg.EnergyWeakDamageTaken - 1f) * 100f:0}% MORE DAMAGE.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "FALL BACK", When = r => r.Mine.Integrity < 0.9f, Wait = TutorWait.Button, Button = OrderButton.RetreatNow, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "IT'S HURT. PRESS E, OR CLICK RETREAT NOW. IT PULLS BACK TO COVER AND REPAIRS.",
                            $"WHILE IT REPAIRS IT CAN'T SHOOT AND MOVES AT {cfg.RepairSpeedMultiplier * 100f:0}% SPEED. A WRECKED PART CAN'T BE REPAIRED AT ALL.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "REPAIR FIRST", After = 0.5f, Wait = TutorWait.Button, Button = OrderButton.RepairHull, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "YOU CAN TELL IT WHAT TO FIX FIRST.",
                            "BOTH HULLS GONE MEANS OUT, SO PRESS J, OR CLICK HULL.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "ARMOR", After = 0.5f, Wait = TutorWait.Button, Button = OrderButton.EnergyArmor, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            $"WHILE IT PATCHES UP, PRESS O, OR CLICK ARMOR: IT TAKES {(1f - cfg.EnergyArmorDamageTaken) * 100f:0}% LESS DAMAGE, WITH SLOWER GUNS AND ENGINE.",
                            $"POWER SWITCHES HAVE THEIR OWN {cfg.EnergyCooldownSeconds:0} S COOLDOWN, SEPARATE FROM ORDERS.",
                        },
                    },
                    new TutorStep
                    {
                        Wait = TutorWait.None,
                        Text = new[] { "THE WRENCH ON THE PANEL SHOWS WHAT IT'S REPAIRING. IT GOES BACK IN ON ITS OWN WHEN IT'S PATCHED UP OR OUT OF ENERGY." },
                    },
                },
                Outro = new[]
                {
                    "POWER AND REPAIRS ARE YOURS TO CALL, ANY TIME, ON THEIR OWN COOLDOWNS.",
                    "NEXT: TWO DIRTY TRICKS.",
                },
            };
        }

        /// <summary>5: mines and the called drone.</summary>
        public static TutorLesson Tricks(int seed = 8, int arena = 4)
        {
            ArenaConfig cfg = TutorialRules.Config(arena, c => TutorialRules.Tough(c, LaterToughness));
            return new TutorLesson
            {
                Name = "5 · MINES AND THE DRONE", Arena = arena, Seed = seed, Config = cfg,
                You = MakeYou, Foe = () => new Brawler(), FoeName = "Brawler",
                Ability = AbilityType.None, Winner = TutorialRun.You, Variants = new[] { Moving, Cover },
                Steps = new[]
                {
                    new TutorStep
                    {
                        Title = "TWO TRICKS", Focus = TutorFocus.Bar,
                        Text = new[] { $"TWO MORE BUTTONS, BOTH LIMITED: {cfg.MinesPerRound} MINES AND 1 DRONE PER ROUND." },
                    },
                    new TutorStep
                    {
                        Title = "THE DRONE", After = 2f, Wait = TutorWait.Button, Button = OrderButton.CallDrone, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            $"PRESS D, OR CLICK CALL DRONE. FOR {cfg.CallDroneEnergy:0} ENERGY A DRONE FLIES IN AND FIGHTS ON YOUR SIDE FOR {cfg.CalledDroneSeconds:0} S.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "MINES", When = r => r.Distance < 300f, After = 1f, Wait = TutorWait.Button, Button = OrderButton.DropMine, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "IT'S COMING FOR YOU. PRESS M, OR CLICK DROP MINE.",
                            $"A MINE DROPS BEHIND ROOKIE AND ARMS AFTER {cfg.MineArmSeconds:0} S. THE ENEMY CAN'T SEE IT UNTIL IT'S WITHIN {cfg.MineRevealRange:0}.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "AGAIN", When = r => r.Distance < 260f, After = 1.5f, Wait = TutorWait.Button, Button = OrderButton.DropMine, Focus = TutorFocus.Button,
                        Text = new[] { "LEAVE ANOTHER ONE. PRESS M." },
                    },
                    new TutorStep
                    {
                        Title = "LAST ONE", When = r => r.Distance < 260f, After = 1.5f, Wait = TutorWait.Button, Button = OrderButton.DropMine, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "AND THE LAST. PRESS M.",
                            $"A MINE THAT GOES OFF TEARS UP A TREAD AND SLOWS THE VICTIM FOR {cfg.MineSlowSeconds:0} S.",
                        },
                    },
                },
                Outro = new[]
                {
                    "MINES ARE A GAMBLE: THEY ONLY PAY OFF IF THE ENEMY DRIVES OVER ONE. THE OTHER COACH HAS THEM TOO.",
                    "SOME MATCHES ALSO HAVE WILD DRONES THAT SHOOT AT EVERYONE. SHOOT ONE DOWN AND IT DROPS ENERGY.",
                    "LAST LESSON: THE ZONE.",
                },
            };
        }

        /// <summary>6: the zone. The other coach ignores it at first, then contests.</summary>
        public static TutorLesson Zone(int seed = 4, int arena = 3)
        {
            ArenaConfig cfg = TutorialRules.Config(arena, c =>
            {
                TutorialRules.Tough(c, 6f);
                c.ZoneEnabled = true;
                c.ZoneAppearFraction = 6f / c.MaxMatchSeconds;
            });
            return new TutorLesson
            {
                Name = "6 · THE ZONE", Arena = arena, Seed = seed, Config = cfg,
                You = MakeYou, Foe = () => new PracticeTarget(), FoeName = "Target",
                Ability = AbilityType.None, Winner = TutorialRun.You, Variants = new[] { Moving, Cover },
                Steps = new[]
                {
                    new TutorStep
                    {
                        Title = "THE ZONE", FoePress = OrderButton.ZoneIgnore,
                        Text = new[]
                        {
                            "LAST ONE. PARTWAY INTO EVERY ROUND A RING APPEARS ON THE FLOOR. THAT'S THE ZONE.",
                            $"IT HOPS TO A NEW SPOT EVERY {cfg.ZoneMoveSeconds:0} S.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "THERE IT IS", Focus = TutorFocus.Zone, When = r => r.Match.Zone != null,
                        Text = new[]
                        {
                            "A ROBOT ALONE IN THE RING GAINS ENERGY, SLOWLY REPAIRS, AND BUILDS HOLD TIME.",
                            $"HOLD IT FOR {cfg.ZoneHoldToWin:0} S IN TOTAL AND YOU WIN THE ROUND, WHATEVER SHAPE YOU'RE IN.",
                        },
                    },
                    new TutorStep
                    {
                        Title = "CONTEST", Wait = TutorWait.Button, Button = OrderButton.ZoneContest, Focus = TutorFocus.Button,
                        Text = new[]
                        {
                            "PRESS Z, OR CLICK CONTEST. ROOKIE WILL GO AND STAND IN THE RING AND FIGHT FROM THERE.",
                            "IGNORE, NEXT TO IT, KEEPS IT OUT. WITH NEITHER LIT THE ROBOT'S CODE DECIDES.",
                        },
                    },
                    new TutorStep
                    {
                        Wait = TutorWait.None, When = r => r.Match.ZoneHold(TutorialRun.You) >= 2f,
                        Text = new[] { "THE ZONE HOLD BAR ON YOUR PANEL IS FILLING. FULL BAR WINS." },
                    },
                    new TutorStep
                    {
                        Title = "CONTESTED", FoePress = OrderButton.ZoneContest, Focus = TutorFocus.Foe,
                        When = r => r.Match.ZoneHold(TutorialRun.You) >= cfg.ZoneHoldToWin * 0.5f && r.Match.OrderCooldownLeft(TutorialRun.Foe) <= 0f,
                        Text = new[]
                        {
                            "THE OTHER COACH HAS NOTICED AND IS SENDING THEIR ROBOT IN.",
                            "WHILE BOTH ROBOTS ARE IN THE RING, NOBODY'S HOLD TIME GOES UP. KEEP THEM OUT, OR KNOCK THEM OUT.",
                        },
                    },
                },
                Outro = new[]
                {
                    "THAT'S EVERYTHING: ORDERS, AN ABILITY, COACHING NOTES, POWER, REPAIRS, MINES, A DRONE AND THE ZONE.",
                },
            };
        }

        /// <summary>The last card, after lesson 6.</summary>
        public static readonly string[] Graduation =
        {
            "YOU'RE DONE, COACH.",
            "PLAY LOCAL PUTS YOU UP AGAINST THE SAMPLE ROBOTS, WITH A COMPUTER COACH ON THE OTHER SIDE.",
            "PLAY ONLINE IS THE REAL THING: YOU AND A FRIEND EACH COACH AN AI THAT WRITES YOUR ROBOT'S CODE BETWEEN ROUNDS.",
            "THIS TUTORIAL STAYS ON THE MENU UNDER HOW TO PLAY.",
        };
    }
}
