using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Scripting.LifecycleManagement;

namespace Coachbots.Audio
{
    /// <summary>
    /// Plays songs live: sequences their sections (shuffled passes, picked variants, fills), synthesizes every note,
    /// and runs the mix through the delay, the hall, the gated reverb, the pump and the tape. Render runs on the audio
    /// thread; everything else is meant for the main thread, which only sets requests the audio thread picks up.
    /// Nothing is allocated while rendering.
    /// </summary>
    [NoAutoStaticsCleanup]
    public sealed class MusicEngine
    {
        public const int Buses = 8;
        /// <summary>Mute bit for the tape hiss and crackle (the buses use bits 0..7, by Bus).</summary>
        public const int HissBit = 1 << 8;
        /// <summary>Mute bit for the voice.</summary>
        public const int VoiceBit = 1 << 9;
        /// <summary>The match layers (Part.Layer, and bits of Layers): the zone is up, the last seconds, your robot is badly hurt.</summary>
        public const int LayerZone = 1, LayerFinal = 2, LayerHurt = 3;
        /// <summary>Punch!: your fighter is on top (the brass theme comes forward).</summary>
        public const int LayerGlory = 4;
        private const int Block = 256;
        private const int VoiceCount = 64;

        /// <summary>How much of each bus is left while coaching (calm), by Bus.</summary>
        private static readonly float[] CalmKeep = { 1f, 0.45f, 0.4f, 0f, 1f, 0f, 0f, 0.2f };
        /// <summary>How much each bus ducks under the pump, by Bus.</summary>
        private static readonly float[] PumpAmount = { 1f, 0.8f, 0.7f, 0.35f, 0.3f, 0f, 0f, 0.3f };
        /// <summary>Each bus's send to the hall and to the delay, by Bus.</summary>
        private static readonly float[] HallSend = { 0.55f, 0.05f, 0.3f, 0.45f, 0.7f, 0.04f, 0.15f, 0.08f };
        private static readonly float[] DelaySend = { 0f, 0f, 0.4f, 0.32f, 0.35f, 0f, 0f, 0f };

        private readonly int _rate;
        private Rng _rng;
        private readonly Voice[] _voices = new Voice[VoiceCount];
        private readonly float[][] _busL = new float[Buses][], _busR = new float[Buses][];
        private readonly float[] _bright = new float[Buses];
        private long _clock;
        private int _seedCounter;

        // Effects.
        private readonly DelayLine _dl, _dr, _wl, _wr;
        private OnePole _delayToneL, _delayToneR, _toneL, _toneR, _hissHp;
        private Svf _hissBand;
        private readonly Reverb _hall, _gateVerb;
        private float _pump = 1f, _pumpCoef, _gate, _gateTimer, _crackle;
        private float _wowPhase, _flutterPhase, _drift, _driftTarget;
        private int _driftCounter;

        // Smoothed controls.
        private float _volume = 0.7f, _calm, _fade, _fadeTarget;
        private readonly float[] _muteGain = new float[Buses + 2];

        // Requests from the main thread.
        private volatile float _volumeTarget = 0.7f, _calmTarget;
        private volatile int _mutes;
        private volatile bool _skipRequested;
        private Song[] _pendingPlaylist;
        private volatile bool _stopRequested;

        // What's playing.
        private Song[] _playlist;
        private int _songIndex;
        private Song _song;
        private Section _sec;
        private readonly List<Section> _queue = new List<Section>();
        private int _queuePos, _passes, _lastPlan = -1;
        private int _step;
        private double _toStep;
        private bool _switching;
        private enum After { Idle, StartFirst, Next }
        private After _after;
        private readonly int[] _variant = new int[16];
        private readonly bool[] _plays = new bool[16];
        private readonly Voice[][] _held = new Voice[16][];
        private readonly Voice[] _mono = new Voice[16];
        private int _chordIndex = -1;
        private int[] _voicing = Array.Empty<int>();
        private readonly int[] _tones = new int[16];
        private int _toneCount;
        private float _brightFrom = 1f, _brightTo = 1f;

        // The voice: every line rendered spoken and whispered (index 2 * line + whispered).
        private float[][] _speechLines = Array.Empty<float[]>();
        private float[] _speech;
        private double _speechPos;
        private float _speechPan;
        private long _speechWait;
        private int _lastLine = -1;
        private volatile bool _sayRequested;

        // Match layers, and the cues around a match (a riser in, a sting out).
        private volatile int _layers;
        private float _dark, _lift;
        private float[] _riser;
        private readonly float[][] _stings = new float[3][];
        private float[] _shot;
        private int _shotPos;
        private sealed class Cue { public float[] Shot; public Song Song; public Song[] Then; }
        private Cue _pendingCue, _afterShot;
        private float _fadeOutTime = 0.6f;

