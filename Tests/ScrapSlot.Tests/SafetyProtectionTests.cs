using System.Collections.Generic;
using ScrapSlot.Core;
using Xunit;

namespace ScrapSlot.Tests
{
    public sealed class SafetyProtectionTests
    {
        private static ItemSafetySnapshot MakeEligibleTaintedApparel(string id = "item-1", bool inDesignatedZone = true)
        {
            return new ItemSafetySnapshot
            {
                ItemId = id,
                DefName = "Apparel_Parka",
                Label = "Tainted Parka (Normal)",
                StackCount = 1,
                TotalMarketValue = 120f,
                TagCategory = ScrapTagCategory.Apparel,
                CompTypeNames = new[] { "Verse.CompQuality", "RimWorld.CompForbiddable", "Verse.CompColorable" },
                IsInDesignatedInputZone = inDesignatedZone,
                IsTainted = true,
                UsesHitPoints = true,
                HitPointsRatio = 0.85f,
                Quality = ScrapItemQuality.Normal
            };
        }

        [Fact]
        public void HardExclusions_CannotBeBypassed_EvenWhenDefaultFilterIsOff()
        {
            var cfg = new ScrapSlotConfig
            {
                DesignatedZoneOnly = false,
                UseDefaultJunkFilter = false // Even with filter OFF, hard exclusions MUST hold
            };

            var questItem = MakeEligibleTaintedApparel("quest");
            questItem.IsQuestRelated = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_Quest, ItemSafetyEvaluator.Evaluate(questItem, cfg));

            var bondedWeapon = MakeEligibleTaintedApparel("bonded");
            bondedWeapon.DefName = "MeleeWeapon_PersonaMonosword";
            bondedWeapon.IsBonded = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(bondedWeapon, cfg));

