using System;
using System.Collections.Generic;
using Coachbots.Net;
using Coachbots.Salvo;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// SALVO's sound: every effect is synthesized once at start (no audio files), then played as one-shots. F10 mutes,
    /// remembered between runs.
    /// </summary>
    public sealed partial class SalvoViewer
    {
        private const int Rate = 44100;
        private const string MutePref = "salvo.mute";

        private enum Sfx { Launch, BlastSmall, BlastBig, BlastHuge, Thud, Pop, Tick, Buzzer, Blip, Click, Cash, Win, Lose }

        private AudioSource _audio;
        private AudioClip[] _clips;
        private readonly float[] _lastPlayed = new float[Enum.GetValues(typeof(Sfx)).Length];
        private int _playedThisFrame;

        // What the sound has already reacted to.
        private SalvoGame _soundGame;
        private SalvoRoomPhase _soundPhase;
        private int _soundTick = -1, _soundReplies, _soundMoney = -1;

        private void InitSound()
        {
            if (FindAnyObjectByType<AudioListener>() == null) _cam.gameObject.AddComponent<AudioListener>();
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            _audio.mute = PlayerPrefs.GetInt(MutePref, 0) == 1;
            var rng = new System.Random(1);
            _clips = new AudioClip[_lastPlayed.Length];
            _clips[(int)Sfx.Launch] = Make("launch", 0.3f, (t, n) => 0.9f * Mathf.Sin(2f * Mathf.PI * Sweep(t, 150f, 45f, 0.3f)) * Env(t, 0.004f, 0.09f) + 0.5f * n * Env(t, 0.001f, 0.035f), rng, 0.25f);
            _clips[(int)Sfx.BlastSmall] = MakeBlast("blast-s", 0.55f, 0.13f, 0.12f, rng);
            _clips[(int)Sfx.BlastBig] = MakeBlast("blast-b", 0.95f, 0.24f, 0.07f, rng);
            _clips[(int)Sfx.BlastHuge] = MakeBlast("blast-h", 1.8f, 0.5f, 0.035f, rng);
            _clips[(int)Sfx.Thud] = Make("thud", 0.3f, (t, n) => 0.8f * n * Env(t, 0.003f, 0.08f) + 0.6f * Mathf.Sin(2f * Mathf.PI * 70f * t) * Env(t, 0.002f, 0.07f), rng, 0.04f);
            _clips[(int)Sfx.Pop] = Make("pop", 0.12f, (t, n) => 0.6f * n * Env(t, 0.001f, 0.02f) + 0.4f * Mathf.Sin(2f * Mathf.PI * 700f * t) * Env(t, 0.001f, 0.03f), rng, 0.5f);
            _clips[(int)Sfx.Tick] = Make("tick", 0.06f, (t, n) => 0.7f * Mathf.Sin(2f * Mathf.PI * 1500f * t) * Env(t, 0.001f, 0.012f), rng);
            _clips[(int)Sfx.Buzzer] = Make("buzzer", 0.4f, (t, n) => 0.35f * Square(220f * t) * Env(t, 0.005f, 0.3f, 0.4f), rng);
            _clips[(int)Sfx.Blip] = Make("blip", 0.2f, (t, n) => 0.4f * Mathf.Sin(2f * Mathf.PI * (t < 0.08f ? 1200f : 1600f) * t) * Env(t, 0.003f, 0.15f, 0.2f) + 0.08f * n, rng, 0.6f);
            _clips[(int)Sfx.Click] = Make("click", 0.03f, (t, n) => 0.5f * Mathf.Sin(2f * Mathf.PI * 2000f * t) * Env(t, 0.0005f, 0.006f), rng);
            _clips[(int)Sfx.Cash] = Make("cash", 0.3f, (t, n) => 0.4f * Mathf.Sin(2f * Mathf.PI * (t < 0.09f ? 1320f : 1760f) * t) * Env(t, 0.002f, 0.12f, 0.3f), rng);
            _clips[(int)Sfx.Win] = Make("win", 0.6f, (t, n) => 0.4f * Mathf.Sin(2f * Mathf.PI * Notes(t, 523f, 659f, 784f) * t) * Env(t, 0.005f, 0.3f, 0.6f), rng);
            _clips[(int)Sfx.Lose] = Make("lose", 0.7f, (t, n) => 0.4f * Mathf.Sin(2f * Mathf.PI * Notes(t, 392f, 330f, 262f) * t) * Env(t, 0.005f, 0.35f, 0.7f), rng);
        }

        private void ToggleMute()
        {
            _audio.mute = !_audio.mute;
            PlayerPrefs.SetInt(MutePref, _audio.mute ? 1 : 0);
            Hint(_audio.mute ? "SOUND OFF (F10)" : "SOUND ON (F10)");
        }

        private void Play(Sfx s, float volume = 1f)
        {
            if (_audio == null || _audio.mute) return;
            // A caught-up volley can raise dozens of events in one frame: a few sounds, and each one no faster than 25 a second.
            if (_playedThisFrame >= 4 || Now - _lastPlayed[(int)s] < 0.04f) return;
            _playedThisFrame++;
            _lastPlayed[(int)s] = Now;
            _audio.PlayOneShot(_clips[(int)s], volume);
        }

        /// <summary>A blast's sound, by its radius (basic and bomblets small, heavy big, nuke huge).</summary>
        private void PlayBlast(float radius)
        {
            if (radius < 50f) Play(Sfx.BlastSmall, 0.8f);
            else if (radius < 120f) Play(Sfx.BlastBig, 0.9f);
            else Play(Sfx.BlastHuge);
        }

        /// <summary>The sounds that come from the game's state rather than its events: clock, radio, shop, the result.</summary>
        private void UpdateSound()
        {
            _playedThisFrame = 0;
            if (_game != _soundGame)
            {
                _soundGame = _game;
                _soundPhase = _game?.State.Phase ?? SalvoRoomPhase.Waiting;
                _soundTick = -1; _soundReplies = _game?.RadioReplies ?? 0; _soundMoney = -1;
            }
            if (_game == null || _screen != Screen.Play) return;
            SalvoStateInfo s = _game.State;
            if (s.Phase == SalvoRoomPhase.Clock)
            {
                int left = Mathf.CeilToInt(ClockLeft);
                if (left != _soundTick && left >= 1 && left <= 3 && _soundPhase == SalvoRoomPhase.Clock) Play(Sfx.Tick, 0.7f);
                _soundTick = left;
            }
            if (s.Phase != _soundPhase)
            {
                if (_soundPhase == SalvoRoomPhase.Clock && (s.Phase == SalvoRoomPhase.Grace || s.Phase == SalvoRoomPhase.Flying)) Play(Sfx.Buzzer, 0.6f);
                if (s.Phase == SalvoRoomPhase.Over && s.Me >= 0 && s.Me < s.Players.Length)
                {
                    int mine = s.Players[s.Me].Team < 0 ? s.Me : s.Players[s.Me].Team;
                    Play(s.Winner == mine ? Sfx.Win : Sfx.Lose);
                }
                _soundPhase = s.Phase;
            }
            if (_game.RadioReplies > _soundReplies) { Play(Sfx.Blip, 0.7f); _soundReplies = _game.RadioReplies; }
            int money = s.Me >= 0 && s.Me < s.Players.Length ? s.Players[s.Me].Money : -1;
            if (s.Phase == SalvoRoomPhase.Shop && _soundMoney >= 0 && money >= 0 && money < _soundMoney) Play(Sfx.Cash, 0.7f);
            _soundMoney = money;
        }

        // ------------------------------------------------------------ synthesis

        private static AudioClip Make(string name, float seconds, Func<float, float, float> wave, System.Random rng, float noiseLowPass = 1f)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += (white - lp) * noiseLowPass; // a one-pole low-pass: smaller = darker noise
                data[i] = Mathf.Clamp(wave(i / (float)Rate, lp), -1f, 1f);
            }
            AudioClip clip = AudioClip.Create("salvo-" + name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>A boom: dark noise with a low rumble, a sharp start and a long tail.</summary>
        private static AudioClip MakeBlast(string name, float seconds, float decay, float darkness, System.Random rng)
        {
            float rumble = 38f + darkness * 200f;
            return Make(name, seconds, (t, n) =>
                (1.6f * n * Env(t, 0.002f, decay) + 0.7f * Mathf.Sin(2f * Mathf.PI * rumble * t) * Env(t, 0.004f, decay * 0.8f)) * 0.9f, rng, darkness);
        }

        /// <summary>Attack, then exponential decay with the given time constant, cut off at an optional end.</summary>
        private static float Env(float t, float attack, float decay, float end = 0f)
        {
            float a = t < attack ? t / attack : Mathf.Exp(-(t - attack) / decay);
            if (end > 0f && t > end * 0.85f) a *= Mathf.Clamp01((end - t) / (end * 0.15f));
            return a;
        }

        /// <summary>The phase of a sine sweeping from f0 to f1 over the given time (integrated, so it doesn't click).</summary>
        private static float Sweep(float t, float f0, float f1, float over)
        {
            float k = (f1 - f0) / over;
            return f0 * t + 0.5f * k * t * t;
        }

        private static float Square(float phase) => (phase - Mathf.Floor(phase)) < 0.5f ? 1f : -1f;

        private static float Notes(float t, float a, float b, float c) => t < 0.13f ? a : t < 0.26f ? b : c;
    }
}
