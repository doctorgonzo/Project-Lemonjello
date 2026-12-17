namespace Coachbots.Punch
{
    /// <summary>
    /// Seeded random numbers (SplitMix64), the same algorithm as the arena's and SALVO's (but with the seed mixed first), so the same seed gives the same
    /// fight on every runtime. Its own copy because Punch! doesn't reference the other sims.
    /// </summary>
    public sealed class PunchRandom
    {
        private ulong _state;

        /// <remarks>
        /// The seed is put through the mixer before it becomes the state. SplitMix64 walks one fixed sequence (each draw
        /// adds the same constant), so a state of seed × that constant made seed k+1 the same fight as seed k, one draw
        /// later. Mixed, nearby seeds start at unrelated points of the sequence.
        /// </remarks>
        public PunchRandom(int seed) { _state = Mix((ulong)(uint)seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL); }

        private static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>The internal state (for hashing).</summary>
        public ulong State => _state;

        /// <summary>For loading a fight's state (PunchMatch.ReadState).</summary>
        public void SetState(ulong state) => _state = state;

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

        public bool Chance(float p) => NextFloat() < p;
    }
}
