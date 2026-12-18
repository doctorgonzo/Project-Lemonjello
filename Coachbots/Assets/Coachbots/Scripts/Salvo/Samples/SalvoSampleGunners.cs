using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>The sample computer gunners by name (online rooms fill empty seats from these).</summary>
    public static class SalvoSampleGunners
    {
        public static readonly string[] Names = { "Bracketer", "Bombardier", "Mole" };

        /// <summary>A fresh gunner, or null for an unknown name (case ignored).</summary>
        public static ISalvoGunner Make(string name, SalvoSkill skill = SalvoSkill.Normal)
        {
            BracketingGunner g = null;
            if (string.Equals(name, "Bracketer", StringComparison.OrdinalIgnoreCase)) g = new Bracketer();
            else if (string.Equals(name, "Bombardier", StringComparison.OrdinalIgnoreCase)) g = new Bombardier();
            else if (string.Equals(name, "Mole", StringComparison.OrdinalIgnoreCase)) g = new Mole();
            if (g != null) g.Skill = skill;
            return g;
        }

        /// <summary>
        /// Computer gunners for this many empty seats, in a random order: everyone different until the roster runs out, and
        /// then numbered ("MOLE 2"), so no two cannons share a name. Title = the name shown.
        /// </summary>
        public static (string Sample, string Title)[] Deal(int count, Random rng)
        {
            var list = new (string, string)[Math.Max(0, count)];
            var pack = new List<string>();
            for (int i = 0; i < list.Length; i++)
            {
                if (pack.Count == 0) pack.AddRange(Names);
                int k = rng.Next(pack.Count);
                string name = pack[k];
                pack.RemoveAt(k);
                int nth = i / Names.Length + 1;
                list[i] = (name, name.ToUpperInvariant() + (nth > 1 ? " " + nth : ""));
            }
            return list;
        }
    }
}