        // Sound effects: their own volume, a queue from the main thread, a few at once.
        private struct SfxReq { public int Id; public float Gain, Pan; }
        private struct SfxPlay { public float[] Buf; public int Pos; public float L, R; }
        private float[][] _sfx = Array.Empty<float[]>();
        private readonly SfxReq[] _sfxQueue = new SfxReq[128];
        private volatile int _sfxWrite;
        private int _sfxRead;
        private readonly SfxPlay[] _sfxPlays = new SfxPlay[24];
        private readonly long[] _sfxLast = NeverPlayed();
        private static long[] NeverPlayed() { var a = new long[SfxBank.Count]; Array.Fill(a, long.MinValue / 2); return a; }
        private volatile float _soundTarget = 0.8f;
        private float _sound = 0.8f;
        /// <summary>The line being said now, or the last one (for the music test).</summary>
        public volatile string NowSpeech = "";

        /// <summary>For the music test: what's playing now (written by the audio thread; read loosely).</summary>
        public volatile string NowSong = "", NowSection = "";
        public volatile int NowBar, NowBars, NowPass;
        public volatile string NowChord = "";

        public MusicEngine(int sampleRate, int seed)
        {
            _rate = sampleRate;
            _rng = new Rng(seed);
            for (int i = 0; i < VoiceCount; i++) _voices[i] = new Voice();
            for (int b = 0; b < Buses; b++) { _busL[b] = new float[Block]; _busR[b] = new float[Block]; _bright[b] = 1f; }
            for (int i = 0; i < _held.Length; i++) _held[i] = new Voice[8];
            for (int i = 0; i < _muteGain.Length; i++) _muteGain[i] = 1f;
            _dl = new DelayLine(sampleRate * 2); _dr = new DelayLine(sampleRate * 2);
            _wl = new DelayLine(sampleRate / 20); _wr = new DelayLine(sampleRate / 20);
            _hall = new Reverb(sampleRate, 1.1f);
            _gateVerb = new Reverb(sampleRate, 0.55f, 6) { Feedback = 0.9f, Damp = 0.15f };
            _delayToneL.Set(2800f, sampleRate); _delayToneR.Set(2800f, sampleRate);
            _hissHp.Set(2500f, sampleRate);
            _hissBand.Set(6000f, 0.5f, sampleRate);
        }

        public int SampleRate => _rate;

        // ============================================================ main thread

        /// <summary>Plays these songs in turn, each for its passes (fading out whatever was playing).</summary>
        public void Play(params Song[] playlist)
        {
            if (playlist == null || playlist.Length == 0) { Stop(); return; }
            Interlocked.Exchange(ref _pendingPlaylist, (Song[])playlist.Clone());
            _stopRequested = false;
        }

        /// <summary>Fades out and goes quiet.</summary>
        public void Stop() { Interlocked.Exchange(ref _pendingPlaylist, null); _stopRequested = true; }

        /// <summary>0..1.</summary>
        public float Volume { get => _volumeTarget; set => _volumeTarget = Math.Clamp(value, 0f, 1f); }

        /// <summary>1 while coaching: drums and leads fade away, the rest goes softer and darker.</summary>
        public float Calm { get => _calmTarget; set => _calmTarget = Math.Clamp(value, 0f, 1f); }

        /// <summary>Muted layers: bit (int)Bus, and HissBit.</summary>
        public int Mutes { get => _mutes; set => _mutes = value; }

        /// <summary>How fast the song plays against its written tempo (0.6 to 1.5; 1 as written). It eases there over a few beats.</summary>
        public float Tempo { get => _tempoTarget; set => _tempoTarget = Math.Clamp(value, 0.6f, 1.5f); }
        private volatile float _tempoTarget = 1f;
        private float _tempo = 1f;

        /// <summary>A big hit (the song's HitChord on the chord, and its HitDrums) on the next sixteenth, so it lands in time.</summary>
        public void Hit() => _hitRequested = true;
        private volatile bool _hitRequested;

        /// <summary>0 to 1: drunk and underwater. The top goes, and the pitch sways like a warped record.</summary>
        public float Daze { get => _dazeTarget; set => _dazeTarget = Math.Clamp(value, 0f, 1f); }
        private volatile float _dazeTarget;
        private float _daze;

        /// <summary>Jumps to the next section at the next bar line.</summary>
        public void SkipSection() => _skipRequested = true;

        public bool Playing => _song != null;

