using UnityEngine;
using UnityEngine.SceneManagement;

namespace Coachbots.Viewer
{
    /// <summary>Moves between the arena and Punch!, which has a scene of its own (Assets/Scenes/Punch.unity).</summary>
    public static class PunchLaunch
    {
        public const string PunchScene = "Punch";

        /// <summary>False (with a log line) when the scene isn't in the build settings: Coachbots > Build Punch Scene adds it.</summary>
        public static bool Open() => Load(PunchScene);

        public static bool BackToArena() => Load(SalvoLaunch.ArenaScene);

        private static bool Load(string scene)
        {
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogError($"[Coachbots] The {scene} scene isn't in the build settings. Run Coachbots > Build Punch Scene in the editor.");
                return false;
            }
            SceneManager.LoadScene(scene);
            return true;
        }
    }
}
