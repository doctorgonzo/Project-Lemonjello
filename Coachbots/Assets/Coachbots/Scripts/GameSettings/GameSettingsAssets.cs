using System;
using Coachbots.Salvo;
using Coachbots.Settings;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.GameSettings
{
    /// <summary>Loads both settings assets when the game starts (Resources/Settings) and makes them the settings in force.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class GameSettingsAssets
    {
        public const string Folder = "Settings";
        public const string ArenaName = "Arena Settings", SalvoName = "SALVO Settings";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadAtStart()
        {
            // A server's settings never outlive the session that connected (play mode can stop mid-game).
            Coachbots.Settings.GameSettings.Arena.ClearRemote();
            Coachbots.Settings.GameSettings.Salvo.ClearRemote();
            Load(ArenaName);
            Load(SalvoName);
        }

        private static void Load(string name)
        {
            var asset = Resources.Load<GameSettingsAsset>(Folder + "/" + name);
            if (asset == null) return; // no asset: the code's defaults
            foreach (string problem in asset.Use()) Debug.LogWarning($"[Coachbots] {name}: {problem}");
        }
    }
}
