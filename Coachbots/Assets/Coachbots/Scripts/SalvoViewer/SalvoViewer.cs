using System;
using System.Collections.Generic;
using System.Text;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// SALVO's scene: its title, local setup, online rooms, and the battlefield with the shot clock, wind, radio, weapon
    /// picker and shop. Flat colour silhouettes against a gradient sky (designer 2026-12-17), drawn with the arena's
    /// canvas through an alpha-blended material instead of the neon one, and the arena's text.
    /// World units: the map is 2400 x 900 with (0, 0) at its bottom left; the panel band sits below it (y -200 to 0) and
    /// the clock band above it (y 900 to 1000).
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed partial class SalvoViewer : MonoBehaviour
    {
        [SerializeField] private Material flatMaterial;

        private const float MapW = 2400f, MapH = 900f, PanelH = 200f, TopH = 100f;

        private enum Screen { Title, LocalSetup, Lobby, Room, Play }
        private Screen _screen = Screen.Title;

        private Camera _cam;
        // Two layers, each a flat mesh with its text on top: the battlefield, then the panels and menus over it.
        private NeonCanvas _world, _ui;
        private readonly List<(Rect rect, Action action)> _hits = new List<(Rect, Action)>();
        private readonly StringBuilder _input = new StringBuilder();
        private const int MaxWords = 160;

        private SalvoGame _game;
        private CoachLink _link;

        // Local setup
        private int _setupCannons = 3, _setupBestOf = 1, _setupGunner;
        private bool _setupTeams;

        private float Now => Time.unscaledTime;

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
            _cam.backgroundColor = SalvoColors.SkyTop;
            UniversalAdditionalCameraData data = _cam.GetUniversalAdditionalCameraData();
            if (data != null) data.renderPostProcessing = false;

            Material flat = flatMaterial != null ? flatMaterial : new Material(Shader.Find("Coachbots/SalvoFlat"));
            var text = new Material(Shader.Find("Coachbots/TextSdf")) { mainTexture = SdfFont.Atlas };
            _world = MakeCanvas("Battlefield", flat, text, 0);
            _ui = MakeCanvas("Panels", flat, text, 2);
            InitSound();
            InitCamera();
        }

        private NeonCanvas MakeCanvas(string name, Material flat, Material text, int order)
        {
            var c = new NeonCanvas();
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = c.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = flat; r.sortingOrder = order;
            var tgo = new GameObject(name + " Text");
            tgo.transform.SetParent(transform, false);
            tgo.AddComponent<MeshFilter>().sharedMesh = c.TextMesh;
            var tr = tgo.AddComponent<MeshRenderer>();
            tr.sharedMaterial = text; tr.sortingOrder = order + 1;
            return c;
        }

        private void OnEnable() { if (Keyboard.current != null) Keyboard.current.onTextInput += OnTextInput; }
        private void OnDisable() { if (Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput; }

        private void OnDestroy()
        {
            _game?.Dispose();
            _link?.Dispose();
        }

        private void OnTextInput(char ch)
        {
            if (_screen != Screen.Play || _game == null || !_game.CanSpeak) return;
            if (char.IsControl(ch) || _input.Length >= MaxWords) return;
            _input.Append(ch);
            _music?.PlaySfx(Coachbots.Audio.SfxId.Type);
        }

        /// <summary>Fits the whole band (panel, map, clock) on screen, centred, with the sky filling any extra room.</summary>
        private void FitCamera()
        {
            float w = MapW + 40f, h = MapH + PanelH + TopH + 20f;
            float aspect = Mathf.Max(0.1f, _cam.aspect);
            _cam.orthographicSize = Mathf.Max(h * 0.5f, w / aspect * 0.5f);
            _cam.transform.position = new Vector3(MapW * 0.5f, (MapH + TopH - PanelH) * 0.5f, -10f);
            int ph = Mathf.Max(1, _cam.pixelHeight);
            float size = _cam.orthographicSize * 2f / ph;
            Vector3 c = _cam.transform.position;
            foreach (NeonCanvas canvas in new[] { _world, _ui })
            {
                canvas.PixelSize = size;
                canvas.PixelOrigin = new Vector2(c.x - _cam.pixelWidth * 0.5f * size, c.y - ph * 0.5f * size);
            }
        }

        /// <summary>The visible world rectangle.</summary>
        private Rect View
        {
            get
            {
                float hh = _cam.orthographicSize, hw = hh * _cam.aspect;
                Vector3 c = _cam.transform.position;
                return new Rect(c.x - hw, c.y - hh, hw * 2f, hh * 2f);
            }
        }

        // ============================================================ frame

        private void Update()
        {
            FitCamera();
            _link?.Poll();
            SendAtBuzzer();
            _game?.Update(Now);
            // A saved session the server no longer accepts: sign in again, then back here.
            if (_screen == Screen.Lobby && _game is SalvoOnlineGame lobby && lobby.Welcomed && !lobby.SignedIn && lobby.Failure == null)
            {
                EndGame();
                SalvoLaunch.Token = null;
                if (SalvoLaunch.SignInThenComeBack()) return;
                _screen = Screen.Title;
            }
            if (_screen == Screen.Play || _screen == Screen.Room || _screen == Screen.Lobby) FollowGame();
            HandleKeys();
            UpdateSound();

            _world.Begin(); _ui.Begin();
            _hits.Clear();
            DrawSky(_world, View);
            switch (_screen)
            {
                case Screen.Title: DrawBackdrop(); DrawTitle(); break;
                case Screen.LocalSetup: DrawBackdrop(); DrawLocalSetup(); break;
                case Screen.Lobby: DrawBackdrop(); DrawLobby(); break;
                case Screen.Room: DrawBackdrop(); DrawRoom(); break;
                case Screen.Play: StepPlayback(); DrawPlay(); break;
            }
            DrawNote();
            _world.End(); _ui.End();
            Click();
        }

        /// <summary>Online: the screen follows the room (list, seats, or the series once it runs).</summary>
        private void FollowGame()
        {
            if (!(_game is SalvoOnlineGame on)) return;
            if (on.Room == null) { if (_screen != Screen.Lobby) { _screen = Screen.Lobby; _overSeen = false; } return; }
            bool running = on.Room.State == 1;
            bool showOver = !running && on.State.Phase == SalvoRoomPhase.Over && !_overSeen && on.Mirror != null;
            Screen want = running || showOver ? Screen.Play : Screen.Room;
            if (want != _screen) { _screen = want; _input.Clear(); }
        }

        private bool _overSeen;

        private void HandleKeys()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame) { Back(); return; }
            if (k.f10Key.wasPressedThisFrame) ToggleMute();
            if (k.f9Key.wasPressedThisFrame) ToggleFollow();
            if (_screen != Screen.Play || _game == null) return;
            if (k.backspaceKey.wasPressedThisFrame && _input.Length > 0) _input.Length--;
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
            {
                if (_game.CanSpeak && _input.Length > 0) { _game.Say(_input.ToString(), Now); _input.Clear(); }
                else if (_game.State.Phase == SalvoRoomPhase.Shop) _game.SetReady(!MeReady);
            }
            Key[] fkeys = { Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8 };
            for (int i = 0; i < fkeys.Length && i < PickerItems.Length; i++)
                if (k[fkeys[i]].wasPressedThisFrame) _game.PickItem(PickerItems[i]);
        }

        /// <summary>
        /// Words still in the order box when the shot clock runs out go to the gunner anyway, as if Enter were pressed. Online
        /// they leave a moment early so they reach the server before its clock ends.
        /// </summary>
        private void SendAtBuzzer()
        {
            if (_screen != Screen.Play || _game == null || _input.Length == 0 || !_game.CanSpeak) return;
            if (_game.State.Phase != SalvoRoomPhase.Clock) return;
            if (ClockLeft > (_game.Online ? BuzzerLeadOnline : BuzzerLeadLocal)) return;
            _game.Say(_input.ToString(), Now);
            _input.Clear();
            Hint("SENT AT THE BUZZER");
        }

        private const float BuzzerLeadOnline = 0.35f, BuzzerLeadLocal = 0.05f;

        private bool MeReady => _game != null && _game.Me >= 0 && _game.Me < _game.State.Players.Length && _game.State.Players[_game.Me].Ready;

        private void Back()
        {
            switch (_screen)
            {
                case Screen.Title: SalvoLaunch.BackToArena(); break;
                case Screen.LocalSetup: _screen = Screen.Title; break;
                case Screen.Lobby: EndGame(); _screen = Screen.Title; break;
                case Screen.Room: ((SalvoOnlineGame)_game).LeaveRoom(); break;
                case Screen.Play:
                    if (_game is SalvoOnlineGame on)
                    {
                        if (on.Room != null && on.Room.State == 0) _overSeen = true;
                        else on.LeaveRoom();
                    }
                    else { EndGame(); _screen = Screen.LocalSetup; }
                    break;
            }
        }

        private void EndGame()
        {
            _game?.Dispose();
            _game = null;
            _input.Clear();
            ResetField();
        }

        private void Click()
        {
            Mouse m = Mouse.current;
            if (m == null || !m.leftButton.wasPressedThisFrame) return;
            Vector2 at = _cam.ScreenToWorldPoint(m.position.ReadValue());
            foreach ((Rect rect, Action action) in _hits.ToArray())
            {
                if (!rect.Contains(at)) continue;
                Play(Sfx.Click, 0.5f);
                action();
                return;
            }
        }

        // ============================================================ starting games

        private void StartLocal()
        {
            EndGame();
            ISalvoTranslator gunner;
            string note = "";
            // No AI helper on this machine (a friend's build): the game server's gunner answers, with the arena's sign-in.
            _link ??= new CoachLink { Server = () => (SalvoLaunch.ServerBase, SalvoLaunch.Token) };
            if (_link.EnsureRunning()) gunner = new SalvoCoachGunner(_link);
            else
            {
                // Not signed in either: a keyword stand-in takes the orders.
                gunner = new FakeSalvoTranslator();
                note = "NOT SIGNED IN  ·  A KEYWORD STAND-IN TAKES YOUR ORDERS  ·  SIGN IN UNDER PLAY ONLINE FOR THE AI GUNNER";
            }
            string name = string.IsNullOrEmpty(SalvoLaunch.PlayerName) ? "YOU" : SalvoLaunch.PlayerName.ToUpperInvariant();
            _game = new SalvoLocalGame(name, SalvoGunners.All[_setupGunner], _setupCannons, _setupBestOf, _setupTeams && _setupCannons % 2 == 0 && _setupCannons >= 4,
                gunner, () => Time.unscaledTime, Environment.TickCount) { GunnerNote = note };
            _overSeen = false;
            _screen = Screen.Play;
        }

        /// <summary>Just signed in through the arena for SALVO online: straight to the online lobby.</summary>
        private void Start()
        {
            if (SalvoLaunch.TakeGoOnline()) StartOnline();
        }

        private void StartOnline()
        {
            // Online needs a sign-in (designer 2026-12-17): the arena's sign-in screen, then back here.
            if (string.IsNullOrEmpty(SalvoLaunch.Token) && SalvoLaunch.SignInThenComeBack()) return;
            EndGame();
            string server = SalvoLaunch.ServerBase;
            if (string.IsNullOrEmpty(server)) server = "http://localhost:5280";
            _game = new SalvoOnlineGame(server, SalvoLaunch.Token);
            _screen = Screen.Lobby;
        }

        // ============================================================ widgets

        private void Button(Rect r, string label, Color c, bool enabled, Action action, float size = 20f, bool lit = false)
        {
            if (!enabled) c = SalvoColors.Disabled;
            _ui.FillRect(r.min, r.max, NeonPalette.WithAlpha(SalvoColors.Panel, 0.92f));
            _ui.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, lit ? 0.35f : 0.12f));
            Frame(_ui, r, NeonPalette.WithAlpha(c, enabled ? 0.95f : 0.5f), lit ? 3f : 2f);
            _ui.Text(label, new Vector2(r.center.x, r.center.y - size * 0.45f), size, enabled ? SalvoColors.Ink : SalvoColors.Disabled, TextAlign.Center, 0f);
            if (enabled) _hits.Add((r, action));
        }

        private static void Frame(NeonCanvas c, Rect r, Color color, float w)
        {
            c.FillRect(new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin + w), color);
            c.FillRect(new Vector2(r.xMin, r.yMax - w), new Vector2(r.xMax, r.yMax), color);
            c.FillRect(new Vector2(r.xMin, r.yMin), new Vector2(r.xMin + w, r.yMax), color);
            c.FillRect(new Vector2(r.xMax - w, r.yMin), new Vector2(r.xMax, r.yMax), color);
        }

        private void PanelBox(Rect r)
        {
            _ui.FillRect(r.min, r.max, NeonPalette.WithAlpha(SalvoColors.Panel, 0.9f));
            Frame(_ui, r, SalvoColors.PanelEdge, 2f);
        }

        /// <summary>A "label  ‹ value ›" row with arrows that change it.</summary>
        private void Stepper(float cx, float y, string label, string value, Action less, Action more, bool enabled = true)
        {
            _ui.Text(label, new Vector2(cx - 40f, y), 20f, SalvoColors.InkDim, TextAlign.Right, 0f);
            Button(new Rect(cx, y - 12f, 50f, 44f), "<", SalvoColors.Accent, enabled, less);
            _ui.Text(value, new Vector2(cx + 200f, y), 22f, enabled ? SalvoColors.Ink : SalvoColors.Disabled, TextAlign.Center, 0f);
            Button(new Rect(cx + 350f, y - 12f, 50f, 44f), ">", SalvoColors.Accent, enabled, more);
        }

        private string _hint = "";
        private float _hintAt = -10f;

        /// <summary>A short note from the screens themselves (sound or camera switched), shown like the game's notes.</summary>
        private void Hint(string text) { _hint = text; _hintAt = Now; }

        private void DrawNote()
        {
            bool mine = Now - _hintAt < 3f && (_game == null || _hintAt >= _game.NoteAt);
            string text = mine ? _hint : _game?.Note ?? "";
            float at = mine ? _hintAt : _game?.NoteAt ?? -10f;
            if (text.Length == 0 || Now - at > 5f) return;
            float a = Mathf.Clamp01(5f - (Now - at));
            _ui.Text(text, new Vector2(MapW * 0.5f, MapH - 150f), 22f, NeonPalette.WithAlpha(SalvoColors.Warn, a), TextAlign.Center, 0f);
        }
    }

    /// <summary>SALVO's flat palette: a dusk sky, layered violet hills, dark ground, bright cannons.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class SalvoColors
    {
        public static readonly Color SkyTop = new Color(0.075f, 0.082f, 0.20f);
        public static readonly Color SkyMid = new Color(0.36f, 0.22f, 0.40f);
        public static readonly Color SkyLow = new Color(0.96f, 0.56f, 0.40f);
        public static readonly Color Sun = new Color(1.00f, 0.82f, 0.55f);
        public static readonly Color[] Hills =
        {
            new Color(0.62f, 0.38f, 0.47f), new Color(0.43f, 0.26f, 0.40f), new Color(0.28f, 0.17f, 0.31f),
        };
        public static readonly Color Ground = new Color(0.10f, 0.075f, 0.14f);
        public static readonly Color Crust = new Color(0.33f, 0.23f, 0.33f);
        public static readonly Color Dirt = new Color(0.45f, 0.32f, 0.26f);
        public static readonly Color Panel = new Color(0.07f, 0.06f, 0.12f);
        public static readonly Color PanelEdge = new Color(0.36f, 0.28f, 0.48f);
        public static readonly Color Ink = new Color(0.97f, 0.94f, 0.90f);
        public static readonly Color InkDim = new Color(0.70f, 0.64f, 0.74f);
        public static readonly Color Accent = new Color(1.00f, 0.70f, 0.36f);
        public static readonly Color Warn = new Color(1.00f, 0.80f, 0.40f);
        public static readonly Color Bad = new Color(1.00f, 0.38f, 0.38f);
        public static readonly Color Good = new Color(0.55f, 0.95f, 0.55f);
        public static readonly Color Disabled = new Color(0.38f, 0.35f, 0.42f);
        public static readonly Color Dead = new Color(0.30f, 0.28f, 0.33f);
        public static readonly Color Blast = new Color(1.00f, 0.78f, 0.35f);
        public static readonly Color BlastCore = new Color(1.00f, 0.97f, 0.85f);
        public static readonly Color[] Cannons =
        {
            new Color(0.33f, 0.86f, 0.96f), new Color(0.98f, 0.42f, 0.66f), new Color(0.66f, 0.93f, 0.35f),
            new Color(1.00f, 0.76f, 0.30f), new Color(0.93f, 0.93f, 0.96f), new Color(0.68f, 0.56f, 1.00f),
        };
        public static Color Of(int cannon) => cannon < 0 ? Ink : Cannons[cannon % Cannons.Length];
    }
}
