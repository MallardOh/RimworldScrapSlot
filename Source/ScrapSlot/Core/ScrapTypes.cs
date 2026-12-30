using System.Collections.Generic;

namespace ScrapSlot.Core
{
    public enum ScrapTagCategory
    {
        Other = 0,
        Weapon = 1,
        Apparel = 2,
        MechTech = 3
    }

    public enum SlotRewardTier
    {
        Miss = 0,
        PracticalSupply = 1,
        TacticalRare = 2,
        PrismJackpot = 3
    }

    /// <summary>
    /// Normalized quality scale matching RimWorld's QualityCategory (0=Awful .. 6=Legendary).
    /// </summary>
    public enum ScrapItemQuality
    {
        None = -1,
        Awful = 0,
        Poor = 1,
        Normal = 2,
        Good = 3,
        Excellent = 4,
        Masterwork = 5,
        Legendary = 6
    }

    public enum SafetyRejectReason
    {
        Allowed = 0,
        HardExcluded_Quest = 1,
        HardExcluded_Bonded = 2,
        HardExcluded_UniqueOrNamed = 3,
        HardExcluded_HeldByPawn = 4,
        HardExcluded_TraderItem = 5,
        HardExcluded_BuildingOrMinified = 6,
        HardExcluded_ProtectedCategoryOrResource = 7,
        HardExcluded_UnknownCustomComp = 8,
        HardExcluded_ZeroOrNegativeValue = 9,
        Protected_Forbidden = 10,
        Protected_OutsideDesignatedZone = 11,
        Protected_HomeImportantStockpile = 12,
        Protected_StorageBuildingOrMod = 13,
        FilteredOut_DefaultJunkFilter = 14
    }

    /// <summary>
    /// Engine-agnostic snapshot of a Thing's safety, zone, storage, and filter attributes.
    /// </summary>
    public sealed class ItemSafetySnapshot
    {
        public string ItemId { get; set; } = string.Empty;
        public string DefName { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public int StackCount { get; set; } = 1;
        public float TotalMarketValue { get; set; }
        public ScrapTagCategory TagCategory { get; set; } = ScrapTagCategory.Other;

        // Layer 2: Hard exclusions
        public bool IsQuestRelated { get; set; }
        public bool IsBonded { get; set; }
        public bool IsUniqueOrNamed { get; set; }
        public bool IsHeldByPawn { get; set; }
        public bool IsTraderItem { get; set; }
        public bool IsBuildingOrMinified { get; set; }
        public bool IsProtectedCategoryOrResource { get; set; }
        public IReadOnlyList<string> CompTypeNames { get; set; } = System.Array.Empty<string>();

        // Layer 4: Zone, Forbid & Storage protection
        public bool IsForbidden { get; set; }
        public bool IsInDesignatedInputZone { get; set; }
        public bool IsInAdjacentInputHopper { get; set; }
        public bool IsInHomeImportantStockpile { get; set; }
        public bool IsInStorageBuilding { get; set; }
        public string StorageContainerTypeName { get; set; } = string.Empty;

        // Default user filter attributes
        public bool IsTainted { get; set; }
        public bool UsesHitPoints { get; set; }
        public float HitPointsRatio { get; set; } = 1f;
        public ScrapItemQuality Quality { get; set; } = ScrapItemQuality.None;
    }

    public sealed class SafetyEvaluationResult
    {
        public ItemSafetySnapshot Snapshot { get; set; }
        public SafetyRejectReason Reason { get; set; }
        public bool IsEligible => Reason == SafetyRejectReason.Allowed;
    }

    public sealed class AbsorptionDryRunReport
    {
        public List<ItemSafetySnapshot> EligibleItems { get; } = new List<ItemSafetySnapshot>();
        public List<SafetyEvaluationResult> RejectedItems { get; } = new List<SafetyEvaluationResult>();
        public float TotalMarketValue { get; set; }
        public float SpinChargeDelta { get; set; }
        public int WeaponCount { get; set; }
        public int ApparelCount { get; set; }
        public int MechTechCount { get; set; }
        public int OtherCount { get; set; }
        public int TotalItemStacks => EligibleItems.Count;
    }
}
