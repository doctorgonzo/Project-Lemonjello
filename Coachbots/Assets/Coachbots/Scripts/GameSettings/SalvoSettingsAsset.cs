using System;
using Coachbots.Salvo;
using Coachbots.Settings;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.GameSettings
{
    public sealed class SalvoSettingsAsset : GameSettingsAsset
    {
        [Tooltip("Every SALVO tunable (SALVO_DESIGN.md). Rounds per series are each room's choice.")]
        public SalvoConfig Settings = Coachbots.Settings.GameSettings.Bare(() => new SalvoConfig());

        public override SettingsSlot Slot => Coachbots.Settings.GameSettings.Salvo;
        public override object Values => Settings;
        public override Type ValuesType => typeof(SalvoConfig);
        public override void ResetToDefaults() => Settings = Coachbots.Settings.GameSettings.Bare(() => new SalvoConfig());
    }
}
