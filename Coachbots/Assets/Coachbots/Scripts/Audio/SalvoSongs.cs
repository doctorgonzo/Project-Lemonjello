using System.Collections.Generic;

namespace Coachbots.Audio
{
    /// <summary>
    /// SALVO's music: a tense, ticking groove in G minor, built from the match kit. A pulsing pedal bass, a clock-like
    /// hat and rim pattern, the Phrygian lean of Ab against G, and the harmonic-minor D that never quite resolves.
    /// Its layers: shells in the air (toms, a fast arp), the shot clock's last seconds (16ths, rolls, crashes, brighter)
    /// and your cannon badly hurt (a heartbeat, the mix darkening). First draft, for the MUSIC TEST screen.
    /// </summary>
    public static class SalvoSongs
    {
        private static Part D(Patch p, string pattern, int layer = 0, float velocity = 1f) => new Part { Patch = p, Type = PartType.Drum, Variants = new[] { pattern }, Layer = layer, Velocity = velocity };

        // ------------------------------------------------------------ GRAVITY HAS NO OPINION: G minor, 104

        public static Song NoOpinion()
        {
            Patch pad = MatchSongs.DarkPad(), bass = MatchSongs.DriveBass(), arp = MatchSongs.FastArp(), lead = MatchSongs.SawLead();
            Patch kick = MatchSongs.LinnKick(), snare = MatchSongs.LinnSnare(), hat = MatchSongs.LinnHat(), open = MatchSongs.LinnOpenHat();
            Patch crash = MatchSongs.Crash(), tom = MatchSongs.Tom(), heart = MatchSongs.Heartbeat();
            // A dry, clicky rim: the clock.
            var rim = new Patch { Name = "rim", Kind = Kind.Hat, Bus = Bus.Hats, Level = 0.09f, Decay = 0.012f, Pan = -0.35f };
            pad.Cutoff = 600f; pad.Level = 0.18f; pad.FilterLfoRate = 0.12f;
            bass.Cutoff = 300f; bass.FilterEnv = 1200f; bass.Decay = 0.08f; bass.Sustain = 0.3f;
            lead.Cutoff = 1800f; lead.Level = 0.17f;

            void Layers(List<Part> parts)
            {
                parts.Add(D(tom, "..........x...x.", MusicEngine.LayerZone, 0.8f));
                parts.Add(D(open, "......x.......x.", MusicEngine.LayerZone));
                parts.Add(new Part { Patch = arp, Type = PartType.Arp, Variants = new[] { "0213021302130213" }, Octave = 24, Layer = MusicEngine.LayerZone, Velocity = 0.75f });
                parts.Add(D(hat, "xXxxxXxxxXxxxXxx", MusicEngine.LayerFinal, 1.4f));
                parts.Add(D(snare, "............o.xx", MusicEngine.LayerFinal, 0.9f));
                parts.Add(D(crash, "x...............................................................", MusicEngine.LayerFinal));
                parts.Add(D(heart, "x..x............", MusicEngine.LayerHurt));
            }

            List<Part> Groove(bool full)
            {
                var parts = new List<Part>
                {
                    new Part { Patch = pad, Type = PartType.Pad },
                    // The pedal: G under everything, ticking 16ths with the octave jumping in.
                    new Part { Patch = bass, Type = PartType.Bass, Variants = new[] { "RrrrRrrrRrrOrRrr", "RrrrRrrrRrOrRrrO" }, Octave = 2 },
                    D(rim, "x...x...x...x..."),
                    D(hat, "..x...x...x...x.", 0, 0.8f),
                };
                if (full)
                {
                    parts.Add(new Part { Patch = kick, Type = PartType.Drum, Variants = new[] { "x.....x...x.....", "x.....x.x.x....." } });
                    parts.Add(new Part { Patch = snare, Type = PartType.Drum, Variants = new[] { "........x......." }, Fills = new[] { "........x.....xx" }, FillChance = 0.35f });
                }
                else parts.Add(D(kick, "x...............", 0, 0.8f));
                Layers(parts);
                return parts;
            }

            var intro = new Section { Name = "Wait", Bars = 4, Chords = "Gm Ab Gm D", BrightFrom = 0.5f, BrightTo = 0.8f, Pump = false, Parts = Groove(false) };
            var a = new Section { Name = "A", Bars = 8, Chords = "Gm Ab Gm D Gm Ab Eb D", Parts = Groove(true) };
            var b = new Section { Name = "B", Bars = 8, Chords = "Cm Gm Ab D Cm Gm Ab D", BrightFrom = 0.9f, BrightTo = 1.2f, Parts = Groove(true) };
            b.Parts.Add(new Part
            {
                Patch = lead, Type = PartType.Melody,
                Variants = new[]
                {
                    "g4/8 ab4/4 g4/4 d5/12 r/4 eb5/4 d5/4 c5/4 bb4/4 a4/8 f#4/8",
                    "c5/6 bb4/2 g4/8 d5/8 r/8 eb5/6 d5/2 c5/4 ab4/4 f#4/16",
                },
            });
            return new Song
            {
                Name = "45° · GRAVITY HAS NO OPINION", Bpm = 104f, Swing = 0.04f,
                Sections = { intro, a, b }, Plans = new[] { "Wait A A B B", "A B A B", "Wait A B B A" },
                Passes = 99,
                PumpDepth = 0.3f, PumpRelease = 0.18f, GateHold = 0.18f, GateLevel = 0.85f,
                Wobble = 0.45f, Hiss = 0.55f, Crackle = 0.35f, Drive = 1.45f, Tone = 10000f,
                ReverbFeedback = 0.82f, ReverbDamp = 0.5f, DelayFeedback = 0.35f,
            }.Build();
        }
    }
}
