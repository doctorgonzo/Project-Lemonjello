using System;
using System.Text;
using Coachbots.Net;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
using UnityEngine.Windows.Speech;
#endif

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// Spoken orders, the same listening as the arena and Punch!: hold TAB (letters always go to the order box, so it
    /// can't be V here) or the TALK button, say it, let go. The game's own listening (LocalEar) does the work where the
    /// player turned it on, Windows dictation otherwise. While the player talks, the volley doesn't fire early; still
    /// talking at the buzzer counts as letting go, and those words get a moment to arrive (SalvoOrderDesk.HoldSeconds).
    /// </summary>
    public sealed partial class SalvoViewer
    {
        private const string GunnerWords = "Artillery orders to a gunner: more power, less power, a bit higher, a lot lower, steeper, flatter, lob it, left, right, turn around, power seventy, angle forty-five, allow for the wind, same again, fire.";

        private bool _voiceHeld, _voiceFinishing, _earHeld, _talkPress, _talkByMouse, _voiceUnavailable, _sentHold;
        private readonly StringBuilder _voiceText = new StringBuilder();
        private string _voicePartial;
        private float _voiceFinishBy;
        private SalvoGame _voiceGame;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private DictationRecognizer _dictation;
#endif

        private bool Talking => _voiceHeld || _voiceFinishing;
        private bool CanTalk => _screen == Screen.Play && _overlay == Overlay.None && _game != null && _game.CanSpeak;

        private void UpdateVoice()
        {
            LocalEar.DownloadPoll();
            if (_game != _voiceGame || (Talking && _screen != Screen.Play)) { CancelVoice(); _voiceGame = _game; }
            if (_screen != Screen.Play && LocalEar.Listening) LocalEar.Close();
            // The rolling recording runs whenever an order could be given, so a clip can start before the button.
            if (LocalEar.Use && CanTalk && !LocalEar.Listening) { LocalEar.Open(out _); LocalEar.WarmUp(); }
            Keyboard k = Keyboard.current;
            bool key = k != null && k.tabKey.isPressed;
            bool press = (k != null && k.tabKey.wasPressedThisFrame) || _talkPress;
            bool mouse = _talkByMouse && Mouse.current != null && Mouse.current.leftButton.isPressed;
            if (!Talking && press && CanTalk) { _talkByMouse = _talkPress; StartVoice(); }
            else if (_voiceHeld && ((!key && !mouse) || !_game.CanSpeak)) LetGo();
            if (_voiceFinishing && Now > _voiceFinishBy) FinishVoice();
            _talkPress = false;

            bool hold = _screen == Screen.Play && _game != null && (Talking || (_game.CanSpeak && _input.Length > 0));
            if (_game != null && hold != _sentHold) { _sentHold = hold; _game.Hold(hold); }
        }

        private void StartVoice()
        {
            _voicePartial = null; _voiceText.Length = 0;
            if (LocalEar.Use)
            {
                LocalEar.Vocabulary = GunnerWords;
                if (LocalEar.Begin(out string why)) { _voiceHeld = true; _earHeld = true; }
                else Hint(why);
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
                        _voiceUnavailable = true;
                        _voiceHeld = false; _voiceFinishing = false;
                        VoiceOff();
                    };
                }
                if (_dictation.Status != SpeechSystemStatus.Running) _dictation.Start();
                _voiceHeld = true;
            }
            catch (Exception e)
            {
                Hint("VOICE UNAVAILABLE: " + e.Message.ToUpperInvariant());
                _voiceHeld = false;
            }
#else
            _voiceUnavailable = true;
            VoiceOff();
#endif
        }

        private void VoiceOff() => Hint("VOICE IS OFF IN WINDOWS: SETTINGS > PRIVACY & SECURITY > SPEECH  ·  OR PICK THE GAME'S OWN LISTENING IN OPTIONS  ·  YOU CAN STILL TYPE");

        /// <summary>The talk button came up: the last words are on their way.</summary>
        private void LetGo()
        {
            _voiceHeld = false; _talkByMouse = false;
            _voiceFinishing = true;
            _voiceFinishBy = Now + 2.5f;
            if (_earHeld)
            {
                _earHeld = false;
                _voiceFinishBy = Now + 8f; // the model can take a moment longer than dictation's last word
                LocalEar.End(words =>
                {
                    if (this == null || !_voiceFinishing) return;
                    if (!string.IsNullOrEmpty(LocalEar.Problem)) Hint(LocalEar.Problem);
                    _voiceText.Length = 0; _voiceText.Append(words); _voicePartial = null;
                    FinishVoice();
                });
                return;
            }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (_dictation != null && _dictation.Status == SpeechSystemStatus.Running) _dictation.Stop();
            else FinishVoice();
#else
            FinishVoice();
#endif
        }

        private void FinishVoice()
        {
            if (!_voiceFinishing) return;
            _voiceFinishing = false;
            string words = _voiceText.ToString().Trim();
            if (words.Length == 0 && !string.IsNullOrEmpty(_voicePartial)) words = _voicePartial.Trim();
            _voicePartial = null;
            if (words.Length == 0) { Hint("DIDN'T CATCH THAT"); return; }
            if (words.Length > MaxWords) words = words.Substring(0, MaxWords);
            SalvoRoomPhase p = _game?.State.Phase ?? SalvoRoomPhase.Waiting;
            if (p == SalvoRoomPhase.Clock || p == SalvoRoomPhase.Grace) _game.Say(words, Now);
            else Hint("TOO LATE FOR THIS VOLLEY");
        }

        /// <summary>Drops whatever is being said.</summary>
        private void CancelVoice()
        {
            if (_earHeld) LocalEar.Close();
            _voiceHeld = _voiceFinishing = _earHeld = _talkByMouse = _sentHold = false;
            _voicePartial = null; _voiceText.Length = 0;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            try { if (_dictation != null && _dictation.Status == SpeechSystemStatus.Running) _dictation.Stop(); } catch (Exception) { }
#endif
        }

        private void CloseVoice()
        {
            CancelVoice();
            LocalEar.Close();
            LocalEar.Vocabulary = null;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (_dictation != null) { try { _dictation.Dispose(); } catch (Exception) { } _dictation = null; }
#endif
        }
    }
}
