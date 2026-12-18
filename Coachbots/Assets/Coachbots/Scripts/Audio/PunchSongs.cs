using System.Collections.Generic;

namespace Coachbots.Audio
{
    /// <summary>
    /// Punch!'s fight music (designer 2026-12-18): the match songs' darksynth, with a brass theme underneath that comes
    /// forward as a fanfare when your fighter is on top (MusicEngine.LayerGlory). The other layers are the match's:
    /// LayerZone when he's pressing, LayerFinal in a round's last seconds, LayerHurt when he's in trouble. The viewer
    /// also moves the tempo with the fight (MusicEngine.Tempo), lands a brass hit with each haymaker (MusicEngine.Hit)
    /// and turns the lot drunk and underwater while he's stunned (MusicEngine.Daze). Four songs, one per fight in turn. A first draft, to be judged by ear.
    /// </summary>
    public static class PunchSongs
    {
        /// <summary>A horn section out of the pad voice: a slow lip, a filter that opens on each note.</summary>
        public static Patch Brass(float level, Bus bus) => new Patch
        {
            Name = "brass", Kind = Kind.Pad, Bus = bus, Level = level,
            Attack = 0.04f, Decay = 0.35f, Sustain = 0.75f, Release = 0.2f,
            Cutoff = 950f, Resonance = 1.1f, Detune = 7f, FilterEnv = 2300f, FilterDecay = 0.28f,
        };

        private static Part D(Patch p, string pattern, int layer = 0, float velocity = 1f) => new Part { Patch = p, Type = PartType.Drum, Variants = new[] { pattern }, Layer = layer, Velocity = velocity };

        /// <summary>One section's own material: its chords, the two brass lines (64 steps each) and how bright it gets.</summary>
        private struct Sec { public string Name, Chords, Under, Over; public float BrightTo; }

        /// <summary>Every fight song is this band with its own key, tempo, groove and theme.</summary>
        private static Song Make(string name, float bpm, string[] kicks, string snarePattern, string[] bassLines, string hatPattern, Sec a, Sec b, float padCutoff = 800f)
        {
            Patch pad = MatchSongs.DarkPad(), bass = MatchSongs.DriveBass(), arp = MatchSongs.FastArp();
            Patch kick = MatchSongs.LinnKick(), snare = MatchSongs.LinnSnare(), hat = MatchSongs.LinnHat(), open = MatchSongs.LinnOpenHat(), crash = MatchSongs.Crash(), tom = MatchSongs.Tom();
            Patch horns = Brass(0.11f, Bus.Bell), fanfare = Brass(0.24f, Bus.Lead);
            pad.Cutoff = padCutoff;

            Section Build(Sec sec) => new Section
            {
                Name = sec.Name, Bars = 8, Chords = sec.Chords, BrightFrom = 1f, BrightTo = sec.BrightTo <= 0f ? 1f : sec.BrightTo,
                Parts =
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    new Part { Patch = bass, Type = PartType.Bass, Variants = bassLines, Octave = 2 },
                    new Part { Patch = kick, Type = PartType.Drum, Variants = kicks, Fills = new[] { "x.....x.x...x.xx" }, FillChance = 0.3f },
                    new Part { Patch = snare, Type = PartType.Drum, Variants = new[] { snarePattern }, Fills = new[] { "....x.......xxxx" }, FillChance = 0.3f },
                    D(hat, hatPattern),
                    // The theme, always there, low and soft: the undertheme.
                    new Part { Patch = horns, Type = PartType.Melody, Variants = new[] { sec.Under }, Octave = -12 },
                    // On top: the same idea as a fanfare, with the full kit behind it.
                    new Part { Patch = fanfare, Type = PartType.Melody, Variants = new[] { sec.Over }, Layer = MusicEngine.LayerGlory },
                    D(kick, "x...x...x...x...", MusicEngine.LayerGlory, 0.7f),
                    // Pressing.
                    D(open, "..x...x...x...x.", MusicEngine.LayerZone),
                    D(tom, "............x.x.", MusicEngine.LayerZone, 0.8f),
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0123321001233210" }, Octave = 24, Layer = MusicEngine.LayerZone, Velocity = 0.7f },
                    // The last seconds of a round.
                    D(hat, "xXxxxXxxxXxxxXxx", MusicEngine.LayerFinal, 1.4f),
                    D(snare, "..........o.o.xx", MusicEngine.LayerFinal, 0.9f),
                    D(crash, "x...............................................................", MusicEngine.LayerFinal),
                    // In trouble.
                    D(MatchSongs.Heartbeat(), "x..x............", MusicEngine.LayerHurt),
                },
            };

            var song = new Song { Name = name, Bpm = bpm, Sections = { Build(a), Build(b) }, Plans = new[] { "A A B B", "A B A B", "A A B" } };
            song.HitChord = Brass(0.3f, Bus.Lead);
            song.HitDrums = new[] { crash, kick, tom };
            song.Passes = 99; // one song lasts the whole fight
            song.PumpDepth = 0.3f; song.PumpRelease = 0.16f;
            song.GateHold = 0.2f; song.GateLevel = 0.9f;
            song.Wobble = 0.4f; song.Hiss = 0.5f; song.Crackle = 0.3f; song.Drive = 1.5f; song.Tone = 11000f;
            song.ReverbFeedback = 0.82f; song.ReverbDamp = 0.45f; song.DelayFeedback = 0.28f;
            return song.Build();
        }

