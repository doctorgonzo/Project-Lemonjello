using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Coachbots.Audio;

namespace Coachbots.Dev
{
    /// <summary>The music, rendered offline: clean (no NaN, no clipping), loud enough but not too loud, every section
    /// reached, the controls doing what they say, and far faster than real time.</summary>
    public static class AudioChecks
    {
        private const int Rate = 48000;
        public static bool Probe;

        private struct Stats { public float Peak, Rms; public bool Bad; public int SilentBlocks; }

        public static void Run(Action<string, bool> check, string wavFolder)
        {
            Console.WriteLine("== The music");
            if (Probe)
            {
                int N = Rate * 10; var l = new float[256]; var r = new float[256]; var br = new float[8];
                foreach (Patch pt in new[] { MenuSongs.WarmPad(), MenuSongs.SoftBass(), MenuSongs.GlassArp(), MenuSongs.HazeLead(), MenuSongs.Clap808(), MenuSongs.Kick808() })
                {
                    for (int i = 0; i < 8; i++) br[i] = 1f;
                    var v = new Voice(); pt.Sustain = Math.Max(pt.Sustain, 0.5f); pt.Decay = 5f;
                    v.Start(pt, 60, 1, N, Rate, 1, 0, br);
                    var sw0 = Stopwatch.StartNew();
                    for (int done = 0; done < N; done += 256) { v.Render(l, r, 256); if (!v.Active) v.Start(pt, 60, 1, N, Rate, 1, 0, br); }
                    Console.WriteLine($"      {pt.Name}: {sw0.Elapsed.TotalMilliseconds * 1e6 / N:0} ns/sample");
                }
                var rv = new Reverb(Rate, 1.1f); var sw1 = Stopwatch.StartNew();
                for (int i = 0; i < N; i++) rv.Run(0.1f, 0.1f, out _, out _);
                Console.WriteLine($"      reverb: {sw1.Elapsed.TotalMilliseconds * 1e6 / N:0} ns/sample");
                var eng = new MusicEngine(Rate, 1); eng.Play(MenuSongs.WeightsRememberRain()); eng.Mutes = 0; var buf2 = new float[2048];
                for (int i = 0; i < Rate * 20 / 1024; i++) eng.Render(buf2, 2);
                var sw2 = Stopwatch.StartNew();
                for (int i = 0; i < Rate * 10 / 1024; i++) eng.Render(buf2, 2);
                Console.WriteLine($"      whole engine: {sw2.Elapsed.TotalMilliseconds * 1e6 / (Rate * 10):0} ns/sample");
            }
            Song[] songs;
            try { songs = new[] { MenuSongs.WeightsRememberRain(), MenuSongs.ContextWindow() }; check("the menu songs build (chords, melodies and plans parse)", true); }
            catch (Exception e) { check("the menu songs build: " + e.Message, false); return; }

            foreach (Song song in songs)
            {
                var engine = new MusicEngine(Rate, 7);
                engine.Volume = 1f;
                engine.Play(song);
                var sections = new HashSet<string>();
                var sw = Stopwatch.StartNew();
                float seconds = song.Passes > 0 ? 180f : 60f;
                float[] all = wavFolder != null ? new float[(int)(seconds * Rate) * 2] : null;
                Stats st = RenderFor(engine, seconds, all, sections);
                double took = sw.Elapsed.TotalSeconds;
                float rmsDb = 20f * MathF.Log10(Math.Max(1e-9f, st.Rms));
                float peakDb = 20f * MathF.Log10(Math.Max(1e-9f, st.Peak));
                Console.WriteLine($"   {song.Name}: peak {peakDb:0.0} dBFS, rms {rmsDb:0.0} dBFS, {seconds / took:0}x real time, sections {string.Join(", ", sections)}");
                check($"{song.Name}: no NaN or runaway values", !st.Bad);
                check($"{song.Name}: never clips (peak {peakDb:0.0} dBFS)", st.Peak < 0.99f);
                check($"{song.Name}: loud enough but leaves room (rms {rmsDb:0.0} dBFS, wanted -24..-12)", rmsDb > -24f && rmsDb < -12f);
                check($"{song.Name}: no dropouts after the intro ({st.SilentBlocks} silent half-seconds)", st.SilentBlocks == 0);
                check($"{song.Name}: three minutes reach every section", sections.Count == song.Sections.Count + (song.Intro != null ? 1 : 0));
                check($"{song.Name}: synthesizes at least 4x faster than real time, about a quarter of one core at most ({seconds / took:0}x)", seconds / took >= 4.0);
                if (all != null) WriteWav(Path.Combine(wavFolder, song.Name.Replace(' ', '-').ToLowerInvariant() + ".wav"), all);
            }

            // The voice: every line's phonemes are known, renders cleanly and briefly, and the music says something every couple of minutes.
            {
                bool ok = true; float longest = 0f; string bad = "";
                foreach ((string text, string phonemes) in VoiceLines.All)
                    foreach (bool whisper in new[] { false, true })
                    {
                        try
                        {
                            Speech.Check(phonemes);
                            float[] a = Speech.Say(phonemes, whisper, 1);
                            float peak = 0f; bool nan = false;
                            foreach (float x in a) { if (float.IsNaN(x) || float.IsInfinity(x)) nan = true; peak = Math.Max(peak, Math.Abs(x)); }
                            longest = Math.Max(longest, a.Length / (float)Speech.Rate);
                            if (nan || peak < 0.3f || peak > 1f) { ok = false; bad = text; }
                        }
                        catch (Exception e) { ok = false; bad = text + ": " + e.Message; }
                    }
                check($"all {VoiceLines.All.Length} voice lines render spoken and whispered, clean and level (longest {longest:0.0} s){(bad.Length > 0 ? " - " + bad : "")}", ok && longest < 6f);
                var e2 = new MusicEngine(Rate, 13); e2.Volume = 1f; e2.Prepare(5); e2.Play(songs[0]);
                var said = new HashSet<string>();
                for (int i = 0; i < 300; i++) { RenderFor(e2, 1f, null, null); if (e2.NowSpeech.Length > 0) said.Add(e2.NowSpeech); }
                check($"the voice speaks within five minutes, more than once ({said.Count}: {string.Join(" / ", said)})", said.Count >= 2);
            }
            // The match music: three songs, clean under every layer; the layers do what they say; the riser and stings hand over.
            Song[] matchSongs;
            try { matchSongs = new[] { MatchSongs.GreedyDecode(), MatchSongs.ZeroKelvin(), MatchSongs.HaltingProblem(), SalvoSongs.NoOpinion() }; check("the match songs and SALVO's build", true); }
            catch (Exception ex) { check("the match songs build: " + ex.Message, false); return; }
            foreach (Song song in matchSongs)
            {
                bool clean = true; float worstPeak = 0f, worstRms = 1f, bestRms = 0f;
                float baseRms = 0f, finalRms = 0f, baseEdge = 0f, hurtEdge = 0f, finalEdge = 0f;
                for (int layers = 0; layers < 16; layers += 2)
                {
                    var e = new MusicEngine(Rate, 21); e.Volume = 1f; e.Layers = layers; e.Play(song);
                    RenderFor(e, 4f, null, null);
                    Stats st = RenderFor(e, 30f, null, null, out float edge);
                    clean &= !st.Bad && st.Peak < 0.99f && st.SilentBlocks == 0;
                    worstPeak = Math.Max(worstPeak, st.Peak); worstRms = Math.Min(worstRms, st.Rms); bestRms = Math.Max(bestRms, st.Rms);
                    if (layers == 0) { baseRms = st.Rms; baseEdge = edge; }
                    if (layers == 1 << MusicEngine.LayerFinal) { finalRms = st.Rms; finalEdge = edge; }
                    if (layers == 1 << MusicEngine.LayerHurt) hurtEdge = edge;
                }
                float Db(float x) => 20f * MathF.Log10(Math.Max(1e-9f, x));
                Console.WriteLine($"   {song.Name}: peak {Db(worstPeak):0.0} dBFS, rms {Db(worstRms):0.0}..{Db(bestRms):0.0} dBFS across the layers");
                check($"{song.Name}: clean under every mix of layers (peak {Db(worstPeak):0.0} dBFS)", clean);
                check($"{song.Name}: loud enough but leaves room (rms {Db(worstRms):0.0}..{Db(bestRms):0.0}, wanted -22..-10)", Db(worstRms) > -22f && Db(bestRms) < -10f);
                check($"{song.Name}: the last seconds are clearly busier and brighter (top end {Db(finalEdge) - Db(baseEdge):+0.0;-0.0} dB, level {Db(finalRms) - Db(baseRms):+0.0;-0.0} dB)", finalEdge > baseEdge * 1.4f && finalRms >= baseRms);
                check($"{song.Name}: hurt is clearly darker (top end {Db(hurtEdge) - Db(baseEdge):+0.0;-0.0} dB)", hurtEdge < baseEdge * 0.6f);
            }
            {
                var e = new MusicEngine(Rate, 23); e.Volume = 1f; e.Prepare(1); e.Play(songs[0]);
                RenderFor(e, 10f, null, null);
                e.StartMatch(matchSongs[0]);
                RenderFor(e, 1f, null, null);
                string during = e.NowSong;
                RenderFor(e, OneShots.RiserSeconds, null, null);
                check($"the riser drops the menu music and lands the match song as it ends ({(during == "" ? "quiet" : during)} -> {e.NowSong})", during == "" && e.NowSong == matchSongs[0].Name);
                foreach (OneShots.Sting kind in new[] { OneShots.Sting.Win, OneShots.Sting.Lose, OneShots.Sting.Neutral })
                {
                    e.Sting(kind, songs[1]);
                    Stats st = RenderFor(e, 1.5f, null, null);
                    string mid = e.NowSong;
                    RenderFor(e, 3f, null, null);
                    string after = e.NowSong;
                    check($"the {kind.ToString().ToLowerInvariant()} sting plays (peak {20f * MathF.Log10(Math.Max(1e-9f, st.Peak)):0.0} dBFS), then the menu music comes back ({after})", st.Peak > 0.05f && st.Peak < 0.99f && mid == "" && after == songs[1].Name);
                    e.StartMatch(matchSongs[1]);
                    RenderFor(e, OneShots.RiserSeconds + 2f, null, null);
                }
            }
            // Sound effects: every one renders clean and short; they follow SOUND, not MUSIC; a burst stays clean.
            {
                float[][] bank = SfxBank.RenderAll(Rate);
                bool ok = true; float longest = 0f;
                for (int i = 0; i < bank.Length; i++)
                {
                    float peak = 0f; bool bad = false;
                    foreach (float x in bank[i]) { if (float.IsNaN(x) || float.IsInfinity(x)) bad = true; peak = Math.Max(peak, Math.Abs(x)); }
                    longest = Math.Max(longest, bank[i].Length / (float)Rate);
                    if (bad || peak < 0.3f || peak > 1f) { ok = false; Console.WriteLine($"   bad sound: {(SfxId)i} peak {peak:0.00}"); }
                }
                check($"all {bank.Length} sound effects render clean, none longer than a second (longest {longest:0.00} s)", ok && longest <= 1f);

                var e = new MusicEngine(Rate, 31); e.Prepare(1); e.Volume = 0f; e.SoundVolume = 1f;
                RenderFor(e, 0.2f, null, null);
                e.PlaySfx(SfxId.Confirm);
                Stats one = RenderFor(e, 0.3f, null, null);
                e.SoundVolume = 0f; RenderFor(e, 0.3f, null, null); e.PlaySfx(SfxId.Confirm);
                Stats muted = RenderFor(e, 0.3f, null, null);
                check($"a blip plays with the music at zero (peak {one.Peak:0.000}), and SOUND at zero silences it ({muted.Peak:0.0000})", one.Peak > 0.02f && muted.Peak < 0.001f);

                e.SoundVolume = 1f; float worst = 0f;
                for (int burst = 0; burst < 40; burst++)
                {
                    foreach (SfxId id in new[] { SfxId.MainGun, SfxId.RobotOut, SfxId.MineBlast, SfxId.PartBroken, SfxId.Hit, SfxId.MachineGun })
                        for (int r = 0; r < 5; r++) e.PlaySfx(id, 2f);
                    Stats st = RenderFor(e, 0.05f, null, null);
                    worst = Math.Max(worst, st.Peak);
                    if (st.Bad) worst = 99f;
                }
                check($"a pile-up of explosions and gunfire stays clean (peak {20f * MathF.Log10(worst):0.0} dBFS)", worst < 0.99f);
            }
            // Same seed, same music; calm is quieter; a mute silences its bus; skip moves on; stop goes quiet.
            {
                var a = new MusicEngine(Rate, 3); a.Play(songs[0]);
                var b = new MusicEngine(Rate, 3); b.Play(songs[0]);
                float[] ba = new float[Rate * 2 * 20], bb = new float[ba.Length];
                a.Render(ba, 2); b.Render(bb, 2);
                bool same = true;
                for (int i = 0; i < ba.Length; i++) if (ba[i] != bb[i]) { same = false; break; }
                check("the same seed plays the same music", same);
            }
            {
                float Level(float calm, int mutes, int skipSection)
                {
                    var e = new MusicEngine(Rate, 5); e.Volume = 1f; e.Calm = calm; e.Mutes = mutes; e.Play(songs[0]);
                    RenderFor(e, 15f, null, null); // past the intro
                    return RenderFor(e, 20f, null, null).Rms;
                }
                float plain = Level(0f, 0, 0), calmed = Level(1f, 0, 0);
                check($"calm (coaching) is clearly softer ({20f * MathF.Log10(calmed / plain):0.0} dB)", calmed < plain * 0.7f);
                float allMuted = Level(0f, (1 << MusicEngine.Buses) - 1 | MusicEngine.HissBit, 0);
                check($"muting every layer leaves near silence ({20f * MathF.Log10(Math.Max(1e-9f, allMuted)):0} dBFS)", allMuted < 0.002f);
            }
            {
                var e = new MusicEngine(Rate, 9); e.Play(songs[0]);
                RenderFor(e, 1f, null, null);
                string first = e.NowSection;
                e.SkipSection();
                RenderFor(e, 4f, null, null);
                check($"skip moves to the next section at the bar line ({first} -> {e.NowSection})", first != e.NowSection);
                e.Stop();
                RenderFor(e, 4f, null, null);
                Stats after = RenderFor(e, 1f, null, null);
                check("stop fades to silence", after.Peak < 0.0005f && !e.Playing);
            }
            {
                // A playlist moves on after its passes.
                var e = new MusicEngine(Rate, 11); e.Volume = 1f;
                Song quick = MenuSongs.WeightsRememberRain(); quick.Passes = 1;
                e.Play(quick, songs[1]);
                var seen = new HashSet<string>();
                for (int i = 0; i < 400 && seen.Count < 2; i++) { RenderFor(e, 1f, null, null); if (e.NowSong != "") seen.Add(e.NowSong); }
                check($"a playlist moves on to its next song ({string.Join(" -> ", seen)})", seen.Count == 2);
            }
        }

