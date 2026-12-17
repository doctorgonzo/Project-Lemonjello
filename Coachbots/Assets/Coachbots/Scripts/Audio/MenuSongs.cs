using System.Collections.Generic;

namespace Coachbots.Audio
{
    /// <summary>
    /// The menus' chillwave: warm, hazy and minor, with laid-back 808 drums, the pump and worn tape. Two songs that
    /// take turns. First drafts by ear on paper, for the designer to audition on the MUSIC TEST screen.
    /// </summary>
    public static class MenuSongs
    {
        // ------------------------------------------------------------ the menu kit

        public static Patch WarmPad() => new Patch
        {
            Name = "warm pad", Kind = Kind.Pad, Bus = Bus.Pad, Level = 0.3f,
            Attack = 1.2f, Decay = 2f, Sustain = 0.85f, Release = 2.2f,
            Cutoff = 1100f, Resonance = 0.9f, Detune = 9f, FilterLfo = 300f, FilterLfoRate = 0.07f,
        };

        public static Patch SoftBass() => new Patch
        {
            Name = "soft bass", Kind = Kind.Bass, Bus = Bus.Bass, Level = 0.5f,
            Attack = 0.008f, Decay = 0.4f, Sustain = 0.55f, Release = 0.18f,
            Cutoff = 260f, Resonance = 1.1f, FilterEnv = 500f, FilterDecay = 0.18f,
        };

        public static Patch GlassArp() => new Patch
        {
            Name = "glass arp", Kind = Kind.Pluck, Bus = Bus.Arp, Level = 0.2f,
            Attack = 0.002f, Decay = 0.32f, Sustain = 0f, Release = 0.15f,
            Cutoff = 700f, Resonance = 1.2f, FilterEnv = 2600f, FilterDecay = 0.12f, Width = 0.35f,
        };

        public static Patch HazeLead() => new Patch
        {
            Name = "haze lead", Kind = Kind.Lead, Bus = Bus.Lead, Level = 0.28f,
            Attack = 0.06f, Decay = 0.5f, Sustain = 0.75f, Release = 0.5f,
            Cutoff = 2600f, Resonance = 0.7f, VibratoDepth = 0.18f, VibratoRate = 4.8f, VibratoDelay = 0.35f,
        };

        public static Patch GlassBell() => new Patch
        {
            Name = "glass bell", Kind = Kind.Bell, Bus = Bus.Bell, Level = 0.14f,
            Attack = 0.002f, Decay = 2.2f, Sustain = 0f, Release = 1.5f, Ratio = 3.5f, Index = 2.5f, FilterDecay = 0.6f,
        };

        public static Patch Kick808() => new Patch
        {
            Name = "808 kick", Kind = Kind.Kick808, Bus = Bus.Drums, Level = 0.75f,
            Decay = 0.55f, PitchStart = 120f, PitchEnd = 46f, PitchFall = 0.045f,
        };

        public static Patch Clap808() => new Patch { Name = "808 clap", Kind = Kind.Clap808, Bus = Bus.Snare, Level = 0.3f, Decay = 0.35f, Gated = true };
        public static Patch ClosedHat() => new Patch { Name = "closed hat", Kind = Kind.Hat, Bus = Bus.Hats, Level = 0.12f, Decay = 0.035f, Pan = 0.2f };
        public static Patch OpenHat() => new Patch { Name = "open hat", Kind = Kind.Hat, Bus = Bus.Hats, Level = 0.09f, Decay = 0.22f, Pan = -0.15f };

        private static Part P(Patch patch, PartType type, params string[] variants) => new Part { Patch = patch, Type = type, Variants = variants };

        // ------------------------------------------------------------ THE WEIGHTS REMEMBER RAIN: A minor, 84

