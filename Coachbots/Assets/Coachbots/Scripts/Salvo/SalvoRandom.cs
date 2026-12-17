namespace Coachbots.Salvo
{
    /// <summary>
    /// Seeded random numbers (SplitMix64), the same algorithm as the arena's DeterministicRandom, so the same seed gives
    /// the same sequence on every runtime. Its own copy because SALVO doesn't reference the arena sim, and because the
    /// state is exposed for StateHash.
    /// </summary>
    public sealed class SalvoRandom
    {
        private ulong _state;

        public SalvoRandom(int seed) { _state = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL; }

        /// <summary>The internal state (for hashing and, later, mirroring).</summary>
        public ulong State => _state;

        public ulong NextULong()
        {
            ulong z = (_state += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>0 (inclusive) to 1 (exclusive).</summary>
        public float NextFloat() => (NextULong() >> 40) * (1f / (1UL << 24));

        public float Range(float min, float max) => min + (max - min) * NextFloat();
    }
}
