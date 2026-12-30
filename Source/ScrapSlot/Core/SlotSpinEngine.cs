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

    public enum MissPityCategory
    {
        None = 0,
        /// <summary>3 distinct symbols, 0 Prism (+4% ~ +7%).</summary>
        AllDifferentNoPrism = 1,
        /// <summary>3 distinct symbols, 1 Prism (+7% ~ +10%).</summary>
        AllDifferentWithOnePrism = 2,
        /// <summary>2 matching non-Prism symbols (+10% ~ +15%).</summary>
        NormalNearMiss = 3,
        /// <summary>2 matching Prism symbols (+18% ~ +25%).</summary>
        PrismNearMiss = 4
    }

    public sealed class SpinOutcome
    {
        public SlotRewardTier Tier { get; set; }
        public bool WasPityTriggered { get; set; }
        public bool TriggersNearMissTension { get; set; }
        public ReelSymbolKind[] Reels { get; set; } = new ReelSymbolKind[3];
        /// <summary>
        /// For winning outcomes (Supply / Rare / Prism), all 3 entries hold the exact RewardDef.DefName
        /// so the 3 stopped reels display the actual dropped item's icon. Null entries for Miss.
        /// </summary>
        public string[] ReelRewardDefNames { get; set; } = new string[3];
        public MissPityCategory MissCategory { get; set; } = MissPityCategory.None;
        public RewardDefCandidate RewardDef { get; set; }
        public int StackCount { get; set; }
        public ScrapItemQuality ForcedQuality { get; set; } = ScrapItemQuality.None;
        public float EstimatedMarketValue { get; set; }
        public float PityDelta { get; set; }
        public float PityAfter { get; set; }
    }

    /// <summary>
    /// 3x1 single-line slot engine with 4-tier probabilities, 4-bracket randomized pity gain on Miss,
    /// recalibrated 40-60% EV compression (default 1,000 silver/spin), dominant tag x2 weighting,
    /// and deterministic pity guarantee at 100%.
    /// </summary>
    public static class SlotSpinEngine
    {
        public const double ProbMiss = 0.45;
        public const double ProbSupply = 0.35;
        public const double ProbRare = 0.16;
        public const double ProbPrism = 0.04;

        /// <summary>
        /// Recalibrated EV target multipliers for the 1,000 silver default spin cost and 4-bracket randomized pity
        /// (~9.02% avg pity/miss -> ~6.1% effective Prism rate):
        /// - Supply: 0.92 * TargetEV (scales cleanly via stack count; ~15.8% realized EV at 0.50 compression)
        /// - Rare:   1.65 * TargetEV pre-quality (~13.5% realized EV at 0.50 compression)
        /// - Prism:  4.50 * TargetEV pre-quality (~18.0% realized EV at 0.50 compression)
        /// Combined realized EV stays squarely within 40%-60% across all compression settings (40%-60%).
        /// </summary>
        public const float SupplyTargetMultiplier = 0.92f;
        public const float RareTargetMultiplier = 1.65f;
        public const float PrismTargetMultiplier = 4.50f;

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
                    PopulateMissReels(outcome, rng);
                    outcome.MissCategory = ClassifyMissReels(outcome.Reels);
                    float pityDelta = RollPityDeltaForMissCategory(outcome.MissCategory, rng);
                    tracker.AddPity(pityDelta);
                    outcome.PityDelta = pityDelta;
                    outcome.PityAfter = tracker.PityGauge;
                    outcome.ReelRewardDefNames = new string[3];
                    break;

                case SlotRewardTier.PracticalSupply:
                    outcome.PityAfter = tracker.PityGauge;
                    ResolveSupplyReward(outcome, pool, targetEv, rng);
                    outcome.Reels = new[] { ReelSymbolKind.Supply, ReelSymbolKind.Supply, ReelSymbolKind.Supply };
                    PopulateWinningReelDefNames(outcome);
                    break;

                case SlotRewardTier.TacticalRare:
                    outcome.PityAfter = tracker.PityGauge;
                    ResolveRareReward(outcome, pool, targetEv, tagMultipliers, rng);
                    var rareSym = CategoryToRareSymbol(outcome.RewardDef?.TagCategory ?? ScrapTagCategory.Weapon);
                    outcome.Reels = new[] { rareSym, rareSym, rareSym };
                    PopulateWinningReelDefNames(outcome);
                    outcome.TriggersNearMissTension = true;
                    break;

                case SlotRewardTier.PrismJackpot:
                    tracker.ResetPity();
                    outcome.PityAfter = tracker.PityGauge;
                    ResolvePrismReward(outcome, pool, targetEv, tagMultipliers, rng);
                    outcome.Reels = new[] { ReelSymbolKind.Prism, ReelSymbolKind.Prism, ReelSymbolKind.Prism };
                    PopulateWinningReelDefNames(outcome);
                    outcome.TriggersNearMissTension = true;
                    break;
            }

            return outcome;
        }

        private static void PopulateWinningReelDefNames(SpinOutcome outcome)
        {
            string defName = outcome.RewardDef?.DefName;
            outcome.ReelRewardDefNames = new[] { defName, defName, defName };
        }

        /// <summary>
        /// Classifies a non-winning 3-reel combination into one of the 4 pity brackets.
        /// </summary>
        public static MissPityCategory ClassifyMissReels(ReelSymbolKind[] reels)
        {
            if (reels == null || reels.Length < 3)
                return MissPityCategory.AllDifferentNoPrism;

            int prismCount = 0;
            for (int i = 0; i < 3; i++)
            {
                if (reels[i] == ReelSymbolKind.Prism)
                    prismCount++;
            }

            bool hasPair = reels[0] == reels[1] || reels[1] == reels[2] || reels[0] == reels[2];

            if (prismCount == 2)
                return MissPityCategory.PrismNearMiss;

            if (hasPair)
                return MissPityCategory.NormalNearMiss;

            if (prismCount == 1)
                return MissPityCategory.AllDifferentWithOnePrism;

            return MissPityCategory.AllDifferentNoPrism;
        }

        /// <summary>
        /// Rolls the randomized pity gauge gain matching the exact 4-tier rule:
        /// - All different, 0 Prism: +4% ~ +7%
        /// - All different, 1 Prism: +7% ~ +10%
        /// - Normal 2-match Near-Miss: +10% ~ +15%
        /// - Prism 2-match Near-Miss: +18% ~ +25%
        /// </summary>
        public static float RollPityDeltaForMissCategory(MissPityCategory category, Random rng)
        {
            rng ??= new Random();
            int pct = category switch
            {
                MissPityCategory.AllDifferentNoPrism => rng.Next(4, 8),         // 4..7%
                MissPityCategory.AllDifferentWithOnePrism => rng.Next(7, 11),   // 7..10%
                MissPityCategory.NormalNearMiss => rng.Next(10, 16),            // 10..15%
                MissPityCategory.PrismNearMiss => rng.Next(18, 26),             // 18..25%
                _ => 5
            };
            return pct / 100f;
        }

        private static void PopulateMissReels(SpinOutcome outcome, Random rng)
        {
            // 4 distinct miss reel patterns matching the 4 pity tiers (never 3-of-a-kind):
            // 10% Prism Near-Miss (2 Prism + 1 Scrap)
            // 18% Normal Near-Miss (2 matching non-Prism + 1 different non-Prism)
            // 22% All different with 1 Prism
            // 50% All different with 0 Prism
            double roll = rng.NextDouble();
            if (roll < 0.10)
            {
                outcome.Reels = new[] { ReelSymbolKind.Prism, ReelSymbolKind.Prism, ReelSymbolKind.Scrap };
                outcome.TriggersNearMissTension = true;
            }
            else if (roll < 0.28)
            {
                ReelSymbolKind[] pairCandidates = { ReelSymbolKind.Supply, ReelSymbolKind.RareWeapon, ReelSymbolKind.RareApparel, ReelSymbolKind.RareTech };
                var sym = pairCandidates[rng.Next(pairCandidates.Length)];
                outcome.Reels = new[] { sym, sym, ReelSymbolKind.Scrap };
                outcome.TriggersNearMissTension = true;
            }
            else if (roll < 0.50)
            {
                ReelSymbolKind[] nonPrism = { ReelSymbolKind.Scrap, ReelSymbolKind.Supply, ReelSymbolKind.RareWeapon, ReelSymbolKind.RareApparel, ReelSymbolKind.RareTech };
                int idx1 = rng.Next(nonPrism.Length);
                int idx2 = (idx1 + 1 + rng.Next(nonPrism.Length - 1)) % nonPrism.Length;
                int prismSlot = rng.Next(3);
                var reels = new ReelSymbolKind[3];
                reels[prismSlot] = ReelSymbolKind.Prism;
                int fill = 0;
                ReelSymbolKind[] others = { nonPrism[idx1], nonPrism[idx2] };
                for (int i = 0; i < 3; i++)
                {
                    if (i != prismSlot)
                        reels[i] = others[fill++];
                }
                outcome.Reels = reels;
                outcome.TriggersNearMissTension = false;
            }
            else
            {
                ReelSymbolKind[] nonPrism = { ReelSymbolKind.Scrap, ReelSymbolKind.Supply, ReelSymbolKind.RareWeapon, ReelSymbolKind.RareApparel, ReelSymbolKind.RareTech };
                // Fisher-Yates pick 3 distinct non-Prism symbols
                for (int i = 0; i < 3; i++)
                {
                    int swap = rng.Next(i, nonPrism.Length);
                    var tmp = nonPrism[i];
                    nonPrism[i] = nonPrism[swap];
                    nonPrism[swap] = tmp;
                }
                outcome.Reels = new[] { nonPrism[0], nonPrism[1], nonPrism[2] };
                outcome.TriggersNearMissTension = false;
            }
        }

        private static void ResolveSupplyReward(SpinOutcome outcome, DynamicRewardPool pool, float targetEv, Random rng)
        {
            if (pool.PracticalSupplies.Count == 0)
                return;

            float budget = Math.Max(20f, targetEv * SupplyTargetMultiplier);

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
