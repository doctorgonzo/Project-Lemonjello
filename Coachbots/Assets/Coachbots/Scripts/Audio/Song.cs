using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Scripting.LifecycleManagement;

namespace Coachbots.Audio
{
    /// <summary>What a part plays.</summary>
    public enum PartType
    {
        /// <summary>A drum grid: x hit, X accent, o ghost, . rest.</summary>
        Drum,
        /// <summary>The chord's root (or slash note): R root, r soft root, 5 fifth, O octave up, - hold, . rest.</summary>
        Bass,
        /// <summary>Chord tones by index, 0 lowest (the voicing, then an octave up): - hold, . rest.</summary>
        Arp,
        /// <summary>Holds each chord for as long as it lasts.</summary>
        Pad,
        /// <summary>Written notes: "a4/4 r/2 c5/2" (note or r, then length in 16ths).</summary>
        Melody,
        /// <summary>Now and then, a random high chord tone (Chance per eighth note).</summary>
        Bells,
    }

    /// <summary>One instrument's line in a section.</summary>
    public sealed class Part
    {
        public Patch Patch;
        public PartType Type;
        /// <summary>One is picked each time the section plays (patterns, or melodies).</summary>
        public string[] Variants = Array.Empty<string>();
        /// <summary>Drums: a fill for the section's last bar, used with FillChance.</summary>
        public string[] Fills = Array.Empty<string>();
        public float FillChance;
        /// <summary>Plays only in these bars of the section (To 0 = to the end).</summary>
        public int From, To;
        /// <summary>The chance this part plays at all on a pass through the section.</summary>
        public float Chance = 1f;
        /// <summary>Bass: the octave of the root. Arp, melody: semitones up or down.</summary>
        public int Octave;
        public float Velocity = 1f;
        /// <summary>Plays only while this layer is on (0: always). See MusicEngine.Layers.</summary>
        public int Layer;

        // Filled by Song.Build: melodies, parsed.
        internal Melody.Note[][] Lines = Array.Empty<Melody.Note[]>();
        internal int[] LineLengths = Array.Empty<int>();
    }

    /// <summary>A stretch of a song: its bars, chords and parts.</summary>
    public sealed class Section
    {
        public string Name = "";
        public int Bars = 4;
        /// <summary>Chords: "Am9 Fmaj7*2 G*0.5" (one bar each unless *bars).</summary>
        public string Chords = "";
        public List<Part> Parts = new List<Part>();
        /// <summary>The pads' and plucks' brightness (cutoff scale) at the start and end of the section.</summary>
        public float BrightFrom = 1f, BrightTo = 1f;
        /// <summary>The pump: pads, bass and arps duck on every beat.</summary>
        public bool Pump = true;

        // Filled by Song.Build.
        internal ChordAt[] Timeline = Array.Empty<ChordAt>();
        public int Steps => Bars * 16;
    }

    internal struct ChordAt
    {
        public int Step, Length;
        public Chord Chord;
    }

    /// <summary>A song: tempo, sound and how its sections are arranged.</summary>
    public sealed class Song
    {
        public string Name = "";
        public float Bpm = 85f;
        /// <summary>0 straight, ~0.12 lazy: how late the off-beat sixteenths land.</summary>
        public float Swing;
        public Section Intro;
        public List<Section> Sections = new List<Section>();
        /// <summary>Arrangements of the sections ("A A B Break"), shuffled: one is played per pass.</summary>
        public string[] Plans = Array.Empty<string>();
        /// <summary>Passes before a playlist moves on to its next song.</summary>
        public int Passes = 3;
        internal Section[][] PlanSections = Array.Empty<Section[]>();

