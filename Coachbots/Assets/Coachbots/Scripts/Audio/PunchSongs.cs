using System.Collections.Generic;

namespace Coachbots.Audio
{
    /// <summary>
    /// Punch!'s fight music (designer 2026-12-18): the match songs' darksynth, with a brass theme underneath that comes
    /// forward as a fanfare when your fighter is on top (MusicEngine.LayerGlory). The other layers are the match's:
    /// LayerZone when he's pressing, LayerFinal in a round's last seconds, LayerHurt when he's in trouble. The viewer
    /// also moves the tempo with the fight (MusicEngine.Tempo), lands a brass hit with each haymaker (MusicEngine.Hit)
    /// and turns the lot drunk and underwater while he's stunned (MusicEngine.Daze). A first draft, to be judged by ear.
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

        // ------------------------------------------------------------ TEN COUNT: D minor, 112 (played from about 80 to 145)

        public static Song TenCount()
        {
            Patch pad = MatchSongs.DarkPad(), bass = MatchSongs.DriveBass(), arp = MatchSongs.FastArp();
            Patch kick = MatchSongs.LinnKick(), snare = MatchSongs.LinnSnare(), hat = MatchSongs.LinnHat(), open = MatchSongs.LinnOpenHat(), crash = MatchSongs.Crash(), tom = MatchSongs.Tom();
            Patch horns = Brass(0.11f, Bus.Bell), fanfare = Brass(0.24f, Bus.Lead);

            List<Part> Groove(string under, string over, string bassLine)
            {
                return new List<Part>
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { bassLine, "R.R.R.O.R.R.5.O." }, Octave = 2 },
                    new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x.....x.x......." , "x.....x.x.....x." }, Fills = new[] { "x.....x.x...x.xx" }, FillChance = 0.3f },
                    new Part { Patch = snare, Type = PartType.Drum, Variants = new[] { "....x.......x..." }, Fills = new[] { "....x.......xxxx" }, FillChance = 0.3f },
                    D(hat, "x.x.x.x.x.x.x.x."),
                    // The theme, always there, low and soft: the undertheme.
                    new Part { Patch = horns, Type = PartType.Melody, Variants = new[] { under }, Octave = -12 },
                    // On top: the same idea as a fanfare, an octave up, with the full kit behind it.
                    new Part { Patch = fanfare, Type = PartType.Melody, Variants = new[] { over }, Layer = MusicEngine.LayerGlory },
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
                };
            }

            var a = new Section
            {
                Name = "A", Bars = 8, Chords = "Dm Bb F C Dm Bb F C",
                Parts = Groove(
                    "d4/8 a4/8 bb4/12 a4/4 f4/8 c5/8 g4/12 e4/4",
                    "d5/2 d5/2 f5/4 a5/8 bb5/6 a5/2 f5/8 c5/2 c5/2 f5/4 a5/4 c6/4 g5/6 e5/2 g5/8",
                    "R..R..R.R..R..O."),
            };
            var b = new Section
            {
                Name = "B", Bars = 8, Chords = "Gm Dm Bb C Gm Dm Bb C", BrightFrom = 1f, BrightTo = 1.2f,
                Parts = Groove(
                    "g4/8 bb4/8 a4/12 f4/4 d5/8 bb4/8 c5/12 g4/4",
                    "g5/4 bb5/4 d6/8 a5/6 f5/2 d5/8 bb5/4 d6/4 f6/8 e6/6 c6/2 g5/8",
                    "R.R..R.RR.R..R.O"),
            };
            var song = new Song { Name = "TEN COUNT", Bpm = 112f, Sections = { a, b }, Plans = new[] { "A A B B", "A B A B", "A A B" } };
            song.HitChord = Brass(0.3f, Bus.Lead);
            song.HitDrums = new[] { crash, kick, tom };
            song.Passes = 99; // one song lasts the whole fight
            song.PumpDepth = 0.3f; song.PumpRelease = 0.16f;
            song.GateHold = 0.2f; song.GateLevel = 0.9f;
            song.Wobble = 0.4f; song.Hiss = 0.5f; song.Crackle = 0.3f; song.Drive = 1.5f; song.Tone = 11000f;
            song.ReverbFeedback = 0.82f; song.ReverbDamp = 0.45f; song.DelayFeedback = 0.28f;
            return song.Build();
        }
    }
}
