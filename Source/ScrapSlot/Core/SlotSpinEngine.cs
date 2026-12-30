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

    public sealed class RewardDropItem
    {
        public RewardDefCandidate RewardDef { get; set; }
        public int StackCount { get; set; } = 1;
        public ScrapItemQuality ForcedQuality { get; set; } = ScrapItemQuality.None;
        public float EstimatedMarketValue { get; set; }
    }

    public sealed class SpinOutcome
    {
        public SlotRewardTier Tier { get; set; }
        public int BetMultiplier { get; set; } = 1;
        public bool WasPityTriggered { get; set; }
        public bool IsNaturalLuckyPrism => Tier == SlotRewardTier.PrismJackpot && !WasPityTriggered;
        public bool TriggersNearMissTension { get; set; }
        public ReelSymbolKind[] Reels { get; set; } = new ReelSymbolKind[3];
        /// <summary>
        /// For winning outcomes (Supply / Rare / Prism), all 3 entries hold the exact main RewardDef.DefName
        /// so the 3 stopped reels display the actual dropped main item's icon. Null entries for Miss.
        /// </summary>
        public string[] ReelRewardDefNames { get; set; } = new string[3];
        public MissPityCategory MissCategory { get; set; } = MissPityCategory.None;
        public RewardDefCandidate RewardDef { get; set; }
        public int StackCount { get; set; }
        public ScrapItemQuality ForcedQuality { get; set; } = ScrapItemQuality.None;
        /// <summary>
        /// Additional bundle items (e.g. Prism Jackpot 1~2 bonus rare/high-tier items, or 3x/5x bet extras).
        /// </summary>
        public List<RewardDropItem> BonusDrops { get; } = new List<RewardDropItem>();
        public int TotalDropCount => (RewardDef != null ? 1 : 0) + BonusDrops.Count;
        public float EstimatedMarketValue { get; set; }
        public float PityDelta { get; set; }
        public float PityAfter { get; set; }
    }

    /// <summary>
    /// 3x1 single-line slot engine with 4-tier probabilities (natural Prism 3.8%),
    /// Prism Jackpot 2-3 item bundle drops, 1x/3x/5x bet lever with 100% pity over-spend guard,
    /// 4-bracket randomized pity gain on Miss, and recalibrated 40-60% EV compression.
    /// </summary>
    public static class SlotSpinEngine
    {
        public const double ProbMiss = 0.455;
        public const double ProbSupply = 0.350;
        public const double ProbRare = 0.160;
        public const double ProbPrism = 0.035;

        /// <summary>
        /// Recalibrated EV target multipliers for 1,000 silver/spin default, 4-bracket pity,
        /// Pity Prism (2-item bundle, resets pity) vs Lucky Natural Prism (3-4 item bundle with 2 top-tier
        /// + UniqueWeapon priority, preserves pity gauge).
        /// </summary>
        public const float SupplyTargetMultiplier = 0.58f;
        public const float RareTargetMultiplier = 1.15f;
        public const float PrismTargetMultiplier = 2.45f;

        public const float QualityMultExcellent = 1.20f;
        public const float QualityMultMasterwork = 1.45f;
        public const float QualityMultLegendary = 1.85f;
        public const float AvgRareQualityMult = 0.70f * QualityMultExcellent + 0.30f * QualityMultMasterwork; // 1.275

        public static int NormalizeBetMultiplier(int requested)
        {
            if (requested >= 5) return 5;
            if (requested >= 3) return 3;
            return 1;
        }

        public static SpinOutcome ResolveSingleSpin(
            SpinGaugeAndTagTracker tracker,
            DynamicRewardPool pool,
            ScrapSlotConfig config,
            Random rng,
            int betMultiplier = 1)
        {
            if (tracker == null || pool == null || config == null)
                throw new ArgumentNullException("Spin dependencies cannot be null.");

            rng ??= new Random();
            config.Clamp();

            bool pityGuaranteed = tracker.PityGauge >= 0.9999f;
            // Guard: when pity is already 100% guaranteed, consume strictly 1 spin so 3x/5x spins are never wasted.
            int effectiveBet = pityGuaranteed ? 1 : NormalizeBetMultiplier(betMultiplier);

            if (!tracker.TryConsumeSpins(effectiveBet))
                return null;

            float targetEv = config.MarketValuePerSpin * config.ExpectedValueCompression;
            var tagMultipliers = tracker.GetRewardCategoryMultipliers();

            SlotRewardTier tier;
            if (pityGuaranteed)
            {
                tier = SlotRewardTier.PrismJackpot;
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
                BetMultiplier = effectiveBet,
                WasPityTriggered = pityGuaranteed
            };

            switch (tier)
            {
                case SlotRewardTier.Miss:
                    PopulateMissReels(outcome, rng);
                    outcome.MissCategory = ClassifyMissReels(outcome.Reels);
                    float basePityDelta = RollPityDeltaForMissCategory(outcome.MissCategory, rng);
                    float scaledPityDelta = Math.Min(1f, basePityDelta * effectiveBet);
                    tracker.AddPity(scaledPityDelta);
                    outcome.PityDelta = scaledPityDelta;
                    outcome.PityAfter = tracker.PityGauge;
                    outcome.ReelRewardDefNames = new string[3];
                    break;

                case SlotRewardTier.PracticalSupply:
                    outcome.PityAfter = tracker.PityGauge;
                    ResolveSupplyReward(outcome, pool, targetEv, effectiveBet, rng);
                    outcome.Reels = new[] { ReelSymbolKind.Supply, ReelSymbolKind.Supply, ReelSymbolKind.Supply };
                    PopulateWinningReelDefNames(outcome);
                    break;

                case SlotRewardTier.TacticalRare:
                    outcome.PityAfter = tracker.PityGauge;
                    ResolveRareReward(outcome, pool, targetEv, effectiveBet, tagMultipliers, rng);
                    var rareSym = CategoryToRareSymbol(outcome.RewardDef?.TagCategory ?? ScrapTagCategory.Weapon);
                    outcome.Reels = new[] { rareSym, rareSym, rareSym };
                    PopulateWinningReelDefNames(outcome);
                    outcome.TriggersNearMissTension = true;
                    break;

                case SlotRewardTier.PrismJackpot:
                    if (pityGuaranteed)
                    {
                        // Guaranteed Pity Prism: resets pity to 0%, 2-item bundle (1 main Prism + 1 bonus Rare)
                        tracker.ResetPity();
                    }
                    else
                    {
                        // Natural Lucky Prism (Plan B): preserves accumulated pity gauge intact!
                        tracker.RecordNaturalJackpotPreservingPity();
                    }
                    outcome.PityAfter = tracker.PityGauge;
                    ResolvePrismBundleReward(outcome, pool, targetEv, effectiveBet, pityGuaranteed, tagMultipliers, rng);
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

        private static RewardDropItem RollSingleSupplyDrop(DynamicRewardPool pool, float budget, Random rng)
        {
            if (pool.PracticalSupplies.Count == 0)
                return null;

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
            return new RewardDropItem
            {
                RewardDef = picked,
                StackCount = stacks[chosenIdx],
                ForcedQuality = ScrapItemQuality.None,
                EstimatedMarketValue = picked.BaseMarketValue * stacks[chosenIdx]
            };
        }

        private static void ResolveSupplyReward(
            SpinOutcome outcome,
            DynamicRewardPool pool,
            float targetEv,
            int betMultiplier,
            Random rng)
        {
            if (pool.PracticalSupplies.Count == 0)
                return;

            float singleBudget = Math.Max(20f, targetEv * SupplyTargetMultiplier);
            var main = RollSingleSupplyDrop(pool, singleBudget, rng);
            if (main == null)
                return;

            outcome.RewardDef = main.RewardDef;
            outcome.ForcedQuality = ScrapItemQuality.None;

            // Scale quantity for betMultiplier; split cleanly into bonus stacks if exceeding StackLimit
            int maxStack = Math.Max(1, Math.Min(main.RewardDef.StackLimit, 75));
            int totalUnits = main.StackCount * betMultiplier;
            int mainUnits = Math.Min(totalUnits, maxStack);
            outcome.StackCount = mainUnits;

            float totalVal = main.RewardDef.BaseMarketValue * mainUnits;
            int remaining = totalUnits - mainUnits;
            while (remaining > 0)
            {
                int chunk = Math.Min(remaining, maxStack);
                float chunkVal = main.RewardDef.BaseMarketValue * chunk;
                outcome.BonusDrops.Add(new RewardDropItem
                {
                    RewardDef = main.RewardDef,
                    StackCount = chunk,
                    ForcedQuality = ScrapItemQuality.None,
                    EstimatedMarketValue = chunkVal
                });
                totalVal += chunkVal;
                remaining -= chunk;
            }

            outcome.EstimatedMarketValue = totalVal;
        }

        private static RewardDropItem RollSingleRareDrop(
            DynamicRewardPool pool,
            float targetEv,
            float multiplierScale,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            if (pool.TacticalRares.Count == 0)
                return RollSingleSupplyDrop(pool, Math.Max(20f, targetEv * 1.4f), rng);

            float targetEffectiveValue = targetEv * RareTargetMultiplier * multiplierScale * AvgRareQualityMult;
            var picked = PickWeightedCandidate(
                pool.TacticalRares,
                targetEffectiveValue,
                c => c.HasQuality ? c.BaseMarketValue * AvgRareQualityMult : c.BaseMarketValue,
                tagMultipliers,
                rng);

            ScrapItemQuality quality = ScrapItemQuality.None;
            float estVal = picked.BaseMarketValue;
            if (picked.HasQuality)
            {
                quality = rng.NextDouble() < 0.70 ? ScrapItemQuality.Excellent : ScrapItemQuality.Masterwork;
                float qualityMult = quality == ScrapItemQuality.Masterwork ? QualityMultMasterwork : QualityMultExcellent;
                estVal = picked.BaseMarketValue * qualityMult;
            }

            return new RewardDropItem
            {
                RewardDef = picked,
                StackCount = 1,
                ForcedQuality = quality,
                EstimatedMarketValue = estVal
            };
        }

        private static void ResolveRareReward(
            SpinOutcome outcome,
            DynamicRewardPool pool,
            float targetEv,
            int betMultiplier,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            var main = RollSingleRareDrop(pool, targetEv, 1.0f, tagMultipliers, rng);
            if (main == null)
                return;

            outcome.RewardDef = main.RewardDef;
            outcome.StackCount = main.StackCount;
            outcome.ForcedQuality = main.ForcedQuality;

            float totalVal = main.EstimatedMarketValue;

            // For 3x / 5x bet multipliers, add (betMultiplier - 1) bonus Tactical Rare drops instead of inflating single-item price
            for (int i = 1; i < betMultiplier; i++)
            {
                var extra = RollSingleRareDrop(pool, targetEv, 1.0f, tagMultipliers, rng);
                if (extra != null)
                {
                    outcome.BonusDrops.Add(extra);
                    totalVal += extra.EstimatedMarketValue;
                }
            }

            outcome.EstimatedMarketValue = totalVal;
        }

        private static RewardDropItem RollSinglePrismDrop(
            DynamicRewardPool pool,
            float targetEv,
            bool forceUniqueWeapon,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            List<RewardDefCandidate> source;
            if (forceUniqueWeapon && pool.UniqueWeapons.Count > 0)
            {
                // Lucky Natural Prism main drop: 100% guaranteed Unique Trait Weapon (CompUniqueWeapon, Legendary)
                source = pool.UniqueWeapons;
            }
            else
            {
                source = pool.PrismJackpots.Count > 0 ? pool.PrismJackpots : pool.TacticalRares;
            }

            if (source.Count == 0)
                return RollSingleSupplyDrop(pool, Math.Max(20f, targetEv * 3.0f), rng);

            float targetEffectiveValue = targetEv * PrismTargetMultiplier * 1.50f;
            var picked = PickWeightedCandidate(
                source,
                targetEffectiveValue,
                c => c.HasQuality ? c.BaseMarketValue * QualityMultLegendary : c.BaseMarketValue,
                tagMultipliers,
                rng);

            ScrapItemQuality quality = ScrapItemQuality.None;
            float estVal = picked.BaseMarketValue;
            if (picked.HasQuality)
            {
                quality = ScrapItemQuality.Legendary;
                estVal = picked.BaseMarketValue * QualityMultLegendary;
            }

            return new RewardDropItem
            {
                RewardDef = picked,
                StackCount = 1,
                ForcedQuality = quality,
                EstimatedMarketValue = estVal
            };
        }

        /// <summary>
        /// Differentiated Prism Jackpot bundles:
        /// - Guaranteed Pity Prism: 1 main Prism + 1 bonus Rare = 2-item bundle (resets pity).
        /// - Natural Lucky Prism (Plan A): 1 main Prism/UniqueWeapon + 1 extra Prism/UniqueWeapon + 1~2 bonus Rares = 3~4 item bundle (preserves pity).
        /// </summary>
        private static void ResolvePrismBundleReward(
            SpinOutcome outcome,
            DynamicRewardPool pool,
            float targetEv,
            int betMultiplier,
            bool wasPityTriggered,
            Dictionary<ScrapTagCategory, float> tagMultipliers,
            Random rng)
        {
            bool isLuckyNatural = !wasPityTriggered;
            // Lucky Natural Prism guarantees a Legendary Unique Trait Weapon as the main drop (when Odyssey/unique weapons exist)
            var main = RollSinglePrismDrop(pool, targetEv, forceUniqueWeapon: isLuckyNatural, tagMultipliers, rng);
            if (main == null)
                return;

            outcome.RewardDef = main.RewardDef;
            outcome.StackCount = main.StackCount;
            outcome.ForcedQuality = main.ForcedQuality;

            float totalVal = main.EstimatedMarketValue;

            if (isLuckyNatural)
            {
                // Plan A: Natural Lucky Prism adds +1 extra top-tier Prism item AND +1~2 bonus Rares (total 3~4 items at 1x)
                var secondPrism = RollSinglePrismDrop(pool, targetEv, forceUniqueWeapon: false, tagMultipliers, rng);
                if (secondPrism != null)
                {
                    outcome.BonusDrops.Add(secondPrism);
                    totalVal += secondPrism.EstimatedMarketValue;
                }

                int luckyBonusRares = rng.Next(1, 3); // 1 or 2
                for (int b = 0; b < luckyBonusRares; b++)
                {
                    var bonus = RollSingleRareDrop(pool, targetEv, 0.85f, tagMultipliers, rng);
                    if (bonus != null)
                    {
                        outcome.BonusDrops.Add(bonus);
                        totalVal += bonus.EstimatedMarketValue;
                    }
                }
            }
            else
            {
                // Guaranteed Pity Prism: 1 main Prism + 1 bonus Rare = 2-item bundle
                var bonus = RollSingleRareDrop(pool, targetEv, 0.85f, tagMultipliers, rng);
                if (bonus != null)
                {
                    outcome.BonusDrops.Add(bonus);
                    totalVal += bonus.EstimatedMarketValue;
                }
            }

            // Bet multiplier extras (for 3x/5x natural Lucky Prism wins)
            for (int m = 1; m < betMultiplier; m++)
            {
                var extraPrism = RollSinglePrismDrop(pool, targetEv, forceUniqueWeapon: false, tagMultipliers, rng);
                if (extraPrism != null)
                {
                    outcome.BonusDrops.Add(extraPrism);
                    totalVal += extraPrism.EstimatedMarketValue;
                }

                var extraRare = RollSingleRareDrop(pool, targetEv, 0.85f, tagMultipliers, rng);
                if (extraRare != null)
                {
                    outcome.BonusDrops.Add(extraRare);
                    totalVal += extraRare.EstimatedMarketValue;
                }
            }

            outcome.EstimatedMarketValue = totalVal;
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
