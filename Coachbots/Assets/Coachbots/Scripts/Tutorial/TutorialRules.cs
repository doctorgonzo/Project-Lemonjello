using System;
using Coachbots.Settings;
using Coachbots.Sim;

namespace Coachbots.Tutorial
{
    /// <summary>
    /// The settings every tutorial match is played with: the code's built-in defaults, never the Arena Settings asset or
    /// a server's settings, so tuning the game can't break a lesson (the checks in SimRunner play every lesson through).
    /// Each lesson then switches on only what it teaches.
    /// </summary>
    public static class TutorialRules
    {
        public static ArenaConfig Config(int arena, Action<ArenaConfig> tweak = null)
        {
            ArenaConfig cfg = GameSettings.Bare(() => new ArenaConfig());
            ArenaLayouts.All[arena].ApplyTo(cfg);
            cfg.ZoneEnabled = false;
            cfg.DroneCount = 0;
            cfg.TeamMode = false;
            cfg.RadarSeesThroughCover = true; // lessons were scripted with radar seeing through cover (the match default until 2026-12-17)
            tweak?.Invoke(cfg);
            return cfg;
        }

        /// <summary>
        /// Makes every robot <paramref name="factor"/> times as tough, so a fight lasts long enough to try the buttons a
        /// lesson teaches. Repairs and mines are scaled along, so they still matter as much as in a normal match.
        /// </summary>
        public static void Tough(ArenaConfig c, float factor)
        {
            foreach (PartSpec p in new[] { c.FrontHull, c.RearHull, c.Tread, c.MainGunPart, c.MachineGunPart, c.Radar }) p.Health *= factor;
            c.MineTreadDamage *= factor;
            c.RepairRate *= factor;
            c.RepairEnergyPerHealth /= factor;
            c.ZoneRepairPerSecond *= factor;
        }
    }
}
