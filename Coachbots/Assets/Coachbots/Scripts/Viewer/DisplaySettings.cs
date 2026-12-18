using System.Collections.Generic;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The game's window: a 1600x900 window unless the player picks otherwise in OPTIONS (designer 2026-12-18: "option A
    /// [a window], but add in the option to switch resolution/windowed mode in the options menu"; size 1600x900). The
    /// choice is kept in PlayerPrefs and put back at every start, before the first screen, for every game mode. The
    /// editor's Game view is left alone.
    /// </summary>
    public static class DisplaySettings
    {
        private const string WidthPref = "display.width", HeightPref = "display.height", FullPref = "display.fullscreen";

        /// <summary>The sizes offered: the game is laid out for 16:9.</summary>
        private static readonly Vector2Int[] All =
        {
            new Vector2Int(1280, 720), new Vector2Int(1366, 768), new Vector2Int(1600, 900), new Vector2Int(1920, 1080),
            new Vector2Int(2560, 1440), new Vector2Int(3840, 2160),
        };

        public static readonly Vector2Int Default = new Vector2Int(1600, 900);

        public static bool Fullscreen { get; private set; }
        public static Vector2Int Size { get; private set; } = Default;

        /// <summary>The sizes this screen can show (always at least the smallest).</summary>
        public static List<Vector2Int> Sizes()
        {
            int sw = Display.main.systemWidth, sh = Display.main.systemHeight;
            var list = new List<Vector2Int>();
            foreach (Vector2Int s in All) if (list.Count == 0 || (s.x <= sw && s.y <= sh)) list.Add(s);
            return list;
        }

        /// <summary>The size to use when the wanted one doesn't fit this screen: the biggest that does, at or under it.</summary>
        public static Vector2Int Fit(Vector2Int want, List<Vector2Int> sizes)
        {
            Vector2Int best = sizes[0];
            foreach (Vector2Int s in sizes) if (s.x <= want.x && s.y <= want.y) best = s;
            return best;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AtStart()
        {
            Fullscreen = PlayerPrefs.GetInt(FullPref, 0) != 0;
            Size = Fit(new Vector2Int(PlayerPrefs.GetInt(WidthPref, Default.x), PlayerPrefs.GetInt(HeightPref, Default.y)), Sizes());
            Apply();
        }

        public static void Set(Vector2Int size, bool fullscreen)
        {
            Size = Fit(size, Sizes());
            Fullscreen = fullscreen;
            PlayerPrefs.SetInt(WidthPref, Size.x); PlayerPrefs.SetInt(HeightPref, Size.y); PlayerPrefs.SetInt(FullPref, fullscreen ? 1 : 0);
            PlayerPrefs.Save();
            Apply();
        }

        /// <summary>The next size up or down (it stops at the ends).</summary>
        public static void StepSize(int dir)
        {
            List<Vector2Int> sizes = Sizes();
            int at = Mathf.Max(0, sizes.IndexOf(Fit(Size, sizes)));
            Set(sizes[Mathf.Clamp(at + dir, 0, sizes.Count - 1)], Fullscreen);
        }

        public static bool CanStep(int dir)
        {
            List<Vector2Int> sizes = Sizes();
            int at = Mathf.Max(0, sizes.IndexOf(Fit(Size, sizes))) + dir;
            return at >= 0 && at < sizes.Count;
        }

        public static void ToggleFullscreen() => Set(Size, !Fullscreen);

        private static void Apply()
        {
            if (Application.isEditor) return; // the Game view has its own size
            // Fullscreen is borderless, drawn at the chosen size and stretched to the screen.
            Screen.SetResolution(Size.x, Size.y, Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
        }
    }
}
