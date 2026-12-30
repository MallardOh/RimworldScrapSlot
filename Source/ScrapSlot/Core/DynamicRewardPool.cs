using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    /// <summary>
    /// Engine-agnostic descriptor of a loaded ThingDef candidate for dynamic reward pool scanning.
    /// </summary>
    public sealed class RewardDefCandidate
    {
        public string DefName { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public float BaseMarketValue { get; set; }
        public int StackLimit { get; set; } = 1;
        public ScrapTagCategory TagCategory { get; set; } = ScrapTagCategory.Other;
        public bool HasQuality { get; set; }
        public bool IsCompactSupply { get; set; }
        public bool IsWeapon { get; set; }
        public bool IsApparel { get; set; }
        public bool IsBionicOrImplant { get; set; }
        public bool IsArchotechOrSerum { get; set; }
        public bool IsSingleUseArtifact { get; set; }
        public bool IsQuestOnlyOrDebug { get; set; }
        public bool IsUnstableOrBlacklisted { get; set; }
        public bool IsBuildingOrCorpseOrPawn { get; set; }
        public bool IsTradeable { get; set; } = true;
    }

    public sealed class DynamicRewardPool
    {
        public List<RewardDefCandidate> PracticalSupplies { get; } = new List<RewardDefCandidate>();
        public List<RewardDefCandidate> TacticalRares { get; } = new List<RewardDefCandidate>();
        public List<RewardDefCandidate> PrismJackpots { get; } = new List<RewardDefCandidate>();

        public int TotalCandidatesScanned { get; private set; }
        public int ExcludedCandidates { get; private set; }

        private static readonly string[] BlacklistedDefTokens =
        {
            "Debug",
            "Test",
            "Quest",
            "Unfinished",
            "Minified",
            "Corpse",
            "Mote",
            "Fleck",
            "Filth",
            "Blueprint",
            "Frame",
            "Shuttle",
            "MechCluster",
            "Genepack"
        };

        public static bool IsBlacklistedDefName(string defName)
        {
            if (string.IsNullOrWhiteSpace(defName))
                return true;

            for (int i = 0; i < BlacklistedDefTokens.Length; i++)
            {
                if (defName.IndexOf(BlacklistedDefTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Dynamically scans all loaded vanilla + modded ThingDefs and classifies them into
        /// PracticalSupply, TacticalRare, and PrismJackpot pools without hardcoded mod lists.
        /// </summary>
        public static DynamicRewardPool BuildFromCandidates(IEnumerable<RewardDefCandidate> candidates)
        {
            var pool = new DynamicRewardPool();
            if (candidates == null)
                return pool;

            foreach (var c in candidates)
            {
                pool.TotalCandidatesScanned++;
                if (c == null ||
                    c.IsQuestOnlyOrDebug ||
                    c.IsUnstableOrBlacklisted ||
                    c.IsBuildingOrCorpseOrPawn ||
                    c.BaseMarketValue <= 1f ||
                    IsBlacklistedDefName(c.DefName))
                {
                    pool.ExcludedCandidates++;
                    continue;
                }

                // Tier 1: Practical Supply (compact high-utility stackables: plasteel, uranium, components, medicine, etc.)
                if (c.IsCompactSupply && c.StackLimit > 1 && c.BaseMarketValue >= 5f && c.BaseMarketValue <= 400f)
                {
                    pool.PracticalSupplies.Add(c);
                }

                // Tier 2: Tactical Rare (weapons/apparel with quality, bionics, single-use artifacts)
                bool eligibleRareGear = (c.IsWeapon || c.IsApparel) && c.HasQuality && c.BaseMarketValue >= 180f && c.BaseMarketValue <= 2500f;
                bool eligibleRareSpecial = (c.IsBionicOrImplant || c.IsSingleUseArtifact) && c.BaseMarketValue >= 250f && c.BaseMarketValue <= 2200f;
                if (eligibleRareGear || eligibleRareSpecial)
                {
                    pool.TacticalRares.Add(c);
                }

                // Tier 3: Prism Jackpot (archotech/serums, or top-tier weapons/apparel/mod items)
                bool eligiblePrismSpecial = c.IsArchotechOrSerum && c.BaseMarketValue >= 600f;
                bool eligiblePrismGear = (c.IsWeapon || c.IsApparel || c.IsBionicOrImplant) && c.BaseMarketValue >= 600f;
                if (eligiblePrismSpecial || eligiblePrismGear)
                {
                    pool.PrismJackpots.Add(c);
                }
            }

            return pool;
        }
    }
}
