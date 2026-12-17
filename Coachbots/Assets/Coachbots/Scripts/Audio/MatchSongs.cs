using System.Collections.Generic;

namespace Coachbots.Audio
{
    /// <summary>
    /// The match music: driving darksynth in minor keys, punchy Linn-style drums with the big gated snare. Three songs,
    /// one per match in turn. Each carries its layers: the zone (more drums, a fast arp), the last seconds (16th hats,
    /// rolls, crashes, all brighter) and hurt (a heartbeat, the mix darkening). First drafts, for the MUSIC TEST screen.
    /// </summary>
    public static class MatchSongs
    {
        // ------------------------------------------------------------ the match kit

        public static Patch LinnKick() => new Patch { Name = "linn kick", Kind = Kind.Kick808, Bus = Bus.Drums, Level = 0.8f, Decay = 0.25f, PitchStart = 170f, PitchEnd = 52f, PitchFall = 0.018f };
        public static Patch LinnSnare() => new Patch { Name = "linn snare", Kind = Kind.Snare, Bus = Bus.Snare, Level = 0.4f, Decay = 0.2f, PitchStart = 190f, PitchFall = 0.02f, Cutoff = 3200f, Gated = true };
        public static Patch LinnHat() => new Patch { Name = "linn hat", Kind = Kind.Hat, Bus = Bus.Hats, Level = 0.1f, Decay = 0.03f, Pan = 0.25f };
        public static Patch LinnOpenHat() => new Patch { Name = "linn open hat", Kind = Kind.Hat, Bus = Bus.Hats, Level = 0.08f, Decay = 0.18f, Pan = -0.2f };
        public static Patch Crash() => new Patch { Name = "crash", Kind = Kind.Hat, Bus = Bus.Hats, Level = 0.1f, Decay = 1.4f, Pan = 0.1f };
        public static Patch Tom() => new Patch { Name = "tom", Kind = Kind.Kick808, Bus = Bus.Drums, Level = 0.45f, Decay = 0.35f, PitchStart = 260f, PitchEnd = 140f, PitchFall = 0.08f, Pan = -0.3f };
        public static Patch Heartbeat() => new Patch { Name = "heartbeat", Kind = Kind.Kick808, Bus = Bus.Drums, Level = 0.75f, Decay = 0.4f, PitchStart = 70f, PitchEnd = 40f, PitchFall = 0.05f };

        public static Patch DriveBass() => new Patch
        {
            Name = "drive bass", Kind = Kind.Bass, Bus = Bus.Bass, Level = 0.55f,
            Attack = 0.003f, Decay = 0.12f, Sustain = 0.45f, Release = 0.06f,
            Cutoff = 380f, Resonance = 1.3f, FilterEnv = 1700f, FilterDecay = 0.09f,
        };

        public static Patch DarkPad() => new Patch
        {
            Name = "dark pad", Kind = Kind.Pad, Bus = Bus.Pad, Level = 0.2f,
            Attack = 0.3f, Decay = 1f, Sustain = 0.8f, Release = 0.8f,
            Cutoff = 800f, Resonance = 1f, Detune = 14f, FilterLfo = 200f, FilterLfoRate = 0.2f,
        };

        public static Patch SawLead() => new Patch
        {
            Name = "saw lead", Kind = Kind.Pad, Bus = Bus.Lead, Level = 0.2f,
            Attack = 0.01f, Decay = 0.3f, Sustain = 0.8f, Release = 0.25f,
            Cutoff = 2400f, Resonance = 1f, Detune = 11f, FilterEnv = 1500f, FilterDecay = 0.2f,
        };

        public static Patch FastArp() => new Patch
        {
            Name = "fast arp", Kind = Kind.Pluck, Bus = Bus.Arp, Level = 0.16f,
            Attack = 0.001f, Decay = 0.14f, Sustain = 0f, Release = 0.08f,
            Cutoff = 900f, Resonance = 1.3f, FilterEnv = 3500f, FilterDecay = 0.07f, Width = 0.5f,
        };

        private static Part D(Patch p, string pattern, int layer = 0, float velocity = 1f) => new Part { Patch = p, Type = PartType.Drum, Variants = new[] { pattern }, Layer = layer, Velocity = velocity };

        private const string Crash4 = "x...............................................................";

        /// <summary>The layers every match song shares, on top of its own parts.</summary>
        private static void AddLayers(List<Part> parts, Patch hat, Patch open, Patch snare, Patch crash, Patch tom, Patch arp, string zoneArp, bool halfTime)
        {
            parts.Add(D(open, "..x...x...x...x.", MusicEngine.LayerZone));
            parts.Add(D(tom, halfTime ? "..............xx" : "............x.x.", MusicEngine.LayerZone, 0.8f));
            parts.Add(new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { zoneArp }, Octave = 24, Layer = MusicEngine.LayerZone, Velocity = 0.8f });
            parts.Add(D(hat, "xXxxxXxxxXxxxXxx", MusicEngine.LayerFinal, 1.4f));
            parts.Add(D(snare, halfTime ? "............o.xx" : "..........o.o.xx", MusicEngine.LayerFinal, 0.9f));
            parts.Add(D(crash, Crash4, MusicEngine.LayerFinal));
            parts.Add(D(Heartbeat(), "x..x............", MusicEngine.LayerHurt));
        }

