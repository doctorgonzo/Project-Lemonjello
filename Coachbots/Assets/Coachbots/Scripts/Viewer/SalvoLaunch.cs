using UnityEngine;
using UnityEngine.SceneManagement;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Moves between the arena and SALVO, which has a scene of its own (Assets/Scenes/Salvo.unity). The arena's title
    /// hands over the server address and the player's sign-in, so PLAY ONLINE in SALVO doesn't ask again.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class SalvoLaunch
    {
        public const string SalvoScene = "Salvo", ArenaScene = "Arena";

        /// <summary>The server's web address and the signed-in session (token null when not signed in).</summary>
        public static string ServerBase, Token, PlayerName;

        /// <summary>False (with a log line) when the scene isn't in the build settings: Coachbots > Build Salvo Scene adds it.</summary>
        public static bool Open(string serverBase, string token, string playerName)
        {
            ServerBase = serverBase; Token = token; PlayerName = playerName;
            return Load(SalvoScene);
        }

        public static bool BackToArena() => Load(ArenaScene);

        /// <summary>
        /// SALVO online needs a sign-in (designer 2026-12-17): with none, SALVO opens the arena's sign-in screen, and once
        /// signed in the arena comes straight back to SALVO's online lobby. Backing out of the sign-in returns to SALVO.
        /// </summary>
        public static bool SignInThenComeBack()
        {
            _signInRequested = true;
            if (Load(ArenaScene)) return true;
            _signInRequested = false;
            return false;
        }

        /// <summary>For the arena as it opens: true once if SALVO sent the player here to sign in.</summary>
        public static bool TakeSignInRequest() { bool r = _signInRequested; _signInRequested = false; return r; }

        /// <summary>For SALVO as it opens: true once if it should go straight to its online lobby (just signed in).</summary>
        public static bool TakeGoOnline() { bool r = _goOnline; _goOnline = false; return r; }

        /// <summary>The arena, after a sign-in SALVO asked for: SALVO again, straight to its online lobby.</summary>
        public static bool OpenOnline(string serverBase, string token, string playerName)
        {
            _goOnline = true;
            if (Open(serverBase, token, playerName)) return true;
            _goOnline = false;
            return false;
        }

        private static bool _signInRequested, _goOnline;

        private static bool Load(string scene)
        {
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogError($"[Coachbots] The {scene} scene isn't in the build settings. Run Coachbots > Build Salvo Scene in the editor.");
                return false;
            }
            SceneManager.LoadScene(scene);
            return true;
        }
    }
}
