using System;
using System.Collections.Generic;
using Coachbots.Audio;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// OPTIONS (from the title): music and sound volume, which microphone and speakers Windows uses (see
    /// <see cref="AudioDevices"/>), and the MUSIC TEST screen, which plays any song, skips
    /// sections, and switches each layer and the coaching calm on and off for listening.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private bool _optionsOpen, _musicTestOpen;
        private int _optionsFocus;
        private int _sliderDragging = -1; // 0 music, 1 sound
        private Rect _musicSlider, _soundSlider;
        private int _testSong = -1, _testMutes;
        private bool _testCalm;
        private const int OptionRows = 7; // music, sound, microphone, speakers, voice orders, music test, back
        private List<AudioDevices.Device> _mics = new List<AudioDevices.Device>(), _speakers = new List<AudioDevices.Device>();
        private int _micAt = -1, _speakerAt = -1;
        private string _deviceNote;

        private static readonly (string label, int bit)[] TestLayers =
        {
            ("PADS", 1 << (int)Bus.Pad), ("BASS", 1 << (int)Bus.Bass), ("ARP", 1 << (int)Bus.Arp), ("LEAD", 1 << (int)Bus.Lead),
            ("BELLS", 1 << (int)Bus.Bell), ("KICK", 1 << (int)Bus.Drums), ("CLAP", 1 << (int)Bus.Snare), ("HATS", 1 << (int)Bus.Hats),
            ("TAPE HISS", MusicEngine.HissBit), ("VOICE", MusicEngine.VoiceBit),
        };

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
                if (dir != 0 && (_optionsFocus == 2 || _optionsFocus == 3)) StepDevice(_optionsFocus == 2, dir);
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                {
                    if (_optionsFocus == 2 || _optionsFocus == 3) StepDevice(_optionsFocus == 2, 1);
                    if (_optionsFocus == 4) VoiceRowPressed();
                    if (_optionsFocus == 5) { OpenMusicTest(); return; }
                    if (_optionsFocus == 6) { CloseOptions(); return; }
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
                }
                if (!m.leftButton.isPressed) _sliderDragging = -1;
                if (_sliderDragging == 0) SetMusicVolume(Mathf.InverseLerp(_musicSlider.xMin, _musicSlider.xMax, at.x));
                if (_sliderDragging == 1) SetSoundVolume(Mathf.InverseLerp(_soundSlider.xMin, _soundSlider.xMax, at.x));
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

            _canvas.FillRect(c + new Vector2(-380f, -366f), c + new Vector2(380f, 290f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.85f));
            _canvas.Rect(c + new Vector2(-380f, -366f), c + new Vector2(380f, 290f), 2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 1f);
            _canvas.Text("OPTIONS", c + new Vector2(0f, 230f), 30f, NeonPalette.Bright, TextAlign.Center, 1.2f, 0.15f);

            _musicSlider = DrawSlider(c + new Vector2(0f, 160f), "MUSIC", _musicVolume, _optionsFocus == 0);
            _soundSlider = DrawSlider(c + new Vector2(0f, 90f), "SOUND", _soundVolume, _optionsFocus == 1);
            _canvas.Text("MENU BLIPS AND MATCH SOUND EFFECTS", c + new Vector2(0f, 54f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);

            DrawDevicePicker(c + new Vector2(0f, 0f), "MICROPHONE", true, _optionsFocus == 2);
            DrawDevicePicker(c + new Vector2(0f, -60f), "SPEAKERS", false, _optionsFocus == 3);
            _canvas.Text(_deviceNote ?? (!AudioDevices.Supported ? "SET THESE IN YOUR SYSTEM'S SOUND SETTINGS"
                    : LocalEar.On ? "THE MICROPHONE IS THE GAME'S OWN CHOICE  ·  SPEAKERS CHANGE WINDOWS' DEFAULT, FOR THE WHOLE PC"
                    : "THIS CHANGES WINDOWS' DEFAULT DEVICE, FOR EVERYTHING ON THIS PC"),
                c + new Vector2(0f, -100f), 8f, _deviceNote != null ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Center, 0.1f);

            // Voice orders: Windows dictation, or the game's own listening (LocalEar) once its model is on this PC.
            _canvas.Text("VOICE ORDERS", c + new Vector2(-340f, -146f), 13f, _optionsFocus == 4 ? NeonPalette.Bright : NeonPalette.Text, TextAlign.Left, _optionsFocus == 4 ? 0.8f : 0.4f);
            string voice = LocalEar.Downloading ? $"GETTING THE MODEL  {Mathf.RoundToInt(LocalEar.DownloadProgress * 100f)}%  ·  CANCEL"
                : LocalEar.On ? "THE GAME LISTENS  ·  ON THIS PC"
                : LocalEar.HasModel ? "WINDOWS LISTENS  ·  SWITCH TO THE GAME"
                : "WINDOWS LISTENS  ·  GET THE GAME'S OWN (488 MB)";
            NetButton(new Rect(c.x - 170f, c.y - 162f, 510f, 44f), voice, LocalEar.On ? NeonPalette.Energy : NeonPalette.Amber, true, VoiceRowPressed, _optionsFocus == 4, 10f);
            _canvas.Text(LocalEar.DownloadProblem ?? "THE GAME'S OWN LISTENING NEEDS A GRAPHICS CARD TO BE QUICK  ·  YOUR VOICE STAYS ON THIS PC",
                c + new Vector2(0f, -184f), 8f, LocalEar.DownloadProblem != null ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Center, 0.1f);

            NetButton(new Rect(c.x - 160f, c.y - 256f, 320f, 48f), "MUSIC TEST", NeonPalette.Energy, _music != null, OpenMusicTest, _optionsFocus == 5);
            NetButton(new Rect(c.x - 160f, c.y - 316f, 320f, 48f), "BACK", NeonPalette.TextDim, true, CloseOptions, _optionsFocus == 6);
            _canvas.Text("UP/DOWN CHOOSE  ·  LEFT/RIGHT OR CLICK TO SET  ·  ENTER  ·  ESC BACK", c + new Vector2(0f, -346f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }

        /// <summary>One device row: its name between a previous and a next button.</summary>
        private void DrawDevicePicker(Vector2 at, string label, bool microphone, bool focused)
        {
            List<AudioDevices.Device> list = microphone ? _mics : _speakers;
            int cur = microphone ? _micAt : _speakerAt;
            Color col = focused ? NeonPalette.Bright : NeonPalette.Text;
            _canvas.Text(label, at + new Vector2(-340f, -6f), 13f, col, TextAlign.Left, focused ? 0.8f : 0.4f);
            string name = list.Count == 0 ? "NONE FOUND" : cur < 0 ? "NONE CHOSEN" : list[cur].Name.ToUpperInvariant();
            if (name.Length > 34) name = name.Substring(0, 33) + "...";
            bool many = list.Count > 1 || (list.Count == 1 && cur < 0);
            NetButton(new Rect(at.x - 170f, at.y - 20f, 40f, 40f), "<", NeonPalette.Energy, many, () => StepDevice(microphone, -1), false, 12f);
            _canvas.Text(name, at + new Vector2(85f, -5f), 10f, list.Count == 0 ? NeonPalette.TextDim : NeonPalette.Energy, TextAlign.Center, focused ? 0.7f : 0.35f);
            NetButton(new Rect(at.x + 300f, at.y - 20f, 40f, 40f), ">", NeonPalette.Energy, many, () => StepDevice(microphone, 1), false, 12f);
            if (list.Count > 1 && cur >= 0) _canvas.Text($"{cur + 1}/{list.Count}", at + new Vector2(85f, -24f), 7f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }

        /// <summary>A labelled volume slider; returns its track (for clicks and drags).</summary>
        private Rect DrawSlider(Vector2 at, string label, float value, bool focused)
        {
            Color col = focused ? NeonPalette.Bright : NeonPalette.Text;
            _canvas.Text(label, at + new Vector2(-280f, -6f), 13f, col, TextAlign.Left, focused ? 0.8f : 0.4f);
            var track = new Rect(at.x - 150f, at.y - 3f, 330f, 6f);
            _canvas.FillRect(track.min, track.max, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.25f));
            _canvas.FillRect(track.min, new Vector2(track.xMin + track.width * value, track.yMax), NeonPalette.WithAlpha(NeonPalette.Energy, focused ? 0.9f : 0.6f));
            float kx = track.xMin + track.width * value;
            _canvas.Rect(new Vector2(kx - 7f, at.y - 13f), new Vector2(kx + 7f, at.y + 13f), focused ? 2.2f : 1.5f, NeonPalette.Energy, focused ? 1.1f : 0.5f);
            _canvas.Text(Mathf.RoundToInt(value * 100f) + "%", at + new Vector2(280f, -6f), 12f, col, TextAlign.Right, 0.3f);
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
            NetButton(new Rect(c.x - 160f, c.y - 400f, 320f, 38f), "BACK", NeonPalette.TextDim, true, CloseMusicTest, false);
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
