using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>Game updates on the title screen (designer 2026-12-17): GameUpdater does the work, this offers and shows it.</summary>
    public sealed partial class ArenaViewer
    {
        private GameUpdater _updater;
        private bool _updaterAsked;

        /// <summary>Each title frame. True when the game is quitting so the update can be installed.</summary>
        private bool PollUpdate()
        {
            if (!_updaterAsked)
            {
                _updaterAsked = true;
                _updater = GameUpdater.StartFor(ServerBase, GameUpdater.BakedVersion(Resources.Load<TextAsset>(BakedServerResource)));
            }
            if (_updater == null) return false;
            if (_updater.State == GameUpdater.Phase.Installing && _updater.Install())
            {
                StopOnline();
                Application.Quit();
                return true;
            }
            Keyboard k = Keyboard.current;
            if (k != null && k.uKey.wasPressedThisFrame) _updater.Begin();
            return false;
        }

        /// <summary>Above the title panel: the offer, the download's progress, or what went wrong.</summary>
        private void DrawUpdateOffer(Vector2 c)
        {
            if (_updater == null) return;
            var button = new Rect(c.x - 200f, c.y + 214f, 400f, 50f);
            Vector2 line = c + new Vector2(0f, 280f);
            switch (_updater.State)
            {
                case GameUpdater.Phase.Available:
                    NetButton(button, "NEW VERSION  ·  UPDATE (U)", NeonPalette.Energy, true, _updater.Begin, true);
                    _canvas.Text("THE GAME DOWNLOADS IT AND RESTARTS BY ITSELF", line, 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                    break;
                case GameUpdater.Phase.Downloading:
                    _canvas.Rect(button.min, button.max, 1.5f, NeonPalette.WithAlpha(NeonPalette.Energy, 0.75f), 0.5f);
                    _canvas.FillRect(button.min, new Vector2(button.xMin + button.width * Mathf.Clamp01(_updater.Progress), button.yMax), NeonPalette.WithAlpha(NeonPalette.Energy, 0.25f));
                    _canvas.Text($"DOWNLOADING UPDATE  ·  {Mathf.FloorToInt(_updater.Progress * 100f)}%", new Vector2(button.center.x, button.center.y - 6f), 13f, NeonPalette.Energy, TextAlign.Center, 0.5f);
                    break;
                case GameUpdater.Phase.Installing:
                    _canvas.Text("INSTALLING  ·  THE GAME WILL RESTART", new Vector2(button.center.x, button.center.y - 6f), 13f, NeonPalette.Energy, TextAlign.Center, 0.5f);
                    break;
                case GameUpdater.Phase.Failed:
                    NetButton(button, "TRY THE UPDATE AGAIN (U)", NeonPalette.Amber, true, _updater.Begin, false);
                    _canvas.Text(_updater.Problem, line, 9f, NeonPalette.Amber, TextAlign.Center, 0.3f);
                    break;
            }
        }
    }
}
