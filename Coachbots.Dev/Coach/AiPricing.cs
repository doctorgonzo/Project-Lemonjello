using System;
using System.Collections.Generic;

namespace Coachbots.Coach
{
    /// <summary>One model's prices in US dollars per million tokens.</summary>
    public sealed class ModelPrice
    {
        public readonly decimal Input, Output, CacheRead, CacheWrite;
        public ModelPrice(decimal input, decimal output, decimal cacheRead, decimal cacheWrite) { Input = input; Output = output; CacheRead = cacheRead; CacheWrite = cacheWrite; }
    }

    /// <summary>
    /// What a Claude call cost, from its token counts. Prices per million tokens (designer 2026-12-16); cache writes are
    /// the 5-minute kind (1.25x input). To add a model, add a row. A model that isn't listed is priced as Sonnet.
    /// </summary>
    public static class AiPricing
    {
        public const string FallbackModel = "claude-sonnet-5-5";

        private static readonly Dictionary<string, ModelPrice> Table = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase)
        {
            ["claude-sonnet-5-5"] = new ModelPrice(2.00m, 10.00m, 0.10m, 2.50m),
            ["claude-opus-5-5"] = new ModelPrice(4.00m, 20.00m, 0.20m, 5.00m),
        };

        public static bool Knows(string model) => model != null && Table.ContainsKey(model);

        public static ModelPrice PriceOf(string model) => model != null && Table.TryGetValue(model, out ModelPrice p) ? p : Table[FallbackModel];

        /// <summary>Dollars for one call. Input tokens are the uncached ones, as the API reports them.</summary>
        public static decimal Cost(string model, long inputTokens, long outputTokens, long cacheReadTokens, long cacheWriteTokens)
        {
            ModelPrice p = PriceOf(model);
            return (Math.Max(0, inputTokens) * p.Input + Math.Max(0, outputTokens) * p.Output
                  + Math.Max(0, cacheReadTokens) * p.CacheRead + Math.Max(0, cacheWriteTokens) * p.CacheWrite) / 1_000_000m;
        }
    }
}
