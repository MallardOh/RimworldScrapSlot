using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    public enum ReelSymbolKind
    {
        Scrap = 0,
        Supply = 1,
        RareWeapon = 2,
        RareApparel = 3,
        RareTech = 4,
        Prism = 5
    }

    public sealed class SpinOutcome
    {
        public SlotRewardTier Tier { get; set; }
        public bool WasPityTriggered { get; set; }
        public bool TriggersNearMissTension { get; set; }
        public ReelSymbolKind[] Reels { get; set; } = new ReelSymbolKind[3];
        public RewardDefCandidate RewardDef { get; set; }
        public int StackCount { get; set; }
        public ScrapItemQuality ForcedQuality { get; set; } = ScrapItemQuality.None;
        public float EstimatedMarketValue { get; set; }
        public float PityDelta { get; set; }
        public float PityAfter { get; set; }
    }

    public sealed class BatchSpinOutcome
    {
        public int SpinsExecuted { get; set; }
        public int MissCount { get; set; }
        public int SupplyCount { get; set; }
        public int RareCount { get; set; }
        public int PrismCount { get; set; }
        public float TotalEstimatedValue { get; set; }
        public List<SpinOutcome> AllOutcomes { get; } = new List<SpinOutcome>();
        /// <summary>
        /// Only TacticalRare and PrismJackpot outcomes pause the 10x fast-skip presentation.
        /// </summary>
        public List<SpinOutcome> HighlightOutcomes { get; } = new List<SpinOutcome>();
    }

    /// <summary>
    /// 3x1 single-line slot engine with 4-tier probabilities, 40-60% EV compression,
    /// dominant tag x2 weighting, pity guarantee at 100%, and 10x fast-skip batch mode.
    /// </summary>
    public static class SlotSpinEngine
    {
        public const double ProbMiss = 0.45;
        public const double ProbSupply = 0.35;
        public const double ProbRare = 0.16;
        public const double ProbPrism = 0.04;

        public static SpinOutcome ResolveSingleSpin(
            SpinGaugeAndTagTracker tracker,
            DynamicRewardPool pool,
            ScrapSlotConfig config,
            Random rng)
        {
            if (tracker == null || pool == null || config == null)
                throw new ArgumentNullException("Spin dependencies cannot be null.");

            rng ??= new Random();
            config.Clamp();

            if (!tracker.TryConsumeSpins(1))
                return null;

            float targetEv = config.MarketValuePerSpin * config.ExpectedValueCompression;
            var tagMultipliers = tracker.GetRewardCategoryMultipliers();

            // Determine tier (max 1 RNG layer + deterministic pity override)
            SlotRewardTier tier;
            bool pityTriggered = false;

            if (tracker.PityGauge >= 0.9999f)
            {
                tier = SlotRewardTier.PrismJackpot;
                pityTriggered = true;
            }
            else
            {
                double roll = rng.NextDouble();
                if (roll < ProbMiss)
                    tier = SlotRewardTier.Miss;
                else if (roll < ProbMiss + ProbSupply)
                    tier = SlotRewardTier.PracticalSupply;
                else if (roll < ProbMiss + ProbSupply + ProbRare)
                    tier = SlotRewardTier.TacticalRare;
                else
                    tier = SlotRewardTier.PrismJackpot;
            }

            var outcome = new SpinOutcome
            {
                Tier = tier,
                WasPityTriggered = pityTriggered
            };

            switch (tier)
            {
                case SlotRewardTier.Miss:
                    tracker.AddPity(config.PityGainPerMiss);
                    outcome.PityDelta = config.PityGainPerMiss;
                    outcome.PityAfter = tracker.PityGauge;
                    PopulateMissReels(outcome, rng);
                    break;

                case SlotRewardTier.PracticalSupply:
                    outcome.PityAfter = tracker.PityGauge;
                    ResolveSupplyReward(outcome, pool, targetEv, rng);
                    outcome.Reels = new[] { ReelSymbolKind.Supply, ReelSymbolKind.Supply, ReelSymbolKind.Supply };
                    break;

                case SlotRewardTier.TacticalRare:
                    outcome.PityAfter = tracker.PityGauge;
                    ResolveRareReward(outcome, pool, targetEv, tagMultipliers, rng);
                    var rareSym = CategoryToRareSymbol(outcome.RewardDef?.TagCategory ?? ScrapTagCategory.Weapon);
                    outcome.Reels = new[] { rareSym, rareSym, rareSym };
                    outcome.TriggersNearMissTension = true;
                    break;

                case SlotRewardTier.PrismJackpot:
                    tracker.ResetPity();
                    outcome.PityAfter = tracker.PityGauge;
                    ResolvePrismReward(outcome, pool, targetEv, tagMultipliers, rng);
                    outcome.Reels = new[] { ReelSymbolKind.Prism, ReelSymbolKind.Prism, ReelSymbolKind.Prism };
                    outcome.TriggersNearMissTension = true;
                    break;
            }

            return outcome;
        }

        public static BatchSpinOutcome ResolveBatchSpins(
            int requestedSpins,
            SpinGaugeAndTagTracker tracker,
            DynamicRewardPool pool,
            ScrapSlotConfig config,
            Random rng)
        {
            int spinsToRun = Math.Min(Math.Clamp(requestedSpins, 1, 10), tracker.AvailableSpins);
            var batch = new BatchSpinOutcome();

            for (int i = 0; i < spinsToRun; i++)
            {
                var outcome = ResolveSingleSpin(tracker, pool, config, rng);
                if (outcome == null)
                    break;

                batch.SpinsExecuted++;
                batch.AllOutcomes.Add(outcome);
                batch.TotalEstimatedValue += outcome.EstimatedMarketValue;

                switch (outcome.Tier)
                {
                    case SlotRewardTier.Miss:
                        batch.MissCount++;
                        break;
                    case SlotRewardTier.PracticalSupply:
                        batch.SupplyCount++;
                        break;
                    case SlotRewardTier.TacticalRare:
                        batch.RareCount++;
                        batch.HighlightOutcomes.Add(outcome);
                        break;
                    case SlotRewardTier.PrismJackpot:
                        batch.PrismCount++;
                        batch.HighlightOutcomes.Add(outcome);
                        break;
                }
            }

            return batch;
        }

        private static void PopulateMissReels(SpinOutcome outcome, Random rng)
        {
            // ~28% of misses generate a dramatic Near-Miss (first 2 symbols match Rare or Prism, 3rd stops on Scrap)
            double nearMissRoll = rng.NextDouble();
            if (nearMissRoll < 0.14)
            {
                outcome.Reels = new[] { ReelSymbolKind.Prism, ReelSymbolKind.Prism, ReelSymbolKind.Scrap };
                outcome.TriggersNearMissTension = true;
            }
            else if (nearMissRoll < 0.28)
            {
                ReelSymbolKind[] rares = { ReelSymbolKind.RareWeapon, ReelSymbolKind.RareApparel, ReelSymbolKind.RareTech };
                var sym = rares[rng.Next(rares.Length)];
                outcome.Reels = new[] { sym, sym, ReelSymbolKind.Scrap };
                outcome.TriggersNearMissTension = true;
            }
            else
            {
                ReelSymbolKind[] nonMatching = { ReelSymbolKind.Scrap, ReelSymbolKind.Supply, ReelSymbolKind.RareWeapon, ReelSymbolKind.RareApparel };
                var r0 = nonMatching[rng.Next(nonMatching.Length)];
                var r1 = nonMatching[(rng.Next(1, nonMatching.Length) + Array.IndexOf(nonMatching, r0)) % nonMatching.Length];
                outcome.Reels = new[] { r0, r1, ReelSymbolKind.Scrap };
                outcome.TriggersNearMissTension = false;
            }
        }

        private static void ResolveSupplyReward(SpinOutcome outcome, DynamicRewardPool pool, float targetEv, Random rng)
        {
            if (pool.PracticalSupplies.Count == 0)
                return;

            // Practical supply budget ~0.65 * TargetEV
            float budget = Math.Max(20f, targetEv * 0.65f);
            var picked = pool.PracticalSupplies[rng.Next(pool.PracticalSupplies.Count)];
            int stack = (int)Math.Round(budget / Math.Max(1f, picked.BaseMarketValue));
            stack = Math.Clamp(stack, 1, Math.Max(1, Math.Min(picked.StackLimit, 75)));

            outcome.RewardDef = picked;
            outcome.StackCount = stack;
            outcome.ForcedQuality = ScrapItemQuality.None;
            outcome.EstimatedMarketValue = picked.BaseMarketValue * stack;
        }

        private static void ResolveRareReward(
            SpinOutcome outcome,
            DynamicRewardPool pool,
            float targetEv,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            if (pool.TacticalRares.Count == 0)
            {
                ResolveSupplyReward(outcome, pool, targetEv * 2f, rng);
                return;
            }

            // Target budget band around 2.1 * TargetEV
            float targetValue = targetEv * 2.1f;
            var picked = PickWeightedCandidate(pool.TacticalRares, targetValue, tagMultipliers, rng);
            outcome.RewardDef = picked;
            outcome.StackCount = 1;

            if (picked.HasQuality)
            {
                // Excellent (70%) or Masterwork (30%)
                outcome.ForcedQuality = rng.NextDouble() < 0.70 ? ScrapItemQuality.Excellent : ScrapItemQuality.Masterwork;
                float qualityMult = outcome.ForcedQuality == ScrapItemQuality.Masterwork ? 1.45f : 1.20f;
                outcome.EstimatedMarketValue = picked.BaseMarketValue * qualityMult;
            }
            else
            {
                outcome.ForcedQuality = ScrapItemQuality.None;
                outcome.EstimatedMarketValue = picked.BaseMarketValue;
            }
        }

        private static void ResolvePrismReward(
            SpinOutcome outcome,
            DynamicRewardPool pool,
            float targetEv,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            var source = pool.PrismJackpots.Count > 0 ? pool.PrismJackpots : pool.TacticalRares;
            if (source.Count == 0)
            {
                ResolveSupplyReward(outcome, pool, targetEv * 6f, rng);
                return;
            }

            // Target budget band around 6.8 * TargetEV so overall EV stays cleanly in 40%-60% compression
            float targetValue = targetEv * 6.8f;
            var picked = PickWeightedCandidate(source, targetValue, tagMultipliers, rng);
            outcome.RewardDef = picked;
            outcome.StackCount = 1;

            if (picked.HasQuality)
            {
                outcome.ForcedQuality = ScrapItemQuality.Legendary;
                outcome.EstimatedMarketValue = picked.BaseMarketValue * 1.85f;
            }
            else
            {
                outcome.ForcedQuality = ScrapItemQuality.None;
                outcome.EstimatedMarketValue = picked.BaseMarketValue;
            }
        }

        private static RewardDefCandidate PickWeightedCandidate(
            List<RewardDefCandidate> candidates,
            float targetValue,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            double totalWeight = 0;
            var weights = new double[candidates.Count];

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                float tagMult = tagMultipliers != null && tagMultipliers.TryGetValue(c.TagCategory, out float m) ? m : 1f;

                // Soft closeness to targetValue keeps EV compression stable across arbitrary modpacks
                float ratio = c.BaseMarketValue / Math.Max(1f, targetValue);
                double closeness = 1.0 / (1.0 + Math.Abs(Math.Log(Math.Max(0.1, ratio))) * 1.5);
                double w = Math.Max(0.05, closeness * tagMult);

                weights[i] = w;
                totalWeight += w;
            }

            double roll = rng.NextDouble() * totalWeight;
            double acc = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                    return candidates[i];
            }

            return candidates[candidates.Count - 1];
        }

        private static ReelSymbolKind CategoryToRareSymbol(ScrapTagCategory category)
        {
            return category switch
            {
                ScrapTagCategory.Weapon => ReelSymbolKind.RareWeapon,
                ScrapTagCategory.Apparel => ReelSymbolKind.RareApparel,
                ScrapTagCategory.MechTech => ReelSymbolKind.RareTech,
                _ => ReelSymbolKind.RareWeapon
            };
        }
    }
}