        private static Song Finish(Song s)
        {
            s.Passes = 99; // one song lasts the whole match
            s.PumpDepth = 0.35f; s.PumpRelease = 0.16f;
            s.GateHold = 0.2f; s.GateLevel = 0.9f;
            s.Wobble = 0.4f; s.Hiss = 0.5f; s.Crackle = 0.3f; s.Drive = 1.5f; s.Tone = 11000f;
            s.ReverbFeedback = 0.8f; s.ReverbDamp = 0.45f; s.DelayFeedback = 0.3f;
            return s.Build();
        }

        // ------------------------------------------------------------ GREEDY_DECODE: E minor, 128

        public static Song GreedyDecode()
        {
            Patch pad = DarkPad(), bass = DriveBass(), arp = FastArp(), lead = SawLead();
            Patch kick = LinnKick(), snare = LinnSnare(), hat = LinnHat(), open = LinnOpenHat(), crash = Crash(), tom = Tom();

            List<Part> Groove(bool withArp)
            {
                var parts = new List<Part>
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "R.R.O.R.R.R.O.R.", "RRRORRROrRRORRRO" }, Octave = 2 },
                    new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x...x...x...x..." }, Fills = new[] { "x...x...x...x.xx" }, FillChance = 0.4f },
                    new Part { Patch = snare, Type = PartType.Drum, Variants = new[] { "....x.......x..." }, Fills = new[] { "....x.......xxxx" }, FillChance = 0.4f },
                    D(hat, "x.x.x.x.x.x.x.x."),
                };
                if (withArp) parts.Add(new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0.2.4.2.0.2.4.2.", "4.2.0.2.4.2.5.2." }, Octave = 12 });
                AddLayers(parts, hat, open, snare, crash, tom, arp, "0123321001233210", false);
                return parts;
            }
            var a = new Section { Name = "A", Bars = 8, Chords = "Em C D Bm Em C D Bm", Parts = Groove(true) };
            var b = new Section { Name = "B", Bars = 8, Chords = "Am Em C D Am Em C D", BrightFrom = 1f, BrightTo = 1.2f, Parts = Groove(false) };
            b.Parts.Add(new Part
            {
                Patch = lead, Type = PartType.Melody,
                Variants = new[]
                {
                    "e5/4 c5/4 a4/4 e5/4 g5/6 f#5/2 e5/8 g5/4 e5/4 c5/4 g5/4 f#5/6 e5/2 d5/8",
                    "a4/2 c5/2 e5/4 a5/8 b5/4 g5/4 e5/8 c6/4 b5/4 g5/4 e5/4 f#5/12 a5/4",
                },
            });
            var drop = new Section
            {
                Name = "Drop", Bars = 4, Chords = "Em*2 C*2", BrightFrom = 0.6f, BrightTo = 1.1f, Pump = false,
                Parts =
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    D(kick, "x.......x......."),
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0123432101234321" }, Octave = 12, Velocity = 0.8f },
                    D(Heartbeat(), "x..x............", MusicEngine.LayerHurt),
                    D(hat, "xXxxxXxxxXxxxXxx", MusicEngine.LayerFinal, 1.4f),
                },
            };
            return Finish(new Song { Name = "GREEDY_DECODE", Bpm = 128f, Sections = { a, b, drop }, Plans = new[] { "A A B B", "A B Drop B", "A A Drop B B" } });
        }

        // ------------------------------------------------------------ ZERO-SHOT / ZERO KELVIN: C minor, 136

        public static Song ZeroKelvin()
        {
            Patch pad = DarkPad(), bass = DriveBass(), arp = FastArp(), lead = SawLead();
            Patch kick = LinnKick(), snare = LinnSnare(), hat = LinnHat(), open = LinnOpenHat(), crash = Crash(), tom = Tom();
            pad.Cutoff = 700f; lead.Detune = 15f; bass.FilterEnv = 2200f;

            List<Part> Groove()
            {
                var parts = new List<Part>
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "R.RR.RR.R.RR.RO.", "RRR.RRR.RRR.RROR" }, Octave = 2 },
                    new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x...x...x...x...", "x...x...x...x.x." } },
                    new Part { Patch = snare, Type = PartType.Drum, Variants = new[] { "....x.......x..." }, Fills = new[] { "....x...x.x.xxxx" }, FillChance = 0.4f },
                    D(hat, "xoxoxoxoxoxoxoxo"),
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0.1.2.3.2.1.0.1.", "0.2.1.3.2.4.3.1." }, Octave = 12, Chance = 0.8f },
                };
                AddLayers(parts, hat, open, snare, crash, tom, arp, "0246420102464201", false);
                return parts;
            }
            var a = new Section { Name = "A", Bars = 8, Chords = "Cm Ab Bb Gm Cm Ab Bb G", Parts = Groove() };
            var b = new Section { Name = "B", Bars = 8, Chords = "Fm Cm Ab G Fm Cm Ab G", BrightFrom = 1f, BrightTo = 1.2f, Parts = Groove() };
            b.Parts.Add(new Part
            {
                Patch = lead, Type = PartType.Melody,
                Variants = new[]
                {
                    "c5/4 ab4/4 f4/4 c5/4 eb5/8 d5/4 c5/4 eb5/4 c5/4 ab4/4 eb5/4 d5/8 b4/8",
                    "f5/6 eb5/2 c5/8 g5/6 f5/2 eb5/8 ab5/4 g5/4 eb5/4 c5/4 b4/8 d5/8",
                },
            });
            var drop = new Section
            {
                Name = "Drop", Bars = 4, Chords = "Ab*2 G*2", BrightFrom = 0.5f, BrightTo = 1.1f, Pump = false,
                Parts =
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    D(kick, "x.......x.......") ,
                    new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "R-------R-------" }, Octave = 2 },
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0246420102464201" }, Octave = 12, Velocity = 0.8f },
                    D(Heartbeat(), "x..x............", MusicEngine.LayerHurt),
                    D(hat, "xXxxxXxxxXxxxXxx", MusicEngine.LayerFinal, 1.4f),
                },
            };
            return Finish(new Song { Name = "ZERO-SHOT / ZERO KELVIN", Bpm = 136f, Sections = { a, b, drop }, Plans = new[] { "A A B B", "A B Drop B", "A B A B Drop" } });
        }

        // ------------------------------------------------------------ HALTING PROBLEM: F# minor, 120, half time

        public static Song HaltingProblem()
        {
            Patch pad = DarkPad(), bass = DriveBass(), arp = FastArp(), lead = SawLead();
            Patch kick = LinnKick(), snare = LinnSnare(), hat = LinnHat(), open = LinnOpenHat(), crash = Crash(), tom = Tom();
            bass.Sustain = 0.7f; bass.Decay = 0.3f; bass.Cutoff = 300f;
            snare.Level = 0.48f; snare.Decay = 0.26f;
            kick.Decay = 0.35f;

            List<Part> Groove()
            {
                var parts = new List<Part>
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "R---..R-R---..O-", "R-R-..R-R-R-..O-" }, Octave = 2 },
                    new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x.......x.x.....", "x.....x...x....." } },
                    new Part { Patch = snare, Type = PartType.Drum, Variants = new[] { "........x......." }, Fills = new[] { "........x...x.xx" }, FillChance = 0.4f },
                    D(hat, "x.x.x.x.x.x.x.x."),
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0..1..2..3..2..1", "3..2..1..0..1..2" }, Octave = 12, Chance = 0.85f },
                };
                AddLayers(parts, hat, open, snare, crash, tom, arp, "0123012301230123", true);
                return parts;
            }
            var a = new Section { Name = "A", Bars = 8, Chords = "F#m D E C#m F#m D E C#", Parts = Groove() };
            var b = new Section { Name = "B", Bars = 8, Chords = "Bm F#m D C# Bm F#m D C#", BrightFrom = 1f, BrightTo = 1.2f, Parts = Groove() };
            b.Parts.Add(new Part
            {
                Patch = lead, Type = PartType.Melody,
                Variants = new[]
                {
                    "f#5/6 d5/2 b4/8 c#5/6 a4/2 f#4/8 a4/4 d5/4 f#5/4 a5/4 g#5/8 e#5/8",
                    "b4/4 d5/4 f#5/8 e5/4 c#5/4 a4/8 d5/6 e5/2 f#5/8 e#5/12 c#5/4",
                },
            });
            var drop = new Section
            {
                Name = "Drop", Bars = 4, Chords = "D*2 C#*2", BrightFrom = 0.5f, BrightTo = 1.1f, Pump = false,
                Parts =
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    D(snare, "........x.......", 0, 0.8f),
                    new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0123012301230123" }, Octave = 12, Velocity = 0.8f },
                    D(Heartbeat(), "x..x............", MusicEngine.LayerHurt),
                    D(hat, "xXxxxXxxxXxxxXxx", MusicEngine.LayerFinal, 1.4f),
                },
            };
            return Finish(new Song { Name = "HALTING PROBLEM [UNRESOLVED]", Bpm = 120f, Sections = { a, b, drop }, Plans = new[] { "A A B B", "A B Drop B", "A A B Drop B" } });
        }
    }
}