        /// <summary>Renders the voice's lines and the match cues (off the main thread, once; a second or so). Until then they stay quiet.</summary>
        public void Prepare(int seed)
        {
            float[][] sfx = SfxBank.RenderAll(_rate);
            Volatile.Write(ref _sfx, sfx);
            float[] riser = OneShots.Riser(_rate);
            float[] win = OneShots.Make(OneShots.Sting.Win, _rate), lose = OneShots.Make(OneShots.Sting.Lose, _rate), neutral = OneShots.Make(OneShots.Sting.Neutral, _rate);
            Volatile.Write(ref _stings[0], win); Volatile.Write(ref _stings[1], lose); Volatile.Write(ref _stings[2], neutral);
            Volatile.Write(ref _riser, riser);
            var lines = new float[VoiceLines.All.Length * 2][];
            for (int i = 0; i < VoiceLines.All.Length; i++)
            {
                lines[2 * i] = Speech.Say(VoiceLines.All[i].phonemes, false, seed + i, 100f + 12f * (i % 3));
                lines[2 * i + 1] = Speech.Say(VoiceLines.All[i].phonemes, true, seed + 100 + i);
            }
            _speechWait = (long)(_rate * (45 + new Rng(seed).Range(30)));
            Volatile.Write(ref _speechLines, lines);
        }

        /// <summary>The voice says something at the next bar line.</summary>
        public void SayNow() => _sayRequested = true;

        /// <summary>The sound effects' volume, 0..1 (apart from the music's).</summary>
        public float SoundVolume { get => _soundTarget; set => _soundTarget = Math.Clamp(value, 0f, 1f); }

        /// <summary>Plays a sound effect (main thread only). Gain scales its usual level; pan is -1 left .. 1 right.</summary>
        public void PlaySfx(SfxId id, float gain = 1f, float pan = 0f)
        {
            int w = _sfxWrite;
            _sfxQueue[w & (_sfxQueue.Length - 1)] = new SfxReq { Id = (int)id, Gain = gain, Pan = pan };
            _sfxWrite = w + 1;
        }

        private bool SfxBusy()
        {
            if (_sfxRead != _sfxWrite) return true;
            for (int i = 0; i < _sfxPlays.Length; i++) if (_sfxPlays[i].Buf != null) return true;
            return false;
        }

        private void TakeSfx()
        {
            float[][] bank = _sfx;
            int w = _sfxWrite, started = 0;
            if (w - _sfxRead > _sfxQueue.Length) _sfxRead = w - _sfxQueue.Length;
            for (; _sfxRead != w; _sfxRead++)
            {
                SfxReq q = _sfxQueue[_sfxRead & (_sfxQueue.Length - 1)];
                if (bank.Length == 0 || q.Id < 0 || q.Id >= bank.Length) continue;
                // No sound faster than ~30 a second, and a handful new per chunk: bursts and catch-ups stay sane.
                if (_clock - _sfxLast[q.Id] < _rate / 30 || started >= 6) continue;
                _sfxLast[q.Id] = _clock;
                int slot = -1, oldest = 0;
                for (int i = 0; i < _sfxPlays.Length; i++)
                {
                    if (_sfxPlays[i].Buf == null) { slot = i; break; }
                    if (_sfxPlays[i].Pos > _sfxPlays[oldest].Pos) oldest = i;
                }
                if (slot < 0) slot = oldest;
                float level = SfxBank.Level((SfxId)q.Id) * Math.Clamp(q.Gain, 0f, 2f);
                float pan = Math.Clamp(q.Pan, -1f, 1f);
                _sfxPlays[slot] = new SfxPlay { Buf = bank[q.Id], Pos = 0, L = level * MathF.Sqrt(0.5f * (1f - pan)), R = level * MathF.Sqrt(0.5f * (1f + pan)) };
                started++;
            }
        }

        /// <summary>The match layers that are on: bit LayerZone, LayerFinal, LayerHurt.</summary>
        public int Layers { get => _layers; set => _layers = value; }

        /// <summary>Into a match: what's playing drops away under the riser, and the song lands on the beat as it ends.</summary>
        public void StartMatch(Song song) => Interlocked.Exchange(ref _pendingCue, new Cue { Shot = Volatile.Read(ref _riser), Song = song });

        /// <summary>Out of a match: the song stops, the sting plays, then these songs come back in.</summary>
        public void Sting(OneShots.Sting kind, params Song[] then) => Interlocked.Exchange(ref _pendingCue, new Cue { Shot = Volatile.Read(ref _stings[(int)kind]), Then = then });

        /// <summary>Voices sounding now, by kind (for the checks).</summary>
        public int ActiveVoices(Kind kind) { int n = 0; foreach (Voice v in _voices) if (v.Active && v.Patch.Kind == kind) n++; return n; }

        // ============================================================ audio thread

