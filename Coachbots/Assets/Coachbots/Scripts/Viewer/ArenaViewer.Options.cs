using System;
using System.Collections.Generic;
using Coachbots.Audio;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// OPTIONS (from the title): music and sound volume, which microphone and speakers Windows uses (see
    /// <see cref="AudioDevices"/>), window or fullscreen and its size (<see cref="DisplaySettings"/>), and the MUSIC TEST screen, which plays any song, skips
    /// sections, and switches each layer and the coaching calm on and off for listening.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private bool _optionsOpen, _musicTestOpen;
        private int _optionsFocus;
        private int _sliderDragging = -1; // 0 music, 1 sound, 2 voices
        private Rect _musicSlider, _soundSlider, _voicesSlider;

        private void SetVoicesVolume(float v)
        {
            _voicesVolume = Mathf.Clamp01(Mathf.Round(v * 20f) / 20f);
            PlayerPrefs.SetFloat(VoicesPref, _voicesVolume);
        }
        private int _testSong = -1, _testMutes;
        private bool _testCalm;
        private const int OptionRows = 10; // music, sound, voices, microphone, speakers, voice orders, display, size, music test, back
        private List<AudioDevices.Device> _mics = new List<AudioDevices.Device>(), _speakers = new List<AudioDevices.Device>();
        private int _micAt = -1, _speakerAt = -1;
        private string _deviceNote;

        private static readonly (string label, int bit)[] TestLayers =
        {
            ("PADS", 1 << (int)Bus.Pad), ("BASS", 1 << (int)Bus.Bass), ("ARP", 1 << (int)Bus.Arp), ("LEAD", 1 << (int)Bus.Lead),
            ("BELLS", 1 << (int)Bus.Bell), ("KICK", 1 << (int)Bus.Drums), ("CLAP", 1 << (int)Bus.Snare), ("HATS", 1 << (int)Bus.Hats),
            ("TAPE HISS", MusicEngine.HissBit), ("VOICE", MusicEngine.VoiceBit),
        };

        /// <summary>The music test takes the music over, so not from inside a match.</summary>
        private bool CanMusicTest => _music != null && !_menuOpen;

        private void OpenOptions() { _optionsOpen = true; _optionsFocus = 0; _deviceNote = null; ReadDevices(); }

        private void ReadDevices()
        {
            _speakers = AudioDevices.List(false, out _speakerAt);
            if (!LocalEar.On) { _mics = AudioDevices.List(true, out _micAt); return; }
            // The game's own listening: Unity's microphone names, and the one the player chose (first, if none yet).
            _mics = new List<AudioDevices.Device>();
            _micAt = -1;
            try
            {
                foreach (string d in Microphone.devices)
                {
                    if (d == LocalEar.Mic) _micAt = _mics.Count;
                    _mics.Add(new AudioDevices.Device { Id = d, Name = d });
                }
            }
            catch (Exception) { }
            if (_micAt < 0 && _mics.Count > 0) _micAt = 0;
        }

        /// <summary>VOICE ORDERS: switches between Windows dictation and the game's own listening, or fetches its model.</summary>
        private void VoiceRowPressed()
        {
            if (LocalEar.Downloading) { LocalEar.CancelDownload(); return; }
            if (!LocalEar.On && !LocalEar.HasModel) { LocalEar.Download(); return; }
            LocalEar.On = !LocalEar.On;
            ReadDevices();
        }

        /// <summary>The next (or previous) microphone or speakers becomes Windows' default, for the whole PC.</summary>
        private void StepDevice(bool microphone, int dir)
        {
            List<AudioDevices.Device> list = microphone ? _mics : _speakers;
            if (list.Count == 0) return;
            int at = microphone ? _micAt : _speakerAt;
            int next = ((at < 0 ? 0 : at + dir) % list.Count + list.Count) % list.Count;
            // With the game's own listening on, the microphone is the game's choice and Windows is left alone.
            if (microphone && LocalEar.On) { LocalEar.Mic = list[next].Id; ReadDevices(); _deviceNote = null; return; }
            bool ok = AudioDevices.SetDefault(list[next].Id);
            ReadDevices();
            _deviceNote = ok ? null : "WINDOWS WOULDN'T SWITCH IT  ·  SET IT IN WINDOWS' SOUND SETTINGS";
        }

        private void CloseOptions()
        {
            _optionsOpen = false;
            _sliderDragging = -1;
            PlayerPrefs.Save();
        }

        private void OpenMusicTest()
        {
            _musicTestOpen = true;
            _testSong = -1; _testMutes = 0; _testCalm = false; _testLayers = 0;
            if (_music != null) { _music.Calm = 0f; _music.Mutes = 0; _music.Layers = 0; }
        }

        private void CloseMusicTest()
        {
            _musicTestOpen = false;
            _musicMode = MusicMode.None; // the menus pick their music up again
            if (_music != null) { _music.Mutes = 0; _music.Calm = 0f; _music.Layers = 0; }
        }

        private void TestPlay(int song)
        {
            if (_music == null || song < 0 || song >= _menuSongs.Length) return;
            _testSong = song;
            _music.Play(_menuSongs[song]);
        }

        private void TestStop() { _testSong = -1; _music?.Stop(); }

        private void ToggleTestLayer(int bit) { _testMutes ^= bit; if (_music != null) _music.Mutes = _testMutes; }

        private void ToggleTestCalm() { _testCalm = !_testCalm; if (_music != null) _music.Calm = _testCalm ? 1f : 0f; }

        // ============================================================ update

        private void UpdateOptions()
        {
            Keyboard k = Keyboard.current;
            bool fetching = LocalEar.Downloading;
            LocalEar.DownloadPoll();
            if (fetching && !LocalEar.Downloading && LocalEar.HasModel) { LocalEar.On = true; ReadDevices(); } // it arrived: on it goes
            if (_musicTestOpen)
            {
                if (k != null && k.escapeKey.wasPressedThisFrame) { CloseMusicTest(); return; }
                ClickNetHits();
                return;
            }
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame) { CloseOptions(); return; }
                if (k.downArrowKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame) _optionsFocus = (_optionsFocus + 1) % OptionRows;
                if (k.upArrowKey.wasPressedThisFrame) _optionsFocus = (_optionsFocus + OptionRows - 1) % OptionRows;
                int dir = k.rightArrowKey.wasPressedThisFrame ? 1 : k.leftArrowKey.wasPressedThisFrame ? -1 : 0;
                if (dir != 0 && _optionsFocus == 0) SetMusicVolume(_musicVolume + 0.05f * dir);
                if (dir != 0 && _optionsFocus == 1) SetSoundVolume(_soundVolume + 0.05f * dir);
                if (dir != 0 && _optionsFocus == 2) SetVoicesVolume(_voicesVolume + 0.05f * dir);
                if (dir != 0 && (_optionsFocus == 3 || _optionsFocus == 4)) StepDevice(_optionsFocus == 3, dir);
                if (dir != 0 && _optionsFocus == 6) DisplaySettings.ToggleFullscreen();
                if (dir != 0 && _optionsFocus == 7) DisplaySettings.StepSize(dir);
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                {
                    if (_optionsFocus == 3 || _optionsFocus == 4) StepDevice(_optionsFocus == 3, 1);
                    if (_optionsFocus == 5) VoiceRowPressed();
                    if (_optionsFocus == 6) DisplaySettings.ToggleFullscreen();
                    if (_optionsFocus == 7) DisplaySettings.StepSize(DisplaySettings.CanStep(1) ? 1 : -1);
                    if (_optionsFocus == 8 && CanMusicTest) { OpenMusicTest(); return; }
                    if (_optionsFocus == 9) { CloseOptions(); return; }
                }
            }

            // Sliders: click or drag along them.
            Mouse m = Mouse.current;
            if (m != null)
            {
                Vector2 at = _cam.ScreenToWorldPoint(m.position.ReadValue());
                if (m.leftButton.wasPressedThisFrame)
                {
                    if (GrowSlider(_musicSlider).Contains(at)) { _sliderDragging = 0; _optionsFocus = 0; }
                    else if (GrowSlider(_soundSlider).Contains(at)) { _sliderDragging = 1; _optionsFocus = 1; }
                    else if (GrowSlider(_voicesSlider).Contains(at)) { _sliderDragging = 2; _optionsFocus = 2; }
                }
                if (!m.leftButton.isPressed) _sliderDragging = -1;
                if (_sliderDragging == 0) SetMusicVolume(Mathf.InverseLerp(_musicSlider.xMin, _musicSlider.xMax, at.x));
                if (_sliderDragging == 1) SetSoundVolume(Mathf.InverseLerp(_soundSlider.xMin, _soundSlider.xMax, at.x));
                if (_sliderDragging == 2) SetVoicesVolume(Mathf.InverseLerp(_voicesSlider.xMin, _voicesSlider.xMax, at.x));
                if (_sliderDragging >= 0) return;
            }
            ClickNetHits();
        }

        private static Rect GrowSlider(Rect r) => new Rect(r.x - 12f, r.y - 14f, r.width + 24f, r.height + 28f);

        // ============================================================ draw

        private void DrawOptions()
        {
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            _netHits.Clear();
            Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
            if (_musicTestOpen) { DrawMusicTest(c); return; }

            // One grid for every row: icons down the left, each control across the same band on the right.
            _canvas.FillRect(c + new Vector2(-380f, -350f), c + new Vector2(380f, 380f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.92f));
            _canvas.Rect(c + new Vector2(-380f, -350f), c + new Vector2(380f, 380f), 2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 1f);
            DrawIcon(Icon.Options, c + new Vector2(0f, 322f), 21f, NeonPalette.Bright, 0.35f);

            _musicSlider = DrawSlider(c + new Vector2(0f, 244f), Icon.Music, "MUSIC", _musicVolume, _optionsFocus == 0);
            _soundSlider = DrawSlider(c + new Vector2(0f, 186f), Icon.Speaker, "SOUND EFFECTS", _soundVolume, _optionsFocus == 1);
            _voicesSlider = DrawSlider(c + new Vector2(0f, 128f), Icon.Talk, "VOICES: FIGHTERS, CORNERS AND THE BOOKIE IN PUNCH!", _voicesVolume, _optionsFocus == 2);
            DrawDevicePicker(c + new Vector2(0f, 70f), Icon.Mic, "MICROPHONE", true, _optionsFocus == 3);
            DrawDevicePicker(c + new Vector2(0f, 12f), Icon.Headphones, "SPEAKERS", false, _optionsFocus == 4);

            // Voice orders: Windows dictation, or the game's own listening (LocalEar) once its model is on this PC.
            OptionLabel(c + new Vector2(0f, -46f), Icon.Ear, LocalEar.On ? "WHO TURNS WHAT YOU SAY INTO WORDS: THE GAME. YOUR VOICE STAYS ON THIS PC"
                : "WHO TURNS WHAT YOU SAY INTO WORDS: WINDOWS. THE GAME CAN DO IT ITSELF, AND NEEDS A GRAPHICS CARD FOR IT", _optionsFocus == 5);
            string voice = LocalEar.Downloading ? $"{Mathf.RoundToInt(LocalEar.DownloadProgress * 100f)}%  ·  CANCEL" : LocalEar.On ? "THIS GAME" : LocalEar.HasModel ? "WINDOWS" : "WINDOWS  ·  GET OURS (488 MB)";
            NetButton(new Rect(c.x + BandLeft, c.y - 66f, BandRight - BandLeft, 40f), voice, LocalEar.On ? NeonPalette.Energy : NeonPalette.Amber, true, VoiceRowPressed, _optionsFocus == 5, 11f,
                LocalEar.Downloading || !LocalEar.HasModel ? Icon.Download : Icon.None);

            // The window: fullscreen or not, and how big.
            string editor = Application.isEditor ? "\nTAKES EFFECT IN THE BUILT GAME, NOT THE EDITOR" : "";
            OptionLabel(c + new Vector2(0f, -104f), Icon.Monitor, "FULLSCREEN OR A WINDOW" + editor, _optionsFocus == 6);
            NetButton(new Rect(c.x + BandLeft, c.y - 124f, BandRight - BandLeft, 40f), DisplaySettings.Fullscreen ? "FULLSCREEN" : "WINDOW", NeonPalette.Energy, true, DisplaySettings.ToggleFullscreen, _optionsFocus == 6, 11f);
            OptionLabel(c + new Vector2(0f, -162f), Icon.Size, (DisplaySettings.Fullscreen ? "SIZE: DRAWN AT THIS SIZE AND STRETCHED TO THE SCREEN" : "WINDOW SIZE") + editor, _optionsFocus == 7);
            NetButton(new Rect(c.x + BandLeft, c.y - 182f, 40f, 40f), null, NeonPalette.Energy, DisplaySettings.CanStep(-1), () => DisplaySettings.StepSize(-1), false, 12f, Icon.Left);
            _canvas.Text($"{DisplaySettings.Size.x} X {DisplaySettings.Size.y}", c + new Vector2((BandLeft + BandRight) * 0.5f, -167f), 11f, NeonPalette.Bright, TextAlign.Center, _optionsFocus == 7 ? 0.7f : 0.35f);
            NetButton(new Rect(c.x + BandRight - 40f, c.y - 182f, 40f, 40f), null, NeonPalette.Energy, DisplaySettings.CanStep(1), () => DisplaySettings.StepSize(1), false, 12f, Icon.Right);

            string problem = _deviceNote ?? LocalEar.DownloadProblem;
            if (!string.IsNullOrEmpty(problem)) _canvas.Text(problem, c + new Vector2(0f, -226f), 10f, NeonPalette.Amber, TextAlign.Center, 0.3f);

            NetButton(new Rect(c.x - 340f, c.y - 312f, 100f, 48f), null, NeonPalette.Energy, CanMusicTest, OpenMusicTest, _optionsFocus == 8, 13f, Icon.Play, "HEAR THE GAME'S MUSIC AND SOUNDS");
            NetButton(new Rect(c.x - 120f, c.y - 312f, 460f, 48f), null, NeonPalette.Text, true, CloseOptions, _optionsFocus == 9, 13f, Icon.Check, "DONE  ·  ESC");
        }

        // Every row's icon sits at LabelLeft; every control runs from BandLeft to BandRight (from the centre).
        private const float LabelLeft = -320f, BandLeft = -240f, BandRight = 340f;

        /// <summary>A row's icon, and its words as the tip of the whole row.</summary>
        private void OptionLabel(Vector2 at, Icon icon, string tip, bool focused)
        {
            DrawIcon(icon, at + new Vector2(LabelLeft, 0f), 13f, focused ? NeonPalette.Bright : NeonPalette.Text, focused ? 0.9f : 0.4f);
            Tip(new Rect(at.x - 350f, at.y - 27f, 700f, 54f), tip, focused);
        }

        /// <summary>One device row: its name between a previous and a next button.</summary>
        private void DrawDevicePicker(Vector2 at, Icon icon, string label, bool microphone, bool focused)
        {
            List<AudioDevices.Device> list = microphone ? _mics : _speakers;
            int cur = microphone ? _micAt : _speakerAt;
            bool wholePc = !(microphone && LocalEar.On);
            OptionLabel(at, icon, label + (wholePc ? "\nCHANGES IT FOR THE WHOLE PC, NOT JUST THIS GAME" : "\nTHIS GAME ONLY"), focused);
            // Always on show: the mouse changes it without ever choosing the row.
            if (wholePc) DrawIcon(Icon.Warning, at + new Vector2(LabelLeft + 38f, 0f), 9f, NeonPalette.Amber, 0.5f);
            string name = list.Count == 0 ? "NONE FOUND" : cur < 0 ? "NONE CHOSEN" : ShortDevice(list[cur].Name);
            bool many = list.Count > 1 || (list.Count == 1 && cur < 0);
            NetButton(new Rect(at.x + BandLeft, at.y - 20f, 40f, 40f), null, NeonPalette.Energy, many, () => { _optionsFocus = microphone ? 3 : 4; StepDevice(microphone, -1); }, false, 12f, Icon.Left);
            _canvas.Text(name, at + new Vector2((BandLeft + BandRight) * 0.5f, -5f), 11f, list.Count == 0 ? NeonPalette.Text : NeonPalette.Bright, TextAlign.Center, focused ? 0.7f : 0.35f);
            NetButton(new Rect(at.x + BandRight - 40f, at.y - 20f, 40f, 40f), null, NeonPalette.Energy, many, () => { _optionsFocus = microphone ? 3 : 4; StepDevice(microphone, 1); }, false, 12f, Icon.Right);
        }

        /// <summary>"Microphone (BlackShark V3 X)" → "BLACKSHARK V3 X": the row already says which kind it is.</summary>
        private static string ShortDevice(string name)
        {
            int open = name.IndexOf('('), close = name.LastIndexOf(')');
            if (open >= 0 && close > open + 1) name = name.Substring(open + 1, close - open - 1);
            name = name.Trim().ToUpperInvariant();
            return name.Length > 30 ? name.Substring(0, 29) + "..." : name;
        }

        /// <summary>A volume slider with its icon; returns its track (for clicks and drags).</summary>
        private Rect DrawSlider(Vector2 at, Icon icon, string tip, float value, bool focused)
        {
            OptionLabel(at, icon, tip, focused);
            var track = new Rect(at.x + BandLeft, at.y - 3f, BandRight - BandLeft - 70f, 6f);
            _canvas.FillRect(track.min, track.max, NeonPalette.WithAlpha(NeonPalette.Text, 0.3f));
            _canvas.FillRect(track.min, new Vector2(track.xMin + track.width * value, track.yMax), NeonPalette.WithAlpha(NeonPalette.Energy, focused ? 0.9f : 0.6f));
            float kx = track.xMin + track.width * value;
            _canvas.Rect(new Vector2(kx - 7f, at.y - 13f), new Vector2(kx + 7f, at.y + 13f), focused ? 2.2f : 1.5f, NeonPalette.Energy, focused ? 1.1f : 0.5f);
            _canvas.Text(Mathf.RoundToInt(value * 100f) + "%", at + new Vector2(BandRight, -6f), 12f, focused ? NeonPalette.Bright : NeonPalette.Text, TextAlign.Right, 0.3f);
            return track;
        }

        private void DrawMusicTest(Vector2 c)
        {
            _canvas.FillRect(c + new Vector2(-560f, -425f), c + new Vector2(560f, 405f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.9f));
            _canvas.Rect(c + new Vector2(-560f, -425f), c + new Vector2(560f, 405f), 2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 1f);
            _canvas.Text("MUSIC TEST", c + new Vector2(0f, 362f), 24f, NeonPalette.Bright, TextAlign.Center, 1.2f, 0.15f);

            // Songs: the menus' (plain), the matches' (with the riser in).
            _canvas.Text("MENU MUSIC", c + new Vector2(-520f, 322f), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            for (int i = 0; i < _menuSongs.Length; i++)
            {
                int song = i;
                NetButton(new Rect(c.x - 520f + i * 250f, c.y + 262f, 230f, 44f), _menuSongs[i].Name, NeonPalette.Teams[i % 2], true, () => TestPlay(song), _testSong == i, 11f);
            }
            NetButton(new Rect(c.x + 290f, c.y + 262f, 230f, 44f), "STOP", NeonPalette.TextDim, _testSong >= 0, TestStop, false, 11f);
            _canvas.Text("MATCH MUSIC  ·  WITH THE RISER IN", c + new Vector2(-520f, 244f), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            for (int i = 0; i < _matchSongs.Length; i++)
            {
                int song = i;
                NetButton(new Rect(c.x - 520f + i * 250f, c.y + 184f, 230f, 44f), _matchSongs[i].Name, NeonPalette.Amber, true, () => TestPlayMatch(song), _testSong == 100 + i, 11f);
            }
            if (_salvoSong != null)
                NetButton(new Rect(c.x - 520f + _matchSongs.Length * 250f, c.y + 184f, 290f, 44f), "SALVO: " + _salvoSong.Name, NeonPalette.Teams[1], true, () => TestPlayMatch(_matchSongs.Length), _testSong == 100 + _matchSongs.Length, 9f);

            // What's playing.
            string now = "NOTHING PLAYING";
            if (_music != null && _music.Playing && _music.NowSong.Length > 0)
                now = $"{_music.NowSong}  ·  {_music.NowSection.ToUpperInvariant()}  ·  BAR {_music.NowBar}/{_music.NowBars}  ·  PASS {_music.NowPass}  ·  {_music.NowChord}";
            _canvas.Text(now, c + new Vector2(0f, 150f), 12f, NeonPalette.Energy, TextAlign.Center, 0.6f);
            NetButton(new Rect(c.x - 275f, c.y + 90f, 260f, 42f), "NEXT SECTION", NeonPalette.Amber, _testSong >= 0, () => _music.SkipSection(), false, 11f);
            NetButton(new Rect(c.x + 15f, c.y + 90f, 260f, 42f), "SAY SOMETHING", NeonPalette.Amber, _testSong >= 0, () => _music.SayNow(), false, 11f);
            if (_music != null && _music.NowSpeech.Length > 0)
                _canvas.Text("VOICE: \"" + _music.NowSpeech.ToUpperInvariant() + "\"", c + new Vector2(0f, 70f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);

            // Layers.
            _canvas.Text("LAYERS  ·  CLICK TO MUTE OR UNMUTE", c + new Vector2(-520f, 42f), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            for (int i = 0; i < TestLayers.Length; i++)
            {
                (string label, int bit) = TestLayers[i];
                bool on = (_testMutes & bit) == 0;
                int col = i % 5, row = i / 5;
                var r = new Rect(c.x - 520f + col * 210f, c.y - 18f - row * 56f, 195f, 44f);
                NetButton(r, label + (on ? "  ON" : "  OFF"), on ? NeonPalette.Energy : NeonPalette.TextDim, true, () => ToggleTestLayer(bit), on, 10f);
            }

            // The match's own layers, and the coaching mix.
            _canvas.Text("MATCH LAYERS  ·  WHAT THE GAME SWITCHES ON", c + new Vector2(-520f, -96f), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            (string label, int layer)[] match = { ("ZONE IS UP", MusicEngine.LayerZone), ("LAST SECONDS", MusicEngine.LayerFinal), ("YOU'RE HURT", MusicEngine.LayerHurt) };
            for (int i = 0; i < match.Length; i++)
            {
                int bit = 1 << match[i].layer;
                bool on = (_testLayers & bit) != 0;
                NetButton(new Rect(c.x - 520f + i * 210f, c.y - 160f, 195f, 44f), match[i].label + (on ? "  ON" : "  OFF"), NeonPalette.Teams[1], true, () => ToggleMatchLayer(bit), on, 10f);
            }
            NetButton(new Rect(c.x - 520f + 4 * 210f, c.y - 160f, 195f, 44f), _testCalm ? "COACHING  ON" : "COACHING  OFF", NeonPalette.Amber, true, ToggleTestCalm, _testCalm, 10f);

            // Stings.
            _canvas.Text("END OF A MATCH", c + new Vector2(-520f, -188f), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            (string label, OneShots.Sting kind)[] stings = { ("WIN STING", OneShots.Sting.Win), ("LOSE STING", OneShots.Sting.Lose), ("NEUTRAL STING", OneShots.Sting.Neutral) };
            for (int i = 0; i < stings.Length; i++)
            {
                OneShots.Sting kind = stings[i].kind;
                NetButton(new Rect(c.x - 520f + i * 210f, c.y - 252f, 195f, 44f), stings[i].label, NeonPalette.Teams[0], _music != null, () => TestSting(kind), false, 10f);
            }

            // Every sound effect, at the SOUND volume.
            _canvas.Text("SOUND EFFECTS  ·  MENUS, THE ARENA, SALVO", c + new Vector2(-520f, -268f), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            int sounds = SfxBank.Count, perRow = (sounds + 2) / 3;
            float cell = 1040f / perRow;
            for (int i = 0; i < sounds; i++)
            {
                SfxId id = (SfxId)i;
                float x = c.x - 520f + (i % perRow) * cell, y = c.y - 302f - (i / perRow) * 28f;
                NetButton(new Rect(x, y, cell - 4f, 24f), SfxLabel(id), i < 5 ? NeonPalette.Teams[1] : id >= SfxId.Launch ? NeonPalette.Amber : NeonPalette.Teams[0], _music != null, () => Sfx(id), false, 6.5f);
            }
            BackButton(_netHits, "BACK  ·  ESC", CloseMusicTest);
        }

        private int _testLayers;

        private void TestPlayMatch(int song)
        {
            if (_music == null || song < 0 || song > _matchSongs.Length || (song == _matchSongs.Length && _salvoSong == null)) return;
            _testSong = 100 + song;
            _music.StartMatch(song < _matchSongs.Length ? _matchSongs[song] : _salvoSong);
        }

        private void ToggleMatchLayer(int bit) { _testLayers ^= bit; if (_music != null) _music.Layers = _testLayers; }

        /// <summary>"CoverBroken" → "COVER BROKEN".</summary>
        private static string SfxLabel(SfxId id)
        {
            string name = id.ToString();
            var b = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++) { if (i > 0 && char.IsUpper(name[i])) b.Append(' '); b.Append(char.ToUpperInvariant(name[i])); }
            return b.ToString();
        }

        private void TestSting(OneShots.Sting kind) { _testSong = -1; _music?.Sting(kind); }
    }
}
