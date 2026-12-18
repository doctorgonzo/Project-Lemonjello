using System;
using Coachbots.Net;
using Coachbots.Viewer;
using UnityEngine;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using UnityEngine.Windows.Speech;
#endif

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch! listen in (phase 11, designer 2026-12-17): on a live online fight, watchers can hear both coaches' real
    /// voices, live. A coach's microphone is recorded only while the talk button (or V) is held, only when someone is
    /// listening, and never if they've opted out (the setting, on by default, with a one-time notice the first time they
    /// coach online). While it's going out an ON AIR light shows; "N LISTENING" sits by the names. The voice goes as
    /// 8 kHz 4-bit ADPCM (PunchVoiceEncoder, ~32 kbps); the server relays it to listeners only and never keeps it.
    /// Watchers get a LISTEN IN button, a small jitter buffer feeding a streamed AudioSource, and each corner's words as
    /// captions under its colour (an opted-out coach is captions only).
    ///
    /// The microphone and Windows' DictationRecognizer: both open the default capture device in shared mode, which
    /// Windows allows, so they should run side by side. That couldn't be tested here; if dictation errors while the
    /// listen-in microphone is running, the microphone gives way for the session (voice orders matter more) and the
    /// listeners get captions only (ListenMicConflict, hooked into the dictation's error handler).
    /// </summary>
    public sealed partial class PunchViewer
    {
        private const string ShareVoiceKey = "punch.shareVoice", VoiceNoticeKey = "punch.voiceNotice";

        // Out: the coach's microphone.
        private AudioClip _mic;
        private int _micRate, _micPos;
        private bool _micOn, _micBroken, _resetDictation;
        private readonly PunchVoiceEncoder _micEncoder = new PunchVoiceEncoder();

        // In: both corners for a watcher listening in.
        private AudioSource _listenOut;
        private PunchVoiceJitter _listenJitter;
        private readonly float[] _voiceAt = { -10f, -10f };
        private readonly string[] _caption = { "", "" };
        private readonly float[] _captionUntil = new float[2];

        private bool _voiceNoticeOpen;

        /// <summary>The opt-out setting: may watchers hear my voice while I hold the talk button? On unless turned off.</summary>
        private static bool ShareVoicePref
        {
            get => PlayerPrefs.GetInt(ShareVoiceKey, 1) == 1;
            set { PlayerPrefs.SetInt(ShareVoiceKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        private void SetShareVoice(bool on)
        {
            ShareVoicePref = on;
            _online?.SetShareVoice(on);
            if (!on && _micOn) MicStop(false);
            Note(on ? "WATCHERS CAN HEAR YOUR VOICE WHILE YOU HOLD THE TALK BUTTON" : "WATCHERS GET YOUR WORDS AS CAPTIONS ONLY");
        }

        private bool Hearing => Online && _watching && _online.Listening;
        private bool OnAir => _micOn && Online && !_watching;

        // ------------------------------------------------------------ every frame

        private void UpdateListen()
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (_resetDictation)
            {
                _resetDictation = false;
                if (_dictation != null)
                {
                    try { if (_dictation.Status == SpeechSystemStatus.Running) _dictation.Stop(); _dictation.Dispose(); }
                    catch (Exception) { }
                    _dictation = null; // made afresh on the next press
                }
            }
#endif
            if (_online == null)
            {
                if (_micOn) MicStop(false);
                if (_listenOut != null && _listenOut.isPlaying) { _listenOut.Stop(); _listenJitter.Clear(); }
                return;
            }

            // In: the corners' voices, for a watcher listening in.
            bool hearing = Hearing;
            if (hearing) EnsureListenPlayer();
            while (_online.VoiceIn.Count > 0)
            {
                PunchVoiceChunk c = _online.VoiceIn.Dequeue();
                if (!hearing) continue;
                _listenJitter.Add(c);
                _voiceAt[Mathf.Clamp(c.Fighter, 0, 1)] = Time.unscaledTime;
            }
            if (_listenOut != null)
            {
                if (hearing && !_listenOut.isPlaying) _listenOut.Play();
                else if (!hearing && _listenOut.isPlaying) { _listenOut.Stop(); _listenJitter.Clear(); }
                _listenOut.volume = Mathf.Clamp01(_soundVolume * 1.25f * VoiceVolume);
            }

            // Out: the microphone, only while the talk button's held, someone's listening, and we're sharing.
            bool want = Online && !_watching && _voiceHeld && _online.ShareVoice && _online.Listeners > 0 && !_micBroken && !_match.IsOver;
            if (want && !_micOn) MicStart();
            else if (!want && _micOn) MicStop(true);
            if (_micOn) MicPump(false);
        }

        // ------------------------------------------------------------ the microphone

        private bool _micShared;

        private void MicStart()
        {
            try
            {
                // With the game's own listening on, its rolling recording is already open: listen-in reads that one
                // (two recordings of one microphone would stop each other).
                if (LocalEar.Listening)
                {
                    _mic = LocalEar.Clip; _micShared = true;
                    _micRate = _mic.frequency; _micPos = LocalEar.Position;
                    _micEncoder.Begin();
                    _micOn = true;
                    return;
                }
                if (Microphone.devices == null || Microphone.devices.Length == 0) { _micBroken = true; return; }
                int min = 0, max = 0;
                try { Microphone.GetDeviceCaps(null, out min, out max); } catch (Exception) { }
                // 16 kHz if the device can (the encoder averages it down to 8 kHz); otherwise whatever it can.
                _micRate = min == 0 && max == 0 ? 16000 : Mathf.Clamp(16000, min, max);
                _mic = Microphone.Start(null, true, 2, _micRate);
                if (_mic == null) { _micBroken = true; return; }
                _micRate = _mic.frequency;
                _micPos = 0;
                _micEncoder.Begin();
                _micOn = true;
            }
            catch (Exception e)
            {
                _micBroken = true;
                Debug.LogWarning("[Punch!] listen-in microphone: " + e.Message);
            }
        }

        /// <summary>Takes what the microphone recorded since last time, and sends each full chunk (and the rest, at the end).</summary>
        private void MicPump(bool end)
        {
            if (_mic == null) return;
            int pos = _micShared ? LocalEar.Position : Microphone.GetPosition(null);
            int len = _mic.samples;
            if (pos >= 0 && len > 0)
            {
                int n = (pos - _micPos + len) % len;
                if (n > 0)
                {
                    var buf = new float[n];
                    _mic.GetData(buf, _micPos); // wraps round the looping clip
                    _micEncoder.Feed(buf, 0, n, _micRate);
                    _micPos = pos;
                }
            }
            PunchVoiceChunk c;
            while ((c = _micEncoder.Take()) != null) _online?.SendVoice(c);
            if (end && (c = _micEncoder.Take(true)) != null) _online?.SendVoice(c);
        }

        private void MicStop(bool send)
        {
            if (send) MicPump(true);
            if (_micShared) { _mic = null; _micShared = false; _micOn = false; return; } // the listener's recording stays open
            try { Microphone.End(null); } catch (Exception) { }
            if (_mic != null) Destroy(_mic);
            _mic = null;
            _micOn = false;
        }

        /// <summary>
        /// Dictation failed: if the listen-in microphone was running it's the likely cause, so it stops for the session
        /// and dictation is made afresh; true when that's what happened (the voice orders carry on).
        /// </summary>
        private bool ListenMicConflict()
        {
            if (!_micOn) return false;
            MicStop(false);
            _micBroken = true;
            _resetDictation = true;
            Note("YOUR MIC CAN'T DO BOTH: VOICE ORDERS KEEP IT, WATCHERS GET CAPTIONS. HOLD TO TALK AGAIN");
            return true;
        }

        // ------------------------------------------------------------ listening in

        private void EnsureListenPlayer()
        {
            if (_listenOut != null) return;
            _listenJitter = new PunchVoiceJitter();
            PunchVoiceJitter jitter = _listenJitter;
            _listenOut = gameObject.AddComponent<AudioSource>();
            _listenOut.playOnAwake = false;
            _listenOut.loop = true;
            _listenOut.spatialBlend = 0f;
            // A streamed clip: the audio thread asks for samples as it plays, and gets both corners from the jitter buffer.
            _listenOut.clip = AudioClip.Create("punch-listen", PunchVoiceCodec.Rate, 1, PunchVoiceCodec.Rate, true,
                data => jitter.Mix(data, 0, data.Length));
        }

        private void ToggleListen()
        {
            if (_online == null) return;
            _online.SetListening(!_online.Listening);
            Note(_online.Listening ? "LISTENING IN: YOU HEAR BOTH CORNERS" : "STOPPED LISTENING IN");
        }

        /// <summary>A corner line (from PunchViewer.Online's CornerHeard): the caption under that corner's colour.</summary>
        private void ListenCaption(PunchCornerInfo c)
        {
            int f = Mathf.Clamp(c.Fighter, 0, 1);
            string text = c.Words.Length > 0 ? "COACH: " + c.Words
                : c.Say.Length > 0 ? (c.Computer ? "CORNER: " : "FIGHTER: ") + c.Say
                : c.Reply != PunchCornerInfo.NoReply ? "FIGHTER: " + Punch.PunchVoice.ReplyText((Punch.PunchReply)c.Reply) : "";
            if (text.Length == 0) return;
            text = text.ToUpperInvariant();
            if (text.Length > 70) text = text.Substring(0, 67) + "...";
            _caption[f] = text;
            _captionUntil[f] = Time.unscaledTime + 5f;
        }

        /// <summary>An online fight began: fresh captions, and the one-time notice for a coach.</summary>
        private void ListenFightStarted()
        {
            _caption[0] = _caption[1] = "";
            _captionUntil[0] = _captionUntil[1] = 0f;
            _listenJitter?.Clear();
            if (!_watching && PlayerPrefs.GetInt(VoiceNoticeKey, 0) == 0) _voiceNoticeOpen = true;
        }

        private void CloseVoiceNotice()
        {
            _voiceNoticeOpen = false;
            PlayerPrefs.SetInt(VoiceNoticeKey, 1);
            PlayerPrefs.Save();
        }

        // ------------------------------------------------------------ drawing

        /// <summary>The setting, where the online screens are: may watchers hear my voice?</summary>
        private void DrawVoiceShareButton(float y)
        {
            bool on = ShareVoicePref;
            Button(Box(0f, y, 460f, 30f), on ? "WATCHERS HEAR MY VOICE WHILE I TALK: ON" : "WATCHERS HEAR MY VOICE: OFF (CAPTIONS ONLY)",
                on ? NeonPalette.Bright : NeonPalette.TextDim, () => SetShareVoice(!ShareVoicePref), true, 11f);
        }

        private void DrawListen()
        {
            if (!Online || _introLeft > 0f) return;
            float halfW = HalfW, now = Time.unscaledTime;

            // N LISTENING, by both names (up above them); a coach who opted out sees that his is captions only.
            int n = _online.Listeners;
            if (n > 0)
                for (int i = 0; i < 2; i++)
                {
                    bool left = i == 0;
                    string label = $"{n} LISTENING" + (!_watching && i == _me && !_online.ShareVoice ? " · CAPTIONS ONLY" : "");
                    _canvas.Text(label, new Vector2(left ? -halfW + 40f : halfW - 40f, 522f), 10f,
                        NeonPalette.WithAlpha(NeonPalette.Teams[i], 0.9f), left ? TextAlign.Left : TextAlign.Right, 0.3f);
                }

            if (!_watching)
            {
                // ON AIR, just above the talk button, while the voice is going out.
                if (OnAir)
                {
                    float pulse = 0.7f + 0.3f * Mathf.Sin(now * 8f);
                    Rect r = new Rect(-halfW + 40f, -446f, 130f, 30f);
                    _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.Red, 0.35f * pulse));
                    _canvas.Rect(r.min, r.max, 2f, NeonPalette.WithAlpha(NeonPalette.Red, pulse), 0.9f);
                    _canvas.FillCircle(new Vector2(r.xMin + 16f, r.center.y), 6f, NeonPalette.WithAlpha(NeonPalette.Red, pulse), 12);
                    _canvas.Text("ON AIR", new Vector2(r.xMin + 30f, r.center.y - 6f), 13f, NeonPalette.Bright, TextAlign.Left, 0.6f);
                }
                if (_voiceNoticeOpen) DrawVoiceNotice();
                return;
            }

            // A watcher: the LISTEN IN toggle (where a coach's talk button is), and the captions while it's on.
            bool listening = _online.Listening;
            Rect b = new Rect(-halfW + 40f, -530f, 260f, 74f);
            Button(b, "", listening ? NeonPalette.Amber : NeonPalette.Bright, ToggleListen, true, 16f, listening);
            _canvas.FillCircle(new Vector2(b.xMin + 32f, b.center.y), 9f, NeonPalette.WithAlpha(listening ? NeonPalette.Amber : NeonPalette.TextDim, 1f), 14);
            _canvas.Text(listening ? "LISTENING IN" : "LISTEN IN", new Vector2(b.xMin + 56f, b.center.y + 2f), 16f, listening ? NeonPalette.Bright : NeonPalette.Amber, TextAlign.Left, 0.5f);
            _canvas.Text(listening ? "CLICK TO STOP" : "HEAR BOTH CORNERS LIVE", new Vector2(b.xMin + 56f, b.center.y - 20f), 9f, NeonPalette.TextDim, TextAlign.Left, 0f);
            if (!listening) return;
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                Color team = NeonPalette.Teams[i];
                float x = left ? -halfW + 40f : halfW - 40f;
                TextAlign align = left ? TextAlign.Left : TextAlign.Right;
                bool talking = now - _voiceAt[i] < 0.35f;
                string head = (i == 0 ? "RED CORNER" : "BLUE CORNER") + (talking ? "  · LIVE" : "");
                _canvas.Text(head, new Vector2(x, -398f), 10f, NeonPalette.WithAlpha(team, talking ? 1f : 0.7f), align, talking ? 0.6f : 0.2f);
                float fade = Mathf.Clamp01((_captionUntil[i] - now) / 0.6f);
                if (fade > 0f && _caption[i].Length > 0)
                    _canvas.Text(_caption[i], new Vector2(x, -420f), 12f, NeonPalette.WithAlpha(team, fade), align, 0.3f * fade);
            }
        }

        /// <summary>The one-time notice, the first time someone coaches an online fight.</summary>
        private void DrawVoiceNotice()
        {
            float w = 760f, h = 200f;
            Vector2 min = new Vector2(-w * 0.5f, -h * 0.5f), max = new Vector2(w * 0.5f, h * 0.5f);
            HitArea(new Rect(-HalfW, -540f, HalfW * 2f, 1080f), () => { }); // clicks stop here, not on the fight behind
            _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.PanelFill.linear, 0.97f));
            _canvas.Rect(min, max, 2f, NeonPalette.Amber, 0.6f);
            _canvas.Text("WATCHERS CAN HEAR YOUR VOICE", new Vector2(0f, 50f), 20f, NeonPalette.Amber, TextAlign.Center, 0.6f);
            _canvas.Text("WATCHERS CAN HEAR YOUR VOICE WHILE YOU HOLD THE TALK BUTTON. TURN IT OFF IN SETTINGS.", new Vector2(0f, 12f), 12f, NeonPalette.Bright, TextAlign.Center, 0.2f);
            _canvas.Text("(THE SETTING IS IN THE ONLINE ROOM. OFF, THEY GET YOUR WORDS AS CAPTIONS.)", new Vector2(0f, -12f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            ButtonRow(0f, -60f, 36f, 14f,
                ("GOT IT", NeonPalette.Amber, (Action)CloseVoiceNotice, 160f),
                ("TURN IT OFF", NeonPalette.Bright, (Action)(() => { SetShareVoice(false); CloseVoiceNotice(); }), 180f));
        }
    }
}