        /// <summary>Every fight song, in playing order.</summary>
        public static Song[] All() => new[] { TenCount(), Southpaw(), LateRounds(), GlassJaw() };

        // ------------------------------------------------------------ TEN COUNT: D minor, 112, a stalking groove

        public static Song TenCount() => Make("TEN COUNT", 112f,
            new[] { "x.....x.x.......", "x.....x.x.....x." }, "....x.......x...",
            new[] { "R..R..R.R..R..O.", "R.R.R.O.R.R.5.O." }, "x.x.x.x.x.x.x.x.",
            new Sec { Name = "A", Chords = "Dm Bb F C Dm Bb F C",
                Under = "d4/8 a4/8 bb4/12 a4/4 f4/8 c5/8 g4/12 e4/4",
                Over = "d5/2 d5/2 f5/4 a5/8 bb5/6 a5/2 f5/8 c5/2 c5/2 f5/4 a5/4 c6/4 g5/6 e5/2 g5/8" },
            new Sec { Name = "B", Chords = "Gm Dm Bb C Gm Dm Bb C", BrightTo = 1.2f,
                Under = "g4/8 bb4/8 a4/12 f4/4 d5/8 bb4/8 c5/12 g4/4",
                Over = "g5/4 bb5/4 d6/8 a5/6 f5/2 d5/8 bb5/4 d6/4 f6/8 e6/6 c6/2 g5/8" });

        // ------------------------------------------------------------ SOUTHPAW: E minor, 124, four on the floor

        public static Song Southpaw() => Make("SOUTHPAW", 124f,
            new[] { "x...x...x...x...", "x...x...x...x.x." }, "....x.......x...",
            new[] { "R.R.O.R.R.R.O.R.", "RRRORRROrRRORRRO" }, "x.x.x.x.x.x.x.x.",
            new Sec { Name = "A", Chords = "Em C G D Em C G D",
                Under = "e4/16 g4/8 e4/8 d4/16 d4/8 f#4/8",
                Over = "b5/6 a5/2 g5/8 e5/4 g5/4 c6/8 b5/6 g5/2 d5/8 a5/4 f#5/4 d5/8" },
            new Sec { Name = "B", Chords = "Am Em C D Am Em C D", BrightTo = 1.2f,
                Under = "a4/8 c5/8 b4/16 g4/8 c5/8 a4/16",
                Over = "a5/4 c6/4 e6/8 b5/6 g5/2 e5/8 c6/4 e6/4 g6/8 f#6/6 d6/2 a5/8" });

        // ------------------------------------------------------------ LATE ROUNDS: C minor, 100, heavy half-time

        public static Song LateRounds() => Make("LATE ROUNDS", 100f,
            new[] { "x.......x.x.....", "x..x....x.x....." }, "........x.......",
            new[] { "R...r..R..R.5...", "R..R....R.R...O." }, "x.x.x.x.x.x.x.x.",
            new Sec { Name = "A", Chords = "Cm Ab Eb Bb Cm Ab Eb Bb",
                Under = "c4/12 eb4/4 ab4/16 g4/12 eb4/4 f4/16",
                Over = "g5/8 eb5/4 c5/4 c6/8 ab5/8 bb5/8 g5/4 eb5/4 f5/6 d5/2 bb4/8" },
            new Sec { Name = "B", Chords = "Fm Cm Ab Bb Fm Cm Ab Bb", BrightTo = 1.15f,
                Under = "f4/16 eb4/16 c4/16 d4/16",
                Over = "f5/4 ab5/4 c6/8 g5/6 eb5/2 c5/8 ab5/4 c6/4 eb6/8 d6/6 bb5/2 f5/8" },
            padCutoff: 700f);

        // ------------------------------------------------------------ GLASS JAW: A minor, 118, off-balance kicks

        public static Song GlassJaw() => Make("GLASS JAW", 118f,
            new[] { "x..x....x.x.....", "x..x..x.x..x...." }, "....x.......x...",
            new[] { "R..R..R.R..R..O.", "R.RR.RR.R.RR.RO." }, "xoxoxoxoxoxoxoxo",
            new Sec { Name = "A", Chords = "Am F C G Am F C G",
                Under = "a4/8 e4/8 f4/16 e4/8 g4/8 d4/16",
                Over = "e5/2 a5/2 c6/4 e6/8 f6/4 c6/4 a5/8 g5/2 c6/2 e6/4 g6/8 d6/6 b5/2 g5/8" },
            new Sec { Name = "B", Chords = "Dm Am F E Dm Am F E", BrightTo = 1.2f,
                Under = "d4/16 c4/16 a4/16 g#4/16",
                Over = "d6/6 a5/2 f5/8 e6/6 c6/2 a5/8 f5/4 a5/4 c6/8 b5/4 g#5/4 e5/8" });
    }
}