        public static Song WeightsRememberRain()
        {
            Patch pad = WarmPad(), bass = SoftBass(), arp = GlassArp(), lead = HazeLead(), bell = GlassBell();
            Patch kick = Kick808(), clap = Clap808(), hat = ClosedHat(), open = OpenHat();

            var intro = new Section
            {
                Name = "Intro", Bars = 4, Chords = "Am9*2 Fmaj7*2", BrightFrom = 0.3f, BrightTo = 0.9f, Pump = false,
                Parts = { P(pad, PartType.Pad), new Part { Patch = bell, Type = PartType.Bells, Chance = 0.1f } },
            };
            List<Part> Groove() => new List<Part>
            {
                P(pad, PartType.Pad),
                new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "R-----r-R-----5-", "R-------R--r--O-" }, Octave = 1 },
                new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x.........x.....", "x.....x...x....." }, Fills = new[] { "x.........x.x.x." }, FillChance = 0.5f },
                new Part { Patch = clap, Type = PartType.Drum, Variants = new[] { "....x.......x..." }, Fills = new[] { "....x.......x.xx", "....x.....x.x.x." }, FillChance = 0.5f },
                new Part { Patch = hat, Type = PartType.Drum, Variants = new[] { "..x...x...x...x.", "o.x.o.x.o.x.oox." }, Fills = new[] { "x.x.x.x.xxxxxxxx" }, FillChance = 0.35f },
                new Part { Patch = open, Type = PartType.Drum, Variants = new[] { "..............x." }, Chance = 0.5f },
            };
            var a = new Section { Name = "A", Bars = 8, Chords = "Am9 Fmaj7 Cmaj7 Em7 Am9 Fmaj7 Cmaj7 Em7", Parts = Groove() };
            a.Parts.Add(new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0.1.2.3.4.3.2.1.", "0..2..4..3..2.1." }, Octave = 12, Chance = 0.85f });
            var b = new Section { Name = "B", Bars = 8, Chords = "Fmaj9 Em7 Dm9 Am9 Fmaj9 Em7 Dm9 Am9", BrightFrom = 1f, BrightTo = 1.15f, Parts = Groove() };
            b.Parts.Add(new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0...2...4...2..." }, Octave = 12, Velocity = 0.8f });
            b.Parts.Add(P(lead, PartType.Melody,
                "e5/6 c5/2 a4/4 g4/4 b4/6 g4/2 e4/8 f4/4 a4/4 c5/4 e5/4 d5/2 c5/2 b4/12",
                "a5/4 g5/4 e5/8 d5/4 e5/2 d5/2 b4/8 c5/6 a4/2 f4/8 e4/4 g4/4 a4/8"));
            var brk = new Section
            {
                Name = "Break", Bars = 4, Chords = "Fmaj7*2 Am9*2", BrightFrom = 0.6f, BrightTo = 0.75f, Pump = false,
                Parts =
                {
                    P(pad, PartType.Pad),
                    new Part { Patch = bell, Type = PartType.Bells, Chance = 0.25f },
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0.......4.......", "................" }, Octave = 12, Velocity = 0.7f },
                    new Part { Patch = hat, Type = PartType.Drum, Variants = new[] { "..o...o...o...o." }, Chance = 0.5f, Velocity = 0.8f },
                },
            };
            return new Song
            {
                Name = "THE WEIGHTS REMEMBER RAIN…", Bpm = 84f, Swing = 0.1f, Intro = intro, Sections = { a, b, brk },
                Plans = new[] { "A A B Break", "A B B Break", "A B A B Break" }, Passes = 3,
                ReverbFeedback = 0.86f, DelaySteps = 3f, DelayFeedback = 0.38f,
                PumpDepth = 0.45f, GateLevel = 0.35f, Wobble = 1f, Hiss = 1f, Tone = 9000f,
            }.Build();
        }

        // ------------------------------------------------------------ CONTEXT WINDOW, WITH A VIEW: D minor, 76

        public static Song ContextWindow()
        {
            Patch pad = WarmPad(), bass = SoftBass(), arp = GlassArp(), lead = HazeLead(), bell = GlassBell();
            Patch kick = Kick808(), clap = Clap808(), hat = ClosedHat(), open = OpenHat();
            pad.Cutoff = 900f; pad.Detune = 12f; pad.Attack = 1.6f;
            arp.Cutoff = 550f; arp.FilterEnv = 1900f; arp.Decay = 0.4f;
            hat.Level = 0.09f;
            lead.VibratoDepth = 0.25f; lead.Cutoff = 2000f;

            var intro = new Section
            {
                Name = "Intro", Bars = 4, Chords = "Dm9*2 Bbmaj7*2", BrightFrom = 0.25f, BrightTo = 0.85f, Pump = false,
                Parts = { P(pad, PartType.Pad), new Part { Patch = bell, Type = PartType.Bells, Chance = 0.12f } },
            };
            List<Part> Groove() => new List<Part>
            {
                P(pad, PartType.Pad),
                new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "R-------r-----5-", "R---------R---r-" }, Octave = 1 },
                new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x.........x.....", "x......x..x....." }, Fills = new[] { "x.........x..xx." }, FillChance = 0.4f },
                new Part { Patch = clap, Type = PartType.Drum, Variants = new[] { "........x......." }, Fills = new[] { "........x.....xx" }, FillChance = 0.4f },
                new Part { Patch = hat, Type = PartType.Drum, Variants = new[] { "x.o.x.o.x.o.x.oo", "x.o.x.o.x.o.xoxo" } },
                new Part { Patch = open, Type = PartType.Drum, Variants = new[] { "......x.........", "..............x." }, Chance = 0.4f },
            };
            var a = new Section { Name = "A", Bars = 8, Chords = "Dm9 Bbmaj7 Gm9 Am7 Dm9 Bbmaj7 Gm9 Am7", Parts = Groove() };
            a.Parts.Add(new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0.2.4.2.1.3.5.3.", "4.3.2.1.0.1.2.3." }, Octave = 12, Chance = 0.8f });
            var b = new Section { Name = "B", Bars = 8, Chords = "Gm9 Am7 Bbmaj9 A7sus4 Gm9 Am7 Bbmaj9 A7sus4", BrightFrom = 0.95f, BrightTo = 1.1f, Parts = Groove() };
            b.Parts.Add(P(lead, PartType.Melody,
                "bb4/4 d5/4 f5/6 e5/2 e5/8 c5/4 a4/4 f5/6 d5/2 c5/4 a4/4 g4/4 a4/4 d5/8",
                "a4/6 bb4/2 d5/8 c5/6 e5/2 a4/8 d5/4 c5/4 a4/4 f4/4 e4/12 d4/4"));
            b.Parts.Add(new Part { Patch = bell, Type = PartType.Bells, Chance = 0.06f });
            var brk = new Section
            {
                Name = "Break", Bars = 4, Chords = "Gm9*2 Dm9*2", BrightFrom = 0.5f, BrightTo = 0.7f, Pump = false,
                Parts =
                {
                    P(pad, PartType.Pad),
                    new Part { Patch = bell, Type = PartType.Bells, Chance = 0.22f },
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0.....3.....5...", "................" }, Octave = 12, Velocity = 0.7f },
                },
            };
            return new Song
            {
                Name = "CONTEXT WINDOW, WITH A VIEW", Bpm = 76f, Swing = 0.14f, Intro = intro, Sections = { a, b, brk },
                Plans = new[] { "A A B Break", "A B B Break", "A B Break A B" }, Passes = 3,
                ReverbFeedback = 0.88f, ReverbDamp = 0.4f, DelaySteps = 3f, DelayFeedback = 0.42f,
                PumpDepth = 0.4f, GateLevel = 0.4f, Wobble = 1.4f, Hiss = 1.2f, Crackle = 1.3f, Tone = 7500f,
            }.Build();
        }
    }
}
