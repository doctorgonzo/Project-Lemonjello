using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.PunchWire;
using Coachbots.Viewer;
using UnityEngine;
using Joint = Coachbots.PunchWire.Joint;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Impact (designer 2026-12-18: "the hits land with about as much impact as a wet fart ... we desperately need to
    /// juice up Punch!"). All four of the designer's picks, at the "punchy" setting: clearly felt on every clean shot
    /// and saved up for the big ones.
    ///
    /// Hit-stop: the fight freezes for a few hundredths of a second when a punch lands. Shake: the camera jolts.
    /// Bursts: sparks, a shock ring and sweat at the point of contact (drawn by the scene). Slow motion and a punch-in
    /// for haymakers, stuns and knockdowns, with a flash across the screen. The fighters' own reactions (the head snap,
    /// the fold, the step back) are in WireRig. Everything scales with the damage done; a watcher online gets the
    /// freeze and slow motion on the picture only, since the server runs that fight.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private PunchMatch _juiceMatch;
        private int _juiceSeen;
        private float _hitStop, _slowLeft, _slowTotal, _slowScale = 1f, _trauma, _zoom, _zoomTarget, _zoomHold, _screenFlash;
        private Color _screenFlashColour = Color.white;

        /// <summary>A punch's damage as 0 (a touch) to 1 (as hard as they come).</summary>
        private static float Power(float damage) => Mathf.Clamp01(damage / 3.4f);

        /// <summary>What the fight's clock is multiplied by this frame: 0 in a hit-stop, a fraction in slow motion.</summary>
        private float JuiceTime(float realDt)
        {
            if (_hitStop > 0f) { _hitStop -= realDt; return 0f; }
            if (_slowLeft > 0f)
            {
                _slowLeft -= realDt;
                // Ease back to full speed over the last quarter.
                float back = Mathf.Clamp01(1f - _slowLeft / Mathf.Max(0.01f, _slowTotal * 0.25f));
                return Mathf.Lerp(_slowScale, 1f, back * back);
            }
            return 1f;
        }

        private const float J = WireScene.Juice;

        private void Stop(float seconds) => _hitStop = Mathf.Max(_hitStop, seconds * J / Mathf.Max(1f, _speed));

        private void Slow(float seconds, float scale)
        {
            seconds *= J;
            if (seconds < _slowLeft && scale >= _slowScale) return;
            _slowLeft = _slowTotal = seconds; _slowScale = scale;
        }

        private void ZoomIn(float amount, float hold) { _zoomTarget = Mathf.Max(_zoomTarget, amount); _zoomHold = Mathf.Max(_zoomHold, hold * J); }

        private void Flash(Color colour, float amount) { amount = Mathf.Min(1f, amount * J); if (amount > _screenFlash) { _screenFlash = amount; _screenFlashColour = colour; } }

        /// <summary>Reads the fight's new events and sets off what each deserves. Called once a frame, after the sim.</summary>
        private void JuiceEvents()
        {
            if (_match == null) return;
            if (_juiceMatch != _match || _juiceSeen > _match.Events.Count)
            {
                _juiceMatch = _match; _juiceSeen = _match.Events.Count;
                _hitStop = _slowLeft = _trauma = _zoom = _zoomTarget = _zoomHold = _screenFlash = 0f;
            }
            if (_screen != Screen.Fight || _rigs == null) { _juiceSeen = _match.Events.Count; return; }
            for (; _juiceSeen < _match.Events.Count; _juiceSeen++)
            {
                PunchEvent e = _match.Events[_juiceSeen];
                switch (e.Type)
                {
                    case PunchEventType.Landed:
                    {
                        float p = Power(e.Value);
                        bool head = _match.Config.Punch(e.Punch).Zone == Zone.Head;
                        WireRig victim = _rigs[1 - e.Fighter], puncher = _rigs[e.Fighter];
                        Stop(0.018f + 0.075f * p);
                        _trauma = Mathf.Min(1f, _trauma + (0.14f + 0.5f * p) * J);
                        // The camera tightens on the big ones (designer 2026-12-18), further the harder it lands.
                        if (p > 0.4f) ZoomIn(0.3f + 0.6f * (p - 0.4f) / 0.6f, 0.22f);
                        V3 at = victim.World[(int)(head ? Joint.Head : Joint.Chest)];
                        V3 away = new V3(at.X - puncher.Position.X, 0f, at.Z - puncher.Position.Z).Normalized;
                        _scene.Burst(at, away, p, head, _scene.Style.Fighters[e.Fighter]);
                        // A deep thump under the big ones.
                        if (p > 0.35f) SfxPitched(SfxId.PunchBody, (0.35f + 0.7f * p) * J, 0.55f);
                        break;
                    }
                    case PunchEventType.HaymakerLanded:
                        Stop(0.13f);
                        Slow(0.55f, 0.3f);
                        ZoomIn(0.8f, 0.5f);
                        _trauma = 1f;
                        Flash(Color.white, 0.35f);
                        break;
                    case PunchEventType.Stunned:
                        Slow(0.4f, 0.45f);
                        ZoomIn(0.55f, 0.4f);
                        Flash(NeonPalette.Amber, 0.18f);
                        break;
                    case PunchEventType.Knockdown:
                        Stop(0.16f);
                        Slow(1.1f, 0.25f);
                        ZoomIn(1f, 1f);
                        _trauma = 1f;
                        Flash(Color.white, 0.6f);
                        break;
                    case PunchEventType.KnockOut:
                    case PunchEventType.TechnicalKnockOut:
                        Slow(1.4f, 0.3f);
                        ZoomIn(1f, 1.4f);
                        break;
                    case PunchEventType.Blocked:
                    case PunchEventType.Parried:
                    {
                        // On the gloves: a small spark, a small jolt, no freeze.
                        WireRig blocker = _rigs[e.Fighter], other = _rigs[1 - e.Fighter];
                        V3 at = V3.Lerp(blocker.World[(int)Joint.GloveL], blocker.World[(int)Joint.GloveR], 0.5f);
                        V3 away = new V3(at.X - other.Position.X, 0f, at.Z - other.Position.Z).Normalized;
                        _scene.Burst(at, away, e.Type == PunchEventType.Parried ? 0.3f : 0.12f, false, _scene.Style.Flash, sparksOnly: true);
                        _trauma = Mathf.Min(1f, _trauma + 0.07f * J);
                        break;
                    }
                }
            }
        }

        /// <summary>Every frame, in real seconds: the shake dies away, the punch-in eases, and the scene is told.</summary>
        private void UpdateJuice(float realDt)
        {
            _trauma = Mathf.Max(0f, _trauma - realDt * 1.9f);
            if (_zoomHold > 0f) _zoomHold -= realDt; else _zoomTarget = 0f;
            _zoom = Mathf.Lerp(_zoom, _zoomTarget, 1f - Mathf.Exp(-realDt * (_zoomTarget > _zoom ? 14f : 3.5f)));
            _screenFlash = Mathf.Max(0f, _screenFlash - realDt * 2.6f);
            bool live = _screen == Screen.Fight && !_inCorner;
            _scene.Shake = live ? _trauma * _trauma : 0f;
            _scene.Zoom = live ? _zoom : 0f;
            _scene.RealDt = _paused ? 0f : realDt;
        }

        /// <summary>The flash across the whole picture, under the HUD.</summary>
        private void DrawJuice()
        {
            if (_screenFlash <= 0.01f || _screen != Screen.Fight) return;
            _canvas.FillRect(new Vector2(-HalfW, -540f), new Vector2(HalfW, 540f), NeonPalette.WithAlpha(_screenFlashColour, _screenFlash * 0.55f));
        }
    }
}