        // The song's room.
        public float ReverbFeedback = 0.86f, ReverbDamp = 0.35f;
        /// <summary>Delay time in sixteenths (3 = dotted eighth), its feedback and level.</summary>
        public float DelaySteps = 3f, DelayFeedback = 0.38f;
        public float PumpDepth = 0.45f, PumpRelease = 0.22f;
        public float GateHold = 0.16f, GateLevel = 0.5f;
        // The tape.
        public float Wobble = 1f, Hiss = 1f, Crackle = 1f, Drive = 1.2f, Tone = 9000f;
        public float Gain = 1f;
        /// <summary>MusicEngine.Hit: the chord stab's sound and the drums that land with it (null: no hits).</summary>
        public Patch HitChord;
        public Patch[] HitDrums = Array.Empty<Patch>();
        /// <summary>Level of each bus (by Bus), 1 if not given.</summary>
        public float[] BusLevels = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };

        public Section Find(string name)
        {
            if (Intro != null && Intro.Name == name) return Intro;
            foreach (Section s in Sections) if (s.Name == name) return s;
            return null;
        }

        /// <summary>Parses chords and melodies; throws with the song's name on a mistake.</summary>
        public Song Build()
        {
            try
            {
                if (Intro != null) BuildSection(Intro);
                foreach (Section s in Sections) BuildSection(s);
                if (Plans.Length == 0) throw new FormatException("no plans");
                PlanSections = new Section[Plans.Length][];
                for (int i = 0; i < Plans.Length; i++)
                    PlanSections[i] = Plans[i].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(n => Find(n) ?? throw new FormatException($"plan names a missing section \"{n}\"")).ToArray();
            }
            catch (Exception e) { throw new FormatException($"song \"{Name}\": {e.Message}", e); }
            return this;
        }

