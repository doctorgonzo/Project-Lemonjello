using System;
using System.Collections.Generic;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>The panels that open over any screen: the pause menu (Esc in a match), HOW TO PLAY, and OPTIONS.</summary>
    public sealed partial class SalvoViewer
    {
        private enum Overlay { None, Pause, HowTo, Options }
        private Overlay _overlay, _overlayUnder;

        private void Open(Overlay o)
        {
            _overlayUnder = _overlay == Overlay.Pause ? Overlay.Pause : Overlay.None;
            _overlay = o;
            _focusOn = false;
            if (o == Overlay.Options) ReadDevices();
        }

        private void CloseOverlay()
        {
            if (_overlay == Overlay.Options) PlayerPrefs.Save();
            _overlay = _overlayUnder;
            _overlayUnder = Overlay.None;
            _focusOn = false;
        }

        private void DrawOverlay()
        {
            if (_overlay == Overlay.None) return;
            Rect v = View;
            _ui.FillRect(v.min, v.max, NeonPalette.WithAlpha(SalvoColors.Panel, 0.6f));
            switch (_overlay)
            {
                case Overlay.Pause: DrawPause(); break;
                case Overlay.HowTo: DrawHowTo(); break;
                case Overlay.Options: DrawOptions(); break;
            }
        }

        private void DrawPause()
        {
            Vector2 c = new Vector2(MapW * 0.5f, 480f);
            PanelBox(new Rect(c.x - 420f, c.y - 250f, 840f, 520f), 1f);
            _ui.Text("LEAVE THE MATCH?", c + new Vector2(0f, 196f), 38f, SalvoColors.Accent, TextAlign.Center, 0f);
            _ui.Text(_game != null && _game.Online ? "YOUR CANNON STAYS ON THE FIELD, SILENT. THE SHOT CLOCK IS RUNNING." : "THE SERIES ENDS HERE. THE SHOT CLOCK IS RUNNING.",
                c + new Vector2(0f, 150f), 18f, SalvoColors.InkDim, TextAlign.Center, 0f);
            Button(new Rect(c.x - 240f, c.y + 50f, 480f, 66f), "KEEP PLAYING", SalvoColors.Good, true, CloseOverlay, 24f, main: true);
            Button(new Rect(c.x - 240f, c.y - 30f, 480f, 66f), "HOW TO PLAY", SalvoColors.Cannons[0], true, () => Open(Overlay.HowTo), 22f);
            Button(new Rect(c.x - 240f, c.y - 110f, 480f, 66f), "OPTIONS", SalvoColors.Cannons[0], true, () => Open(Overlay.Options), 22f);
            Button(new Rect(c.x - 240f, c.y - 210f, 480f, 66f), "LEAVE", SalvoColors.Bad, true, () => { _overlay = _overlayUnder = Overlay.None; Back(); }, 22f);
        }

        // ------------------------------------------------------------ how to play

        private static readonly (string Head, string Text)[] HowTo =
        {
            ("THE GOAL", "Be the last cannon standing. Every cannon fires at the same moment, volley after volley."),
            ("CALL YOUR SHOT", "You don't aim. You tell your gunner, in your own words: \"a bit more power\", \"lob it higher\", \"power 70\". Type it and press Enter, or hold TAB and say it. The arrow on your cannon shows where they've set it."),
            ("ADD TO IT", "Orders in one volley add up. When every player's order is in, the volley fires without waiting for the clock."),
            ("READ THE FIELD", "Crosses mark where your last shot came down. The wind at the top changes every volley and pushes shells sideways."),
            ("WEAPONS", "Pick one with F1 to F8 before the volley fires. A repair kit, digout or dirt wall is used instead of a shot: picking it is enough, no words needed."),
            ("DIRT", "Blasts dig the ground out from under cannons, and falls hurt. A buried cannon's shots burst in the dirt on top of it, but each one blows some off: a digout clears it all at once."),
            ("THE SHOP", "Damage, knockouts and surviving pay. Spend it between rounds; what you don't use carries over, except shields."),
            ("THE COMPUTERS", "BRACKETER goes after whoever hit it. BOMBARDIER goes for the strongest and saves up for big shells. MOLE picks on the weakest and buries them."),
        };

        private void DrawHowTo()
        {
            Vector2 c = new Vector2(MapW * 0.5f, 440f);
            Rect r = new Rect(c.x - 820f, c.y - 500f, 1640f, 1010f);
            PanelBox(r, 1f);
            _ui.Text("HOW TO PLAY", new Vector2(c.x, r.yMax - 62f), 36f, SalvoColors.Accent, TextAlign.Center, 0f);
            float y = r.yMax - 122f;
            foreach ((string head, string text) in HowTo)
            {
                _ui.Text(head, new Vector2(r.xMin + 50f, y), 20f, SalvoColors.Cannons[0], TextAlign.Left, 0f);
                foreach (string line in Wrap(text.ToUpperInvariant(), 18f, 1170f))
                {
                    _ui.Text(line, new Vector2(r.xMin + 420f, y), 18f, SalvoColors.Ink, TextAlign.Left, 0f);
                    y -= 32f;
                }
                y -= 18f;
            }
            Button(new Rect(c.x - 150f, r.yMin + 24f, 300f, 58f), "BACK  (ESC)", SalvoColors.InkDim, true, CloseOverlay, 20f, main: true);
        }

        // ------------------------------------------------------------ options

        private static readonly Color RowColor = SalvoColors.Cannons[0];
        private List<AudioDevices.Device> _mics = new List<AudioDevices.Device>();
        private int _micAt = -1;

        private void ReadDevices()
        {
            if (!LocalEar.On) { _mics = AudioDevices.List(true, out _micAt); return; }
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

        private void StepMic(int dir)
        {
            if (_mics.Count == 0) return;
            int next = ((_micAt < 0 ? 0 : _micAt + dir) % _mics.Count + _mics.Count) % _mics.Count;
            if (LocalEar.On) LocalEar.Mic = _mics[next].Id;
            else if (!AudioDevices.SetDefault(_mics[next].Id)) Hint("WINDOWS WOULDN'T SWITCH IT: SET IT IN WINDOWS' SOUND SETTINGS");
            ReadDevices();
        }

        private void SetVolume(ref float volume, string pref, float value)
        {
            volume = Mathf.Clamp01(Mathf.Round(value * 20f) / 20f);
            PlayerPrefs.SetFloat(pref, volume);
            ApplyVolumes();
        }

        private void PressVoice()
        {
            if (LocalEar.Downloading) { LocalEar.CancelDownload(); return; }
            if (!LocalEar.On && !LocalEar.HasModel) { LocalEar.Download(); return; }
            LocalEar.On = !LocalEar.On;
            ReadDevices();
        }

        private bool _wasFetching;

        private void DrawOptions()
        {
            // The game's own listening just finished arriving: on it goes, as in the arena's OPTIONS.
            if (_wasFetching && !LocalEar.Downloading && LocalEar.HasModel) { LocalEar.On = true; ReadDevices(); }
            _wasFetching = LocalEar.Downloading;

            Vector2 c = new Vector2(MapW * 0.5f, 460f);
            Rect r = new Rect(c.x - 620f, c.y - 400f, 1240f, 830f);
            PanelBox(r, 1f);
            _ui.Text("OPTIONS", new Vector2(c.x, r.yMax - 62f), 36f, SalvoColors.Accent, TextAlign.Center, 0f);
            float y = r.yMax - 150f;
            void Row(string label, string value, Action less, Action more, bool canLess = true, bool canMore = true)
            {
                _ui.Text(label, new Vector2(r.xMin + 60f, y), 20f, SalvoColors.InkDim, TextAlign.Left, 0f);
                Button(new Rect(c.x - 170f, y - 14f, 56f, 48f), "<", RowColor, canLess, less);
                Fitted(value, new Vector2(c.x + 200f, y), 20f, 600f, SalvoColors.Ink);
                Button(new Rect(c.x + 514f, y - 14f, 56f, 48f), ">", RowColor, canMore, more);
                y -= 66f;
            }
            Row("MUSIC", Mathf.RoundToInt(_musicVolume * 100f) + "%", () => SetVolume(ref _musicVolume, MusicPref, _musicVolume - 0.05f), () => SetVolume(ref _musicVolume, MusicPref, _musicVolume + 0.05f), _musicVolume > 0f, _musicVolume < 1f);
            Row("SOUND", Mathf.RoundToInt(_soundVolume * 100f) + "%" + (_muted ? "  ·  MUTED (F10)" : ""), () => SetVolume(ref _soundVolume, SoundPref, _soundVolume - 0.05f), () => SetVolume(ref _soundVolume, SoundPref, _soundVolume + 0.05f), _soundVolume > 0f, _soundVolume < 1f);
            bool many = _mics.Count > 1 || (_mics.Count == 1 && _micAt < 0);
            Row("MICROPHONE", _mics.Count == 0 ? "NONE FOUND" : _micAt < 0 ? "NONE CHOSEN" : _mics[_micAt].Name.ToUpperInvariant(), () => StepMic(-1), () => StepMic(1), many, many);
            Row("CAMERA", _follow ? "FOLLOWS THE SHELLS" : "WHOLE MAP", ToggleFollow, ToggleFollow);
            Row("DISPLAY", DisplaySettings.Fullscreen ? "FULLSCREEN" : "WINDOW", DisplaySettings.ToggleFullscreen, DisplaySettings.ToggleFullscreen);
            Row("SIZE", $"{DisplaySettings.Size.x} X {DisplaySettings.Size.y}", () => DisplaySettings.StepSize(-1), () => DisplaySettings.StepSize(1), DisplaySettings.CanStep(-1), DisplaySettings.CanStep(1));

            _ui.Text("VOICE ORDERS", new Vector2(r.xMin + 60f, y), 20f, SalvoColors.InkDim, TextAlign.Left, 0f);
            string voice = LocalEar.Downloading ? $"DOWNLOADING {Mathf.RoundToInt(LocalEar.DownloadProgress * 100f)}%  ·  CANCEL"
                : LocalEar.On ? "THE GAME LISTENS" : LocalEar.HasModel ? "WINDOWS LISTENS" : "WINDOWS LISTENS  ·  GET THE GAME'S OWN (488 MB)";
            Button(new Rect(c.x - 170f, y - 14f, 740f, 48f), voice, RowColor, true, PressVoice, 18f);
            y -= 50f;
            string note = LocalEar.DownloadProblem ?? (LocalEar.On ? "YOUR VOICE STAYS ON THIS PC. THE MICROPHONE IS FOR THIS GAME ONLY." : "WITH WINDOWS LISTENING, THE MICROPHONE CHANGES FOR THE WHOLE PC.");
            _ui.Text(note, new Vector2(c.x, y), 18f, LocalEar.DownloadProblem != null ? SalvoColors.Warn : SalvoColors.InkDim, TextAlign.Center, 0f);
            Button(new Rect(c.x - 150f, r.yMin + 24f, 300f, 58f), "BACK  (ESC)", SalvoColors.InkDim, true, CloseOverlay, 20f, main: true);
        }
    }
}
