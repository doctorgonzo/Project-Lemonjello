using System;
using System.Collections.Generic;
using System.Text;
using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using UnityEngine.Windows.Speech;
#endif

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch!'s corner, voice only (designer, 2026-12-17: no typed orders). Hold V and shout. On release the words are
    /// read two ways: the keyword reading (PunchVoice.Keywords) goes in at once, so the fighter reacts within the
    /// half-second acknowledgement; the AI's reading (op "punch" through the coach helper or the game server) follows
    /// and refines it without a new cooldown (PunchMatch.RefineOrders). The fighter shouts back one line from a fixed
    /// set, through the phoneme synthesizer, crushed to sound like an 8-bit cartridge (designer: "lots of audio grunge").
    /// </summary>
    public sealed partial class PunchViewer
    {
        // ------------------------------------------------------------ state

        private bool _voiceHeld, _voiceFinishing, _voiceUnavailable;
        private float _voiceFinishBy;
        private string _voicePartial;
        private readonly StringBuilder _voiceText = new StringBuilder();
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private DictationRecognizer _dictation;
#endif
        private CoachLink _link;
        private bool _aiReady;
        private string _aiRequest;
        private bool _aiThinking, _keywordUnderstood;
        /// <summary>The plan before the shout: what the AI is told and what its answer builds on (not the keyword guess).</summary>
        private PunchOrders _aiBasis;
        private string _aiNote;
        private PunchReply _bubble;
        private float _bubbleUntil;
        /// <summary>Every spoken voice in Punch! plays at this much of its old level (designer 2026-12-18: "turn down the
        /// volume of all voices in Punch! by 50%"): your fighter, the other corner, the bookie, and corners you listen in on.</summary>
        private const float VoiceVolume = 0.5f;

        /// <summary>The player's VOICES slider in OPTIONS (designer 2026-12-18: "give voices their own sound slider"),
        /// kept by the arena's options screen. It starts at the half the designer asked for, and SOUND doesn't touch it.</summary>
        public const string VoicesPref = "audio.voices";

        /// <summary>A voice's volume right now: its own level times the VOICES slider. Set on the source just before it plays.</summary>
        private static float VoiceGain(float level) => Mathf.Clamp01(level * PlayerPrefs.GetFloat(VoicesPref, VoiceVolume));

        private AudioSource _voiceOut;
        private readonly Dictionary<PunchReply, AudioClip> _clips = new Dictionary<PunchReply, AudioClip>();
        /// <summary>The same lines, said stunned (phase 9, designer: properly garbled, still understandable).</summary>
        private readonly Dictionary<PunchReply, AudioClip> _dazedClips = new Dictionary<PunchReply, AudioClip>();

        /// <summary>The fighter's lines as phonemes (ARPAbet, 1 = stress, _ = pause), one per PunchReply.</summary>
        private static readonly Dictionary<PunchReply, string> Phonemes = new Dictionary<PunchReply, string>
        {
            [PunchReply.GotIt] = "G AA1 T _ IH1 T",
            [PunchReply.HandsUp] = "HH AE1 N D Z _ AH1 P _ _ G AA1 T _ IH T",
            [PunchReply.ElbowsIn] = "EH1 L B OW Z _ IH1 N",
            [PunchReply.ToTheBody] = "G OW1 IH NG _ T UW DH AH _ B AA1 D IY",
            [PunchReply.ToTheHead] = "HH EH1 D _ HH AH1 N T IH NG",
            [PunchReply.GoingLeft] = "HH IH Z _ L EH1 F T _ S AY1 D",
            [PunchReply.GoingRight] = "HH IH Z _ R AY1 T _ S AY1 D",
            [PunchReply.Pressure] = "W AO1 K IH NG _ HH IH M _ D AW1 N",
            [PunchReply.Patient] = "N AY1 S _ AH N D _ P EY1 SH AH N T",
            [PunchReply.Survive] = "JH AH1 S T _ S ER V AY1 V IH NG",
            [PunchReply.AllOut] = "EH1 V R IY TH IH NG _ AY _ G AA1 T",
            [PunchReply.Jab] = "JH AE1 B _ JH AE1 B _ JH AE1 B",
            [PunchReply.Counter] = "W EY1 T IH NG _ AA N DH AH _ R AY1 T",
            [PunchReply.Clinch] = "AY L _ T AY1 _ HH IH M _ AH1 P",
            [PunchReply.Outside] = "S T EY1 IH NG _ L AO1 NG",
            [PunchReply.Inside] = "G EH1 T IH NG _ IH N S AY1 D",
            [PunchReply.Busy] = "L EH1 T IH NG _ DH EH M _ G OW1",
            [PunchReply.SlowDown] = "S L OW1 IH NG _ IH T _ D AW1 N",
            [PunchReply.Circle] = "M UW1 V IH NG",
            [PunchReply.OffRopes] = "AO1 F _ DH AH _ R OW1 P S",
            [PunchReply.KnockHimOut] = "L AY1 T S _ AW1 T",
            [PunchReply.Steady] = "B AE1 K _ T UW _ B EY1 S IH K S",
            [PunchReply.SayAgain] = "S EY1 _ AH G EH1 N",
            [PunchReply.TakeTheEight] = "T EY1 K IH NG _ DH IY _ EY1 T",
            [PunchReply.GettingUp] = "AY M _ AH1 P",
            [PunchReply.TooTired] = "AY M _ G AE1 S T _ K OW1 CH",
            [PunchReply.CantSee] = "K AE1 N T _ S IY1 _ AW1 T _ AH V _ IH T",
            [PunchReply.Ribs] = "M AY _ R IH1 B Z _ K OW1 CH",
            [PunchReply.Parry] = "P IH1 K IH NG _ DH EH M _ AO1 F",
            [PunchReply.Weave] = "M UW1 V IH NG _ M AY _ HH EH1 D",
            [PunchReply.GoingLow] = "G OW1 IH NG _ L OW1",
            [PunchReply.UseHead] = "Y UW1 Z IH NG _ M AY _ HH EH1 D",
            [PunchReply.Rabbit] = "B IH HH AY1 N D _ DH AH _ HH EH1 D",
            [PunchReply.HoldHit] = "HH OW1 L D _ AH N D _ HH IH1 T",
            [PunchReply.LateShots] = "AE1 F T ER _ DH AH _ B EH1 L",
            [PunchReply.FightDirty] = "W AH T EH1 V ER _ IH T _ T EY1 K S",
            [PunchReply.Sneaky] = "W EH N _ HH IY Z _ N AA1 T _ L UH1 K IH NG",
            [PunchReply.Clean] = "K IY1 P IH NG _ IH T _ K L IY1 N",
            [PunchReply.RefOnMe] = "R EH1 F S _ AA1 N _ M IY _ _ K OW1 CH",
            [PunchReply.TellHim] = "T EH1 L _ HH IH M _ _ K OW1 CH",
            [PunchReply.Combos] = "P AH1 N CH IH Z _ IH N _ B AH1 N CH IH Z",
            [PunchReply.Singles] = "W AH1 N _ AE T _ AH _ T AY1 M",
            [PunchReply.Plant] = "P L AE1 N T IH NG _ M AY _ F IY1 T",
            [PunchReply.CounterJab] = "W EY1 T IH NG _ AA N DH AH _ JH AE1 B",
            [PunchReply.CounterHook] = "W EY1 T IH NG _ AA N DH AH _ HH UH1 K",
            [PunchReply.CounterAny] = "M EY1 K _ HH IH M _ P EY1",
            [PunchReply.LegsGone] = "L EH1 G Z _ AA R _ G AO1 N _ K OW1 CH",
            [PunchReply.Dazed] = "W AH1 T _ _ Y EH1 _ _ Y EH1",
            [PunchReply.FireBack] = "F AY1 ER IH NG _ B AE1 K",
            [PunchReply.GetOut] = "G EH1 T IH NG _ AW1 T _ AH V _ HH IH1 R",
        };

        /// <summary>How much faster than the shared synthesizer's pace the fighter talks (a Punch! setting).</summary>
        private float VoiceSpeed => _match != null ? _match.Config.FighterVoiceSpeed : 1.6f;

        // ------------------------------------------------------------ setup

        private void SetUpVoice()
        {
            _voiceOut = gameObject.AddComponent<AudioSource>();
            _voiceOut.playOnAwake = false;
            _voiceOut.volume = 0.9f * VoiceVolume;
            // Every line, checked and rendered once up front: a bad phoneme fails here, loudly, not mid-fight.
            foreach (PunchReply r in Enum.GetValues(typeof(PunchReply)))
            {
                if (!Phonemes.TryGetValue(r, out string ph)) { Debug.LogError($"[Punch!] No phonemes for the reply {r}"); continue; }
                try { Speech.Check(ph); }
                catch (FormatException e) { Debug.LogError("[Punch!] " + e.Message); continue; }
                float[] raw = Speech.Say(ph, false, 1000 + (int)r, 82f, VoiceSpeed);
                float[] crunched = Grunge(raw, 1000 + (int)r);
                AudioClip clip = AudioClip.Create("punch-" + r, crunched.Length, 1, Speech.Rate, false);
                clip.SetData(crunched, 0);
                _clips[r] = clip;
                float[] dazed = Grunge(Daze(Speech.Say(ph, false, 1000 + (int)r, 74f, VoiceSpeed * 0.72f), 2000 + (int)r), 2000 + (int)r);
                AudioClip dz = AudioClip.Create("punch-dazed-" + r, dazed.Length, 1, Speech.Rate, false);
                dz.SetData(dazed, 0);
                _dazedClips[r] = dz;
            }
            // The AI: the coach helper on this machine, or the game server with the arena's sign-in.
            _link = new CoachLink { Server = () => (PunchLaunch.ServerBase, PunchLaunch.Token) };
            _aiReady = _link.EnsureRunning();
        }

        private void OnDestroy()
        {
            _link?.Dispose();
            _online?.Dispose();
            LocalEar.Close();
            SdfFont.MinHeight = 0f;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (_dictation != null)
            {
                if (_dictation.Status == SpeechSystemStatus.Running) _dictation.Stop();
                _dictation.Dispose();
            }
#endif
        }

        /// <summary>
        /// The 8-bit treatment: a deep overdriven voice, sample-and-held down to a cheap DAC's rate, crushed to 4 bits,
        /// with buzz, hiss and the odd stutter where a cartridge would skip. Deterministic per line.
        /// </summary>
        public static float[] Grunge(float[] x, int seed)
        {
            var rng = new System.Random(seed);
            var y = new List<float>(x.Length + x.Length / 6);
            const int hold = 4;          // 22050 / 4: about a 5.5 kHz DAC
            const float levels = 7.5f;   // 4 bits: -7.5..7.5 in 16 steps
            float held = 0f;
            float peak = 1e-4f;
            foreach (float v in x) peak = Mathf.Max(peak, Mathf.Abs(v));
            for (int i = 0; i < x.Length; i++)
            {
                if (i % hold == 0)
                {
                    float d = (float)Math.Tanh(x[i] / peak * 3.2f);                   // overdrive
                    d += (float)(rng.NextDouble() * 2.0 - 1.0) * 0.035f;               // hiss
                    d += (i / 92 % 2 == 0 ? 0.03f : -0.03f) * Mathf.Abs(d) * 4f;       // a ~120 Hz buzz riding the voice
                    held = Mathf.Round(Mathf.Clamp(d, -1f, 1f) * levels) / levels;    // crush
                }
                y.Add(held);
                // Now and then a stutter: the last 25 ms again, like a cartridge skipping.
                if (i > 600 && i % 1500 == 0 && rng.NextDouble() < 0.18)
                    for (int k = i - 550; k < i; k++) y.Add(y[k]);
            }
            for (int i = 0; i < y.Count; i++) y[i] *= 0.8f;
            return y.ToArray();
        }

        /// <summary>
        /// Stunned: the pitch wobbles and sags (a slow, uneven warble), words smear, and the line drops out here and
        /// there, as if the cartridge is losing contact. Still readable: the wobble is slow and the dropouts short.
        /// </summary>
        public static float[] Daze(float[] x, int seed)
        {
            var rng = new System.Random(seed);
            var y = new List<float>(x.Length * 5 / 4);
            double pos = 0;
            double rate1 = 2.6 + rng.NextDouble(), rate2 = 0.9 + rng.NextDouble() * 0.4;
            int dropUntil = -1;
            for (int i = 0; pos < x.Length - 1; i++)
            {
                double t = i / (double)Speech.Rate;
                // Playback speed wobbles around 0.88: slower, lower, and seasick.
                double speed = 0.88 + 0.1 * Math.Sin(2 * Math.PI * rate1 * t) + 0.06 * Math.Sin(2 * Math.PI * rate2 * t + 1.3);
                int k = (int)pos;
                float v = (float)(x[k] + (x[k + 1] - x[k]) * (pos - k));
                // Smear: a little of what was said 30 ms ago under the voice.
                int back = y.Count - 660;
                if (back >= 0) v = v * 0.8f + y[back] * 0.25f;
                // Dropouts: 30-70 ms of near silence now and then.
                if (i > dropUntil && rng.NextDouble() < 0.00018) dropUntil = i + 660 + rng.Next(880);
                if (i <= dropUntil) v *= 0.08f;
                y.Add(v);
                pos += speed;
            }
            return y.ToArray();
        }

        /// <summary>The clip for a line: garbled while the fighter is stunned.</summary>
        private AudioClip ClipFor(PunchReply r)
        {
            bool dazed = _match != null && _me >= 0 && _me < 2 && _match.Fighters[_me].Stunned;
            if (dazed && _dazedClips.TryGetValue(r, out AudioClip d)) return d;
            return _clips.TryGetValue(r, out AudioClip c) ? c : null;
        }

        // ------------------------------------------------------------ hold V

        private bool CanTalk => _screen == Screen.Fight && _introLeft <= 0f && !_match.IsOver && !_spectating;

        private void UpdateVoice()
        {
            _link?.Poll();
            ApplyLateAi();
            // The rolling recording runs whenever an order could be given, so a clip can start before the button.
            if (LocalEar.Use && CanTalk && !LocalEar.Listening) { LocalEar.Open(out _); LocalEar.WarmUp(); }
            Keyboard k = Keyboard.current;
            if (k == null) return;
            // The V key, or the talk button held down with the mouse.
            bool press = k.vKey.wasPressedThisFrame || _talkPress;
            bool mouseHeld = _talkByMouse && Mouse.current != null && Mouse.current.leftButton.isPressed;
            if (!_voiceHeld && !_voiceFinishing && press && CanTalk && !(Online && _watching)) { _talkByMouse = _talkPress; StartVoice(); }
            else if (_voiceHeld && !k.vKey.isPressed && !mouseHeld)
            {
                _talkByMouse = false;
                _voiceHeld = false;
                _voiceFinishing = true;
                _voiceFinishBy = Time.unscaledTime + 2.5f;
                if (_earHeld)
                {
                    // The game's own listening: the model can take a moment longer than dictation's last word.
                    _earHeld = false;
                    _voiceFinishBy = Time.unscaledTime + 8f;
                    LocalEar.End(words =>
                    {
                        if (!string.IsNullOrEmpty(LocalEar.Problem)) Note(LocalEar.Problem);
                        _voiceText.Length = 0; _voiceText.Append(words); _voicePartial = null;
                        FinishVoice();
                    });
                    _talkPress = false;
                    return;
                }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (_dictation != null && _dictation.Status == SpeechSystemStatus.Running) _dictation.Stop();
                else FinishVoice();
#else
                FinishVoice();
#endif
            }
            if (_voiceFinishing && Time.unscaledTime > _voiceFinishBy) FinishVoice();
            _talkPress = false;
        }

        private bool _earHeld;

        private void StartVoice()
        {
            // The game's own listening, where the player turned it on and has the model (LocalEar).
            if (LocalEar.Use)
            {
                _voicePartial = null; _voiceText.Length = 0;
                if (LocalEar.Begin(out string why)) { _voiceHeld = true; _earHeld = true; }
                else Note(why);
                return;
            }
            if (_voiceUnavailable) { VoiceOff(); return; }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            try
            {
                if (_dictation == null)
                {
                    _dictation = new DictationRecognizer(ConfidenceLevel.Low, DictationTopicConstraint.Dictation);
                    _dictation.DictationHypothesis += text => _voicePartial = text;
                    _dictation.DictationResult += (text, confidence) =>
                    {
                        if (_voiceText.Length > 0) _voiceText.Append(' ');
                        _voiceText.Append(text);
                        _voicePartial = null;
                    };
                    _dictation.DictationComplete += cause => { if (_voiceFinishing) FinishVoice(); };
                    _dictation.DictationError += (error, hresult) =>
                    {
                        // Phase 11: if the listen-in microphone was running, it's the likely cause: it goes, the voice orders stay.
                        if (ListenMicConflict()) { _voiceHeld = false; _voiceFinishing = false; return; }
                        _voiceUnavailable = true;
                        _voiceOffInWindows = hresult == SpeechPolicyNotAccepted;
                        _voiceHeld = false; _voiceFinishing = false;
                        VoiceOff();
                    };
                }
                _voicePartial = null;
                _voiceText.Length = 0;
                if (_dictation.Status != SpeechSystemStatus.Running) _dictation.Start();
                _voiceHeld = true;
            }
            catch (Exception e)
            {
                Note("VOICE UNAVAILABLE: " + e.Message.ToUpperInvariant());
                _voiceHeld = false;
            }
#else
            _voiceUnavailable = true;
            VoiceOff();
#endif
        }

        /// <summary>Windows' answer when "Online speech recognition" is switched off in its privacy settings.</summary>
        private const int SpeechPolicyNotAccepted = unchecked((int)0x80045509);
        private bool _voiceOffInWindows;

        private void VoiceOff() => Note(_voiceOffInWindows ? "WINDOWS' SPEECH RECOGNITION IS SWITCHED OFF" : "WINDOWS COULDN'T START LISTENING");

        /// <summary>The voice button when voice isn't working: opens the Windows setting that's off, or just tries again.</summary>
        private void FixVoice()
        {
            if (_voiceOffInWindows) Application.OpenURL("ms-settings:privacy-speech");
            else { _voiceUnavailable = false; Note("HOLD THE BUTTON AND TRY AGAIN"); }
        }

        /// <summary>Back from Windows' settings: voice gets another go.</summary>
        private void OnApplicationFocus(bool focused) { if (focused && _voiceOffInWindows) { _voiceOffInWindows = false; _voiceUnavailable = false; } }

        private void FinishVoice()
        {
            if (!_voiceFinishing) return;
            _voiceFinishing = false;
            string words = _voiceText.ToString().Trim();
            if (words.Length == 0 && !string.IsNullOrEmpty(_voicePartial)) words = _voicePartial.Trim();
            _voicePartial = null;
            _voiceText.Length = 0;
            if (words.Length > 0) Shout(words);
        }

        // ------------------------------------------------------------ from words to orders

        /// <summary>The coach's words, from the microphone (or a test): heard, read, and answered.</summary>
        public void Shout(string words)
        {
            if (!CanTalk || string.IsNullOrWhiteSpace(words)) return;
            _heard = words.Trim().ToUpperInvariant();
            if (_heard.Length > 80) _heard = _heard.Substring(0, 80) + "...";
            if (Online) { ShoutOnline(words); return; }
            // On the stool it's a conversation, not a shout: no cooldown, and the fighter answers in its own words.
            if (InBreak) { CornerTalk(words); return; }
            float cd = PunchReport.CooldownLeft(_match, _me);
            if (cd > 0f) { Note($"HE CAN'T TAKE MORE YET · {cd:0.0} S"); return; }

            PunchFighter me = _match.Fighters[_me];
            PunchOrders now = me.PendingOrders ?? me.Orders;
            // Written before the keyword reading goes in, so the AI reads the coach's words against the real plan.
            _aiBasis = now.Next();
            _aiNote = PunchVoice.Describe(_match, _me, words, _cornerNote);
            PunchOrders read = PunchVoice.Keywords(words, now, out PunchReply reply, out bool understood);
            _keywordUnderstood = understood;
            _keywordComplained = read.Complain != FoulKind.None;
            if (understood)
            {
                _match.GiveOrders(_me, read, out _);
                Reply(PunchVoice.Limit(read, me, _match.Config) ?? reply);
            }
            _aiRequest = null;
            _aiThinking = false;
            _lateAi = null;
            if (_aiReady)
            {
                _aiThinking = true;
                string id = null;
                id = _link.Send(new CoachHostRequest { op = "punch", note = _aiNote }, r => AiAnswered(id, r));
                _aiRequest = id;
            }
            else if (!understood) Reply(PunchReply.SayAgain);
        }

        private void AiAnswered(string id, CoachHostReply r)
        {
            if (id != _aiRequest) return; // a newer shout replaced this one
            _aiThinking = false;
            _aiRequest = null;
            if (_match.IsOver) return;
            if (r == null || !r.ok)
            {
                if (!_keywordUnderstood) Reply(PunchReply.SayAgain);
                if (r != null && !string.IsNullOrEmpty(r.error)) Debug.LogWarning("[Punch!] corner AI: " + r.error);
                return;
            }
            PunchFighter me = _match.Fighters[_me];
            PunchOrders basis = me.PendingOrders ?? me.Orders;
            PunchOrders ai = PunchVoice.FromWire(_aiBasis ?? basis, r.guard, r.aggression, r.punchTarget, r.range, r.tempo, r.focus, r.getUpAt, r.headMove, r.dirty, r.foul, r.complain, r.showboat, r.combo, r.pattern);
            PunchReply said = PunchVoice.ReplyFromWire(r.replyId, PunchReply.GotIt);
            if (_keywordComplained) ai.Complain = FoulKind.None; // the ref heard it already
            if (_keywordUnderstood)
            {
                // The fighter already answered; the AI quietly corrects the plan if it read the words differently.
                // Late (a cold start can take over 3 s): then it goes in as a normal order once the cooldown allows.
                if (!Same(ai, basis) && !_match.RefineOrders(_me, ai) && !_match.GiveOrders(_me, ai, out _)) _lateAi = ai;
            }
            else
            {
                if (said == PunchReply.SayAgain || Same(ai, basis)) { Reply(said == PunchReply.SayAgain ? said : PunchReply.GotIt); return; }
                if (_match.GiveOrders(_me, ai, out _)) Reply(PunchVoice.Limit(ai, me, _match.Config) ?? said);
            }
        }

        /// <summary>An AI correction that arrived too late to refine and too early for a new order: applied when it can be.</summary>
        private PunchOrders _lateAi;
        private bool _keywordComplained;

        private void ApplyLateAi()
        {
            if (_lateAi == null || _match == null || _match.IsOver) { _lateAi = null; return; }
            if (PunchReport.CooldownLeft(_match, _me) <= 0f && _match.GiveOrders(_me, _lateAi, out _)) _lateAi = null;
        }

        private static bool Same(PunchOrders a, PunchOrders b) => a.Complain == b.Complain && a.SamePlan(b);

        private void Reply(PunchReply r)
        {
            _bubble = r;
            _bubbleUntil = Time.unscaledTime + 2.8f;
            AudioClip clip = ClipFor(r);
            if (clip != null && _voiceOut != null)
            {
                _voiceOut.Stop();
                _voiceOut.clip = clip;
                _voiceOut.pitch = UnityEngine.Random.Range(0.94f, 1.04f);
                _voiceOut.volume = VoiceGain(0.9f);
                _voiceOut.Play();
            }
        }

        // ------------------------------------------------------------ drawing

        private void DrawVoice()
        {
            if (_introLeft > 0f) return;
            // The fighter's reply, in a bubble over its own (ghost) head.
            if (Time.unscaledTime < _bubbleUntil)
            {
                string text = PunchVoice.ReplyText(_bubble).ToUpperInvariant();
                Vector2 head = new Vector2(_scene.PlayerHead.X, _scene.PlayerHead.Y);
                float w = SdfFont.Measure(text, 14f) + 28f;
                Vector2 at = new Vector2(Mathf.Clamp(head.x, -HalfW + w * 0.5f + 20f, HalfW - w * 0.5f - 20f), Mathf.Clamp(head.y + 70f, -300f, 360f));
                float fade = Mathf.Clamp01((_bubbleUntil - Time.unscaledTime) / 0.4f);
                Vector2 min = at + new Vector2(-w * 0.5f, -14f), max = at + new Vector2(w * 0.5f, 26f);
                _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.PanelFill.linear, fade));
                _canvas.Rect(min, max, 2f, NeonPalette.WithAlpha(NeonPalette.Teams[_me], fade), 0.6f);
                _canvas.FillPolygon(new[] { at + new Vector2(-8f, -14f), at + new Vector2(8f, -14f), at + new Vector2(-2f, -28f) }, NeonPalette.WithAlpha(NeonPalette.Teams[_me], fade));
                _canvas.Text(text, at, 14f, NeonPalette.WithAlpha(NeonPalette.Bright, fade), TextAlign.Center, 0.4f);
            }

            // Listening: a pulsing mic dot and the words so far, just above the orders card.
            if (_voiceHeld)
            {
                float pulse = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 10f);
                string so = _voiceText.ToString() + (string.IsNullOrEmpty(_voicePartial) ? "" : (_voiceText.Length > 0 ? " " : "") + _voicePartial);
                string line = "LISTENING" + (so.Length > 0 ? ": " + so.ToUpperInvariant() : "...");
                if (line.Length > 90) line = "..." + line.Substring(line.Length - 87);
                _canvas.FillCircle(new Vector2(-SdfFont.Measure(line, 13f) * 0.5f - 18f, -357f), 6f, NeonPalette.WithAlpha(NeonPalette.Red, pulse), 12);
                _canvas.Text(line, new Vector2(0f, -362f), 13f, NeonPalette.Bright, TextAlign.Center, 0.4f);
            }
            else if (_aiThinking || _voiceFinishing)
                _canvas.Text("· · ·", new Vector2(0f, -340f), 12f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
        }
    }
}
