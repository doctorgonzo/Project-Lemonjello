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
    /// Punch!'s scene: the fight seen from behind the player's fighter, with pseudo-3D wireframe boxers (hidden lines
    /// removed on the opponent; the player's own fighter a see-through ghost), the ring and the crowd. This file is the
    /// setup, the frame loop and the keys; the other parts hold the HUD, the corner, the voice, the menu and so on.
    /// Orders are spoken (PunchViewer.Voice); the game plans on Alt + a number are a developer's shortcut in the editor.
    ///
    /// Drawing: one canvas on an alpha-blended material (so a face filled with the background really hides what's
    /// behind it), bloom on the camera for the neon glow, and the text through an overlay camera so it stays crisp.
    /// Canvas units are screen pixels at 1080p with (0, 0) at the centre of the screen.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed partial class PunchViewer : MonoBehaviour
    {
        [SerializeField] private Material flatMaterial;
        [SerializeField] private float bloomIntensity = 0.9f;
        [SerializeField] private float bloomThreshold = 0.5f;

        private const int TextLayer = 5; // Unity's built-in "UI" layer
        private const float IntroSeconds = 4.5f;

        private Camera _cam, _textCam;
        private NeonCanvas _canvas;
        private readonly List<Vector2> _poly = new List<Vector2>(16);

        private PunchMatch _match;
        private WireRig[] _rigs;
        private readonly WireRig _refRig = WireRig.Referee();
        private readonly WireScene _scene = new WireScene();
        private readonly DrawList _list = new DrawList();
        private readonly System.Random _rng = new System.Random();
        private int _seed = 1, _eventsSeen;
        /// <summary>Our fighter: 0 in single-player; online, our corner (red when watching).</summary>
        private int _me;
        private bool _title, _paused, _endHandled;
        private CornerLine _firstBark;
        private float _accumulator, _speed = 1f, _breakLeft, _excitement, _introLeft, _cardFlash, _roundBanner;
        private string _note = "";
        private float _noteUntil;

        /// <summary>Game plans for Alt + a number key (the editor only).</summary>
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
                Background = C(NeonPalette.Background.linear), Ropes = C(NeonPalette.Border), Crowd = C(NeonPalette.Scale(NeonPalette.Border, 0.32f)),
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

        private void Start()
        {
            NewFight();
            SetUpVoice();
            SetUpRivalVoice();
            SetUpSpectatorAudio();
            SetUpCrowdSound();
            SetUpSound();
        }

        private void NewFight()
        {
            _seed = _rng.Next(1, int.MaxValue);
            _me = 0; _scene.Player = 0;
            _match = new PunchMatch(new PunchConfig(), _seed, new PunchOrders(), new PunchOrders(), _title, "YOU", _opponent.Name, null, _opponent, PunchReferee.KindFor(_seed));
            _cpu = new PunchCpuCorner(1, _opponent, _seed);
            _match.GiveOrders(1, _cpu.PlanFor(_match, 1, out _firstBark), out _);
            ResetFightState(null, LastName(_opponent.Name));
        }

        /// <summary>
        /// Everything a fight leaves behind, cleared in one place for every way one starts: against the computer, online and
        /// the spectators' card. The match and its seed are set first. What isn't here leaks into the next fight (a pause
        /// used to, and froze it).
        /// </summary>
        private void ResetFightState(string redSign, string blueSign)
        {
            _paused = false; _speed = 1f; _accumulator = 0f;
            _introLeft = IntroSeconds; _preFightLeft = 0f; _breakLeft = _match.Config.BreakSeconds; _breakSkipped = false; _roundBanner = 0f;
            _endHandled = false; _resultAt = 0f; _showReport = false; _reportRows = null;
            _eventsSeen = 0; _excitement = 0.2f; _cardFlash = 0f;
            _rigs = new[] { new WireRig(0), new WireRig(1) };
            _scene.People = new WireCrowd(_seed, redSign, blueSign);
            ResetCrowdSound();
            _scene.CrowdShot = 0f; _cutWaiting = false; _nextCutAt = 0f;
            _cutSurges = _match.Crowd.Surges; _cutTurns = _match.Crowd.Turns; _cutFull = true;
            _commentary = new PunchCommentary(_seed); _commentaryUntil = 0f;
            _refCall = null; _refCallUntil = 0f;
            // The corner and its talk; an answer still on its way belongs to the last fight.
            _inCorner = false; _scene.Corner = false; _cornerNote = null; _talk.Clear(); _shown.Clear(); _sayQueue.Clear();
            _heard = null; _bubbleUntil = 0f; _rivalBark = ""; _rivalBarkUntil = 0f; _redBark = ""; _redBarkUntil = 0f;
            _aiRequest = null; _breakRequest = null; _aiThinking = false; _lateAi = null; _aiBasis = null; _breakBasis = null;
        }

        // ============================================================ loop

        private void Update()
        {
            UpdateOnline();
            UpdateListen(); // phase 11: listen in (the mic while the talk button's held, and the corners for watchers)
            HandlePointer();
            bool menu = _screen != Screen.Fight;
            if (_screen == Screen.Menu) { if (Keyboard.current != null) MenuKeys(Keyboard.current); }
            else if (_screen == Screen.Lobby) { if (Keyboard.current != null) LobbyKeys(Keyboard.current); }
            else { UpdateVoice(); HandleKeys(); }
            float dt = _paused || menu ? 0f : Time.deltaTime * _speed;
            if (_spectating && (FlashWaiting || InBreak)) dt = Mathf.Min(dt, Time.deltaTime); // the book and the bookie's question get real seconds
            dt *= JuiceTime(_paused || menu ? 0f : Time.unscaledDeltaTime); // hit-stop and slow motion
            if (Online) AdvanceOnline(Time.deltaTime);
            else if (_screen != Screen.Lobby || _online?.Mirror?.Match != _match) Advance(dt);
            UpdateCorner();
            UpdateSpectator();
            if (_match.IsOver && !_endHandled)
            {
                _endHandled = true;
                _resultAt = Time.unscaledTime + (_match.Result != null && _match.Result.Ending == FightEnding.Decision ? 2.4f : 3.6f);
                FightEnded();
            }
            JuiceEvents();
            UpdateJuice(Time.unscaledDeltaTime);
            _rigs[0].Other = _rigs[1]; _rigs[1].Other = _rigs[0]; // what each one's punches are aimed at
            foreach (WireRig r in _rigs) r.Update(_match, dt, Mathf.Clamp01(_accumulator * _match.Config.TickRate));
            foreach (WireRig r in _rigs) r.Connect();
            if (_match.Ref != null) _refRig.UpdateRef(_match, dt);
            CrowdNoise(dt);
            _scene.People?.Update(_match, dt);
            CrowdCut();
            UpdateSound();

            _canvas.Begin();
            ClearHits();
            float ph = Mathf.Max(1, _cam.pixelHeight);
            _canvas.PixelSize = 1080f / ph;
            // No text too small to read: 11 units, and a little more when the window is small enough to shrink them.
            SdfFont.MinHeight = Mathf.Clamp(8.3f * _canvas.PixelSize, 11f, 13f);
            _canvas.PixelOrigin = new Vector2(-_cam.pixelWidth * 0.5f * _canvas.PixelSize, -540f);
            _scene.Excitement = _excitement;
            _scene.Build(_match, _rigs, dt, _list, _match.Ref != null ? _refRig : null);
            DrawList();
            DrawJuice();
            DrawSigns();
            if (_screen == Screen.Menu) DrawMenu(); else if (_screen == Screen.Lobby) DrawLobby(); else DrawHud();
            if (_screen == Screen.Fight) DrawListen(); // phase 11: LISTEN IN, captions, ON AIR and N LISTENING
            _canvas.End();
        }

        private void Advance(float dt)
        {
            if (_match.IsOver) return;
            if (_introLeft > 0f)
            {
                _introLeft -= dt;
                if (_introLeft <= 0f) _preFightLeft = _spectating ? SpectatorBookSeconds : PreFightSeconds; // into the corner (or the book) before the first bell
                return;
            }
            if (_preFightLeft > 0f)
            {
                _preFightLeft -= dt;
                if (_preFightLeft <= 0f)
                {
                    _preFightLeft = 0f;
                    _roundBanner = 1.6f;
                    RingBell();
                    RivalBark(_firstBark);
                    if (_spectating) { RedBark(_firstBark0); BookieSays("Book's closed.", "B UH1 K S _ K L OW1 Z D"); }
                }
                return;
            }
            _roundBanner = Mathf.Max(0f, _roundBanner - dt);
            if (_match.Phase == PunchPhase.BetweenRounds)
            {
                _breakLeft -= dt;
                if (_breakLeft <= 0f)
                {
                    RivalNextRound(); // the other corner's plan, shouted across the ring
                    if (_spectating) RedNextRound();
                    _match.StartNextRound();
                    RingBell();
                    _breakLeft = _match.Config.BreakSeconds;
                    _roundBanner = 1.6f;
                }
                return;
            }
            _accumulator += dt;
            float tick = _match.Config.Dt;
            int steps = 0;
            while (_accumulator >= tick && steps < 32 && _match.Phase == PunchPhase.Fighting)
            {
                RivalCornerTick();
                if (_spectating) RedCornerTick();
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
                if (e.Type == PunchEventType.OrdersApplied && e.Fighter == _me) _cardFlash = 1f;
                SoundFor(e);
                if (e.Type == PunchEventType.Misheard && e.Fighter == _me) Reply(PunchReply.Dazed);
                RefCall(e);
                if (e.Type == PunchEventType.Stunned || e.Type == PunchEventType.HaymakerLanded) _excitement = Mathf.Max(_excitement, 0.9f);
                if (e.Type == PunchEventType.Landed) _excitement += 0.05f + e.Value * 0.04f;
                else if (e.Type == PunchEventType.Knockdown) _excitement = 1.2f;
                else if (e.Type == PunchEventType.KnockOut || e.Type == PunchEventType.TechnicalKnockOut) _excitement = 1.5f;
            }
            _excitement = Mathf.Max(0.15f, _excitement * Mathf.Exp(-dt * 0.9f));
            _cardFlash = Mathf.Max(0f, _cardFlash - Time.unscaledDeltaTime * 1.4f);
        }

        private void HandleKeys()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
#if UNITY_EDITOR
            // Developer shortcut only (the game is voice only): Alt + a number key gives that game plan.
            if (k.altKey.isPressed && CanTalk && !Online)
            for (int i = 0; i < Plans.Length; i++)
            {
                KeyControl key = k[(Key)((int)Key.Digit1 + i)];
                if (!key.wasPressedThisFrame) continue;
                if (_match.GiveOrders(_me, Plans[i].orders, out string why)) { _heard = Plans[i].name; if (_match.Phase != PunchPhase.Fighting) _cardFlash = 1f; }
                else Note("CAN'T YET: " + why.ToUpperInvariant());
            }
#endif
            if (Online)
            {
                // The server keeps the time: no pause, no speed, no rematch. Enter is READY (the bell rings once both corners are).
                if ((k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) && InBreak && !_watching)
                {
                    _online.SetReady(true);
                    Note("READY: THE BELL RINGS WHEN BOTH CORNERS ARE");
                }
                if (k.cKey.wasPressedThisFrame) { CycleCamera(); }
                if (k.rKey.wasPressedThisFrame && _match.IsOver) _showReport = !_showReport;
                if (k.escapeKey.wasPressedThisFrame) { if (_inCorner) EndCorner(); _sayQueue.Clear(); _screen = Screen.Lobby; }
                return;
            }
            if (k.spaceKey.wasPressedThisFrame) _paused = !_paused;
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
            {
                // Skip the intro, or cut the break short.
                if (_introLeft > 0f) SkipIntro();
                else if (InBreak) SkipBreak();
                else if (_match.IsOver && !ResultUp) _resultAt = 0f;
                else if (_match.IsOver && _career) StartCareerFight(); // next fight, or try again
            }
            if (k.fKey.wasPressedThisFrame) { _speed = _speed >= 4f ? 1f : _speed * 2f; Note($"SPEED x{_speed:0}"); }
            if (k.cKey.wasPressedThisFrame) { CycleCamera(); }
            if (k.rKey.wasPressedThisFrame && _match.IsOver) _showReport = !_showReport;
            if (k.nKey.wasPressedThisFrame && !_career) { NewFight(); Note("REMATCH"); }
            if (k.escapeKey.wasPressedThisFrame) ToMenu();
        }

        /// <summary>The fight's over: when the result comes up (a few seconds later, so the finish is seen). Enter or a click brings it now.</summary>
        private float _resultAt;
        private bool ResultUp => _match.IsOver && _endHandled && Time.unscaledTime >= _resultAt;

        private void SkipIntro() { _introLeft = 0.01f; _paused = false; }

        private int _cutSurges, _cutTurns;
        private bool _cutFull, _cutWaiting;
        private float _nextCutAt, _cutAngle;

        /// <summary>
        /// Phase 12: a moment on the stands (about 1.5 s) when the house swings hard (a knockdown, or nearly the whole
        /// house behind one man) or turns angry. Never mid-exchange, never on the stool, never more than one in 12 s.
        /// A knockdown is seen first: the stands wait until the man is on the canvas, the slow motion is over and the
        /// ref has reached two.
        /// </summary>
        private void CrowdCut()
        {
            PunchCrowd h = _match.Crowd;
            WireCrowd people = _scene.People;
            bool full = Mathf.Max(h.Support[0], h.Support[1]) >= 0.8f;
            bool knock = h.Surges != _cutSurges && h.SurgeCause == PunchEventType.Knockdown;
            bool fullNow = full && !_cutFull;
            bool turned = h.Turns != _cutTurns;
            _cutSurges = h.Surges; _cutTurns = h.Turns; _cutFull = full;
            if (_cutWaiting && !_paused)
            {
                PunchFighter down = _match.Fighters[0].Down ? _match.Fighters[0] : _match.Fighters[1].Down ? _match.Fighters[1] : null;
                if (down == null || _match.IsOver || _inCorner) _cutWaiting = false; // up already, or it's finished: no cut
                else if (down.Count >= 2 && _slowLeft <= 0f) CutToStands();
                return;
            }
            if (people == null || _inCorner || _introLeft > 0f || !(knock || fullNow || turned) || Time.unscaledTime < _nextCutAt) return;
            bool exchange = false;
            foreach (PunchFighter f in _match.Fighters) if (f.State == FighterState.WindUp || f.State == FighterState.Clinch) exchange = true;
            if (exchange && !knock) return;
            // Look where the swing is: the surging fighter's fans' end (or, angry, wherever).
            int side = h.SurgeSide;
            float angle = 0f;
            float best = float.MaxValue;
            for (int i = 0; i < WireCrowd.Count; i += 7)
            {
                float score = side == 0 ? people.People[i].Lean : side == 1 ? 1f - people.People[i].Lean : Mathf.Abs(people.People[i].Lean - 0.5f);
                if (score < best) { best = score; angle = WireCrowd.Angle(i); }
            }
            _cutAngle = angle;
            if (knock) _cutWaiting = true; else CutToStands();
        }

        private void CutToStands()
        {
            _cutWaiting = false;
            _scene.CrowdShot = 1.5f / Mathf.Max(1f, _speed);
            _scene.CrowdShotAngle = _cutAngle;
            _nextCutAt = Time.unscaledTime + 12f;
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
                        else _canvas.Circle(V(pts[it.Start]), it.Radius, it.Width, stroke, it.Radius > 24f ? 0.8f : 0.3f, it.Radius > 24f ? 28 : 10); // big ones are the shock rings
                        break;
                    default:
                        _poly.Clear();
                        for (int k = 0; k < it.Count; k++) _poly.Add(V(pts[it.Start + k]));
                        if (it.Fill.A > 0f) _canvas.FillPolygon(_poly, U(it.Fill));
                        _canvas.Polyline(_poly, true, it.Width, stroke, it.NoGlow ? 0f : it.Fill.A > 0f ? 0.9f : 0.4f);
                        break;
                }
            }
        }

        private static Vector2 V(P2 p) => new Vector2(p.X, p.Y);

        /// <summary>The words on the crowd's signs: only while the fight is on screen, and never over the opponent.</summary>
        private void DrawSigns()
        {
            if (_screen != Screen.Fight || _introLeft > 0f || InBreak || _match.IsOver) return;
            P2 lo = _scene.OpponentMin, hi = _scene.OpponentMax;
            float floor = SdfFont.MinHeight;
            SdfFont.MinHeight = 0f; // sized to their boards, however far off
            bool down = _match.Fighters[0].Down || _match.Fighters[1].Down;
            foreach (DrawLabel l in _list.Labels)
            {
                if (l.Height < 5f) continue;
                float half = SdfFont.Measure(l.Text, l.Height) * 0.5f;
                if (l.At.X + half > lo.X && l.At.X - half < hi.X && l.At.Y + l.Height > lo.Y && l.At.Y - l.Height < hi.Y) continue;
                // Nor under the HUD: the message line and clock, the fighters' bars, the count, the round banner, the orders.
                Rect r = new Rect(l.At.X - half, l.At.Y - l.Height, half * 2f, l.Height * 2f);
                if (r.Overlaps(KeepTop) || r.yMax > 400f || r.yMin < -360f || ((down || _roundBanner > 0f) && r.Overlaps(KeepCount))) continue;
                float size = l.Height * 0.88f; // inside the board's edge
                _canvas.Text(l.Text, new Vector2(l.At.X, l.At.Y - size * 0.5f), size, U(l.Colour), TextAlign.Center, 0.2f);
            }
            SdfFont.MinHeight = floor;
        }

        private static readonly Rect KeepTop = Rect.MinMaxRect(-420f, 330f, 420f, 540f), KeepCount = Rect.MinMaxRect(-190f, 200f, 190f, 400f);

        /// <summary>"SILAS MARROW" → "MARROW" for the crowd's signs; the ordinary rival has no name worth a sign.</summary>
        private static string LastName(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "RIVAL") return null;
            int sp = name.LastIndexOf(' ');
            return sp >= 0 ? name.Substring(sp + 1) : name;
        }
    }
}
