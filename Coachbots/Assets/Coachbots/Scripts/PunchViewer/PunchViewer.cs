using System.Collections.Generic;
using Coachbots.Punch;
using Coachbots.PunchWire;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch!'s scene, phase 2 (designer, 2026-12-17): a live fight seen from behind the player's fighter, with
    /// pseudo-3D wireframe boxers (hidden lines removed on the opponent; the player's own fighter a see-through ghost),
    /// the ring and a crowd. Orders come from number keys for now (game plans), so fights can be judged by eye before
    /// the HUD (phase 3), typed orders (phase 4) and voice (phase 5).
    ///
    /// Drawing: one canvas on an alpha-blended material (so a face filled with the background really hides what's
    /// behind it), bloom on the camera for the neon glow, and the text through an overlay camera so it stays crisp.
    /// Canvas units are screen pixels at 1080p with (0, 0) at the centre of the screen.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class PunchViewer : MonoBehaviour
    {
        [SerializeField] private Material flatMaterial;
        [SerializeField] private float bloomIntensity = 0.9f;
        [SerializeField] private float bloomThreshold = 0.5f;

        private const int TextLayer = 5; // Unity's built-in "UI" layer
        private const float BreakSeconds = 4f;

        private Camera _cam, _textCam;
        private NeonCanvas _canvas;
        private readonly List<Vector2> _poly = new List<Vector2>(16);

        private PunchMatch _match;
        private WireRig[] _rigs;
        private readonly WireScene _scene = new WireScene();
        private readonly DrawList _list = new DrawList();
        private readonly System.Random _rng = new System.Random();
        private int _seed = 1, _plan, _opponentPlan, _eventsSeen;
        private bool _title, _paused;
        private float _accumulator, _speed = 1f, _breakLeft, _excitement;
        private string _note = "";
        private float _noteUntil;

        /// <summary>Game plans for the number keys (stand-ins for spoken orders until phases 4-5).</summary>
        private static readonly (string name, PunchOrders orders)[] Plans =
        {
            ("STEADY", new PunchOrders()),
            ("PRESSURE", new PunchOrders { Aggression = Aggression.Pressure, Range = RangePref.Inside }),
            ("WORK THE BODY", new PunchOrders { Target = Target.Body, Range = RangePref.Inside }),
            ("HIGH GUARD, JAB, OUTSIDE", new PunchOrders { Guard = Guard.High, Focus = Focus.WorkJab, Range = RangePref.Outside }),
            ("PATIENT, COUNTER THE RIGHT", new PunchOrders { Aggression = Aggression.Patient, Focus = Focus.CounterRight }),
            ("ALL OUT, BUSY", new PunchOrders { Aggression = Aggression.AllOut, Tempo = Tempo.Busy }),
            ("SURVIVE, CLINCH WHEN HURT", new PunchOrders { Aggression = Aggression.Survive, Guard = Guard.High, Focus = Focus.ClinchWhenHurt }),
            ("HANDS LOW, ELBOWS IN", new PunchOrders { Guard = Guard.Low }),
            ("GO AFTER HIS LEFT SIDE", new PunchOrders { Target = Target.LeftSide, Aggression = Aggression.Pressure }),
        };

        // ============================================================ setup

        private void Awake()
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                _cam = camGo.AddComponent<Camera>();
            }
            _cam.orthographic = true;
            _cam.orthographicSize = 540f;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = NeonPalette.Background;
            _cam.transform.position = new Vector3(0f, 0f, -10f);
            _cam.nearClipPlane = 0.1f; _cam.farClipPlane = 100f;
            UniversalAdditionalCameraData data = _cam.GetUniversalAdditionalCameraData();
            if (data != null) data.renderPostProcessing = true;
            if (FindAnyObjectByType<Volume>() == null) CreateBloom();

            Material flat = flatMaterial != null ? flatMaterial : new Material(Shader.Find("Coachbots/SalvoFlat"));
            _canvas = new NeonCanvas { HaloAlpha = 0.22f };
            var go = new GameObject("Punch Canvas");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _canvas.Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = flat;

            var textMat = new Material(Shader.Find("Coachbots/TextSdf")) { mainTexture = SdfFont.Atlas };
            var textGo = new GameObject("Punch Text") { layer = TextLayer };
            textGo.transform.SetParent(transform, false);
            textGo.AddComponent<MeshFilter>().sharedMesh = _canvas.TextMesh;
            textGo.AddComponent<MeshRenderer>().sharedMaterial = textMat;
            _cam.cullingMask &= ~(1 << TextLayer);
            var tc = new GameObject("Text Camera");
            tc.transform.SetParent(_cam.transform, false);
            _textCam = tc.AddComponent<Camera>();
            _textCam.orthographic = true;
            _textCam.orthographicSize = 540f;
            _textCam.cullingMask = 1 << TextLayer;
            _textCam.clearFlags = CameraClearFlags.Nothing;
            UniversalAdditionalCameraData td = _textCam.GetUniversalAdditionalCameraData();
            td.renderType = CameraRenderType.Overlay;
            td.renderPostProcessing = false;
            data?.cameraStack.Add(_textCam);

            _scene.Style = new WireStyle
            {
                Background = C(NeonPalette.Background), Ropes = C(NeonPalette.Border), Crowd = C(NeonPalette.Scale(NeonPalette.Border, 0.32f)),
                Floor = C(NeonPalette.GridMajor).Scaled(1.6f), Fighters = new[] { C(NeonPalette.Teams[0]), C(NeonPalette.Teams[1]) },
                Tell = C(NeonPalette.Amber), Hurt = C(NeonPalette.Red), Flash = C(NeonPalette.Bright),
            };
        }

        private void CreateBloom()
        {
            var go = new GameObject("Punch Bloom");
            go.transform.SetParent(transform, false);
            Volume v = go.AddComponent<Volume>();
            v.isGlobal = true;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(bloomIntensity);
            bloom.threshold.Override(bloomThreshold);
            bloom.scatter.Override(0.65f);
            bloom.highQualityFiltering.Override(true);
            v.sharedProfile = profile;
        }

        private static Rgba C(Color c) => new Rgba(c.r, c.g, c.b, c.a);
        private static Color U(Rgba c) => new Color(c.R, c.G, c.B, c.A);

        private void Start() => NewFight();

        private void NewFight()
        {
            _seed = _rng.Next(1, int.MaxValue);
            _opponentPlan = _rng.Next(Plans.Length);
            _match = new PunchMatch(new PunchConfig(), _seed, Plans[_plan].orders, Plans[_opponentPlan].orders, _title, "YOU", "RIVAL");
            _rigs = new[] { new WireRig(0), new WireRig(1) };
            _accumulator = 0f; _eventsSeen = 0; _excitement = 0.2f; _breakLeft = BreakSeconds;
        }

        // ============================================================ loop

        private void Update()
        {
            HandleKeys();
            float dt = _paused ? 0f : Time.deltaTime * _speed;
            Advance(dt);
            foreach (WireRig r in _rigs) r.Update(_match, dt, Mathf.Clamp01(_accumulator * _match.Config.TickRate));
            CrowdNoise(dt);

            _canvas.Begin();
            float ph = Mathf.Max(1, _cam.pixelHeight);
            _canvas.PixelSize = 1080f / ph;
            _canvas.PixelOrigin = new Vector2(-_cam.pixelWidth * 0.5f * _canvas.PixelSize, -540f);
            _scene.Excitement = _excitement;
            _scene.Build(_match, _rigs, dt, _list);
            DrawList();
            DrawHud();
            _canvas.End();
        }

        private void Advance(float dt)
        {
            if (_match.IsOver) return;
            if (_match.Phase == PunchPhase.BetweenRounds)
            {
                _breakLeft -= dt;
                if (_breakLeft <= 0f)
                {
                    // The rival's corner changes the plan between rounds.
                    _opponentPlan = _rng.Next(Plans.Length);
                    _match.GiveOrders(1, Plans[_opponentPlan].orders, out _);
                    _match.StartNextRound();
                    _breakLeft = BreakSeconds;
                }
                return;
            }
            _accumulator += dt;
            float tick = _match.Config.Dt;
            int steps = 0;
            while (_accumulator >= tick && steps < 32 && _match.Phase == PunchPhase.Fighting)
            {
                _match.Step();
                _accumulator -= tick;
                steps++;
            }
        }

        private void CrowdNoise(float dt)
        {
            for (; _eventsSeen < _match.Events.Count; _eventsSeen++)
            {
                PunchEvent e = _match.Events[_eventsSeen];
                if (e.Type == PunchEventType.Landed) _excitement += 0.05f + e.Value * 0.04f;
                else if (e.Type == PunchEventType.Knockdown) _excitement = 1.2f;
                else if (e.Type == PunchEventType.KnockOut || e.Type == PunchEventType.TechnicalKnockOut) _excitement = 1.5f;
            }
            _excitement = Mathf.Max(0.15f, _excitement * Mathf.Exp(-dt * 0.9f));
        }

        private void HandleKeys()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
            for (int i = 0; i < Plans.Length; i++)
            {
                KeyControl key = k[(Key)((int)Key.Digit1 + i)];
                if (!key.wasPressedThisFrame) continue;
                if (_match.GiveOrders(0, Plans[i].orders, out string why)) { _plan = i; Note("ORDERS: " + Plans[i].name); }
                else Note("CAN'T YET: " + why.ToUpperInvariant());
            }
            if (k.spaceKey.wasPressedThisFrame) _paused = !_paused;
            if (k.fKey.wasPressedThisFrame) { _speed = _speed >= 4f ? 1f : _speed * 2f; Note($"SPEED x{_speed:0}"); }
            if (k.cKey.wasPressedThisFrame) { _scene.Mode = (CameraMode)(((int)_scene.Mode + 1) % 3); Note("CAMERA: " + _scene.Mode.ToString().ToUpperInvariant()); }
            if (k.tKey.wasPressedThisFrame) { _title = !_title; NewFight(); Note(_title ? "TITLE FIGHT: 5 ROUNDS" : "3 ROUNDS"); }
            if (k.nKey.wasPressedThisFrame) { NewFight(); Note("NEW FIGHT"); }
            if (k.escapeKey.wasPressedThisFrame) PunchLaunch.BackToArena();
        }

        private void Note(string s) { _note = s; _noteUntil = Time.unscaledTime + 2.2f; }

        // ============================================================ drawing

        private void DrawList()
        {
            List<P2> pts = _list.Points;
            foreach (DrawItem it in _list.Items)
            {
                Color stroke = U(it.Stroke);
                switch (it.Kind)
                {
                    case DrawKind.Line:
                        _canvas.Line(V(pts[it.Start]), V(pts[it.Start + 1]), it.Width, stroke, it.Depth > 900f ? 0f : 0.6f);
                        break;
                    case DrawKind.Circle:
                        // Width 0 = a solid dot (the crowd).
                        if (it.Width <= 0f) _canvas.FillCircle(V(pts[it.Start]), it.Radius, stroke, 8);
                        else _canvas.Circle(V(pts[it.Start]), it.Radius, it.Width, stroke, 0.3f, 10);
                        break;
                    default:
                        _poly.Clear();
                        for (int k = 0; k < it.Count; k++) _poly.Add(V(pts[it.Start + k]));
                        if (it.Fill.A > 0f) _canvas.FillPolygon(_poly, U(it.Fill));
                        _canvas.Polyline(_poly, true, it.Width, stroke, it.Fill.A > 0f ? 0.9f : 0.4f);
                        break;
                }
            }
        }

        private static Vector2 V(P2 p) => new Vector2(p.X, p.Y);

        /// <summary>A bare readout until the real HUD (phase 3): clock, both fighters' health and stamina, the plan, the keys.</summary>
        private void DrawHud()
        {
            float halfW = 540f * _cam.aspect;
            PunchConfig cfg = _match.Config;
            int left = Mathf.Max(0, cfg.RoundTicks - _match.RoundTick) / cfg.TickRate;
            string clock = _match.Phase == PunchPhase.BetweenRounds ? $"BETWEEN ROUNDS  ·  {Mathf.CeilToInt(_breakLeft)}" : $"ROUND {_match.Round}/{_match.RoundsTotal}  ·  {left / 60}:{left % 60:00}";
            _canvas.Text("PUNCH!", new Vector2(0f, 500f), 22f, NeonPalette.Amber, TextAlign.Center, 1f);
            _canvas.Text(clock, new Vector2(0f, 468f), 13f, NeonPalette.Bright, TextAlign.Center, 0.4f);

            Bars(_match.Fighters[0], new Vector2(-halfW + 40f, 490f), NeonPalette.Teams[0], TextAlign.Left);
            Bars(_match.Fighters[1], new Vector2(halfW - 40f, 490f), NeonPalette.Teams[1], TextAlign.Right);

            _canvas.Text("YOUR PLAN: " + Plans[_plan].name, new Vector2(-halfW + 40f, -440f), 12f, NeonPalette.Teams[0], TextAlign.Left, 0.4f);
            _canvas.Text("RIVAL'S PLAN: " + Plans[_opponentPlan].name, new Vector2(halfW - 40f, -440f), 12f, NeonPalette.Teams[1], TextAlign.Right, 0.4f);
            string keys = "";
            for (int i = 0; i < Plans.Length; i++) keys += (i > 0 ? "   " : "") + (i + 1) + " " + Plans[i].name;
            _canvas.Text(keys, new Vector2(0f, -480f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            _canvas.Text($"SPACE PAUSE  ·  F SPEED x{_speed:0}  ·  C CAMERA  ·  T TITLE FIGHT  ·  N NEW FIGHT  ·  ESC BACK", new Vector2(0f, -505f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);

            if (_paused) _canvas.Text("PAUSED", new Vector2(0f, 380f), 26f, NeonPalette.Bright, TextAlign.Center, 0.8f);
            if (Time.unscaledTime < _noteUntil) _canvas.Text(_note, new Vector2(0f, 420f), 14f, NeonPalette.Amber, TextAlign.Center, 0.5f);
            PunchFighter down = _match.Fighters[0].Down ? _match.Fighters[0] : _match.Fighters[1].Down ? _match.Fighters[1] : null;
            if (down != null) _canvas.Text(down.Count.ToString(), new Vector2(0f, 300f), 64f, NeonPalette.Red, TextAlign.Center, 1.2f);
            if (_match.IsOver)
            {
                _canvas.Backdrop(new Vector2(-420f, 180f), new Vector2(420f, 300f), NeonPalette.PanelFill);
                _canvas.Text(_match.Result.Reason.ToUpperInvariant(), new Vector2(0f, 250f), 20f, NeonPalette.Bright, TextAlign.Center, 0.8f);
                _canvas.Text("N  NEW FIGHT", new Vector2(0f, 205f), 11f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
        }

        private void Bars(PunchFighter f, Vector2 at, Color colour, TextAlign align)
        {
            PunchConfig cfg = _match.Config;
            const float w = 300f;
            float dir = align == TextAlign.Left ? 1f : -1f;
            _canvas.Text(f.Name, at, 14f, colour, align, 0.5f);
            void Bar(float y, float frac, Color c)
            {
                Vector2 a = at + new Vector2(0f, y), b = a + new Vector2(dir * w, 10f);
                Vector2 min = Vector2.Min(a, b), max = Vector2.Max(a, b);
                _canvas.Rect(min, max, 1.2f, NeonPalette.Scale(c, 0.5f), 0.2f);
                float filled = w * Mathf.Clamp01(frac);
                Vector2 fa = a, fb = a + new Vector2(dir * filled, 10f);
                if (filled > 1f) _canvas.FillRect(Vector2.Min(fa, fb), Vector2.Max(fa, fb), NeonPalette.WithAlpha(c, 0.85f));
            }
            Bar(-28f, f.Health / cfg.MaxHealth, colour);
            Bar(-46f, f.Stamina / cfg.MaxStamina, NeonPalette.Energy);
        }
    }
}