        private static void BuildSection(Section s)
        {
            var list = new List<ChordAt>();
            int step = 0;
            foreach (string token in s.Chords.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string name = token; float bars = 1f;
                int star = token.IndexOf('*');
                if (star > 0) { name = token.Substring(0, star); bars = float.Parse(token.Substring(star + 1), System.Globalization.CultureInfo.InvariantCulture); }
                int len = Math.Max(1, (int)Math.Round(bars * 16));
                list.Add(new ChordAt { Step = step, Length = len, Chord = Chord.Parse(name) });
                step += len;
            }
            if (list.Count == 0) throw new FormatException($"section {s.Name} has no chords");
            if (step != s.Steps) throw new FormatException($"section {s.Name}: chords last {step / 16f} bars, the section {s.Bars}");
            s.Timeline = list.ToArray();
            foreach (Part p in s.Parts)
            {
                if (p.Patch == null) throw new FormatException($"section {s.Name}: a part has no patch");
                if (p.Type == PartType.Melody)
                {
                    if (p.Variants.Length == 0) throw new FormatException($"section {s.Name}: {p.Patch.Name} has no melody");
                    p.Lines = p.Variants.Select(Melody.Parse).ToArray();
                    p.LineLengths = p.Variants.Select(Melody.Length).ToArray();
                }
                else if (p.Type != PartType.Pad && p.Type != PartType.Bells)
                {
                    if (p.Variants.Length == 0) throw new FormatException($"section {s.Name}: {p.Patch.Name} has no pattern");
                    foreach (string v in p.Variants.Concat(p.Fills)) if (v.Length == 0 || (v.Length % 16 != 0 && 16 % v.Length != 0)) throw new FormatException($"section {s.Name}: {p.Patch.Name} pattern length {v.Length}");
                }
            }
        }
    }

    /// <summary>A chord: its root, its bass note and its tones (semitones above the root).</summary>
    [NoAutoStaticsCleanup]
    public sealed class Chord
    {
        public int Root, BassNote;
        public int[] Intervals = Array.Empty<int>();
        public string Name = "";

        private static readonly Dictionary<string, int[]> Qualities = new Dictionary<string, int[]>
        {
            [""] = new[] { 0, 4, 7 }, ["m"] = new[] { 0, 3, 7 }, ["5"] = new[] { 0, 7, 12 },
            ["7"] = new[] { 0, 4, 7, 10 }, ["m7"] = new[] { 0, 3, 7, 10 }, ["maj7"] = new[] { 0, 4, 7, 11 },
            ["m9"] = new[] { 0, 3, 7, 10, 14 }, ["maj9"] = new[] { 0, 4, 7, 11, 14 }, ["9"] = new[] { 0, 4, 7, 10, 14 },
            ["add9"] = new[] { 0, 4, 7, 14 }, ["madd9"] = new[] { 0, 3, 7, 14 }, ["m11"] = new[] { 0, 3, 7, 10, 14, 17 },
            ["sus2"] = new[] { 0, 2, 7 }, ["sus4"] = new[] { 0, 5, 7 }, ["7sus4"] = new[] { 0, 5, 7, 10 },
            ["6"] = new[] { 0, 4, 7, 9 }, ["m6"] = new[] { 0, 3, 7, 9 }, ["dim"] = new[] { 0, 3, 6 }, ["m7b5"] = new[] { 0, 3, 6, 10 },
            ["mmaj7"] = new[] { 0, 3, 7, 11 },
        };

        /// <summary>"Am9", "Fmaj7", "C/E", "Bbmaj7".</summary>
        public static Chord Parse(string name)
        {
            string main = name, bass = null;
            int slash = name.IndexOf('/');
            if (slash > 0) { main = name.Substring(0, slash); bass = name.Substring(slash + 1); }
            int i = 0;
            int root = Melody.PitchClass(main, ref i);
            string q = main.Substring(i);
            if (!Qualities.TryGetValue(q, out int[] iv)) throw new FormatException($"unknown chord \"{name}\"");
            int bassNote = root;
            if (bass != null) { int j = 0; bassNote = Melody.PitchClass(bass, ref j); if (j != bass.Length) throw new FormatException($"bad bass note in \"{name}\""); }
            return new Chord { Root = root, BassNote = bassNote, Intervals = iv, Name = name };
        }

        /// <summary>Stacked from a root near G3 (MIDI 49..60), lightest at five tones: the fifth goes.</summary>
        public int[] Voicing()
        {
            int r = 48 + Root;
            if (r < 49) r += 12;
            var notes = new List<int>();
            foreach (int iv in Intervals)
            {
                if (Intervals.Length >= 5 && iv == 7) continue;
                notes.Add(r + iv);
            }
            return notes.ToArray();
        }
    }

    /// <summary>A written line: (start step, MIDI note, length in steps).</summary>
    public static class Melody
    {
        public struct Note { public int Step, Pitch, Length; }

        public static int PitchClass(string s, ref int i)
        {
            if (i >= s.Length) throw new FormatException($"no note in \"{s}\"");
            int pc;
            switch (char.ToLowerInvariant(s[i]))
            {
                case 'c': pc = 0; break; case 'd': pc = 2; break; case 'e': pc = 4; break; case 'f': pc = 5; break;
                case 'g': pc = 7; break; case 'a': pc = 9; break; case 'b': pc = 11; break;
                default: throw new FormatException($"bad note \"{s}\"");
            }
            i++;
            if (i < s.Length && s[i] == '#') { pc++; i++; }
            else if (i < s.Length && s[i] == 'b') { pc--; i++; }
            return (pc + 12) % 12;
        }

        public static Note[] Parse(string line)
        {
            var notes = new List<Note>();
            int step = 0;
            foreach (string token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int slash = token.IndexOf('/');
                if (slash < 1) throw new FormatException($"melody token \"{token}\" needs /length");
                string n = token.Substring(0, slash);
                int len = int.Parse(token.Substring(slash + 1));
                if (len <= 0) throw new FormatException($"melody token \"{token}\"");
                if (n != "r")
                {
                    int i = 0;
                    int pc = PitchClass(n, ref i);
                    int octave = int.Parse(n.Substring(i));
                    notes.Add(new Note { Step = step, Pitch = 12 * (octave + 1) + pc, Length = len });
                }
                step += len;
            }
            return notes.ToArray();
        }

        public static int Length(string line)
        {
            int total = 0;
            foreach (string token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries)) total += int.Parse(token.Substring(token.IndexOf('/') + 1));
            return total;
        }
    }
}
