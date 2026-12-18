using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Runs a match with the sample bots and draws it in the neon tactical style.
    /// Keys: Space pause, Left/Right speed, Period step one tick (paused), R restart, N next seed.
    /// </summary>
    public sealed partial class ArenaViewer : MonoBehaviour
    {
        [SerializeField] private Material neonMaterial;
        [SerializeField] private int seed = 1;
        [SerializeField] private float playbackSpeed = 1f;
        [SerializeField] private bool autoNextMatch = true;
        [SerializeField] private float bloomIntensity = 0.84f;
        [SerializeField] private float bloomThreshold = 0.55f;
        [Tooltip("Overall line brightness fed to the neon shader. Higher = more bloom.")]
        [SerializeField] private float brightness = 1.25f;

        private const float TopStripHeight = 46f;
        /// <summary>Width of each side column that holds the robot panels on a wide screen (designer 2026-12-16: the
        /// panels move out of the arena into the side bands instead of black columns).</summary>
        private const float ColumnWidth = 200f;
        /// <summary>Use the side columns only if they keep at least this share of the arena's on-screen size (my call).</summary>
        private const float ColumnMinScale = 0.85f;
        /// <summary>True while the robot panels sit in side columns beside the arena (set by FitCamera each frame).</summary>
        private bool _sideColumns;
        private const float Margin = 18f;
        private const float MinTextPixels = 8f, MaxMinText = 10.5f;

        private Match _match;
        private ArenaConfig _cfg;
        private NeonCanvas _canvas;
        private Camera _cam;
        /// <summary>Draws only the text mesh, stacked on the main camera after its bloom, so text isn't smeared.</summary>
        private Camera _textCam;
        private const int TextLayer = 5; // Unity's built-in "UI" layer
        private float _accumulator;
        private bool _paused;
        private int _eventCursor;
        private float _overSince = -1f;

        private readonly List<Fx> _fx = new List<Fx>();
        private readonly NeonParticles _particles = new NeonParticles();
        private float _lastParticleTime;
        private readonly List<Vector2>[] _trails = { new List<Vector2>(), new List<Vector2>(), new List<Vector2>(), new List<Vector2>() };
        private readonly PopupStack _popups = new PopupStack();
        private readonly LabelLayout _labels = new LabelLayout();
        private readonly List<Rect> _labelObstacles = new List<Rect>();
        private readonly Vector2[] _popupPos = new Vector2[4];
        private readonly bool[] _popupAlive = new bool[4];
        private readonly List<string> _feed = new List<string>();
        private readonly List<Color> _feedColors = new List<Color>();

        private float Now => _match != null ? _match.Time : 0f;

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
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = NeonPalette.Background;
            _cam.transform.position = new Vector3(800f, 470f, -10f);
            UniversalAdditionalCameraData camData = _cam.GetUniversalAdditionalCameraData();
            if (camData != null) camData.renderPostProcessing = true;

            if (FindAnyObjectByType<Volume>() == null) CreateBloomVolume();

            neonMaterial = neonMaterial != null ? new Material(neonMaterial) : new Material(Shader.Find("Coachbots/NeonAdditive"));
            neonMaterial.SetFloat("_Intensity", brightness);

            _canvas = new NeonCanvas();
            var meshGo = new GameObject("Neon Canvas");
            meshGo.transform.SetParent(transform, false);
            meshGo.AddComponent<MeshFilter>().sharedMesh = _canvas.Mesh;
            meshGo.AddComponent<MeshRenderer>().sharedMaterial = neonMaterial;

            SetUpTextCamera(camData);
        }

        /// <summary>
        /// Text is drawn by an overlay camera with post-processing off, stacked on the main camera: the main camera
        /// blooms the neon lines, then the text lands on top crisp, with only its own faint glow.
        /// </summary>
        private void SetUpTextCamera(UniversalAdditionalCameraData mainData)
        {
            var textMat = new Material(Shader.Find("Coachbots/TextSdf")) { mainTexture = SdfFont.Atlas };
            var textGo = new GameObject("Neon Text") { layer = TextLayer };
            textGo.transform.SetParent(transform, false);
            textGo.AddComponent<MeshFilter>().sharedMesh = _canvas.TextMesh;
            textGo.AddComponent<MeshRenderer>().sharedMaterial = textMat;

            _cam.cullingMask &= ~(1 << TextLayer);
            var go = new GameObject("Text Camera");
            go.transform.SetParent(_cam.transform, false);
            _textCam = go.AddComponent<Camera>();
            _textCam.orthographic = true;
            _textCam.cullingMask = 1 << TextLayer;
            _textCam.clearFlags = CameraClearFlags.Nothing;
            UniversalAdditionalCameraData textData = _textCam.GetUniversalAdditionalCameraData();
            textData.renderType = CameraRenderType.Overlay;
            textData.renderPostProcessing = false;
            if (mainData != null) mainData.cameraStack.Add(_textCam);
        }

        /// <summary>Keeps the text camera matched to the main one and tells the canvas where screen pixels fall.</summary>
        private void SyncTextCamera()
        {
            if (_textCam != null) _textCam.orthographicSize = _cam.orthographicSize;
            int ph = Mathf.Max(1, _cam.pixelHeight);
            float size = _cam.orthographicSize * 2f / ph;
            Vector3 c = _cam.transform.position;
            // Small text stays readable: at least this many pixels tall, as far as the layouts have room for it.
            SdfFont.MinHeight = Mathf.Min(MaxMinText, MinTextPixels * size);
            _canvas.PixelSize = size;
            _canvas.PixelOrigin = new Vector2(c.x - _cam.pixelWidth * 0.5f * size, c.y - ph * 0.5f * size);
        }

        private void CreateBloomVolume()
        {
            var go = new GameObject("Neon Bloom");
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

        private void Start()
        {
            _cfg = new ArenaConfig();
            InitMusic();
            InitTutorial();
            EnterTitle();
        }

        private void NewMatch(int s)
        {
            StopOnline();
            seed = s;
            _inSetup = false;
            int[] kept = { _botPicked[0], _botPicked[1] };
            ResolvePicks(seed);
            ApplySeriesPicks(kept);
            _cfg = BuildMatchConfig();
            int n = RobotCount;
            var bots = new IBot[n];
            var names = new string[n];
            for (int i = 0; i < n; i++) { bots[i] = MakeBot(_botPicked[i]); names[i] = Library.Bots[_botPicked[i]].Name; }
            _match = new Match(_cfg, seed, bots, names);
            ApplyLocalCoaching(_match);
            ResetMatchVisuals();
            StartGhosts();
        }

        /// <summary>Clears effects, feed, trails and popups for a fresh match (local or watched on the server).</summary>
        private void ResetMatchVisuals()
        {
            _accumulator = 0f;
            _eventCursor = 0;
            _overSince = -1f;
            _fx.Clear();
            _particles.Clear();
            _lastParticleTime = 0f;
            _feed.Clear(); _feedColors.Clear();
            ResetOrders();
            ResetField();
            foreach (List<Vector2> t in _trails) t.Clear();
            _popups.Clear();
            _labels.Clear();
            SetPanelObstacles();
        }

        /// <summary>Popups keep clear of the corner robot panels, unless those panels are out in the side columns.</summary>
        private void SetPanelObstacles()
        {
            _popups.Obstacles.Clear();
            if (_sideColumns || _cfg == null) return;
            _popups.Obstacles.Add(new Rect(10f, _cfg.ArenaHeight - 230f, 340f, 220f));
            _popups.Obstacles.Add(new Rect(_cfg.ArenaWidth - 350f, _cfg.ArenaHeight - 230f, 340f, 220f));
        }

        // ============================================================ update

        private void Update()
        {
            FitCamera();
            SyncTextCamera();
            _link?.Poll();
            UpdateMusic();
            TrackPointer();
            UpdateUiSounds();
            if (_menuOpen && _screen != NetScreen.Room) { UpdateMenu(); return; } // an online room keeps running: see UpdateRoom
            if (_tutOn) { UpdateTutorial(); return; }
            if (_coachOpen) { if (_diffOpen) UpdateDiff(); else UpdateCoach(); return; }
            if (_screen != NetScreen.None) { UpdateNetScreen(); return; }
            if (_inSetup) { if (_libraryOpen) UpdateLibrary(); else UpdateSetup(); return; }
            if (_match != null) UpdateVoice();
            if (_orderOpen) UpdateOrderLine(); else { HandleInput(); UpdateBar(); }
            if (_match == null) return;
            StepGhosts();

            if (!_paused && !_match.IsOver)
            {
                _accumulator += Time.deltaTime * playbackSpeed * (_orderOpen || _voiceHeld || _voiceFinishing ? orderSlowMotion : 1f);
                float dt = _cfg.Dt;
                int steps = 0;
                while (_accumulator >= dt && steps < 64 && !_match.IsOver)
                {
                    StepOnce();
                    _accumulator -= dt;
                    steps++;
                }
            }

            // Particles run on match time, but keep drifting briefly after the match ends.
            float simDt = _match.IsOver && !_paused ? Time.deltaTime * playbackSpeed : Now - _lastParticleTime;
            _lastParticleTime = Now;
            if (simDt > 0f)
            {
                EmitContinuous(simDt);
                _particles.Update(simDt);
            }

            if (_match.IsOver)
            {
                if (_overSince < 0f) _overSince = Time.unscaledTime;
                if (autoNextMatch && !InSeries && Time.unscaledTime - _overSince > 6f) NewMatch(seed + 1);
                UpdateSeries();
            }
        }

        private void StepOnce()
        {
            _match.Step();
            TrackGhostSplit();
            AfterStep();
        }

        /// <summary>Trails and effects for the tick just played (stepped locally, or copied in from the server).</summary>
        private void AfterStep()
        {
            if (_match.Tick % 4 == 0)
            {
                for (int i = 0; i < _match.Robots.Count; i++)
                {
                    Robot r = _match.Robots[i];
                    if (!r.Alive) continue;
                    _trails[i].Add(V(r.Position));
                    if (_trails[i].Count > 70) _trails[i].RemoveAt(0);
                }
            }
            ProcessEvents();
        }

        private void HandleInput()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame) { OpenMenu(); return; }
            if (KeysQuiet) return;
            if (k.spaceKey.wasPressedThisFrame) _paused = !_paused;
            if (k.rightArrowKey.wasPressedThisFrame || k.equalsKey.wasPressedThisFrame) playbackSpeed = Mathf.Min(8f, playbackSpeed * 2f);
            if (k.leftArrowKey.wasPressedThisFrame || k.minusKey.wasPressedThisFrame) playbackSpeed = Mathf.Max(0.125f, playbackSpeed * 0.5f);
            if (k.periodKey.wasPressedThisFrame && _paused && _match != null && !_match.IsOver) StepOnce();
            if (k.rKey.wasPressedThisFrame && PressedTwice('R', InSeries ? "RESTART THE ROUND" : "RESTART THE MATCH")) NewMatch(seed);
            if (k.nKey.wasPressedThisFrame)
            {
                if (InSeries) NextRound();
                else if (PressedTwice('N', "DROP THIS MATCH FOR THE NEXT SEED")) NewMatch(seed + 1);
            }
            if (SeriesDecided && _match != null && _match.IsOver && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) EnterSetup();
            if (k.cKey.wasPressedThisFrame) OpenCoach(0);
            if (k.gKey.wasPressedThisFrame) _showGhosts = !_showGhosts;
            if (k.tKey.wasPressedThisFrame) OpenOrderLine(_match != null && _orderSide < _match.Robots.Count ? _orderSide : 0);
        }

        private void FitCamera()
        {
            if (_cfg == null) return;
            float w = _cfg.ArenaWidth + Margin * 2f;
            // The order bar (ArenaViewer.Buttons.cs) gets its own strip under the arena, so it never covers the fight.
            float bar = BarExtraHeight;
            float h = _cfg.ArenaHeight + Margin * 2f + TopStripHeight + bar;
            float aspect = Mathf.Max(0.1f, _cam.aspect);
            float plain = Mathf.Max(h * 0.5f, w * 0.5f / aspect);
            // On a wide screen the robot panels move into columns beside the arena, filling the side bands.
            float withColumns = Mathf.Max(h * 0.5f, (w + ColumnWidth * 2f) * 0.5f / aspect);
            // Local matches, and online ones while the match itself is on screen (not the room or its coaching screens).
            bool matchShown = _screen == NetScreen.None ? !_inSetup : _screen == NetScreen.Room && Online && !_roomScreenOverMatch;
            bool columns = _match != null && matchShown && !_coachOpen && plain / withColumns >= ColumnMinScale;
            if (columns != _sideColumns) { _sideColumns = columns; SetPanelObstacles(); }
            _cam.orthographicSize = columns ? withColumns : plain;
            _cam.transform.position = new Vector3(_cfg.ArenaWidth * 0.5f, (_cfg.ArenaHeight + TopStripHeight - bar) * 0.5f, -10f);
        }

        // ============================================================ events → effects

        private void ProcessEvents()
        {
            IReadOnlyList<SimEvent> ev = _match.Events;
            for (; _eventCursor < ev.Count; _eventCursor++)
            {
                SimEvent e = ev[_eventCursor];
                Vector2 p = V(e.Position);
                EmitParticles(e);
                MatchSound(e);
                switch (e.Type)
                {
                    case SimEventType.Fired:
                        _fx.Add(new Fx(FxType.Muzzle, V(_match.Robots[e.Robot].Position) + NeonCanvas.Dir(e.Value) * _cfg.MuzzleDistance, Now, 0.06f)
                            { Angle = e.Value, Robot = e.Robot, Big = e.Weapon == WeaponType.MainGun });
                        break;
                    case SimEventType.Hit:
                        if (e.Value > 0f)
                        {
                            if (e.Weapon != WeaponType.Ram) _fx.Add(new Fx(FxType.Spark, p, Now, 0.22f) { Big = e.Weapon == WeaponType.MainGun });
                            HitCard(e);
                        }
                        else
                        {
                            CountCard(e.Robot, e.Weapon == WeaponType.Ram ? "ram" : "blocked", e.Weapon == WeaponType.Ram ? "RAM" : "BLOCKED",
                                e.Weapon == WeaponType.Ram ? NeonPalette.Amber : NeonPalette.TextDim, 0.7f);
                        }
                        break;
                    case SimEventType.Ricochet:
                        _fx.Add(new Fx(FxType.Ricochet, p, Now, 0.4f));
                        CountCard(e.Robot, "ricochet", "RICOCHET", NeonPalette.Bright, 0.8f);
                        break;
                    case SimEventType.PartDestroyed:
                    {
                        _fx.Add(new Fx(FxType.Ring, p, Now, 0.6f) { Color = NeonPalette.Red });
                        _popups.Dismiss(e.Robot, "part:" + e.Part, Now);
                        Popup card = _popups.Push(e.Robot, "destroyed:" + e.Part, 2.6f, Now, 3);
                        card.Boxed = true;
                        card.Accent = NeonPalette.Red;
                        card.Lines.Clear();
                        card.Lines.Add(new PopupLine($"{PartName(e.Part)} DESTROYED", 12f, NeonPalette.Red));
                        card.Lines.Add(new PopupLine(DestroyedEffect(e.Part), 8.5f, NeonPalette.Amber));
                        AddFeed(e, $"{Name(e.Robot)} {PartName(e.Part)} DESTROYED", NeonPalette.Red);
                        break;
                    }
                    case SimEventType.PartCritical:
                        AddFeed(e, $"{Name(e.Robot)} {PartName(e.Part)} CRITICAL", NeonPalette.Amber);
                        break;
                    case SimEventType.RobotOut:
                        _fx.Add(new Fx(FxType.Explosion, p, Now, 1.6f) { Color = NeonPalette.Teams[e.Robot] });
                        AddFeed(e, $"{Name(e.Robot)} IS OUT", NeonPalette.Red);
                        break;
                    case SimEventType.PickupSpawned:
                        _fx.Add(new Fx(FxType.Ring, p, Now, 0.8f) { Color = NeonPalette.Energy });
                        break;
                    case SimEventType.PickupCollected:
                    {
                        Popup card = _popups.Push(e.Robot, null, 1.2f, Now, 2);
                        card.Accent = NeonPalette.Energy;
                        card.Lines.Add(new PopupLine($"+{e.Value:0} NRG", 12f, NeonPalette.Energy));
                        AddFeed(e, $"{Name(e.Robot)} +{e.Value:0} ENERGY", NeonPalette.Energy);
                        break;
                    }
                    case SimEventType.RepairStarted:
                        AddFeed(e, $"{Name(e.Robot)} REPAIRING {PartName(e.Part)}", NeonPalette.Amber);
                        break;
                    case SimEventType.BotError:
                        AddFeed(e, $"{Name(e.Robot)} BOT ERROR", NeonPalette.Red);
                        break;
                    case SimEventType.SittingDuck:
                    {
                        _fx.Add(new Fx(FxType.Ring, p, Now, 0.7f) { Color = NeonPalette.Red });
                        Popup card = _popups.Push(e.Robot, "duck", 1.8f, Now, 3);
                        if (card != null)
                        {
                            card.Boxed = true;
                            card.Accent = NeonPalette.Red;
                            card.Lines.Clear();
                            card.Lines.Add(new PopupLine("SITTING DUCK", 12f, NeonPalette.Red));
                            card.Lines.Add(new PopupLine($"PARKED UP CLOSE  ·  ×{e.Value:0.##} DAMAGE TAKEN", 8.5f, NeonPalette.Amber));
                        }
                        AddFeed(e, $"{Name(e.Robot)} SITTING DUCK  ×{e.Value:0.##} DAMAGE", NeonPalette.Red);
                        break;
                    }
                    case SimEventType.OrdersGiven:
                        // Online the words are blanked for everyone: show your own from the server's reply, others' not at all.
                        // Offline the computer coaches' button presses stay hidden too (only their effects show).
                        if (!Online && !OrdersVisible(e.Robot)) break;
                        if (!string.IsNullOrEmpty(e.Text)) AddFeed(e, $"{Name(e.Robot)} ORDERS: {e.Text}", NeonPalette.Teams[e.Robot]);
                        else if (Online && e.Robot == _myRobot && _onlineOrdersSummary != null) AddFeed(e, $"{Name(e.Robot)} ORDERS: {_onlineOrdersSummary}", NeonPalette.Teams[e.Robot]);
                        break;
                    case SimEventType.MatchEnded:
                        AddFeed(e, e.Robot < 0 ? "DRAW" : $"{WinnerName(e.Robot)} {(_match.Teams ? "WIN" : "WINS")}", NeonPalette.Bright);
                        break;
                    case SimEventType.AbilityUsed:
                        OnAbilityEvent(e);
                        break;
                    case SimEventType.DroneSpawned:
                        _fx.Add(new Fx(FxType.Ring, p, Now, 0.8f) { Color = NeonPalette.Drone });
                        break;
                    case SimEventType.DroneFired:
                        _fx.Add(new Fx(FxType.Muzzle, p + NeonCanvas.Dir(e.Value2) * (_cfg.DroneRadius + 4f), Now, 0.05f) { Angle = e.Value2, Robot = DroneOwnerById((int)e.Value) });
                        break;
                    case SimEventType.DroneHit:
                        _fx.Add(new Fx(FxType.Spark, p, Now, 0.18f) { Big = e.Weapon == WeaponType.MainGun });
                        break;
                    case SimEventType.DroneDestroyed:
                        _fx.Add(new Fx(FxType.Ring, p, Now, 0.7f) { Color = NeonPalette.Drone });
                        _fx.Add(new Fx(FxType.Ring, p, Now, 1.0f) { Color = NeonPalette.Energy });
                        if (e.Robot >= 0)
                        {
                            Popup card = _popups.Push(e.Robot, null, 1.4f, Now, 2);
                            if (card != null) { card.Accent = NeonPalette.Drone; card.Lines.Add(new PopupLine("DRONE DOWN", 11f, NeonPalette.Drone)); }
                        }
                        AddFeed(e, $"{Name(e.Robot)} SHOT DOWN A DRONE", NeonPalette.Drone);
                        break;
                    default:
                        OnFieldEvent(e); // mines, called drones, the zone (ArenaViewer.Field.cs)
                        break;
                }
            }
            _fx.RemoveAll(f => Now - f.Start > f.Duration && !(_match.IsOver && f.Type == FxType.Explosion));
        }

        /// <summary>Particles for one event. Called for every new event as the match steps.</summary>
        private void EmitParticles(SimEvent e)
        {
            Vector2 p = V(e.Position);
            switch (e.Type)
            {
                case SimEventType.Fired:
                {
                    Robot r = _match.Robots[e.Robot];
                    Vector2 muzzle = V(r.Position) + NeonCanvas.Dir(e.Value) * _cfg.MuzzleDistance;
                    if (r.Loadout.HasSecondMainGun && e.Weapon == WeaponType.MainGun)
                        muzzle += NeonCanvas.Dir(r.TurretHeading + 90f) * (e.Part == PartId.SecondMainGun ? -Match.TwinBarrelOffset : Match.TwinBarrelOffset);
                    _particles.Muzzle(muzzle, e.Value, e.Weapon == WeaponType.MainGun, NeonPalette.Teams[e.Robot]);
                    break;
                }
                case SimEventType.Hit:
                {
                    Robot target = _match.Robots[e.Robot];
                    float back = e.OtherRobot >= 0 ? Angle(p, V(_match.Robots[e.OtherRobot].Position)) : Random.Range(0f, 360f);
                    Color partColor = PartColor(target.Part(e.Part), NeonPalette.Teams[e.Robot]);
                    partColor.a = 1f;
                    if (e.Weapon == WeaponType.MainGun)
                    {
                        _particles.HitSparks(p, back, 18, 380f, NeonPalette.Spark);
                        if (e.Value > 0f) _particles.Burst(p, 22f, 22, NeonPalette.Amber);
                        _particles.ArmorFlakes(p, back, e.Value > 0f ? 8 : 5, partColor);
                    }
                    else if (e.Weapon == WeaponType.MachineGun || e.Weapon == WeaponType.DroneGun)
                    {
                        _particles.HitSparks(p, back, e.Value > 0f ? 4 : 2, 240f, NeonPalette.Spark);
                        if (Random.value < 0.6f) _particles.ArmorFlakes(p, back, 1, partColor);
                    }
                    else
                    {
                        _particles.HitSparks(p, Random.Range(0f, 360f), 10, 160f, NeonPalette.Amber);
                    }
                    break;
                }
                case SimEventType.Ricochet:
                {
                    float back = e.OtherRobot >= 0 ? Angle(p, V(_match.Robots[e.OtherRobot].Position)) : 0f;
                    float side = Random.value < 0.5f ? 1f : -1f;
                    _particles.Ricochet(p, back + side * Random.Range(110f, 150f));
                    break;
                }
                case SimEventType.PartDestroyed:
                    _particles.PartBlowout(p, NeonPalette.Teams[e.Robot]);
                    break;
                case SimEventType.RobotOut:
                    _particles.RobotExplosion(p, NeonPalette.Teams[e.Robot]);
                    break;
                case SimEventType.PickupCollected:
                    _particles.EnergyBurst(p);
                    break;
                case SimEventType.DroneFired:
                {
                    int owner = DroneOwnerById((int)e.Value); // a called drone fires in its owner's colour
                    _particles.Muzzle(p + NeonCanvas.Dir(e.Value2) * (_cfg.DroneRadius + 4f), e.Value2, false, owner >= 0 && owner < NeonPalette.Teams.Length ? NeonPalette.Teams[owner] : NeonPalette.Drone);
                    break;
                }
                case SimEventType.DroneHit:
                    _particles.HitSparks(p, Random.Range(0f, 360f), 3, 200f, NeonPalette.Spark);
                    break;
                case SimEventType.CoverHit:
                    EmitCoverHit(e, p);
                    break;
                case SimEventType.CoverDestroyed:
                    EmitCoverDestroyed(e, p);
                    break;
                case SimEventType.DroneDestroyed:
                    _particles.PartBlowout(p, NeonPalette.Drone);
                    _particles.Burst(p, 26f, 26, NeonPalette.Amber);
                    break;
            }
        }

        /// <summary>Particles that flow continuously: smoke from critical parts, tread dust, shell embers, repair sparks.</summary>
        private void EmitContinuous(float dt)
        {
            foreach (Robot r in _match.Robots)
            {
                if (!r.Alive) continue;
                Color team = NeonPalette.Teams[r.Index];
                foreach (PartState part in r.Parts)
                {
                    if (!part.Mounted) continue; // not on this chassis: nothing to smoke
                    if (!part.Destroyed && part.Fraction < _cfg.CriticalFraction && Random.value < 30f * dt)
                        _particles.CriticalSmolder(PartWorldPosition(r, part.Id));
                    if (part.Destroyed && Random.value < 8f * dt)
                        _particles.Smoke(PartWorldPosition(r, part.Id), 1.3f);
                }
                if (Mathf.Abs(r.Speed) > 10f)
                {
                    float rate = 40f * Mathf.Abs(r.Speed) / r.TopSpeed;
                    foreach (PartId tread in new[] { PartId.TreadLeft, PartId.TreadRight })
                    {
                        if (r.Part(tread).Destroyed || Random.value > rate * dt) continue;
                        Vector2 rear = PartWorldPosition(r, tread) - NeonCanvas.Dir(r.Heading) * (_cfg.RobotLength * 0.5f);
                        _particles.TreadDust(rear, V(r.Velocity), team);
                    }
                }
                if (r.Repairing != null && Random.value < 40f * dt)
                    _particles.RepairSpark(PartWorldPosition(r, r.Repairing.Value));
            }
            foreach (Projectile pr in _match.Projectiles)
            {
                if (pr.Weapon == WeaponType.MainGun && pr.Owner >= 0 && Random.value < 90f * dt)
                    _particles.ShellEmber(V(pr.Position), V(pr.Velocity), NeonPalette.Teams[pr.Owner]);
            }
            EmitAbilityContinuous(dt);
        }

        /// <summary>Roughly where a part sits on the robot, in arena coordinates.</summary>
        private Vector2 PartWorldPosition(Robot r, PartId id)
        {
            float L = _cfg.RobotLength, W = _cfg.RobotWidth, T = _cfg.TreadWidth;
            Vector2 local;
            switch (id)
            {
                case PartId.TreadLeft: local = new Vector2(0f, W * 0.5f - T * 0.5f); break;
                case PartId.TreadRight: local = new Vector2(0f, -(W * 0.5f - T * 0.5f)); break;
                case PartId.FrontHull: local = new Vector2(L * 0.25f, 0f); break;
                case PartId.RearHull: local = new Vector2(-L * 0.25f, 0f); break;
                case PartId.MainGun:
                case PartId.SecondMainGun:
                {
                    Vector2 gun = NeonCanvas.Dir(r.TurretHeading - r.Heading) * 12f;
                    if (r.Loadout.HasSecondMainGun)
                        gun += NeonCanvas.Dir(r.TurretHeading - r.Heading + 90f) * (id == PartId.SecondMainGun ? -Match.TwinBarrelOffset : Match.TwinBarrelOffset);
                    local = gun;
                    break;
                }
                case PartId.MachineGun: local = (Vector2)(Quaternion.Euler(0f, 0f, r.TurretHeading - r.Heading) * new Vector3(10f, 7f, 0f)); break;
                default: local = new Vector2(-L * 0.5f + 9f, 0f); break;
            }
            return V(r.Position) + (Vector2)(Quaternion.Euler(0f, 0f, r.Heading) * local);
        }

        private static float Angle(Vector2 from, Vector2 to) => Mathf.Atan2(to.y - from.y, to.x - from.x) * Mathf.Rad2Deg;

        /// <summary>The per-part damage card. Repeated hits on the same part add up on one card.</summary>
        private void HitCard(SimEvent e)
        {
            Popup card = _popups.Push(e.Robot, "part:" + e.Part, 1.8f, Now, 2);
            if (card == null) return;
            string weapon = e.Weapon == WeaponType.MainGun ? "MAIN GUN" : e.Weapon == WeaponType.MachineGun ? "MG" : "RAM";
            card.Tag = card.Count == 0 || card.Tag == weapon ? weapon : "MIXED";
            card.Sum += e.Value;
            card.Count++;

            Robot r = _match.Robots[e.Robot];
            PartState part = r.Part(e.Part);
            Color col = part.Destroyed ? NeonPalette.Dead
                : part.Fraction < _cfg.CriticalFraction ? NeonPalette.Red
                : part.Fraction < 0.6f ? NeonPalette.Amber : NeonPalette.Teams[e.Robot];
            string state = part.Destroyed ? "DESTROYED" : part.Fraction < _cfg.CriticalFraction ? "CRITICAL" : part.Fraction < 0.6f ? "DAMAGED" : "HIT";

            card.Boxed = true;
            card.Accent = col;
            card.Bar = part.Fraction;
            card.Lines.Clear();
            card.Lines.Add(new PopupLine($"{PartName(e.Part)}  {state}  {part.Fraction * 100f:0}%", 10f, col));
            string hits = (card.Count > 1 ? $"  ×{card.Count}" : "") + (r.SittingDuck ? $"  (×{_cfg.SittingDuckDamageMultiplier:0.##} DUCK)" : "");
            card.Lines.Add(new PopupLine($"-{card.Sum:0.#} {card.Tag}{hits}", e.Weapon == WeaponType.MainGun ? 15f : 12f, NeonPalette.Spark));
            card.Lines.Add(new PopupLine($"ARMOR {part.Armor:0.#}  (EFF {e.Value2:0.#})", 8f, NeonPalette.Bright));
            card.Lines.Add(new PopupLine(PartEffect(part), 8f, NeonPalette.Amber));
        }

        /// <summary>A one-line card that counts repeats: BLOCKED ×4, RICOCHET ×2.</summary>
        private void CountCard(int owner, string key, string text, Color color, float hold)
        {
            Popup card = _popups.Push(owner, key, hold, Now, 0);
            if (card == null) return;
            card.Count++;
            card.Accent = color;
            card.Lines.Clear();
            card.Lines.Add(new PopupLine(card.Count > 1 ? $"{text} ×{card.Count}" : text, 9f, color));
        }

        private void AddFeed(SimEvent e, string text, Color color)
        {
            _feed.Add($"{FormatTime(e.Tick * _cfg.Dt)}  {text}");
            _feedColors.Add(color);
            if (_feed.Count > 6) { _feed.RemoveAt(0); _feedColors.RemoveAt(0); }
        }

        // ============================================================ drawing

        private void LateUpdate()
        {
            _canvas.Begin();
            _tips.Clear();
            if (_menuOpen && _optionsOpen) { DrawGrid(); DrawOptions(); }
            else if (_menuOpen)
            {
                _canvas.Fade = 0.14f;
                _canvas.ShortPieces = true;
                DrawScreens();
                _canvas.Fade = 1f;
                _canvas.ShortPieces = false;
                _tips.Clear();
                DrawMenu();
            }
            else DrawScreens();
            DrawKeyFocus();
            DrawHover();
            DrawTip();
            _canvas.End();
        }

        private void DrawScreens()
        {
            if (_tutOn)
            {
                if (TutorialFullScreen) DrawTutorialScreen();
                else { DrawLiveMatch(); DrawTutorialOverlay(); }
            }
            else if (_coachOpen && _diffOpen) DrawDiff();
            else if (_coachOpen) DrawCoach();
            else if (_screen != NetScreen.None) DrawNetScreen();
            else if (_inSetup && _libraryOpen) DrawLibrary();
            else if (_inSetup) DrawSetup();
            else if (_match != null) DrawLiveMatch();
        }

        private void DrawLiveMatch()
        {
            DrawMatchScene();
            DrawHud();
            DrawOrders();
            DrawBar();
            DrawMenuButton();
        }

        /// <summary>The arena and everything in it, without the HUD (also drawn dimmed behind the title menu).</summary>
        private void DrawMatchScene()
        {
            DrawArena();
            DrawPickups();
            DrawZone();
            DrawMines();
            int count = _match.Robots.Count;
            for (int i = 0; i < count; i++) DrawRadar(_match.Robots[i]);
            for (int i = 0; i < count; i++) DrawTrail(i);
            DrawGhosts();
            DrawDistance();
            for (int i = 0; i < count; i++) DrawAbilityUnder(_match.Robots[i]);
            for (int i = 0; i < count; i++) DrawRobotWithData(_match.Robots[i]);
            for (int i = 0; i < count; i++) DrawAbilityOver(_match.Robots[i]);
            for (int i = 0; i < count; i++) DrawSlowed(_match.Robots[i]);
            DrawDrones();
            DrawProjectiles();
            _particles.Draw(_canvas);
            DrawFx();
            for (int i = 0; i < 4; i++)
            {
                bool has = i < count;
                _popupPos[i] = has ? V(_match.Robots[i].Position) : Vector2.zero;
                _popupAlive[i] = has && _match.Robots[i].Alive;
            }
            _popups.Draw(_canvas, Now, Time.unscaledDeltaTime, _popupPos, _popupAlive, new Vector2(_cfg.ArenaWidth, _cfg.ArenaHeight));

            // Persistent labels dodge popup cards, the corner panels, robot bodies and each other.
            _labelObstacles.Clear();
            _labelObstacles.AddRange(_popups.CardRects);
            _labelObstacles.AddRange(_popups.Obstacles);
            foreach (Robot r in _match.Robots)
                if (r.Alive) _labelObstacles.Add(new Rect(r.Position.X - 34f, r.Position.Y - 34f, 68f, 68f));
            foreach (Drone d in _match.Drones)
                if (d.Alive) _labelObstacles.Add(new Rect(d.Position.X - 22f, d.Position.Y - 22f, 44f, 44f));
            _labels.Resolve(_canvas, _labelObstacles, new Rect(4f, 4f, _cfg.ArenaWidth - 8f, _cfg.ArenaHeight - 8f));
        }

        private void DrawArena()
        {
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            for (float x = 25f; x < w; x += 25f)
            {
                bool major = Mathf.Approximately(x % 100f, 0f);
                _canvas.Line(new Vector2(x, 0f), new Vector2(x, h), major ? 1.4f : 1f, major ? NeonPalette.GridMajor : NeonPalette.GridMinor, 0f);
            }
            for (float y = 25f; y < h; y += 25f)
            {
                bool major = Mathf.Approximately(y % 100f, 0f);
                _canvas.Line(new Vector2(0f, y), new Vector2(w, y), major ? 1.4f : 1f, major ? NeonPalette.GridMajor : NeonPalette.GridMinor, 0f);
            }
            _canvas.Rect(Vector2.zero, new Vector2(w, h), 2.5f, NeonPalette.Border, 1f);

            DrawCover();
        }

        private void DrawPickups()
        {
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 5f);
            foreach (Pickup p in _match.Pickups)
            {
                Vector2 c = V(p.Position);
                float r = _cfg.PickupRadius;
                _canvas.PushTransform(c, Time.unscaledTime * 60f);
                var diamond = new[] { new Vector2(r, 0), new Vector2(0, r), new Vector2(-r, 0), new Vector2(0, -r) };
                _canvas.FillPolygon(diamond, NeonPalette.WithAlpha(NeonPalette.Energy, 0.18f * pulse));
                _canvas.Polyline(diamond, true, 2.2f, NeonPalette.WithAlpha(NeonPalette.Energy, pulse), 1.4f);
                _canvas.PopTransform();
                _labels.Add(null, $"+{p.Energy:0}", c + new Vector2(0f, -r - 14f), 9f, NeonPalette.WithAlpha(NeonPalette.Energy, 0.8f), TextAlign.Center, 0.3f, 2, c);
            }
        }

        private void DrawRadar(Robot r)
        {
            if (!r.Alive) return;
            float range = r.CurrentRadarRange(_cfg);
            if (range <= 0f) return;
            Color team = NeonPalette.Teams[r.Index];
            Vector2 pos = V(r.Position);
            float half = _cfg.RadarArcDeg * 0.5f, h = r.RadarHeading;
            _canvas.FillSector(pos, range, h - half, h + half, NeonPalette.WithAlpha(team, 0.075f), NeonPalette.WithAlpha(team, 0f), 24);
            _canvas.Line(pos, pos + NeonCanvas.Dir(h - half) * range, 1f, NeonPalette.WithAlpha(team, 0.16f), 0f);
            _canvas.Line(pos, pos + NeonCanvas.Dir(h + half) * range, 1f, NeonPalette.WithAlpha(team, 0.16f), 0f);
            _canvas.Arc(pos, range, h - half, h + half, 1.2f, NeonPalette.WithAlpha(team, 0.35f), 0.4f, 48);
            bool boost = _match.Time < _cfg.OpeningRadarSeconds;
            string mode = boost ? "BOOST" : (Mathf.Abs(r.Speed) < 1f ? "STILL" : "MOVING");
            Vector2 tip = pos + NeonCanvas.Dir(h) * (range + 14f);
            tip.x = Mathf.Clamp(tip.x, 40f, _cfg.ArenaWidth - 40f);
            tip.y = Mathf.Clamp(tip.y, 14f, _cfg.ArenaHeight - 20f);
            _labels.Add("rdr" + r.Index, $"RDR {range:0} {mode}", tip, 8f, NeonPalette.WithAlpha(team, 0.7f), TextAlign.Center, 0.3f, 1);
        }

        private void DrawTrail(int i)
        {
            List<Vector2> t = _trails[i];
            Color team = NeonPalette.Teams[i];
            for (int k = 1; k < t.Count; k += 2)
                _canvas.Line(t[k - 1], t[k], 1.6f, NeonPalette.WithAlpha(team, 0.06f + 0.22f * k / t.Count), 0f);
        }

        private void DrawDistance()
        {
            if (_match.Robots.Count != 2) return;
            Robot a = _match.Robots[0], b = _match.Robots[1];
            if (!a.Alive || !b.Alive) return;
            Vector2 pa = V(a.Position), pb = V(b.Position);
            _canvas.Dashed(pa, pb, 4f, 10f, 1f, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.5f), 0f);
            Vector2 mid = (pa + pb) * 0.5f;
            _labels.Add("dist", $"DIST {Vector2.Distance(pa, pb):0}", mid + new Vector2(0f, 10f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f, 2, mid);
        }

        private void DrawRobotWithData(Robot r)
        {
            Color team = NeonPalette.Teams[r.Index];
            Vector2 pos = V(r.Position);

            if (r.Alive)
            {
                // Turret aim line.
                Vector2 muzzle = pos + NeonCanvas.Dir(r.TurretHeading) * _cfg.MuzzleDistance;
                _canvas.Dashed(muzzle, muzzle + NeonCanvas.Dir(r.TurretHeading) * 240f, 6f, 8f, 1f, NeonPalette.WithAlpha(team, 0.3f), 0f);

                // Velocity vector.
                if (Mathf.Abs(r.Speed) > 3f)
                {
                    Vector2 v = V(r.Velocity) * 0.55f;
                    Vector2 tipV = pos + v;
                    _canvas.Line(pos, tipV, 1.8f, NeonPalette.WithAlpha(team, 0.6f), 0.4f);
                    Vector2 back = -v.normalized * 9f;
                    _canvas.Line(tipV, tipV + (Vector2)(Quaternion.Euler(0, 0, 28f) * back), 1.8f, NeonPalette.WithAlpha(team, 0.6f), 0.4f);
                    _canvas.Line(tipV, tipV + (Vector2)(Quaternion.Euler(0, 0, -28f) * back), 1.8f, NeonPalette.WithAlpha(team, 0.6f), 0.4f);
                    _labels.Add("vel" + r.Index, $"{Mathf.Abs(r.Speed):0} U/S  HDG {Mathf.Repeat(r.Heading, 360f):000}°", tipV + new Vector2(8f, 6f), 8.5f, NeonPalette.WithAlpha(team, 0.75f), TextAlign.Left, 0.3f, 3, tipV);
                }
            }

            // Inside its smoke the robot is drawn dimmer (the cloud goes over it in DrawAbilityOver).
            float fade = _canvas.Fade;
            if (InSmoke(r)) _canvas.Fade = fade * 0.4f;
            DrawRobot(r, pos, r.Heading, 1f, team, false);
            _canvas.Fade = fade;
            if (r.Alive) DrawLockIn(r, pos);

            // Name and status under the robot.
            Vector2 label = pos + new Vector2(0f, -48f);
            _labels.Add("name" + r.Index, r.Name.ToUpperInvariant(), label, 9f, NeonPalette.WithAlpha(team, 0.85f), TextAlign.Center, 0.4f, 5, pos);
            _labels.Add("chassis" + r.Index, ChassisTag(r), label + new Vector2(0f, 12f), 7f, NeonPalette.WithAlpha(ChassisColor(r.Chassis), 0.9f), TextAlign.Center, 0.3f, 4, pos);
            if (r.Repairing != null)
            {
                PartState part = r.Part(r.Repairing.Value);
                _labels.Add("rep" + r.Index, $"REPAIRING {PartName(part.Id)} {part.Fraction * 100f:0}%", label + new Vector2(0f, -14f), 8.5f, NeonPalette.Amber, TextAlign.Center, 0.4f, 4, pos);
            }
        }

        /// <summary>
        /// Sitting-duck warning: an amber arc fills while the robot sits still up close; once the grace
        /// period runs out it becomes a pulsing red ring and a label until the robot moves.
        /// </summary>
        private void DrawLockIn(Robot r, Vector2 pos)
        {
            if (r.StillUpCloseSeconds <= 0f) return;
            const float radius = 46f;
            if (!r.SittingDuck)
            {
                float t = Mathf.Clamp01(r.StillUpCloseSeconds / _cfg.SittingDuckGraceSeconds);
                int segs = Mathf.Max(1, Mathf.CeilToInt(40 * t));
                float sweep = 360f * t;
                for (int i = 0; i < segs; i++)
                {
                    float a0 = 90f - sweep * i / segs, a1 = 90f - sweep * (i + 1) / segs;
                    _canvas.Line(pos + NeonCanvas.Dir(a0) * radius, pos + NeonCanvas.Dir(a1) * radius, 2f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.5f + 0.4f * t), 0.6f);
                }
                return;
            }
            float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 12f);
            _canvas.Circle(pos, radius, 2.4f, NeonPalette.WithAlpha(NeonPalette.Red, pulse), 1.2f, 40);
            _canvas.Circle(pos, radius + 6f, 1f, NeonPalette.WithAlpha(NeonPalette.Red, pulse * 0.5f), 0.4f, 40);
            _labels.Add("duck" + r.Index, $"SITTING DUCK ×{_cfg.SittingDuckDamageMultiplier:0.##}", pos + new Vector2(0f, 58f), 9f, NeonPalette.WithAlpha(NeonPalette.Red, 0.6f + 0.4f * pulse), TextAlign.Center, 0.8f, 4, pos);
        }

        /// <summary>Draws a robot with every part colored and filled by its own health.</summary>
        private void DrawRobot(Robot r, Vector2 pos, float heading, float scale, Color team, bool schematic)
        {
            float L = _cfg.RobotLength, W = _cfg.RobotWidth, T = _cfg.TreadWidth;
            float glow = schematic ? 0.7f : 1.2f;
            _canvas.PushTransform(pos, heading, scale);
            DrawChassisTrim(r, glow);

            // Treads.
            for (int side = 0; side < 2; side++)
            {
                PartState p = r.Part(side == 0 ? PartId.TreadLeft : PartId.TreadRight);
                float sgn = side == 0 ? 1f : -1f;
                float yo = sgn * W * 0.5f, yi = sgn * (W * 0.5f - T);
                Vector2 min = new Vector2(-L * 0.5f, Mathf.Min(yo, yi)), max = new Vector2(L * 0.5f, Mathf.Max(yo, yi));
                DrawPartBox(p, team, min, max, glow, true);
                if (!p.Destroyed)
                {
                    Color c = PartColor(p, team);
                    for (float x = -L * 0.5f + 6f; x < L * 0.5f - 2f; x += 8f)
                        _canvas.Line(new Vector2(x, min.y + 2f), new Vector2(x, max.y - 2f), 0.9f, NeonPalette.WithAlpha(c, 0.35f * c.a), 0f);
                }
            }

            // Hull sections.
            float hy = W * 0.5f - T - 2f;
            float hull = HullLineWidth(r);
            if (r.Chassis == ChassisType.Dart) DrawDartNose(r.Part(PartId.FrontHull), team, hy, glow);
            else DrawPartBox(r.Part(PartId.FrontHull), team, new Vector2(1.5f, -hy), new Vector2(L * 0.5f - 3f, hy), glow, true, hull);
            DrawPartBox(r.Part(PartId.RearHull), team, new Vector2(-(L * 0.5f - 3f), -hy), new Vector2(-1.5f, hy), glow, false, hull);

            // Radar dish at the back, pointing along the radar heading.
            {
                PartState p = r.Part(PartId.Radar);
                Color c = PartColor(p, team);
                Vector2 basePt = new Vector2(-L * 0.5f + 9f, 0f);
                float rel = r.RadarHeading - heading;
                Vector2 dish = basePt - NeonCanvas.Dir(rel) * 3f;
                if (p.Destroyed)
                {
                    _canvas.Line(basePt + new Vector2(-4, -4), basePt + new Vector2(4, 4), 1.5f, c, 0f);
                    _canvas.Line(basePt + new Vector2(-4, 4), basePt + new Vector2(4, -4), 1.5f, c, 0f);
                }
                else
                {
                    _canvas.Arc(dish, r.Chassis == ChassisType.Sniper ? 9.5f : 6.5f, rel - 65f, rel + 65f, 2.2f, c, glow, 16);
                    _canvas.FillCircle(basePt, 1.5f + 1.5f * p.Fraction, c, 8);
                }
            }

            // Turret: ring and main barrel(s) per chassis, machine gun alongside if mounted.
            _canvas.PushTransform(Vector2.zero, r.TurretHeading - heading);
            {
                // The ring shows the main gun's health (Dart: the machine gun's).
                PartState main = r.Loadout.HasMainGun ? r.Part(PartId.MainGun) : r.Part(PartId.MachineGun);
                Color c = PartColor(main, team);
                float ring = r.Loadout.HasSecondMainGun ? 10.5f : 9f;
                if (main.Destroyed)
                {
                    _canvas.Circle(Vector2.zero, ring, 1.4f, c, 0f, 20);
                }
                else
                {
                    _canvas.FillCircle(Vector2.zero, ring, NeonPalette.WithAlpha(c, 0.18f * c.a), 16);
                    _canvas.Circle(Vector2.zero, ring, 2f, c, glow, 20);
                    _canvas.Arc(Vector2.zero, 5.5f, 90f, 90f - 360f * main.Fraction, 2.6f, c, 0.4f, 20);
                }
                float barrel = r.Chassis == ChassisType.Sniper ? 36f : 25.5f;
                if (r.Loadout.HasSecondMainGun)
                {
                    DrawMainBarrel(r.Part(PartId.MainGun), team, Match.TwinBarrelOffset, barrel, glow);
                    DrawMainBarrel(r.Part(PartId.SecondMainGun), team, -Match.TwinBarrelOffset, barrel, glow);
                }
                else if (r.Loadout.HasMainGun) DrawMainBarrel(r.Part(PartId.MainGun), team, 0f, barrel, glow);

                PartState mg = r.Part(PartId.MachineGun);
                Color m = PartColor(mg, team);
                if (!mg.Mounted) { }
                else if (mg.Destroyed)
                {
                    _canvas.Dashed(new Vector2(4f, 7f), new Vector2(22f, 7f), 2f, 2f, 1.4f, m, 0f);
                }
                else
                {
                    _canvas.Rect(new Vector2(2f, 4.5f), new Vector2(8f, 9.5f), 1.4f, m, glow * 0.7f);
                    _canvas.Line(new Vector2(8f, 7f), new Vector2(8f + 16f * Mathf.Max(0.35f, mg.Fraction), 7f), 2f, m, glow * 0.7f);
                    if (mg.Fraction < 1f) _canvas.Line(new Vector2(8f + 16f * Mathf.Max(0.35f, mg.Fraction), 7f), new Vector2(24f, 7f), 1f, NeonPalette.WithAlpha(m, 0.35f * m.a), 0f);
                }
            }
            _canvas.PopTransform();
            _canvas.PopTransform();
        }

        private void DrawPartBox(PartState p, Color team, Vector2 min, Vector2 max, float glow, bool fillFromMin, float width = 2f)
        {
            Color c = PartColor(p, team);
            if (p.Destroyed)
            {
                _canvas.DashedRect(min, max, 3f, 3f, 1.4f, c, 0f);
                _canvas.Line(new Vector2(min.x + 3, min.y + 2), new Vector2(max.x - 3, max.y - 2), 1.2f, c, 0f);
                _canvas.Line(new Vector2(min.x + 3, max.y - 2), new Vector2(max.x - 3, min.y + 2), 1.2f, c, 0f);
                return;
            }
            _canvas.Rect(min, max, width, c, glow);
            float len = (max.x - min.x - 3f) * p.Fraction;
            Vector2 fMin, fMax;
            if (fillFromMin) { fMin = new Vector2(min.x + 1.5f, min.y + 1.5f); fMax = new Vector2(min.x + 1.5f + len, max.y - 1.5f); }
            else { fMin = new Vector2(max.x - 1.5f - len, min.y + 1.5f); fMax = new Vector2(max.x - 1.5f, max.y - 1.5f); }
            _canvas.FillRect(fMin, fMax, NeonPalette.WithAlpha(c, 0.30f * c.a));
        }

        private Color PartColor(PartState p, Color team)
        {
            if (p.Destroyed) return NeonPalette.Dead;
            if (p.Fraction < _cfg.CriticalFraction)
            {
                bool on = Mathf.Repeat(Time.unscaledTime * 4.4f, 1f) < 0.5f;
                return NeonPalette.WithAlpha(NeonPalette.Red, on ? 1f : 0.2f);
            }
            if (p.Fraction < 0.6f) return NeonPalette.Amber;
            return team;
        }

        /// <summary>
        /// Hostile drones (designer 2026-12-16): a small red X-frame quad-rotor with four spinning rotor rings,
        /// a gun nub pointing at its target, a health arc and a faint circle showing its firing range.
        /// A coach's called drone is drawn in its owner's colour with a "+" frame and a halo, fading out at the end.
        /// </summary>
        private void DrawDrones()
        {
            float rad = _cfg.DroneRadius;
            float fade0 = _canvas.Fade;
            foreach (Drone d in _match.Drones)
            {
                if (!d.Alive) continue;
                Vector2 c = V(d.Position);
                DroneLook(d, out Color red, out float droneFade, out float frame, out bool friendly);
                _canvas.Fade = fade0 * droneFade;
                bool firing = d.Target >= 0;
                _canvas.Circle(c, _cfg.DroneRange, 1f, NeonPalette.WithAlpha(red, firing ? 0.16f : 0.07f), 0f, 64);
                if (friendly) DrawFriendlyDroneExtras(d, c, red);

                float spin = Time.unscaledTime * 900f;
                _canvas.PushTransform(c, frame);
                for (int k = 0; k < 4; k++)
                {
                    Vector2 arm = NeonCanvas.Dir(k * 90f) * rad;
                    _canvas.Line(Vector2.zero, arm, 2f, red, 1f);
                    _canvas.Circle(arm, 6f, 1.4f, NeonPalette.WithAlpha(red, 0.85f), 1f, 12);
                    float a = spin + k * 47f;
                    _canvas.Line(arm + NeonCanvas.Dir(a) * 5f, arm - NeonCanvas.Dir(a) * 5f, 1f, NeonPalette.WithAlpha(Color.white, 0.55f), 0.6f);
                }
                _canvas.PopTransform();
                _canvas.FillCircle(c, 4.5f, NeonPalette.WithAlpha(red, 0.9f), 10);
                _canvas.Line(c, c + NeonCanvas.Dir(d.GunHeading) * (rad * 0.8f), 2.2f, NeonPalette.WithAlpha(Color.white, 0.8f), 0.8f);
                if (d.Fraction < 0.999f)
                    _canvas.Arc(c, rad + 9f, 90f, 90f + 360f * d.Fraction, 1.6f, d.Fraction < 0.35f ? NeonPalette.Amber : red, 0.6f, 24);
            }
            _canvas.Fade = fade0;
        }

        private void DrawProjectiles()
        {
            foreach (Projectile p in _match.Projectiles)
            {
                Vector2 pos = V(p.Position);
                Vector2 dir = V(p.Velocity).normalized;
                Color team = p.Owner >= 0 ? NeonPalette.Teams[p.Owner] : NeonPalette.Drone;
                Color hot = Color.Lerp(team, Color.white, 0.6f);
                if (p.Weapon == WeaponType.MainGun)
                {
                    _canvas.Line(pos - dir * 56f, pos - dir * 18f, 3f, NeonPalette.WithAlpha(team, 0.45f), 1f);
                    _canvas.Line(pos - dir * 18f, pos, 4.2f, hot, 1.6f);
                    _canvas.FillCircle(pos, 3.2f, Color.white, 8);
                    Vector2 perp = new Vector2(-dir.y, dir.x);
                    if (perp.y < 0f) perp = -perp;
                    _labels.Add(null, $"{p.Velocity.Length:0} U/S  DMG {p.Damage:0}", pos + perp * 16f, 8f, NeonPalette.WithAlpha(hot, 0.85f), TextAlign.Center, 0.3f, 0, pos);
                }
                else
                {
                    _canvas.Line(pos - dir * 22f, pos, 2f, NeonPalette.WithAlpha(hot, 0.9f), 0.9f);
                }
            }
        }

        private void DrawFx()
        {
            foreach (Fx f in _fx)
            {
                float t = Mathf.Clamp01((Now - f.Start) / f.Duration);
                float fade = 1f - t;
                switch (f.Type)
                {
                    case FxType.Muzzle:
                    {
                        Color c = Color.Lerp(f.Robot >= 0 ? NeonPalette.Teams[f.Robot] : NeonPalette.Drone, Color.white, f.Robot >= 0 ? 0.7f : 0.3f);
                        float s = f.Big ? 16f : 7f;
                        Vector2 d = NeonCanvas.Dir(f.Angle);
                        _canvas.Line(f.Pos, f.Pos + d * s, f.Big ? 6f : 3f, NeonPalette.WithAlpha(c, fade), 2f);
                        if (f.Big) _canvas.FillCircle(f.Pos, 6f * fade + 2f, NeonPalette.WithAlpha(c, 0.7f * fade), 10);
                        break;
                    }
                    case FxType.Spark:
                    {
                        float s = (f.Big ? 26f : 12f) * (0.4f + t);
                        for (int k = 0; k < 6; k++)
                        {
                            float a = k * 60f + f.Start * 997f % 60f;
                            _canvas.Line(f.Pos + NeonCanvas.Dir(a) * s * 0.3f, f.Pos + NeonCanvas.Dir(a) * s, f.Big ? 2.6f : 1.6f, NeonPalette.WithAlpha(NeonPalette.Spark, fade), 1.5f);
                        }
                        _canvas.FillCircle(f.Pos, (f.Big ? 6f : 3f) * fade, NeonPalette.WithAlpha(NeonPalette.Spark, fade), 8);
                        break;
                    }
                    case FxType.Ricochet:
                        _canvas.Arc(f.Pos, 6f + 14f * t, 0f, 360f, 1.4f, NeonPalette.WithAlpha(NeonPalette.Bright, fade), 0.8f, 16);
                        break;
                    case FxType.Ring:
                        _canvas.Circle(f.Pos, 8f + 40f * t, 2f, NeonPalette.WithAlpha(f.Color, fade), 1.2f, 32);
                        break;
                    case FxType.Explosion:
                    {
                        float tt = Mathf.Clamp01((Now - f.Start) / f.Duration);
                        float ef = 1f - tt;
                        for (int k = 0; k < 3; k++)
                            _canvas.Circle(f.Pos, 20f + 140f * Mathf.Clamp01(tt * (1f + k * 0.4f)), 3f - k, NeonPalette.WithAlpha(k == 0 ? NeonPalette.Spark : f.Color, ef), 1.6f, 48);
                        _canvas.Text("OUT", f.Pos + new Vector2(0f, 50f), 26f, NeonPalette.Red, TextAlign.Center, 1.4f);
                        break;
                    }
                }
            }
        }

        // ------------------------------------------------------------ HUD

        private void DrawHud()
        {
            float w = _cfg.ArenaWidth, top = _cfg.ArenaHeight + Margin;
            // Top strip.
            _canvas.Line(new Vector2(0f, top), new Vector2(w, top), 1f, NeonPalette.GridMajor, 0f);
            string status = _paused ? "PAUSED" : $"X{playbackSpeed:0.###}";
            int arenaShown = Online ? _mirror.Start.Settings.Arena : _arenaPicked;
            string arenaTag = Online || _tutOn ? "" : _arenaSel == 0 ? " (RANDOM)" : "";
            int seedShown = Online ? _mirror.Start.Settings.Seed : seed;
            if (Online) status = _slowMo.On ? "SLOW-MO" : "LIVE";
            _canvas.Text($"{_arenas[arenaShown].Name.ToUpperInvariant()}{arenaTag}  ·  {FormatTime(_match.Time)}{(InSeries ? "" : $"  ·  TICK {_match.Tick}")}  ·  SEED {seedShown}{SeriesTag}{(_cfg.RadarSeesThroughCover ? "  ·  RADAR SEES THROUGH COVER" : "")}  ·  {status}", new Vector2(w * 0.5f, top + 14f), 12f, NeonPalette.Text, TextAlign.Center, 0.4f);
            if (_match.Robots.Count == 2)
            {
                for (int i = 0; i < 2; i++)
                {
                    Robot r = _match.Robots[i];
                    Color team = NeonPalette.Teams[i];
                    string s = $"{r.Name.ToUpperInvariant()}  INTEGRITY {r.Integrity * 100f:0}%  NRG {r.Energy:0}";
                    _canvas.Text(s, new Vector2(i == 0 ? 4f : w - 4f, top + 14f), 12f, team, i == 0 ? TextAlign.Left : TextAlign.Right, 0.7f);
                }
                if (_sideColumns)
                {
                    DrawColumnPanels();
                }
                else
                {
                    DrawSchematic(_match.Robots[0], new Vector2(10f, _cfg.ArenaHeight - 230f));
                    DrawSchematic(_match.Robots[1], new Vector2(w - 350f, _cfg.ArenaHeight - 230f));
                    DrawZoneHold(_match.Robots[0], new Vector2(14f, _cfg.ArenaHeight - 246f), 160f, 7.5f);
                    DrawZoneHold(_match.Robots[1], new Vector2(w - 346f, _cfg.ArenaHeight - 246f), 160f, 7.5f);
                }
            }
            else if (_sideColumns)
            {
                DrawColumnPanels();
                for (int i = 0; i < _match.Robots.Count; i++)
                {
                    Robot r = _match.Robots[i];
                    bool left = i % 2 == 0;
                    float x = left ? 4f + (i / 2) * 190f : w - 4f - (i / 2) * 190f;
                    _canvas.Text($"{r.Name.ToUpperInvariant()} {r.Integrity * 100f:0}%", new Vector2(x, top + 14f), 11f, NeonPalette.Teams[i], left ? TextAlign.Left : TextAlign.Right, 0.6f);
                }
            }
            else
            {
                // 3-4 robots: compact panels, two stacked in each top corner (0 and 2 left, 1 and 3 right).
                for (int i = 0; i < _match.Robots.Count; i++)
                {
                    Robot r = _match.Robots[i];
                    bool left = i % 2 == 0;
                    float y = i < 2 ? _cfg.ArenaHeight - 116f : _cfg.ArenaHeight - 230f;
                    DrawCompactSchematic(r, new Vector2(left ? 10f : w - 350f, y));
                    string s = $"{r.Name.ToUpperInvariant()} {r.Integrity * 100f:0}%";
                    float x = left ? 4f + (i / 2) * 190f : w - 4f - (i / 2) * 190f;
                    _canvas.Text(s, new Vector2(x, top + 14f), 11f, NeonPalette.Teams[i], left ? TextAlign.Left : TextAlign.Right, 0.6f);
                }
            }

            // Event feed.
            for (int i = 0; i < _feed.Count; i++)
            {
                float age = _feed.Count - 1 - i;
                Color c = NeonPalette.WithAlpha(_feedColors[i], 1f - age * 0.13f);
                _canvas.Text(_feed[i], new Vector2(14f, 14f + (_feed.Count - 1 - i) * 16f), 9f, c, TextAlign.Left, 0.3f);
            }

            DrawGhostHud(w);
            DrawOnlineStatus(w);
            DrawOnlineOrdersHud(w);
            if (Online) _canvas.Text(_match.IsOver ? "ENTER BACK TO THE ROOM  ·  ESC MENU" : _myRobot >= 0 ? "T ORDERS  ·  HOLD V TALK  ·  ESC MENU" : "WATCHING  ·  ESC MENU", new Vector2(w - 12f, 12f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            else if (!_tutOn) _canvas.Text((_ghosts[0] != null || _ghosts[1] != null ? "G GHOST  ·  " : "") + "T ORDERS  ·  HOLD V TALK  ·  C COACH  ·  SPACE PAUSE  ·  ←/→ SPEED  ·  . STEP  ·  R TWICE RESTART  ·  " + (InSeries ? "" : "N TWICE NEXT SEED  ·  ") + "ESC MENU", new Vector2(w - 12f, 12f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);

            if (_match.IsOver && !_tutOn)
            {
                MatchResult res = _match.Result;
                string headline = res.Winner < 0 ? "DRAW" : $"{WinnerName(res.Winner)} {(_match.Teams ? "WIN" : "WINS")}";
                Color c = res.Winner < 0 ? NeonPalette.Bright : NeonPalette.Teams[res.Winner];
                Vector2 center = new Vector2(w * 0.5f, _cfg.ArenaHeight * 0.5f);
                int ghostLines = (_ghosts[0] != null ? 1 : 0) + (_ghosts[1] != null ? 1 : 0);
                float bottom = -60f - ghostLines * 18f - SeriesCardExtra;
                // A solid backdrop just inside the border, so the result reads over the arena (opacity my call).
                float half = 330f;
                foreach (GhostRun g in _ghosts) if (g != null) half = Mathf.Max(half, StrokeFont.Measure("BEFORE COACHING  ·  " + GhostSummary(g), 8.5f) * 0.5f + 20f);
                _canvas.Backdrop(center + new Vector2(2f - half, bottom + 2f), center + new Vector2(half - 2f, 68f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.9f));
                _canvas.Rect(center + new Vector2(-half, bottom), center + new Vector2(half, 70f), 2f, c, 1.2f);
                float gy = -62f;
                foreach (GhostRun g in _ghosts)
                {
                    if (g == null) continue;
                    _canvas.Text("BEFORE COACHING  ·  " + GhostSummary(g), center + new Vector2(0f, gy), 8.5f, NeonPalette.WithAlpha(NeonPalette.Teams[g.Side], 0.8f), TextAlign.Center, 0.2f);
                    gy -= 18f;
                }
                DrawSeriesCard(center, gy - 4f);
                _canvas.Text(headline, center + new Vector2(0f, 18f), 34f, c, TextAlign.Center, 1.4f);
                DrawZoneWinRibbon(center, c);
                _canvas.Text(res.Reason.ToUpperInvariant(), center + new Vector2(0f, -16f), 11f, NeonPalette.Text, TextAlign.Center, 0.4f);
                if (Online) _canvas.Text("ENTER BACK TO THE ROOM", center + new Vector2(0f, -40f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                else _canvas.Text(InSeries ? (SeriesDecided ? "C COACH  ·  R REPLAY THE LAST ROUND" : "COACHING BREAK IN A MOMENT  ·  C NOW  ·  N SKIP TO NEXT ROUND") : autoNextMatch ? "C COACH THE ROBOTS  ·  R REPLAY  ·  NEXT MATCH SOON" : "C COACH THE ROBOTS  ·  R REPLAY  ·  N NEXT SEED", center + new Vector2(0f, -40f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
        }

        // ------------------------------------------------------------ side-column panels (wide screens)

        /// <summary>
        /// The robot panels in the side columns: robots 0 and 2 on the left, 1 and 3 on the right, each a tall, narrow
        /// panel (layout my call, flagged). Two robots: one full-height panel per side; three or four: two stacked.
        /// </summary>
        private void DrawColumnPanels()
        {
            float camY = _cam.transform.position.y, half = _cam.orthographicSize;
            float topY = camY + half - 8f, bottomY = camY - half + 8f;
            float width = ColumnWidth - 16f;
            float leftX = -Margin - ColumnWidth + 8f, rightX = _cfg.ArenaWidth + Margin + 8f;
            int n = _match.Robots.Count;
            int perSide = n <= 2 ? 1 : 2;
            float gap = 10f;
            float slot = (topY - bottomY - gap * (perSide - 1)) / perSide;
            for (int i = 0; i < n; i++)
            {
                bool left = i % 2 == 0;
                int row = i / 2;
                float yTop = topY - row * (slot + gap);
                DrawColumnPanel(_match.Robots[i], new Vector2(left ? leftX : rightX, yTop), width, slot, n > 2);
            }
        }

        /// <summary>One tall robot panel, drawn downward from its top-left corner: name, integrity, the robot, a row per
        /// part, energy, status, energy preset and zone hold. The robot picture shrinks if the panel is short.</summary>
        private void DrawColumnPanel(Robot r, Vector2 topLeft, float width, float maxHeight, bool crowded)
        {
            Color team = NeonPalette.Teams[r.Index];
            PartId[] all = { PartId.MainGun, PartId.SecondMainGun, PartId.MachineGun, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.Radar };
            var rows = new List<PartId>(all.Length);
            foreach (PartId id in all) if (r.Part(id).Mounted) rows.Add(id);

            const float header = 58f, rowH = 22f, footer = 70f;
            bool showOrders = crowded && !r.Orders.IsEmpty && OrdersVisible(r.Index);
            float fixedH = header + (showOrders ? 14f : 0f) + rows.Count * rowH + footer;
            float pictureH = Mathf.Clamp(maxHeight - fixedH, 40f, 160f);
            float height = Mathf.Min(maxHeight, fixedH + pictureH);
            Vector2 min = new Vector2(topLeft.x, topLeft.y - height), max = new Vector2(topLeft.x + width, topLeft.y);
            _canvas.FillRect(min, max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.35f));
            _canvas.Rect(min, max, 1.2f, NeonPalette.WithAlpha(team, 0.45f), 0.3f);

            float x = topLeft.x + 10f, xr = max.x - 10f, y = topLeft.y - 18f;
            _canvas.Text(r.Name.ToUpperInvariant(), new Vector2(x, y), 11f, team, TextAlign.Left, 0.6f);
            y -= 16f;
            _canvas.Text(r.Alive ? $"INTEGRITY {r.Integrity * 100f:0}%" : "OUT", new Vector2(x, y), 9f, r.Alive ? NeonPalette.Bright : NeonPalette.Red, TextAlign.Left, 0.3f);
            y -= 14f;
            string teamTag = _match.Teams ? (r.Team == 0 ? " · CYAN" : " · MAGENTA") : " CHASSIS";
            _canvas.Text(Fit(ChassisTag(r) + teamTag, 7f, width - 20f), new Vector2(x, y), 7f, ChassisColor(r.Chassis), TextAlign.Left, 0.3f);
            if (showOrders)
            {
                y -= 14f;
                _canvas.Text(r.Orders.ToString(), new Vector2(x, y), 6.5f, team, TextAlign.Left, 0.4f);
            }
            y -= 10f;

            // The robot, scaled to the room it has (2.25 is the corner panel's scale for ~150 units of picture).
            float scale = Mathf.Clamp(pictureH / 150f * 2.1f, 0.6f, 2.25f);
            DrawRobot(r, new Vector2(topLeft.x + width * 0.5f, y - pictureH * 0.5f), 90f, scale, team, true);
            y -= pictureH + 6f;

            float barW = width - 20f;
            foreach (PartId id in rows)
            {
                PartState p = r.Part(id);
                Color c = PartColor(p, team);
                _canvas.Text(PartName(p.Id), new Vector2(x, y), 7.5f, c, TextAlign.Left, 0.3f);
                _canvas.Text(p.Destroyed ? "X" : $"{p.Health:0}  A{p.Armor:0.#}", new Vector2(xr, y), 7f, c, TextAlign.Right, 0.2f);
                Vector2 bMin = new Vector2(x, y - 9f), bMax = new Vector2(x + barW, y - 5f);
                _canvas.Rect(bMin, bMax, 0.8f, NeonPalette.WithAlpha(c, 0.45f * c.a), 0f);
                if (!p.Destroyed) _canvas.FillRect(bMin, new Vector2(bMin.x + barW * p.Fraction, bMax.y), c);
                y -= rowH;
            }

            y -= 4f;
            _canvas.Text("NRG", new Vector2(x, y), 7.5f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
            Vector2 eMin = new Vector2(x + 8f + StrokeFont.Measure("NRG", 7.5f), y - 1f), eMax = new Vector2(xr, y + 7f);
            _canvas.Rect(eMin, eMax, 0.8f, NeonPalette.WithAlpha(NeonPalette.Energy, 0.5f), 0f);
            _canvas.FillRect(eMin, new Vector2(eMin.x + (eMax.x - eMin.x) * r.Energy / _cfg.MaxEnergy, eMax.y), NeonPalette.Energy);
            y -= 16f;
            string status = !r.Alive ? "OUT" : r.Repairing != null ? $"REPAIRING {PartName(r.Repairing.Value)}" : GunStatus(r);
            _canvas.Text(status, new Vector2(x, y), 7f, r.Repairing != null ? NeonPalette.Amber : NeonPalette.Text, TextAlign.Left, 0.2f);
            y -= 14f;
            DrawEnergyModeTag(r, new Vector2(x, y), 7f);
            y -= 14f;
            DrawZoneHold(r, new Vector2(x, y), barW, 7f);
        }

        private void DrawSchematic(Robot r, Vector2 origin)
        {
            Color team = NeonPalette.Teams[r.Index];
            Vector2 size = new Vector2(340f, 220f);
            _canvas.FillRect(origin, origin + size, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.35f));
            _canvas.Rect(origin, origin + size, 1.2f, NeonPalette.WithAlpha(team, 0.45f), 0.3f);
            _canvas.Text(r.Name.ToUpperInvariant(), origin + new Vector2(12f, size.y - 20f), 11f, team, TextAlign.Left, 0.6f);
            _canvas.Text(ChassisTag(r) + " CHASSIS", origin + new Vector2(12f, size.y - 34f), 7.5f, ChassisColor(r.Chassis), TextAlign.Left, 0.3f);
            _canvas.Text($"INTEGRITY {r.Integrity * 100f:0}%", origin + new Vector2(size.x - 12f, size.y - 20f), 10f, NeonPalette.Bright, TextAlign.Right, 0.3f);

            DrawRobot(r, origin + new Vector2(80f, 104f), 90f, 2.25f, team, true);

            PartId[] all = { PartId.MainGun, PartId.SecondMainGun, PartId.MachineGun, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.Radar };
            var rows = new List<PartId>(all.Length);
            foreach (PartId id in all) if (r.Part(id).Mounted) rows.Add(id); // skip parts this chassis doesn't have
            for (int i = 0; i < rows.Count; i++)
            {
                PartState p = r.Part(rows[i]);
                Color c = PartColor(p, team);
                float y = origin.y + size.y - 46f - i * 21f;
                float x = origin.x + 160f;
                _canvas.Text(PartName(p.Id), new Vector2(x, y), 7.5f, c, TextAlign.Left, 0.3f);
                Vector2 bMin = new Vector2(x, y - 7f), bMax = new Vector2(x + 92f, y - 3f);
                _canvas.Rect(bMin, bMax, 0.8f, NeonPalette.WithAlpha(c, 0.45f * c.a), 0f);
                if (!p.Destroyed) _canvas.FillRect(bMin, new Vector2(bMin.x + 92f * p.Fraction, bMax.y), c);
                _canvas.Text(p.Destroyed ? "X" : $"{p.Health:0}", new Vector2(origin.x + size.x - 46f, y - 6f), 7.5f, c, TextAlign.Right, 0.3f);
                _canvas.Text($"A{p.Armor:0.#}", new Vector2(origin.x + size.x - 8f, y - 6f), 7f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            }

            // Energy and status.
            Vector2 eMin = origin + new Vector2(20f + StrokeFont.Measure("NRG", 7.5f), 12f), eMax = origin + new Vector2(150f, 20f);
            _canvas.Text("NRG", origin + new Vector2(12f, 12f), 7.5f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
            _canvas.Rect(eMin, eMax, 0.8f, NeonPalette.WithAlpha(NeonPalette.Energy, 0.5f), 0f);
            _canvas.FillRect(eMin, new Vector2(eMin.x + (eMax.x - eMin.x) * r.Energy / _cfg.MaxEnergy, eMax.y), NeonPalette.Energy);
            string status;
            if (!r.Alive) status = "OUT";
            else if (r.Repairing != null) status = $"REPAIRING {PartName(r.Repairing.Value)} · GUNS LOCKED";
            else status = GunStatus(r);
            _canvas.Text(status, origin + new Vector2(160f, 12f), 7.5f, r.Repairing != null ? NeonPalette.Amber : NeonPalette.Text, TextAlign.Left, 0.2f);
            DrawEnergyModeTag(r, origin + new Vector2(40f, 26f), 7f);
        }

        // ============================================================ text helpers

        private string Name(int robot) => robot >= 0 ? _match.Robots[robot].Name.ToUpperInvariant() : "";

        /// <summary>The winner's name for headlines: the robot, or in 2v2 its team ("CYAN TEAM").</summary>
        private string WinnerName(int team) => _match.Teams ? (team == 0 ? "CYAN TEAM" : "MAGENTA TEAM") : Name(team);

        /// <summary>A half-height robot panel for 3-4 robot matches: name, integrity, orders, a small robot, part bars, energy.</summary>
        private void DrawCompactSchematic(Robot r, Vector2 origin)
        {
            Color team = NeonPalette.Teams[r.Index];
            Vector2 size = new Vector2(340f, 106f);
            _canvas.FillRect(origin, origin + size, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.35f));
            _canvas.Rect(origin, origin + size, 1.2f, NeonPalette.WithAlpha(team, 0.45f), 0.3f);
            string teamTag = _match.Teams ? (r.Team == 0 ? "  ·  CYAN TEAM" : "  ·  MAGENTA TEAM") : "";
            _canvas.Text(r.Name.ToUpperInvariant(), origin + new Vector2(10f, size.y - 16f), 10f, team, TextAlign.Left, 0.6f);
            _canvas.Text(ChassisTag(r) + teamTag, origin + new Vector2(10f, size.y - 29f), 7f, ChassisColor(r.Chassis), TextAlign.Left, 0.3f);
            _canvas.Text(r.Alive ? $"INTEGRITY {r.Integrity * 100f:0}%" : "OUT", origin + new Vector2(size.x - 10f, size.y - 16f), 9f, r.Alive ? NeonPalette.Bright : NeonPalette.Red, TextAlign.Right, 0.3f);
            if (!r.Orders.IsEmpty && OrdersVisible(r.Index))
                _canvas.Text(r.Orders.ToString(), origin + new Vector2(size.x - 10f, size.y - 29f), 7f, team, TextAlign.Right, 0.4f);

            DrawRobot(r, origin + new Vector2(40f, 46f), 90f, 0.95f, team, true);

            PartId[] all = { PartId.MainGun, PartId.SecondMainGun, PartId.MachineGun, PartId.FrontHull, PartId.RearHull, PartId.TreadLeft, PartId.TreadRight, PartId.Radar };
            int col = 0;
            foreach (PartId id in all)
            {
                PartState p = r.Part(id);
                if (!p.Mounted) continue;
                Color c = PartColor(p, team);
                float x = origin.x + 84f + (col % 4) * 63f, y = origin.y + (col < 4 ? 60f : 38f);
                _canvas.Text(ShortPart(id), new Vector2(x, y), 6.5f, c, TextAlign.Left, 0.2f);
                Vector2 bMin = new Vector2(x, y - 6f), bMax = new Vector2(x + 54f, y - 3f);
                _canvas.Rect(bMin, bMax, 0.7f, NeonPalette.WithAlpha(c, 0.45f * c.a), 0f);
                if (!p.Destroyed) _canvas.FillRect(bMin, new Vector2(bMin.x + 54f * p.Fraction, bMax.y), c);
                col++;
            }

            Vector2 eMin = origin + new Vector2(84f, 10f), eMax = origin + new Vector2(170f, 16f);
            _canvas.Rect(eMin, eMax, 0.7f, NeonPalette.WithAlpha(NeonPalette.Energy, 0.5f), 0f);
            _canvas.FillRect(eMin, new Vector2(eMin.x + (eMax.x - eMin.x) * r.Energy / _cfg.MaxEnergy, eMax.y), NeonPalette.Energy);
            string status = !r.Alive ? "OUT" : r.Repairing != null ? $"REPAIRING {PartName(r.Repairing.Value)}" : GunStatus(r);
            _canvas.Text(status, origin + new Vector2(178f, 10f), 6.5f, r.Repairing != null ? NeonPalette.Amber : NeonPalette.Text, TextAlign.Left, 0.2f);
            DrawZoneHold(r, origin + new Vector2(84f, 21f), 120f, 6.5f);
            DrawEnergyModeTag(r, origin + new Vector2(size.x - 70f, 20f), 6.5f);
        }

        private static string ShortPart(PartId id)
        {
            switch (id)
            {
                case PartId.TreadLeft: return "TRD L";
                case PartId.TreadRight: return "TRD R";
                case PartId.FrontHull: return "FRONT";
                case PartId.RearHull: return "REAR";
                case PartId.MainGun: return "MAIN";
                case PartId.SecondMainGun: return "MAIN 2";
                case PartId.MachineGun: return "MG";
                default: return "RADAR";
            }
        }

        private static string FormatTime(float seconds)
        {
            int m = (int)(seconds / 60f);
            return $"{m:00}:{seconds - m * 60f:00.0}";
        }

        public static string PartName(PartId id)
        {
            switch (id)
            {
                case PartId.TreadLeft: return "TREAD L";
                case PartId.TreadRight: return "TREAD R";
                case PartId.FrontHull: return "FRONT HULL";
                case PartId.RearHull: return "REAR HULL";
                case PartId.MainGun: return "MAIN GUN";
                case PartId.SecondMainGun: return "MAIN GUN 2";
                case PartId.MachineGun: return "MG";
                default: return "RADAR";
            }
        }

        private static string DestroyedEffect(PartId id)
        {
            switch (id)
            {
                case PartId.TreadLeft: return "SPEED -50%  PULLS LEFT";
                case PartId.TreadRight: return "SPEED -50%  PULLS RIGHT";
                case PartId.FrontHull: return "MAIN GUN OFFLINE";
                case PartId.RearHull: return "SPEED -60%  TURN -50%";
                case PartId.MainGun: return "MAIN GUN OFFLINE";
                case PartId.SecondMainGun: return "MAIN GUN 2 OFFLINE";
                case PartId.MachineGun: return "MG OFFLINE";
                default: return "RADAR BLIND";
            }
        }

        private string PartEffect(PartState p)
        {
            if (p.Destroyed) return DestroyedEffect(p.Id);
            float lost = 1f - p.Fraction;
            switch (p.Id)
            {
                case PartId.TreadLeft:
                case PartId.TreadRight:
                    float mult = Mathf.Lerp(_cfg.DamagedTreadMinMultiplier, 1f, p.Fraction);
                    return lost <= 0f ? "NO EFFECT" : $"SPEED/TURN -{(1f - mult) * 50f:0}%  PULL {(p.Id == PartId.TreadLeft ? "LEFT" : "RIGHT")}";
                case PartId.FrontHull:
                case PartId.RearHull:
                    return "NO EFFECT UNTIL DESTROYED";
                case PartId.MainGun:
                case PartId.SecondMainGun:
                case PartId.MachineGun:
                    WeaponSpec w = p.Id == PartId.MachineGun ? _cfg.MachineGun : _cfg.MainGun;
                    return $"SPREAD +{w.DamagedExtraSpreadDeg * lost:0.0}°  RATE -{(1f - 1f / Mathf.Lerp(w.DamagedIntervalMultiplier, 1f, p.Fraction)) * 100f:0}%";
                default:
                    return $"RANGE -{(1f - Mathf.Lerp(_cfg.RadarMinRangeMultiplier, 1f, p.Fraction)) * 100f:0}%";
            }
        }

        private static Vector2 V(Vec2 v) => new Vector2(v.X, v.Y);

        // ============================================================ types

        private enum FxType { Muzzle, Spark, Ricochet, Ring, Explosion }

        private sealed class Fx
        {
            public readonly FxType Type;
            public readonly Vector2 Pos;
            public readonly float Start;
            public readonly float Duration;
            public float Angle;
            public int Robot;
            public bool Big;
            public bool Small;
            public string Text;
            public string Text2;
            public Color Color = Color.white;

            public Fx(FxType type, Vector2 pos, float start, float duration)
            {
                Type = type; Pos = pos; Start = start; Duration = duration;
            }
        }
    }
}
