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
        public bool IsUniqueWeapon { get; set; }
        public bool IsSingleUseArtifact { get; set; }
        public bool IsQuestOnlyOrDebug { get; set; }
        public bool IsUnstableOrBlacklisted { get; set; }
        public bool IsBuildingOrCorpseOrPawn { get; set; }
        public bool IsTradeable { get; set; } = true;
    }

    public sealed class DynamicRewardPool
    {
        /// <summary>
        /// Upper base market value cap for Prism Jackpot candidates to prevent ultra-expensive
        /// modded weapons/items from breaking the 40-60% EV compression envelope.
        /// </summary>
        public const float MaxPrismBaseMarketValue = 4000f;

        public List<RewardDefCandidate> PracticalSupplies { get; } = new List<RewardDefCandidate>();
        public List<RewardDefCandidate> TacticalRares { get; } = new List<RewardDefCandidate>();
        public List<RewardDefCandidate> PrismJackpots { get; } = new List<RewardDefCandidate>();
        /// <summary>
        /// Odyssey / modded unique trait weapons (CompUniqueWeapon) prioritized for Lucky Natural Prism Jackpots.
        /// </summary>
        public List<RewardDefCandidate> UniqueWeapons { get; } = new List<RewardDefCandidate>();

        public int TotalCandidatesScanned { get; private set; }
        public int ExcludedCandidates { get; private set; }

        /// <summary>
        /// Specific debug/non-item tokens. Avoids bare "Test" substring to prevent false positives
        /// on legitimate modded defs (e.g., "Testament", "Protester").
        /// </summary>
        private static readonly string[] BlacklistedDefTokens =
        {
            "Debug",
            "TestItem",
            "TestWeapon",
            "TestApparel",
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

            // Exact token match on underscore-separated segments catches "Test", "Test_DummyGun", "Gun_Test"
            // without falsely excluding legitimate words like "MeleeWeapon_TestamentBlade" or "Protester".
            string[] segments = defName.Split('_');
            for (int s = 0; s < segments.Length; s++)
            {
                if (string.Equals(segments[s], "Test", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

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
        public static DynamicRewardPool BuildFromCandidates(IEnumerable<RewardDefCandidate> candidates, float maxPrismMarketValue = MaxPrismBaseMarketValue)
        {
            var pool = new DynamicRewardPool();
            if (candidates == null)
                return pool;

            float prismCap = Math.Max(1000f, maxPrismMarketValue);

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

                // Tier 3: Prism Jackpot (archotech/serums, unique trait weapons, or top-tier weapons/apparel/mod items, capped at prismCap)
                bool withinPrismCap = c.BaseMarketValue <= prismCap;
                if (c.IsUniqueWeapon && c.BaseMarketValue >= 200f && withinPrismCap)
                {
                    pool.UniqueWeapons.Add(c);
                    pool.PrismJackpots.Add(c);
                }
                else
                {
                    bool eligiblePrismSpecial = c.IsArchotechOrSerum && c.BaseMarketValue >= 600f && withinPrismCap;
                    bool eligiblePrismGear = (c.IsWeapon || c.IsApparel || c.IsBionicOrImplant) && c.BaseMarketValue >= 600f && withinPrismCap;
                    if (eligiblePrismSpecial || eligiblePrismGear)
                    {
                        pool.PrismJackpots.Add(c);
                    }
                }
            }

            return pool;
        }
    }
}
