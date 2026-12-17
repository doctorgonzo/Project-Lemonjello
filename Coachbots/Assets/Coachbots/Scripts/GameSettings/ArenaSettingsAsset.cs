using System;
using Coachbots.Salvo;
using Coachbots.Settings;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.GameSettings
{
    public sealed class ArenaSettingsAsset : GameSettingsAsset
    {
        [Tooltip("Every arena tunable (DESIGN.md). Arena size, cover and spawns come from the arena layouts; teams, drones and see-through cover are each room's choice.")]
        public ArenaConfig Settings = Coachbots.Settings.GameSettings.Bare(() => new ArenaConfig());

        public override SettingsSlot Slot => Coachbots.Settings.GameSettings.Arena;
        public override object Values => Settings;
        public override Type ValuesType => typeof(ArenaConfig);
        public override void ResetToDefaults() => Settings = Coachbots.Settings.GameSettings.Bare(() => new ArenaConfig());
    }
}
