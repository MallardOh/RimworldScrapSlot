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
    /// 3x1 single-line slot engine with 4-tier probabilities, recalibrated 40-60% EV compression
    /// (accounting for quality multipliers and 5%-10% pity steady-state), dominant tag x2 weighting,
    /// pity guarantee at 100%, and 10x fast-skip batch mode.
    /// </summary>
    public static class SlotSpinEngine
    {
        public const double ProbMiss = 0.45;
        public const double ProbSupply = 0.35;
        public const double ProbRare = 0.16;
        public const double ProbPrism = 0.04;

        /// <summary>
        /// Recalibrated EV target multipliers relative to TargetEV = MarketValuePerSpin * Compression:
        /// - Supply: 0.60 * TargetEV (contributes ~0.210 * TargetEV)
        /// - Rare:   1.55 * TargetEV pre-quality (~1.95 * TargetEV post-quality; contributes ~0.312 * TargetEV)
        /// - Prism:  4.40 * TargetEV pre-quality (~7.20 * TargetEV post-quality; at ~5.64% pity steady-state contributes ~0.406 * TargetEV)
        /// Combined realized EV stays within 40%-60% across pity gain 5% / 7.5% / 10%.
        /// </summary>
        public const float SupplyTargetMultiplier = 0.60f;
        public const float RareTargetMultiplier = 1.55f;
        public const float PrismTargetMultiplier = 4.40f;

        public const float QualityMultExcellent = 1.20f;
        public const float QualityMultMasterwork = 1.45f;
        public const float QualityMultLegendary = 1.85f;
        public const float AvgRareQualityMult = 0.70f * QualityMultExcellent + 0.30f * QualityMultMasterwork; // 1.275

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

            float budget = Math.Max(20f, targetEv * SupplyTargetMultiplier);

            // Weight supply candidates by how cleanly their clamped stack fits the budget
            // so high-unit-price supplies (e.g. ComponentSpacer) do not systematically overshoot EV.
            double totalWeight = 0;
            var weights = new double[pool.PracticalSupplies.Count];
            var stacks = new int[pool.PracticalSupplies.Count];

            for (int i = 0; i < pool.PracticalSupplies.Count; i++)
            {
                var c = pool.PracticalSupplies[i];
                int maxStack = Math.Max(1, Math.Min(c.StackLimit, 75));
                int stack = (int)Math.Round(budget / Math.Max(1f, c.BaseMarketValue));
                stack = Math.Clamp(stack, 1, maxStack);
                stacks[i] = stack;

                float realizedVal = c.BaseMarketValue * stack;
                float ratio = realizedVal / Math.Max(1f, budget);
                double closeness = 1.0 / (1.0 + Math.Abs(Math.Log(Math.Max(0.1, ratio))) * 2.5);
                weights[i] = Math.Max(1e-4, closeness);
                totalWeight += weights[i];
            }

            int chosenIdx = pool.PracticalSupplies.Count - 1;
            double roll = rng.NextDouble() * totalWeight;
            double acc = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                {
                    chosenIdx = i;
                    break;
                }
            }

            var picked = pool.PracticalSupplies[chosenIdx];
            outcome.RewardDef = picked;
            outcome.StackCount = stacks[chosenIdx];
            outcome.ForcedQuality = ScrapItemQuality.None;
            outcome.EstimatedMarketValue = picked.BaseMarketValue * stacks[chosenIdx];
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
                ResolveSupplyReward(outcome, pool, targetEv * 1.5f, rng);
                return;
            }

            // Target post-quality value around RareTargetMultiplier * AvgRareQualityMult * TargetEV (~1.97 * TargetEV)
            float targetEffectiveValue = targetEv * RareTargetMultiplier * AvgRareQualityMult;
            var picked = PickWeightedCandidate(
                pool.TacticalRares,
                targetEffectiveValue,
                c => c.HasQuality ? c.BaseMarketValue * AvgRareQualityMult : c.BaseMarketValue,
                tagMultipliers,
                rng);

            outcome.RewardDef = picked;
            outcome.StackCount = 1;

            if (picked.HasQuality)
            {
                outcome.ForcedQuality = rng.NextDouble() < 0.70 ? ScrapItemQuality.Excellent : ScrapItemQuality.Masterwork;
                float qualityMult = outcome.ForcedQuality == ScrapItemQuality.Masterwork ? QualityMultMasterwork : QualityMultExcellent;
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
                ResolveSupplyReward(outcome, pool, targetEv * 4.0f, rng);
                return;
            }

            // Target post-quality value around PrismTargetMultiplier * 1.65 * TargetEV (~7.26 * TargetEV)
            // so even with Legendary 1.85x and 5%-10% pity steady-state, overall EV stays cleanly in 40%-60%.
            float targetEffectiveValue = targetEv * PrismTargetMultiplier * 1.65f;
            var picked = PickWeightedCandidate(
                source,
                targetEffectiveValue,
                c => c.HasQuality ? c.BaseMarketValue * QualityMultLegendary : c.BaseMarketValue,
                tagMultipliers,
                rng);

            outcome.RewardDef = picked;
            outcome.StackCount = 1;

            if (picked.HasQuality)
            {
                outcome.ForcedQuality = ScrapItemQuality.Legendary;
                outcome.EstimatedMarketValue = picked.BaseMarketValue * QualityMultLegendary;
            }
            else
            {
                outcome.ForcedQuality = ScrapItemQuality.None;
                outcome.EstimatedMarketValue = picked.BaseMarketValue;
            }
        }

        /// <summary>
        /// Weighted candidate selection without a high static floor (no 0.05 floor) so extreme-value
        /// modded items cannot distort expected value.
        /// </summary>
        private static RewardDefCandidate PickWeightedCandidate(
            List<RewardDefCandidate> candidates,
            float targetEffectiveValue,
            Func<RewardDefCandidate, float> effectiveValueSelector,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            double totalWeight = 0;
            var weights = new double[candidates.Count];

            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                float tagMult = tagMultipliers != null && tagMultipliers.TryGetValue(c.TagCategory, out float m) ? m : 1f;
                float effVal = Math.Max(1f, effectiveValueSelector(c));

                double logDist = Math.Abs(Math.Log(effVal / Math.Max(1.0, targetEffectiveValue)));
                // Sharp Gaussian-like decay around targetEffectiveValue with no 0.05 floor
                double closeness = Math.Exp(-logDist * logDist * 2.2);
                double w = Math.Max(1e-6, closeness * tagMult);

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
