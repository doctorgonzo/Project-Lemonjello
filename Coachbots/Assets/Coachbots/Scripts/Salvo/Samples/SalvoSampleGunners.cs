using System;
using Coachbots.Api;

namespace Coachbots.Salvo.Samples
{
    /// <summary>The sample computer gunners by name (online rooms fill empty seats from these).</summary>
    public static class SalvoSampleGunners
    {
        public static readonly string[] Names = { "Bracketer", "Bombardier", "Mole" };

        /// <summary>A fresh gunner, or null for an unknown name (case ignored).</summary>
        public static ISalvoGunner Make(string name)
        {
            if (string.Equals(name, "Bracketer", StringComparison.OrdinalIgnoreCase)) return new Bracketer();
            if (string.Equals(name, "Bombardier", StringComparison.OrdinalIgnoreCase)) return new Bombardier();
            if (string.Equals(name, "Mole", StringComparison.OrdinalIgnoreCase)) return new Mole();
            return null;
        }
    }
}