        /// <summary>Fills an interleaved buffer (1 or 2 channels; more get the left and right in the first two).</summary>
        public void Render(float[] data, int channels)
        {
            int frames = data.Length / channels;
            int done = 0;
            while (done < frames)
            {
                TakeRequests();
                if (_song == null && _fade <= 0.0001f && _shot == null && !SfxBusy())
                {
                    for (int i = done * channels; i < data.Length; i++) data[i] = 0f;
                    _sound = _soundTarget; // nothing is sounding, so the next effect starts at the new volume
                    return;
                }
                int n = Math.Min(Block, frames - done);
                if (_song != null)
                {
                    if (_toStep <= 0.0) { Tick(); continue; }
                    n = Math.Min(n, Math.Max(1, (int)Math.Ceiling(_toStep)));
                }
                RenderChunk(data, done, n, channels);
                if (_song != null) _toStep -= n;
                done += n;
            }
        }

        private void TakeRequests()
        {
            Song[] pending = Interlocked.Exchange(ref _pendingPlaylist, null);
            if (pending != null)
            {
                _playlist = pending;
                _songIndex = 0;
                if (_song == null) StartSong(_playlist[0]);
                else { _switching = true; _after = After.StartFirst; _fadeTarget = 0f; }
            }
            Cue cue = Interlocked.Exchange(ref _pendingCue, null);
            if (cue != null)
            {
                // Whatever plays goes quickly; the cue plays on its own; what follows starts when it ends.
                _pendingPlaylist = null;
                if (_song != null) { _switching = true; _after = After.Idle; _fadeTarget = 0f; _fadeOutTime = 0.12f; }
                _playlist = null;
                _shot = cue.Shot; _shotPos = 0;
                _afterShot = cue;
                if (_shot == null) FinishCue();
            }
            if (_stopRequested) { _stopRequested = false; _playlist = null; if (_song != null) { _switching = true; _after = After.Idle; _fadeTarget = 0f; } }
        }

        private void FinishCue()
        {
            Cue c = _afterShot;
            _afterShot = null;
            _shot = null;
            if (c == null) return;
            _fadeOutTime = 0.6f;
            if (c.Song != null)
            {
                _playlist = new[] { c.Song }; _songIndex = 0;
                StartSong(c.Song);
                _fade = 1f; // the match music lands at full strength
            }
            else if (c.Then != null && c.Then.Length > 0)
            {
                _playlist = (Song[])c.Then.Clone(); _songIndex = 0;
                StartSong(_playlist[0]);
            }
        }

        private void StartSong(Song s)
        {
            foreach (Voice v in _voices) v.Active = false;
            _dl.Clear(); _dr.Clear(); _hall.Clear(); _gateVerb.Clear();
            _song = s;
            _hall.Feedback = s.ReverbFeedback; _hall.Damp = s.ReverbDamp;
            _toneL.Set(s.Tone, _rate); _toneR.Set(s.Tone, _rate);
            _pumpCoef = Dsp.Coef(s.PumpRelease / 3f, _rate);
            _queue.Clear(); _queuePos = 0; _passes = 0; _lastPlan = -1;
            if (s.Intro != null) _queue.Add(s.Intro);
            _sec = null; _step = 0; _toStep = 0.0;
            _switching = false; _fade = Math.Max(_fade, 0.0001f); _fadeTarget = 1f;
            NowSong = s.Name;
        }

        private void NextSong()
        {
            if (_playlist == null) { _song = null; NowSong = ""; NowSection = ""; return; }
            _songIndex = (_songIndex + 1) % _playlist.Length;
            StartSong(_playlist[_songIndex]);
        }

        // One sixteenth: section changes, chord changes, and every part's notes on this step.
        private void Tick()
        {
            if (_sec == null || _step >= _sec.Steps || (_skipRequested && _step % 16 == 0 && _step > 0))
            {
                _skipRequested = false;
                if (!NextSection()) return;
            }
            int s = _step;
            _tempo += (_tempoTarget - _tempo) * 0.06f; // a step at a time: no lurch
            float stepLen = 60f / (_song.Bpm * _tempo) / 4f * _rate;
            ChordChange(s, stepLen);
            if (s % 16 == 0) { NowBar = s / 16 + 1; NowChord = _sec.Timeline[_chordIndex].Chord.Name; }
            if (_sec.Pump && s % 4 == 0) _pump = 1f - _song.PumpDepth;
            if (s % 16 == 0 && _speech == null && (_sayRequested || _speechWait <= 0) && _speechLines.Length > 0) StartSpeech();
            for (int i = 0; i < _sec.Parts.Count && i < 16; i++)
            {
                Part p = _sec.Parts[i];
                if (!_plays[i]) continue;
                int bar = s / 16;
                if (bar < p.From || (p.To > 0 && bar >= p.To) || !LayerOn(p)) { ReleaseMono(i); continue; }
                PlayPart(i, p, s, stepLen);
            }
            if (_hitRequested)
            {
                _hitRequested = false;
                if (_song.HitChord != null)
                    for (int k = 0; k < _toneCount && k < 5; k++) Start(_song.HitChord, _tones[k] + (k >= 3 ? 12 : 0), 1f, (int)(stepLen * 3.5f));
                foreach (Patch d in _song.HitDrums) Start(d, 60f, 1f, (int)(stepLen * 0.5f));
            }
            _step++;
            float swing = (s & 1) == 0 ? 1f + _song.Swing : 1f - _song.Swing;
            _toStep += stepLen * swing;
        }