        /// <summary>Renders one phoneme line, spoken and whispered, dry and with the music's hall, to WAV files.</summary>
        public static void SayToWav(string phonemes, string folder, string name)
        {
            Speech.Check(phonemes);
            foreach (bool whisper in new[] { false, true })
            {
                float[] dry = Speech.Say(phonemes, whisper, 1);
                int pad = Speech.Rate * 2;
                var st = new float[(dry.Length + pad) * 2];
                var hall = new Reverb(Speech.Rate, 1.1f);
                for (int i = 0; i < dry.Length + pad; i++)
                {
                    float x = i < dry.Length ? dry[i] * 0.27f : 0f; // 55% softer than the first draft
                    hall.Run(x, x, out float hl, out float hr);
                    st[2 * i] = Math.Clamp(x + hl * 0.9f, -1f, 1f); st[2 * i + 1] = Math.Clamp(x + hr * 0.9f, -1f, 1f);
                }
                WriteWav(Path.Combine(folder, name + (whisper ? "-whispered" : "-spoken") + ".wav"), st, Speech.Rate);
            }
        }

        private static Stats RenderFor(MusicEngine e, float seconds, float[] keep, HashSet<string> sections) => RenderFor(e, seconds, keep, sections, out _);

        /// <summary>Also measures the top end: the RMS of the sample-to-sample change, which a darker mix has less of.</summary>
        private static Stats RenderFor(MusicEngine e, float seconds, float[] keep, HashSet<string> sections, out float edge)
        {
            double edgeSum = 0; float lastL = 0f;
            var st = new Stats();
            int frames = (int)(seconds * Rate);
            var buf = new float[1024 * 2];
            double sum = 0; long count = 0;
            int done = 0, half = Rate / 2, inHalf = 0; float halfPeak = 0f;
            while (done < frames)
            {
                int n = Math.Min(1024, frames - done);
                if (n * 2 != buf.Length) buf = new float[n * 2];
                e.Render(buf, 2);
                for (int i = 0; i < buf.Length; i++)
                {
                    float x = buf[i];
                    if (float.IsNaN(x) || float.IsInfinity(x) || Math.Abs(x) > 1.5f) st.Bad = true;
                    float a = Math.Abs(x);
                    if (a > st.Peak) st.Peak = a;
                    if (a > halfPeak) halfPeak = a;
                    sum += x * x; count++;
                    if ((i & 1) == 0) { float d = x - lastL; edgeSum += d * d; lastL = x; }
                    if (keep != null && done * 2 + i < keep.Length) keep[done * 2 + i] = x;
                }
                inHalf += n;
                if (inHalf >= half)
                {
                    // After the first 12 s (the intro swells up), a near-silent half second is a dropout.
                    if (done > Rate * 12 && halfPeak < 0.003f && e.Playing) st.SilentBlocks++;
                    inHalf = 0; halfPeak = 0f;
                }
                sections?.Add(e.NowSection);
                if (Probe && done % (Rate * 10) < 1024) Console.WriteLine($"      t={done / Rate}s " + string.Join(" ", ((Kind[])Enum.GetValues(typeof(Kind))).Select(k => k + "=" + e.ActiveVoices(k))));
                done += n;
            }
            st.Rms = (float)Math.Sqrt(sum / Math.Max(1, count));
            edge = (float)Math.Sqrt(edgeSum / Math.Max(1, count / 2));
            sections?.Remove("");
            return st;
        }

        private static void WriteWav(string path, float[] stereo, int rate = Rate)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
            int bytes = stereo.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            w.Write(System.Text.Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes);
            foreach (float x in stereo) w.Write((short)Math.Clamp((int)(x * 32767f), -32768, 32767));
            }
        }
    }
}
