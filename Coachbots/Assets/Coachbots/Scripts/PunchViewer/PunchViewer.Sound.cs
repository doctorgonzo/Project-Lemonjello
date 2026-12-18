using System.Collections.Generic;
using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch!'s sound and commentary (phase 8): the ring bell (start and end of every round, three for the finish),
    /// leather landing on heads and bodies, gloves on gloves, and a crowd that murmurs and roars with the fight. A
    /// ringside commentary line under the clock. Sounds follow the game's SOUND volume.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private const int SfxRate = 44100;
        private AudioSource _sfxOut, _crowdOut;
        private readonly Dictionary<SfxId, AudioClip> _sfx = new Dictionary<SfxId, AudioClip>();
        private float _soundVolume = 0.8f, _bellAt = -1f;
        private int _bellsLeft;
        private PunchCommentary _commentary;
        private float _commentaryUntil;

        private void SetUpSound()
        {
            _soundVolume = PlayerPrefs.GetFloat("audio.sound", 0.8f);
            _sfxOut = gameObject.AddComponent<AudioSource>();
            _sfxOut.playOnAwake = false;
            foreach (SfxId id in new[] { SfxId.Bell, SfxId.PunchHead, SfxId.PunchBody, SfxId.PunchBlock, SfxId.Confirm, SfxId.Focus })
            {
                float[] data = SfxBank.Render(id, SfxRate);
                AudioClip c = AudioClip.Create("punch-" + id, data.Length, 1, SfxRate, false);
                c.SetData(data, 0);
                _sfx[id] = c;
            }
            float[] bed = CrowdBed.Make(SfxRate, 6f, 7);
            AudioClip crowd = AudioClip.Create("punch-crowd", bed.Length, 1, SfxRate, false);
            crowd.SetData(bed, 0);
            _crowdOut = gameObject.AddComponent<AudioSource>();
            _crowdOut.clip = crowd;
            _crowdOut.loop = true;
            _crowdOut.volume = 0f;
            _crowdOut.Play();
            SetUpMusic();
        }

        private AudioSource _sfxPitched;

        /// <summary>A sound at another pitch (its own source, so the rest stay at 1).</summary>
        private void SfxPitched(SfxId id, float gain, float pitch)
        {
            if (_sfxOut == null || !_sfx.TryGetValue(id, out AudioClip c)) return;
            if (_sfxPitched == null) { _sfxPitched = gameObject.AddComponent<AudioSource>(); _sfxPitched.playOnAwake = false; }
            _sfxPitched.pitch = pitch;
            _sfxPitched.PlayOneShot(c, Mathf.Clamp01(SfxBank.Level(id) * gain * _soundVolume * 1.6f));
        }

        private void Sfx(SfxId id, float gain = 1f)
        {
            if (_sfxOut == null || !_sfx.TryGetValue(id, out AudioClip c)) return;
            _sfxOut.PlayOneShot(c, Mathf.Clamp01(SfxBank.Level(id) * gain * _soundVolume * 1.6f));
        }

        /// <summary>Rings the bell <paramref name="times"/> times, a beat apart.</summary>
        private void RingBell(int times = 1)
        {
            _bellsLeft = times;
            _bellAt = Time.unscaledTime;
        }

        /// <summary>The fight's sounds from an event (called as the view reads each new event).</summary>
        private void SoundFor(PunchEvent e)
        {
            switch (e.Type)
            {
                case PunchEventType.Landed:
                    bool body = e.Punch == PunchType.LeadBodyHook || e.Punch == PunchType.RearBodyHook;
                    Sfx(body ? SfxId.PunchBody : SfxId.PunchHead, Mathf.Clamp(0.45f + e.Value * 0.22f, 0.4f, 1.3f));
                    break;
                case PunchEventType.Blocked:
                    Sfx(SfxId.PunchBlock, 0.8f);
                    break;
                // Phase 9: a parry is a sharp tock, higher than a block; a haymaker a deep, heavy thump.
                case PunchEventType.Parried:
                    SfxPitched(SfxId.PunchBlock, 1f, 1.45f);
                    break;
                case PunchEventType.HaymakerLanded:
                    SfxPitched(SfxId.PunchHead, 1.2f, 0.72f);
                    break;
                case PunchEventType.Stunned:
                    SfxPitched(SfxId.Bell, 0.35f, 2.3f); // a ring in the ears
                    break;
                case PunchEventType.RoundEnd:
                    RingBell(1);
                    break;
                case PunchEventType.KnockOut:
                case PunchEventType.TechnicalKnockOut:
                case PunchEventType.Disqualified:
                case PunchEventType.RefStoppage:
                    RingBell(3);
                    break;
                // Phase 10: a foul lands dull and low; the ref's time out is a single bell.
                case PunchEventType.Foul when (FoulKind)(int)e.Value == FoulKind.Headbutt:
                    SfxPitched(SfxId.PunchHead, 1f, 0.6f);
                    break;
                case PunchEventType.HeadClash:
                    SfxPitched(SfxId.PunchHead, 0.9f, 0.55f);
                    break;
                case PunchEventType.PointDeducted:
                    SfxPitched(SfxId.Bell, 0.5f, 0.7f);
                    break;
            }
        }

        private void UpdateSound()
        {
            if (_bellsLeft > 0 && _bellAt >= 0f && Time.unscaledTime >= _bellAt)
            {
                Sfx(SfxId.Bell);
                _bellsLeft--;
                _bellAt = _bellsLeft > 0 ? Time.unscaledTime + 0.42f : -1f;
            }

            // The crowd: a murmur in the menu and the corner, louder and brighter as the fight heats up.
            if (_crowdOut != null)
            {
                float heat = _screen == Screen.Fight && _match != null ? _match.Crowd.Heat : 0f; // phase 12: the house's own temperature
                float target = _screen == Screen.Menu ? 0.05f : InBreak ? 0.09f + 0.08f * heat : 0.1f + 0.32f * Mathf.Clamp01(Mathf.Max(_excitement / 1.2f, heat));
                if (_paused) target *= 0.4f;
                _crowdOut.volume = Mathf.MoveTowards(_crowdOut.volume, target * _soundVolume * CrowdVolume * CrowdDuck, Time.unscaledDeltaTime * 0.8f);
                _crowdOut.pitch = Mathf.MoveTowards(_crowdOut.pitch, 0.95f + 0.12f * Mathf.Clamp01(_excitement), Time.unscaledDeltaTime * 0.5f);
            }

            UpdateCrowdSound();
            UpdateMusic();

            if (_commentary != null && _screen == Screen.Fight && _introLeft <= 0f && _commentary.Update(_match))
                _commentaryUntil = Time.unscaledTime + 4f;
        }

        private void DrawCommentary()
        {
            if (_commentary == null || _commentary.Line == null || InBreak || _introLeft > 0f) return;
            float left = _commentaryUntil - Time.unscaledTime;
            if (left <= 0f) return;
            float a = Mathf.Clamp01(left / 0.6f);
            _canvas.Text(_commentary.Line, new Vector2(0f, 404f), 12f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.85f * a), TextAlign.Center, 0.3f * a);
        }
    }
}