        private bool NextSection()
        {
            if (_queuePos >= _queue.Count)
            {
                if (_passes >= _song.Passes && _playlist != null && _playlist.Length > 1 && !_switching) { _switching = true; _after = After.Next; _fadeTarget = 0f; }
                _queue.Clear(); _queuePos = 0;
                int plan = _rng.Range(_song.Plans.Length);
                if (plan == _lastPlan && _song.Plans.Length > 1) plan = (plan + 1) % _song.Plans.Length;
                _lastPlan = plan;
                _queue.AddRange(_song.PlanSections[plan]);
                _passes++;
                NowPass = _passes;
            }
            _sec = _queue[_queuePos++];
            _step = 0;
            _chordIndex = -1;
            // Whatever the last section held lets go (its parts sat in other slots).
            for (int i = 0; i < 16; i++)
            {
                ReleaseMono(i);
                Voice[] held = _held[i];
                for (int k = 0; k < held.Length; k++) { if (held[k] != null && held[k].Active) held[k].Release(); held[k] = null; }
            }
            for (int i = 0; i < _sec.Parts.Count && i < 16; i++)
            {
                Part p = _sec.Parts[i];
                _variant[i] = p.Variants.Length > 1 ? _rng.Range(p.Variants.Length) : 0;
                _plays[i] = p.Chance >= 1f || _rng.Chance(p.Chance);
            }
            _fillRoll = _rng.Unit();
            _brightFrom = _sec.BrightFrom; _brightTo = _sec.BrightTo;
            NowSection = _sec.Name; NowBars = _sec.Bars;
            return true;
        }

        private float _fillRoll;

        private void ChordChange(int s, float stepLen)
        {
            int ci = _chordIndex < 0 ? 0 : _chordIndex;
            while (ci + 1 < _sec.Timeline.Length && _sec.Timeline[ci + 1].Step <= s) ci++;
            if (ci == _chordIndex) return;
            _chordIndex = ci;
            ChordAt c = _sec.Timeline[ci];
            _voicing = c.Chord.Voicing();
            _toneCount = 0;
            for (int o = 0; o < 2; o++)
                foreach (int n in _voicing) if (_toneCount < _tones.Length) _tones[_toneCount++] = n + 12 * o;
            // The pads: let the old chord go, strike the new one for as long as it lasts.
            for (int i = 0; i < _sec.Parts.Count && i < 16; i++)
            {
                Part p = _sec.Parts[i];
                if (p.Type != PartType.Pad) continue;
                Voice[] held = _held[i];
                for (int k = 0; k < held.Length; k++) { if (held[k] != null && held[k].Active && held[k].Patch == p.Patch) held[k].Release(); held[k] = null; }
                int bar = s / 16;
                if (!_plays[i] || bar < p.From || (p.To > 0 && bar >= p.To) || !LayerOn(p)) continue;
                int gate = (int)(c.Length * stepLen);
                for (int k = 0; k < _voicing.Length && k < held.Length; k++) held[k] = Start(p.Patch, _voicing[k] + p.Octave, p.Velocity, gate);
            }
        }