            var uniqueWeapon = MakeEligibleTaintedApparel("unique");
            uniqueWeapon.IsUniqueOrNamed = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_UniqueOrNamed, ItemSafetyEvaluator.Evaluate(uniqueWeapon, cfg));

            var pawnHeld = MakeEligibleTaintedApparel("equipped");
            pawnHeld.IsHeldByPawn = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_HeldByPawn, ItemSafetyEvaluator.Evaluate(pawnHeld, cfg));

            var traderItem = MakeEligibleTaintedApparel("trader");
            traderItem.IsTraderItem = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_TraderItem, ItemSafetyEvaluator.Evaluate(traderItem, cfg));

            var minifiedBuilding = MakeEligibleTaintedApparel("building");
            minifiedBuilding.IsBuildingOrMinified = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_BuildingOrMinified, ItemSafetyEvaluator.Evaluate(minifiedBuilding, cfg));

            foreach (string rawOrValuable in new[] { "Steel", "Plasteel", "ComponentIndustrial", "MechSerumHealer", "MechSerumResurrector", "ArchotechEye", "MedicineUltratech" })
            {
                var raw = MakeEligibleTaintedApparel("raw-" + rawOrValuable);
                raw.DefName = rawOrValuable;
                Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(raw, cfg));
            }

            var customCompModItem = MakeEligibleTaintedApparel("mod-custom");
            customCompModItem.CompTypeNames = new[] { "Verse.CompQuality", "CustomRPGMod.CompSoulboundRelicCharge" };
            Assert.Equal(SafetyRejectReason.HardExcluded_UnknownCustomComp, ItemSafetyEvaluator.Evaluate(customCompModItem, cfg));
        }

        [Fact]
        public void StorageMods_And_HomeImportantStockpiles_And_Forbidden_AreProtected()
        {
            var radiusCfg = new ScrapSlotConfig
            {
                DesignatedZoneOnly = false,
                UseDefaultJunkFilter = true
            };

            // Forbidden item in designated zone -> MUST be rejected
            var forbidden = MakeEligibleTaintedApparel("forbid", inDesignatedZone: true);
            forbidden.IsForbidden = true;
            Assert.Equal(SafetyRejectReason.Protected_Forbidden, ItemSafetyEvaluator.Evaluate(forbidden, radiusCfg));

            // Neat Storage container -> MUST be rejected
            var neatStorageItem = MakeEligibleTaintedApparel("neat", inDesignatedZone: false);
            neatStorageItem.StorageContainerTypeName = "NeatStorage.Building_NeatStorageShelf";
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(neatStorageItem, radiusCfg));

            // Adaptive Storage Framework container -> MUST be rejected
            var adaptiveStorageItem = MakeEligibleTaintedApparel("asf", inDesignatedZone: false);
            adaptiveStorageItem.StorageContainerTypeName = "AdaptiveStorage.ThingClass_Storage";
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(adaptiveStorageItem, radiusCfg));

            // Vanilla Building_Storage -> MUST be rejected
            var vanillaShelfItem = MakeEligibleTaintedApparel("shelf", inDesignatedZone: false);
            vanillaShelfItem.IsInStorageBuilding = true;
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(vanillaShelfItem, radiusCfg));

            // Home Area high-priority stockpile -> MUST be rejected in radius mode
            var homeVaultItem = MakeEligibleTaintedApparel("home-vault", inDesignatedZone: false);
            homeVaultItem.IsInHomeImportantStockpile = true;
            Assert.Equal(SafetyRejectReason.Protected_HomeImportantStockpile, ItemSafetyEvaluator.Evaluate(homeVaultItem, radiusCfg));
        }

        [Fact]
        public void DefaultDesignatedZoneMode_RejectsItemsOutsideInputZone()
        {
            var defaultCfg = new ScrapSlotConfig(); // DesignatedZoneOnly = true by default
            Assert.True(defaultCfg.DesignatedZoneOnly);
            Assert.False(defaultCfg.SkipDryRunConfirmation); // Dry-Run ON by default

            var outside = MakeEligibleTaintedApparel("outside", inDesignatedZone: false);
            Assert.Equal(SafetyRejectReason.Protected_OutsideDesignatedZone, ItemSafetyEvaluator.Evaluate(outside, defaultCfg));

            var inside = MakeEligibleTaintedApparel("inside", inDesignatedZone: true);
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(inside, defaultCfg));

            var inHopper = MakeEligibleTaintedApparel("hopper", inDesignatedZone: false);
            inHopper.IsInAdjacentInputHopper = true;
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(inHopper, defaultCfg));
        }

        [Fact]
        public void DefaultJunkFilter_MatchesTaintedOrLowHpLowQualityOnly()
        {
            var cfg = new ScrapSlotConfig { DesignatedZoneOnly = true, UseDefaultJunkFilter = true };

            // Clean, high-HP Normal rifle -> protected by default filter
            var cleanNormal = MakeEligibleTaintedApparel("clean-normal");
            cleanNormal.IsTainted = false;
            cleanNormal.HitPointsRatio = 0.90f;
            cleanNormal.Quality = ScrapItemQuality.Normal;
            Assert.Equal(SafetyRejectReason.FilteredOut_DefaultJunkFilter, ItemSafetyEvaluator.Evaluate(cleanNormal, cfg));

            // Clean, damaged (55% HP) Excellent rifle -> protected by default filter (quality > Normal)
            var damagedExcellent = MakeEligibleTaintedApparel("damaged-excellent");
            damagedExcellent.IsTainted = false;
            damagedExcellent.HitPointsRatio = 0.55f;
            damagedExcellent.Quality = ScrapItemQuality.Excellent;
            Assert.Equal(SafetyRejectReason.FilteredOut_DefaultJunkFilter, ItemSafetyEvaluator.Evaluate(damagedExcellent, cfg));

            // Clean, damaged (55% HP) Poor rifle -> ELIGIBLE
            var damagedPoor = MakeEligibleTaintedApparel("damaged-poor");
            damagedPoor.IsTainted = false;
            damagedPoor.HitPointsRatio = 0.55f;
            damagedPoor.Quality = ScrapItemQuality.Poor;
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(damagedPoor, cfg));
        }

        [Fact]
        public void DryRunEvaluation_ProducesAccurateSummary_WithoutMutatingCandidates()
        {
            var cfg = new ScrapSlotConfig { MarketValuePerSpin = 500f, DesignatedZoneOnly = true };
            var items = new List<ItemSafetySnapshot>
            {
                MakeEligibleTaintedApparel("a1"),
                new ItemSafetySnapshot
                {
                    ItemId = "w1",
                    DefName = "Gun_Autopistol",
                    Label = "Autopistol (Poor)",
                    StackCount = 1,
                    TotalMarketValue = 130f,
                    TagCategory = ScrapTagCategory.Weapon,
                    IsInDesignatedInputZone = true,
                    UsesHitPoints = true,
                    HitPointsRatio = 0.45f,
                    Quality = ScrapItemQuality.Poor
                },
                new ItemSafetySnapshot
                {
                    ItemId = "bonded-1",
                    DefName = "MeleeWeapon_PersonaZeushammer",
                    TotalMarketValue = 2500f,
                    IsInDesignatedInputZone = true,
                    IsBonded = true
                }
            };

            var report = ItemSafetyEvaluator.EvaluateBatch(items, cfg);
            Assert.Equal(2, report.EligibleItems.Count);
            Assert.Single(report.RejectedItems);
            Assert.Equal(250f, report.TotalMarketValue, 2);
            Assert.Equal(0.50f, report.SpinChargeDelta, 3);
            Assert.Equal(1, report.WeaponCount);
            Assert.Equal(1, report.ApparelCount);
        }
    }
}
