using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Balance work without a rebuild: environment variables override defaults for a run.
    /// PUNCH_CFG="DamageScale=0.24 RestHealth=6" sets PunchConfig fields; PUNCH_STYLE="kettle.Engine=0.9 tull.Power=1.3"
    /// sets ladder fighters' numbers. Unset (as in every real check run), nothing changes.
    /// </summary>
    public static class Tune
    {
        private static readonly string Cfg = Environment.GetEnvironmentVariable("PUNCH_CFG") ?? "";
        private static readonly string Sty = Environment.GetEnvironmentVariable("PUNCH_STYLE") ?? "";

        public static PunchConfig Config()
        {
            var c = new PunchConfig();
            foreach (string kv in Cfg.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = kv.Split('=');
                var f = typeof(PunchConfig).GetField(p[0]) ?? throw new ArgumentException("no PunchConfig." + p[0]);
                f.SetValue(c, Convert.ChangeType(p[1], f.FieldType, CultureInfo.InvariantCulture));
            }
            return c;
        }

        public static List<PunchStyle> Styles(List<PunchStyle> styles)
        {
            foreach (string kv in Sty.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = kv.Split('='); string[] idField = p[0].Split('.');
                PunchStyle s = styles.FirstOrDefault(x => x.Id == idField[0]);
                if (s == null) continue;
                var f = typeof(PunchStyle).GetField(idField[1]) ?? throw new ArgumentException("no PunchStyle." + idField[1]);
                f.SetValue(s, Convert.ChangeType(p[1], f.FieldType, CultureInfo.InvariantCulture));
            }
            return styles;
        }
    }
}