        private void PlayPart(int i, Part p, int s, float stepLen)
        {
            switch (p.Type)
            {
                case PartType.Drum:
                {
                    string pat = p.Variants[_variant[i]];
                    bool lastBar = s / 16 == _sec.Bars - 1;
                    if (lastBar && p.Fills.Length > 0 && _fillRoll < p.FillChance) pat = p.Fills[(int)(_fillRoll * 1000f) % p.Fills.Length];
                    char ch = pat[s % pat.Length];
                    float vel = ch == 'X' ? 1.25f : ch == 'x' ? 1f : ch == 'o' ? 0.5f : 0f;
                    if (vel > 0f)
                    {
                        Start(p.Patch, 60f, vel * p.Velocity * (0.94f + 0.06f * _rng.Unit()), (int)(stepLen * 0.5f));
                        if (p.Patch.Gated) _gateTimer = _song.GateHold;
                    }
                    break;
                }
                case PartType.Bass:
                case PartType.Arp:
                {
                    string pat = p.Variants[_variant[i]];
                    char ch = pat[s % pat.Length];
                    if (ch == '-') break;
                    if (p.Type == PartType.Bass || ch == '.') ReleaseMono(i);
                    if (ch == '.') break;
                    int len = 1;
                    while (len < 16 && pat[(s + len) % pat.Length] == '-') len++;
                    ChordAt c = _sec.Timeline[_chordIndex];
                    float note, vel = p.Velocity;
                    if (p.Type == PartType.Bass)
                    {
                        int root = 12 * (p.Octave + 1) + c.Chord.BassNote;
                        switch (ch)
                        {
                            case 'R': note = root; break;
                            case 'r': note = root; vel *= 0.6f; break;
                            case '5': note = root + 7; break;
                            case 'O': note = root + 12; break;
                            default: note = root; break;
                        }
                    }
                    else
                    {
                        int idx = ch - '0';
                        if (idx < 0 || idx > 9 || _toneCount == 0) break;
                        note = _tones[Math.Min(idx, _toneCount - 1)] + p.Octave;
                        vel *= 0.85f + 0.15f * _rng.Unit();
                    }
                    Voice v = Start(p.Patch, note, vel, (int)(len * stepLen * 0.9f));
                    if (p.Type == PartType.Bass) _mono[i] = v;
                    break;
                }
                case PartType.Melody:
                {
                    if (p.Lines.Length == 0) break;
                    Melody.Note[] notes = p.Lines[_variant[i]];
                    int len = p.LineLengths[_variant[i]];
                    int local = len > 0 ? (s - p.From * 16) % len : 0;
                    foreach (Melody.Note n in notes)
                        if (n.Step == local)
                        {
                            ReleaseMono(i);
                            _mono[i] = Start(p.Patch, n.Pitch + p.Octave, p.Velocity, (int)(n.Length * stepLen * 0.95f));
                        }
                    break;
                }
                case PartType.Bells:
                    if ((s & 1) == 0 && _toneCount > 0 && _rng.Chance(p.Chance))
                        Start(p.Patch, _tones[_toneCount / 2 + _rng.Range(_toneCount - _toneCount / 2)] + 12 + p.Octave, p.Velocity * (0.5f + 0.5f * _rng.Unit()), (int)(stepLen * 2f));
                    break;
            }
        }

        private bool LayerOn(Part p) => p.Layer <= 0 || (_layers & (1 << p.Layer)) != 0;

        private void StartSpeech()
        {
            _sayRequested = false;
            int count = _speechLines.Length / 2;
            int line = _rng.Range(count);
            if (line == _lastLine && count > 1) line = (line + 1 + _rng.Range(count - 1)) % count;
            _lastLine = line;
            bool whisper = _rng.Chance(0.5f);
            _speech = _speechLines[2 * line + (whisper ? 1 : 0)];
            _speechPos = 0.0;
            _speechPan = _rng.Bipolar() * 0.35f;
            _speechWait = (long)(_rate * (100 + _rng.Range(50))); // every couple of minutes
            NowSpeech = (whisper ? "(whispered) " : "") + VoiceLines.All[line].text;
        }

        private void ReleaseMono(int i) { if (_mono[i] != null) { if (_mono[i].Active) _mono[i].Release(); _mono[i] = null; } }

        private Voice Start(Patch p, float note, float vel, int gate)
        {
            Voice pick = null;
            foreach (Voice v in _voices) if (!v.Active) { pick = v; break; }
            if (pick == null)
            {
                // Steal: the oldest voice already letting go, or else the oldest.
                foreach (Voice v in _voices) if (pick == null || v.StartedAt < pick.StartedAt) pick = v;
            }
            pick.Start(p, note, vel, Math.Max(1, gate), _rate, ++_seedCounter, _clock, _bright);
            return pick;
        }

