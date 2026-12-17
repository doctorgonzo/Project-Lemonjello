using Coachbots.Salvo;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// The follow camera: while shells fly, the battlefield zooms (up to <see cref="MaxZoom"/>) to frame every shell in
    /// the air and the blasts they just made, then eases back to the whole map. Only the battlefield moves: the sky, the
    /// clock and the panels stay put. F9 turns it off, remembered between runs.
    /// </summary>
    public sealed partial class SalvoViewer
    {
        private const float MaxZoom = 1.8f;
        private const float FramePad = 170f;
        private const float HoldAfter = 0.8f;   // seconds to keep the framing after the last shell lands
        private const string FollowPref = "salvo.follow";

        private float _camZoom = 1f;
        private Vector2 _camCentre = new Vector2(MapW * 0.5f, MapH * 0.5f);
        private Rect _camLastFrame;
        private float _camLastSeen = -10f;
        private bool _follow = true;

        private void InitCamera() => _follow = PlayerPrefs.GetInt(FollowPref, 1) == 1;

        private void ToggleFollow()
        {
            _follow = !_follow;
            PlayerPrefs.SetInt(FollowPref, _follow ? 1 : 0);
            Hint(_follow ? "CAMERA FOLLOWS THE SHELLS (F9)" : "CAMERA SHOWS THE WHOLE MAP (F9)");
        }

        private void ResetCamera()
        {
            _camZoom = 1f;
            _camCentre = new Vector2(MapW * 0.5f, MapH * 0.5f);
            _camLastSeen = -10f;
        }

        /// <summary>Moves the camera a frame towards what it should show now.</summary>
        private void UpdateFollow(SalvoMatch m)
        {
            float targetZoom = 1f;
            Vector2 targetCentre = new Vector2(MapW * 0.5f, MapH * 0.5f);
            if (_follow && FrameNow(m, out Rect box))
            {
                _camLastFrame = box;
                _camLastSeen = Now;
            }
            if (_follow && Now - _camLastSeen < HoldAfter)
            {
                Rect b = _camLastFrame;
                // Pad, then grow the short side to the map's shape so the zoom is the same both ways.
                float w = Mathf.Max(b.width + FramePad * 2f, MapW / MaxZoom), h = Mathf.Max(b.height + FramePad * 2f, MapH / MaxZoom);
                float aspect = (float)MapW / MapH;
                if (w / h > aspect) h = w / aspect; else w = h * aspect;
                targetZoom = Mathf.Clamp(MapW / w, 1f, MaxZoom);
                targetCentre = b.center;
            }
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f);
            _camZoom = Mathf.Lerp(_camZoom, targetZoom, k);
            _camCentre = Vector2.Lerp(_camCentre, targetCentre, k);
            _camCentre = ClampCentre(_camCentre, _camZoom);
        }

        /// <summary>The box around every shell in the air and blasts under half a second old; false if there are none.</summary>
        private bool FrameNow(SalvoMatch m, out Rect box)
        {
            bool any = false;
            float x0 = 0f, y0 = 0f, x1 = 0f, y1 = 0f;
            void Grow(Vector2 p)
            {
                if (!any) { x0 = x1 = p.x; y0 = y1 = p.y; any = true; return; }
                x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
            }
            foreach (SalvoShell s in m.Shells) Grow(V(s.Position));
            foreach (Fx f in _fx) if (f.Kind == FxKind.Blast && Now - f.Start < 0.5f) Grow(f.At);
            box = Rect.MinMaxRect(x0, y0, x1, y1);
            return any;
        }

        /// <summary>Keeps the zoomed view inside the map: no empty space past its edges or under the ground.</summary>
        private static Vector2 ClampCentre(Vector2 c, float zoom)
        {
            float hw = MapW * 0.5f / zoom, hh = MapH * 0.5f / zoom;
            return new Vector2(Mathf.Clamp(c.x, hw, MapW - hw), Mathf.Clamp(c.y, hh, MapH - hh));
        }

        /// <summary>Draws what follows in the camera's frame: world point C lands at the middle of the field.</summary>
        private void PushCamera() =>
            _world.PushTransform(new Vector2(MapW * 0.5f, MapH * 0.5f) - _camCentre * _camZoom, 0f, _camZoom);
    }
}
