using System;
using Coachbots.Salvo;
using Coachbots.Settings;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.GameSettings
{
    /// <summary>
    /// A game's settings, edited in the Inspector. Local play uses them from the moment Play is pressed; online games
    /// use the server's settings file, which the Inspector rewrites whenever this changes (restart the server to use it).
    /// </summary>
    public abstract class GameSettingsAsset : ScriptableObject
    {
        /// <summary>The slot these fill (GameSettings.Arena or GameSettings.Salvo).</summary>
        public abstract SettingsSlot Slot { get; }
        /// <summary>The settings object (ArenaConfig or SalvoConfig) the Inspector edits.</summary>
        public abstract object Values { get; }
        public abstract Type ValuesType { get; }
        /// <summary>Puts the code's defaults back.</summary>
        public abstract void ResetToDefaults();

        /// <summary>The code's defaults, ignoring any settings in force.</summary>
        public object Defaults() => Coachbots.Settings.GameSettings.Bare(() => Activator.CreateInstance(ValuesType));

        /// <summary>These settings as a settings file.</summary>
        public string ToText() => SettingsText.Write(Values, Defaults(), Coachbots.Settings.GameSettings.Header(Slot), Slot.PerRoom);

        /// <summary>Makes these the settings in force on this machine. Returns any problems.</summary>
        public System.Collections.Generic.List<string> Use() => Slot.UseLocal(ToText(), ValuesType);
    }
}