        private void RenderChunk(float[] data, int offset, int n, int channels)
        {
            for (int b = 0; b < Buses; b++) { Array.Clear(_busL[b], 0, n); Array.Clear(_busR[b], 0, n); }

            // Controls, once per chunk.
            float k = Dsp.Coef(0.05f, _rate) * n;
            _volume += Math.Min(1f, k) * (_volumeTarget - _volume);
            _calm += Math.Min(1f, Dsp.Coef(1.2f, _rate) * n) * (_calmTarget - _calm);
            int mutes = _mutes;
            for (int i = 0; i < _muteGain.Length; i++)
            {
                float target = (mutes & (1 << i)) != 0 ? 0f : 1f;
                _muteGain[i] += Math.Min(1f, Dsp.Coef(0.08f, _rate) * n) * (target - _muteGain[i]);
            }
            float fadeSpeed = Math.Min(1f, Dsp.Coef(_fadeTarget > _fade ? 0.8f : _fadeOutTime, _rate) * n);
            _fade += fadeSpeed * (_fadeTarget - _fade);
            if (_switching && _fade < 0.002f)
            {
                _fade = 0f;
                _switching = false;
                if (_playlist == null || _after == After.Idle) { _song = null; _sec = null; NowSong = ""; NowSection = ""; foreach (Voice v in _voices) v.Active = false; }
                else if (_after == After.StartFirst) StartSong(_playlist[_songIndex]);
                else NextSong();
            }
            // Hurt: the mix darkens; the last seconds: everything opens up.
            int layers = _layers;
            _dark += Math.Min(1f, Dsp.Coef(0.8f, _rate) * n) * (((layers & (1 << LayerHurt)) != 0 ? 1f : 0f) - _dark);
            _lift += Math.Min(1f, Dsp.Coef(1.5f, _rate) * n) * (((layers & (1 << LayerFinal)) != 0 ? 1f : 0f) - _lift);
            _daze += Math.Min(1f, Dsp.Coef(0.35f, _rate) * n) * (_dazeTarget - _daze);
            float daze = _daze;
            if (_song != null)
            {
                float tone = _song.Tone * (1f - Math.Max(0.78f * _dark, 0.93f * daze)) * (1f + 0.25f * _lift);
                _toneL.Set(tone, _rate); _toneR.Set(tone, _rate);
            }
            if (_sec != null)
            {
                float progress = _sec.Steps > 0 ? Math.Clamp(_step / (float)_sec.Steps, 0f, 1f) : 1f;
                float bright = (_brightFrom + (_brightTo - _brightFrom) * progress) * (1f - 0.4f * _calm) * (1f + 0.3f * _lift);
                _bright[(int)Bus.Pad] = bright; _bright[(int)Bus.Arp] = bright; _bright[(int)Bus.Lead] = 0.6f + 0.4f * bright;
                _bright[(int)Bus.Bass] = 0.8f + 0.2f * bright;
            }

            foreach (Voice v in _voices) if (v.Active) v.Render(_busL[(int)v.Patch.Bus], _busR[(int)v.Patch.Bus], n);
            _clock += n;
            if (_song != null && _speech == null) _speechWait -= n;
            float[] speech = _speech;
            double speechStep = (double)Speech.Rate / _rate;
            float speechGain = 0.144f * _muteGain[Buses + 1] * (1f - 0.35f * _calm);
            float spL = MathF.Sqrt(0.5f * (1f - _speechPan)), spR = MathF.Sqrt(0.5f * (1f + _speechPan));
            float[] shot = _shot;
            TakeSfx();
            _sound += Math.Min(1f, Dsp.Coef(0.05f, _rate) * n) * (_soundTarget - _sound);
            float soundGain = _sound * _sound;
            float shotGain = _volume * _volume * 0.9f;

            Song song = _song;
            float[] busGain = _busGainScratch;
            for (int b = 0; b < Buses; b++)
            {
                float level = song != null ? song.BusLevels[b] : 1f;
                busGain[b] = level * _muteGain[b] * (1f - _calm * (1f - CalmKeep[b]));
            }
            float master = _volume * _volume * _fade * (song?.Gain ?? 1f) * (1f - 0.3f * _calm);
            float hissLevel = (song?.Hiss ?? 1f) * 0.0045f * _muteGain[Buses];
            float crackleLevel = (song?.Crackle ?? 1f) * _muteGain[Buses];
            float wobble = song?.Wobble ?? 1f, drive = song?.Drive ?? 1.2f;
            float delayTime = (song != null ? song.DelaySteps * 60f / song.Bpm / 4f : 0.35f) * _rate;
            float delayFb = song?.DelayFeedback ?? 0.35f;
            float gateLevel = song?.GateLevel ?? 0.5f;
            float gateClose = Dsp.Coef(0.012f, _rate);
            float dt = 1f / _rate;

            for (int i = 0; i < n; i++)
            {
                _pump += _pumpCoef * (1f - _pump);
                float l = 0f, r = 0f, hall = 0f, delay = 0f, gateIn = 0f;
                for (int b = 0; b < Buses; b++)
                {
                    float duck = 1f - PumpAmount[b] * (1f - _pump);
                    float g = busGain[b] * duck;
                    float bl = _busL[b][i] * g, br = _busR[b][i] * g;
                    l += bl; r += br;
                    float mono = bl + br;
                    hall += mono * HallSend[b];
                    delay += mono * DelaySend[b];
                    if (b == (int)Bus.Snare) gateIn += mono;
                }

                // The voice: dry under the music, mostly heard through the delay and the hall.
                if (speech != null)
                {
                    int si = (int)_speechPos;
                    if (si + 1 < speech.Length)
                    {
                        float f = (float)(_speechPos - si);
                        float v = (speech[si] + f * (speech[si + 1] - speech[si])) * speechGain;
                        l += v * spL; r += v * spR;
                        hall += v * 1.6f;
                        delay += v * 1.1f;
                        _speechPos += speechStep;
                    }
                    else { speech = null; _speech = null; }
                }

                // Ping-pong delay with a darkening feedback.
                float dL = _dl.Read(delayTime), dR = _dr.Read(delayTime);
                _dl.Write(delay * 0.5f + _delayToneR.Low(dR) * delayFb);
                _dr.Write(_delayToneL.Low(dL) * delayFb);
                l += dL * 0.55f; r += dR * 0.55f;
                hall += (dL + dR) * 0.15f;

                _hall.Run(hall, hall, out float hl, out float hr);
                l += hl * 0.9f; r += hr * 0.9f;

                // Gated reverb: wide open for GateHold after each snare, then slammed shut.
                if (_gateTimer > 0f) { _gateTimer -= dt; _gate = 1f; } else _gate -= gateClose * _gate;
                _gateVerb.Run(gateIn, gateIn, out float gl, out float gr);
                l += gl * _gate * gateLevel * 1.4f; r += gr * _gate * gateLevel * 1.4f;

                // The tape: wow, flutter and a slow wander, as a moving delay.
                _wowPhase += (0.33f + 0.45f * daze) * dt; if (_wowPhase >= 1f) _wowPhase -= 1f;
                _flutterPhase += 5.7f * dt; if (_flutterPhase >= 1f) _flutterPhase -= 1f;
                if (++_driftCounter >= 2048) { _driftCounter = 0; _driftTarget = _rng.Bipolar(); }
                _drift += 0.00004f * (_driftTarget - _drift);
                float wob = (0.0011f * MathF.Sin(Dsp.TwoPi * _wowPhase) + 0.00005f * MathF.Sin(Dsp.TwoPi * _flutterPhase) + 0.0012f * _drift) * wobble
                    + 0.008f * daze * MathF.Sin(Dsp.TwoPi * _wowPhase); // dazed: a sway of most of a semitone
                float wd = (0.006f + 0.012f * daze + wob) * _rate;
                _wl.Write(l); _wr.Write(r);
                l = _wl.Read(wd); r = _wr.Read(wd + 3f);

                // Saturation and a warm top.
                l = _toneL.Low(Dsp.Soft(l * drive) / drive);
                r = _toneR.Low(Dsp.Soft(r * drive) / drive);

                // Hiss and the odd crackle.
                _hissBand.Run(_rng.Bipolar());
                float hiss = _hissHp.High(_hissBand.Band) * hissLevel;
                if (crackleLevel > 0f && _rng.Unit() < 2.5f * dt) _crackle = (_rng.Bipolar() > 0f ? 1f : -1f) * (0.01f + 0.03f * _rng.Unit()) * crackleLevel;
                float crack = _crackle; _crackle *= 0.55f;

                float shotL = 0f, shotR = 0f;
                if (shot != null)
                {
                    if (_shotPos + 1 < shot.Length) { shotL = shot[_shotPos] * shotGain; shotR = shot[_shotPos + 1] * shotGain; _shotPos += 2; }
                    else { shot = null; FinishCue(); }
                }
                float fxL = 0f, fxR = 0f;
                for (int k2 = 0; k2 < _sfxPlays.Length; k2++)
                {
                    float[] b = _sfxPlays[k2].Buf;
                    if (b == null) continue;
                    float x = b[_sfxPlays[k2].Pos];
                    fxL += x * _sfxPlays[k2].L; fxR += x * _sfxPlays[k2].R;
                    if (++_sfxPlays[k2].Pos >= b.Length) _sfxPlays[k2].Buf = null;
                }
                float outL = Dsp.Soft((l + hiss + crack) * master * 0.9f + shotL + fxL * soundGain);
                float outR = Dsp.Soft((r + hiss - crack * 0.6f) * master * 0.9f + shotR + fxR * soundGain);
                int o = (offset + i) * channels;
                if (channels == 1) data[o] = 0.5f * (outL + outR);
                else
                {
                    data[o] = outL; data[o + 1] = outR;
                    for (int c = 2; c < channels; c++) data[o + c] = 0f;
                }
            }
        }

        private readonly float[] _busGainScratch = new float[Buses];
    }
}
