using System;
using Coachbots.Punch;
using Coachbots.Settings;
using UnityEngine;

namespace Coachbots.GameSettings
{
    public sealed class PunchSettingsAsset : GameSettingsAsset
    {
        [Tooltip("Every Punch! tunable (PUNCH_DESIGN.md): the fight, the body, punches and defence, the corner and the voice.")]
        public PunchConfig Settings = Coachbots.Settings.GameSettings.Bare(() => new PunchConfig());

        public override SettingsSlot Slot => Coachbots.Settings.GameSettings.Punch;
        public override object Values => Settings;
        public override Type ValuesType => typeof(PunchConfig);
        public override void ResetToDefaults() => Settings = Coachbots.Settings.GameSettings.Bare(() => new PunchConfig());
    }
}
