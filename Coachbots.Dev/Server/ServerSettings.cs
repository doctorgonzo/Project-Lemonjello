using System;
using System.IO;
using Coachbots.Salvo;
using Coachbots.Settings;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// The server's game settings: <c>arena.json</c> and <c>salvo.json</c> in the settings folder (--settings DIR, default
    /// data\settings), read once at start. A missing file is written with every setting at its default, so whoever
    /// hosts has a complete file to edit. Players' games take these settings at Welcome.
    /// </summary>
    public static class ServerSettings
    {
        /// <summary>Every setting in force, as text, sent to each player at Welcome.</summary>
        public static string ArenaText { get; private set; } = "";
        public static string SalvoText { get; private set; } = "";
        public static string PunchText { get; private set; } = "";

        public static void Load(string dir, ILogger log)
        {
            ArenaText = LoadOne(GameSettings.Arena, typeof(ArenaConfig), dir, log);
            SalvoText = LoadOne(GameSettings.Salvo, typeof(SalvoConfig), dir, log);
            PunchText = LoadOne(GameSettings.Punch, typeof(Coachbots.Punch.PunchConfig), dir, log);
        }

        private static string LoadOne(SettingsSlot slot, Type type, string dir, ILogger log)
        {
            string path = Path.Combine(dir, slot.Game + ".json");
            object defaults = GameSettings.Bare(() => Activator.CreateInstance(type));
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(path, SettingsText.Write(defaults, defaults, GameSettings.Header(slot), slot.PerRoom));
                log.LogInformation("Wrote the default {Game} settings to {Path}: edit it and restart to change them", slot.Game, path);
            }
            foreach (string problem in slot.UseLocal(File.ReadAllText(path), type))
                log.LogWarning("{Game} settings ({Path}): {Problem}", slot.Game, path, problem);
            object now = Activator.CreateInstance(type);
            var changed = SettingsText.Differences(now, defaults, slot.PerRoom);
            if (changed.Count == 0) log.LogInformation("{Game} settings from {Path}: all built-in defaults", slot.Game, path);
            else log.LogInformation("{Game} settings from {Path}: {Count} changed from the defaults: {Changes}", slot.Game, path, changed.Count, string.Join("; ", changed));
            return SettingsText.Write(now, defaults, GameSettings.Header(slot), slot.PerRoom);
        }
    }
}
