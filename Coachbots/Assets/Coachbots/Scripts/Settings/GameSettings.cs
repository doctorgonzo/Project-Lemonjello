using System;
using System.Collections.Generic;

namespace Coachbots.Settings
{
    /// <summary>
    /// One game's settings in force. Every new settings object (ArenaConfig, SalvoConfig) starts from the code's
    /// defaults and then takes these: the connected server's while online, else this machine's own (Unity's settings
    /// asset, or the server's settings file). With neither, the code's defaults stand.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class SettingsSlot
    {
        private volatile SettingsText.Node _local, _remote;

        public SettingsSlot(string game, ICollection<string> perRoom)
        {
            Game = game;
            PerRoom = perRoom;
        }

        /// <summary>"arena" or "salvo": the settings file's name without .json.</summary>
        public string Game { get; }

        /// <summary>Fields each room (or arena layout) chooses for itself: never read from or written to settings.</summary>
        public ICollection<string> PerRoom { get; }

        /// <summary>True while a server's settings are in force.</summary>
        public bool UsingServer => _remote != null;

        /// <summary>This machine's own settings (null or empty text: the code's defaults). <paramref name="type"/> is the settings class (ArenaConfig or SalvoConfig). Returns any problems found.</summary>
        public List<string> UseLocal(string text, Type type) => Use(text, type, n => _local = n);

        /// <summary>The connected server's settings, which win over the local ones until <see cref="ClearRemote"/>.</summary>
        public List<string> UseRemote(string text, Type type) => Use(text, type, n => _remote = n);

        public void ClearRemote() => _remote = null;

        private List<string> Use(string text, Type type, Action<SettingsText.Node> set)
        {
            var problems = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) { set(null); return problems; }
            SettingsText.Node n = SettingsText.Parse(text, out string error);
            if (n == null) { problems.Add($"couldn't read the {Game} settings ({error}); using the built-in defaults"); set(null); return problems; }
            // Find problems once, here, on a throwaway object, so building settings later is quiet.
            object probe = GameSettings.Bare(() => Activator.CreateInstance(type));
            SettingsText.Apply(n, probe, problems, PerRoom);
            set(n);
            return problems;
        }

        /// <summary>Called by each settings object's constructor: puts the settings in force into it.</summary>
        public void ApplyTo(object settings)
        {
            if (GameSettings.IsBare) return;
            SettingsText.Node n = _remote ?? _local;
            if (n != null) SettingsText.Apply(n, settings, null, PerRoom);
        }
    }

    /// <summary>The two games' settings slots, and how to make settings objects that ignore them.</summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class GameSettings
    {
        public static readonly SettingsSlot Arena = new SettingsSlot("arena", new HashSet<string>
        {
            // Set by the arena layouts (ArenaLayouts) for every match.
            "Cover", "CustomSpawns", "Spawn0X", "Spawn0Y", "Spawn0Heading", "Spawn1X", "Spawn1Y", "Spawn1Heading",
            // Chosen by each room's host.
            "TeamMode", "DroneCount", "RadarSeesThroughCover",
        });

        public static readonly SettingsSlot Salvo = new SettingsSlot("salvo", new HashSet<string>
        {
            // Chosen by each room's host.
            "BestOf",
        });

        public static readonly SettingsSlot Punch = new SettingsSlot("punch", new HashSet<string>());

        [ThreadStatic] private static int _bare;

        /// <summary>True inside <see cref="Bare{T}"/>: new settings objects keep the code's defaults.</summary>
        public static bool IsBare => _bare > 0;

        /// <summary>Runs <paramref name="make"/> with the slots switched off, e.g. to get the code's defaults.</summary>
        public static T Bare<T>(Func<T> make)
        {
            _bare++;
            try { return make(); }
            finally { _bare--; }
        }

        /// <summary>The header comment written at the top of a settings file.</summary>
        public static string[] Header(SettingsSlot slot) => new[]
        {
            $"Coachbots {(slot == Salvo ? "SALVO" : "arena")} settings.",
            "Change a value, save, and restart the server: every game on it uses these, and players' games follow the",
            "server's settings while connected. Values that differ from the built-in default say so in a // note.",
            "Delete a line, or the whole file, to go back to the default (a missing file is written again at start).",
            "Units: distances in game units, times in seconds, angles in degrees, power in percent, chances as fractions",
            "(0.2 = 20%), unless a name says otherwise. In Unity these are the \"" + (slot == Salvo ? "SALVO" : "Arena") + " Settings\" asset (Assets/Coachbots/Resources/Settings).",
        };
    }
}
