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

            var questItem = MakeEligibleTaintedApparel("quest", inDesignatedZone: false);
            questItem.IsQuestRelated = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_Quest, ItemSafetyEvaluator.Evaluate(questItem, cfg));

            var bondedWeapon = MakeEligibleTaintedApparel("bonded", inDesignatedZone: false);
            bondedWeapon.DefName = "MeleeWeapon_PersonaMonosword";
            bondedWeapon.IsBonded = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(bondedWeapon, cfg));

            var uniqueWeapon = MakeEligibleTaintedApparel("unique", inDesignatedZone: false);
            uniqueWeapon.IsUniqueOrNamed = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_UniqueOrNamed, ItemSafetyEvaluator.Evaluate(uniqueWeapon, cfg));

            var pawnHeld = MakeEligibleTaintedApparel("equipped", inDesignatedZone: false);
            pawnHeld.IsHeldByPawn = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_HeldByPawn, ItemSafetyEvaluator.Evaluate(pawnHeld, cfg));

            var traderItem = MakeEligibleTaintedApparel("trader", inDesignatedZone: false);
            traderItem.IsTraderItem = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_TraderItem, ItemSafetyEvaluator.Evaluate(traderItem, cfg));

            var minifiedBuilding = MakeEligibleTaintedApparel("building", inDesignatedZone: false);
            minifiedBuilding.IsBuildingOrMinified = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_BuildingOrMinified, ItemSafetyEvaluator.Evaluate(minifiedBuilding, cfg));

            foreach (string rawOrValuable in new[] { "Steel", "Plasteel", "ComponentIndustrial", "MechSerumHealer", "MechSerumResurrector", "ArchotechEye", "MedicineUltratech" })
            {
                var raw = MakeEligibleTaintedApparel("raw-" + rawOrValuable, inDesignatedZone: false);
                raw.DefName = rawOrValuable;
                Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(raw, cfg));
            }

            var customCompModItem = MakeEligibleTaintedApparel("mod-custom", inDesignatedZone: false);
            customCompModItem.CompTypeNames = new[] { "Verse.CompQuality", "CustomRPGMod.CompSoulboundRelicCharge" };
            Assert.Equal(SafetyRejectReason.HardExcluded_UnknownCustomComp, ItemSafetyEvaluator.Evaluate(customCompModItem, cfg));

            // CompUseEffect (single-use artifacts / trainers / serums) is NOT in benign allowlist
            var useEffectItem = MakeEligibleTaintedApparel("use-effect", inDesignatedZone: false);
            useEffectItem.CompTypeNames = new[] { "RimWorld.CompUseEffect" };
            Assert.Equal(SafetyRejectReason.HardExcluded_UnknownCustomComp, ItemSafetyEvaluator.Evaluate(useEffectItem, cfg));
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

            // LWM Deep Storage container -> MUST be rejected
            var deepStorageItem = MakeEligibleTaintedApparel("deep", inDesignatedZone: false);
            deepStorageItem.StorageContainerTypeName = "LWM.DeepStorage.CompDeepStorage";
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(deepStorageItem, radiusCfg));

            // Adaptive Storage Framework container -> MUST be rejected
            var adaptiveStorageItem = MakeEligibleTaintedApparel("asf", inDesignatedZone: false);
            adaptiveStorageItem.StorageContainerTypeName = "AdaptiveStorage.ThingClass_Storage";
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(adaptiveStorageItem, radiusCfg));

            // Vanilla Building_Storage -> MUST be rejected
            var vanillaShelfItem = MakeEligibleTaintedApparel("shelf", inDesignatedZone: false);
            vanillaShelfItem.IsInStorageBuilding = true;
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(vanillaShelfItem, radiusCfg));

            // Unrelated building name containing bare "Storage" word should NOT over-match
            Assert.False(ItemSafetyEvaluator.IsProtectedStorageContainerType("SomeMod.Building_ColdStorageFloorLamp"));

            // Home Area protected stockpile -> MUST be rejected in radius mode
            var homeVaultItem = MakeEligibleTaintedApparel("home-vault", inDesignatedZone: false);
            homeVaultItem.IsInHomeImportantStockpile = true;
            Assert.Equal(SafetyRejectReason.Protected_HomeImportantStockpile, ItemSafetyEvaluator.Evaluate(homeVaultItem, radiusCfg));
        }

        [Fact]
        public void DefaultDesignatedZoneMode_RejectsItemsOutsideInputZone()
        {
            var defaultCfg = new ScrapSlotConfig(); // DesignatedZoneOnly = true by default
            Assert.True(defaultCfg.DesignatedZoneOnly);
            Assert.True(defaultCfg.ProtectHomeNormalStockpiles);
            Assert.False(defaultCfg.SkipDryRunConfirmation); // Dry-Run ON by default
            Assert.Equal(30, defaultCfg.UndoTimeoutSeconds);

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
            var cfg = new ScrapSlotConfig
            {
                DesignatedZoneOnly = true,
                StrictFilterInDesignatedZone = true,
                UseDefaultJunkFilter = true
            };

            var cleanNormal = MakeEligibleTaintedApparel("clean-normal");
            cleanNormal.IsTainted = false;
            cleanNormal.HitPointsRatio = 0.90f;
            cleanNormal.Quality = ScrapItemQuality.Normal;
            Assert.Equal(SafetyRejectReason.FilteredOut_DefaultJunkFilter, ItemSafetyEvaluator.Evaluate(cleanNormal, cfg));

            var damagedExcellent = MakeEligibleTaintedApparel("damaged-excellent");
            damagedExcellent.IsTainted = false;
            damagedExcellent.HitPointsRatio = 0.55f;
            damagedExcellent.Quality = ScrapItemQuality.Excellent;
            Assert.Equal(SafetyRejectReason.FilteredOut_DefaultJunkFilter, ItemSafetyEvaluator.Evaluate(damagedExcellent, cfg));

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

        /// <summary>
        /// Verification (d): Re-validation at Dry-Run confirmation time rejects items that became
        /// Forbidden, moved outside the designated zone, or changed stack count / value.
        /// </summary>
        [Fact]
        public void DryRunConfirmationRevalidation_RejectsForbiddenOrMovedItems_AndUsesUpdatedStackValue()
        {
            var cfg = new ScrapSlotConfig { MarketValuePerSpin = 500f, DesignatedZoneOnly = true };

            // Initial Dry-Run scan: all 3 items were eligible (total 400 silver)
            var initialScan = new List<ItemSafetySnapshot>
            {
                MakeEligibleTaintedApparel("item-forbid-later", inDesignatedZone: true),
                MakeEligibleTaintedApparel("item-moved-later", inDesignatedZone: true),
                new ItemSafetySnapshot
                {
                    ItemId = "item-stack-changed",
                    DefName = "Apparel_Pants",
                    StackCount = 2,
                    TotalMarketValue = 160f,
                    TagCategory = ScrapTagCategory.Apparel,
                    IsInDesignatedInputZone = true,
                    IsTainted = true
                }
            };

            var initialReport = ItemSafetyEvaluator.EvaluateBatch(initialScan, cfg);
            Assert.Equal(3, initialReport.EligibleItems.Count);
            Assert.Equal(400f, initialReport.TotalMarketValue, 2);

            // State changes before user clicks Confirm:
            // 1) item-forbid-later becomes Forbidden
            // 2) item-moved-later is hauled outside the designated input zone
            // 3) item-stack-changed loses 1 stack (value drops from 160 -> 80)
            var freshSnapshots = new List<ItemSafetySnapshot>
            {
                new ItemSafetySnapshot
                {
                    ItemId = "item-forbid-later",
                    DefName = "Apparel_Parka",
                    StackCount = 1,
                    TotalMarketValue = 120f,
                    IsInDesignatedInputZone = true,
                    IsTainted = true,
                    IsForbidden = true
                },
                new ItemSafetySnapshot
                {
                    ItemId = "item-moved-later",
                    DefName = "Apparel_Parka",
                    StackCount = 1,
                    TotalMarketValue = 120f,
                    IsInDesignatedInputZone = false,
                    IsTainted = true
                },
                new ItemSafetySnapshot
                {
                    ItemId = "item-stack-changed",
                    DefName = "Apparel_Pants",
                    StackCount = 1,
                    TotalMarketValue = 80f,
                    TagCategory = ScrapTagCategory.Apparel,
                    IsInDesignatedInputZone = true,
                    IsTainted = true
                }
            };

            var revalidated = ItemSafetyEvaluator.RevalidateConfirmedBatch(freshSnapshots, cfg);

            Assert.Single(revalidated.EligibleItems);
            Assert.Equal("item-stack-changed", revalidated.EligibleItems[0].ItemId);
            Assert.Equal(2, revalidated.RejectedItems.Count);
            Assert.Contains(revalidated.RejectedItems, r => r.Reason == SafetyRejectReason.Protected_Forbidden);
            Assert.Contains(revalidated.RejectedItems, r => r.Reason == SafetyRejectReason.Protected_OutsideDesignatedZone);
            Assert.Equal(80f, revalidated.TotalMarketValue, 2);
            Assert.Equal(80f / 500f, revalidated.SpinChargeDelta, 4);
        }

        [Fact]
        public void DesignatedZoneRelaxedMode_AllowsNormalGearRawMaterialsComponentsAndNonCriticalComps()
        {
            var defaultCfg = new ScrapSlotConfig(); // DesignatedZoneOnly=true, StrictFilterInDesignatedZone=false
            Assert.False(defaultCfg.StrictFilterInDesignatedZone);
            Assert.True(defaultCfg.ProtectArchotechAndSerumsInDesignatedZone);

            // Clean full-HP Good weapon in designated zone -> Allowed
            var cleanWeapon = new ItemSafetySnapshot
            {
                ItemId = "wpn-good",
                DefName = "Gun_AssaultRifle",
                Label = "Assault rifle (Good)",
                StackCount = 1,
                TotalMarketValue = 500f,
                TagCategory = ScrapTagCategory.Weapon,
                IsInDesignatedInputZone = true,
                IsTainted = false,
                UsesHitPoints = true,
                HitPointsRatio = 1.0f,
                Quality = ScrapItemQuality.Good
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(cleanWeapon, defaultCfg));

            // Clean full-HP apparel in adjacent hopper -> Allowed
            var cleanApparel = new ItemSafetySnapshot
            {
                ItemId = "app-clean",
                DefName = "Apparel_FlakVest",
                Label = "Flak vest (Normal)",
                StackCount = 1,
                TotalMarketValue = 280f,
                TagCategory = ScrapTagCategory.Apparel,
                IsInAdjacentInputHopper = true,
                IsTainted = false,
                UsesHitPoints = true,
                HitPointsRatio = 0.95f,
                Quality = ScrapItemQuality.Normal
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(cleanApparel, defaultCfg));

            // Raw materials, components, medicine/food in designated zone -> Allowed
            foreach (string defName in new[] { "Steel", "Plasteel", "ComponentIndustrial", "MedicineIndustrial", "MealSimple" })
            {
                var resource = new ItemSafetySnapshot
                {
                    ItemId = "res-" + defName,
                    DefName = defName,
                    StackCount = 10,
                    TotalMarketValue = 150f,
                    IsInDesignatedInputZone = true,
                    IsProtectedCategoryOrResource = true
                };
                Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(resource, defaultCfg));
            }

            // Non-critical custom mod Comp on weapon in designated zone -> Allowed
            var moddedWeapon = new ItemSafetySnapshot
            {
                ItemId = "mod-wpn",
                DefName = "Gun_CustomRifle",
                StackCount = 1,
                TotalMarketValue = 320f,
                TagCategory = ScrapTagCategory.Weapon,
                IsInDesignatedInputZone = true,
                CompTypeNames = new[] { "Verse.CompQuality", "SomeWeaponMod.CompBarrelHeatVisual" }
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(moddedWeapon, defaultCfg));
        }

        [Fact]
        public void DesignatedZoneRelaxedMode_BlocksAbsoluteGuards_AndArchotechSerumsByDefault()
        {
            var defaultCfg = new ScrapSlotConfig();

            var quest = MakeEligibleTaintedApparel("dz-quest", inDesignatedZone: true);
            quest.IsQuestRelated = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_Quest, ItemSafetyEvaluator.Evaluate(quest, defaultCfg));

            var bonded = MakeEligibleTaintedApparel("dz-bonded", inDesignatedZone: true);
            bonded.IsBonded = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(bonded, defaultCfg));

            var unique = MakeEligibleTaintedApparel("dz-unique", inDesignatedZone: true);
            unique.IsUniqueOrNamed = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_UniqueOrNamed, ItemSafetyEvaluator.Evaluate(unique, defaultCfg));

            var forbidden = MakeEligibleTaintedApparel("dz-forbid", inDesignatedZone: true);
            forbidden.IsForbidden = true;
            Assert.Equal(SafetyRejectReason.Protected_Forbidden, ItemSafetyEvaluator.Evaluate(forbidden, defaultCfg));

            var held = MakeEligibleTaintedApparel("dz-held", inDesignatedZone: true);
            held.IsHeldByPawn = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_HeldByPawn, ItemSafetyEvaluator.Evaluate(held, defaultCfg));

            var trader = MakeEligibleTaintedApparel("dz-trader", inDesignatedZone: true);
            trader.IsTraderItem = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_TraderItem, ItemSafetyEvaluator.Evaluate(trader, defaultCfg));

            var building = MakeEligibleTaintedApparel("dz-bldg", inDesignatedZone: true);
            building.IsBuildingOrMinified = true;
            Assert.Equal(SafetyRejectReason.HardExcluded_BuildingOrMinified, ItemSafetyEvaluator.Evaluate(building, defaultCfg));

            // Archotech / healer & resurrector serums blocked by default in designated zone
            foreach (string rareDef in new[] { "ArchotechEye", "MechSerumHealer", "MechSerumResurrector" })
            {
                var rareItem = new ItemSafetySnapshot
                {
                    ItemId = "dz-" + rareDef,
                    DefName = rareDef,
                    StackCount = 1,
                    TotalMarketValue = 2000f,
                    IsInDesignatedInputZone = true,
                    IsArchotechOrSerum = true
                };
                Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(rareItem, defaultCfg));
            }

            // When user explicitly turns off Archotech/serum protection in designated zone, allow it
            var allowArchotechCfg = new ScrapSlotConfig { ProtectArchotechAndSerumsInDesignatedZone = false };
            var serum = new ItemSafetySnapshot
            {
                ItemId = "dz-serum-allowed",
                DefName = "MechSerumHealer",
                StackCount = 1,
                TotalMarketValue = 1300f,
                IsInDesignatedInputZone = true,
                IsArchotechOrSerum = true,
                CompTypeNames = new[] { "RimWorld.CompUseEffect" }
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(serum, allowArchotechCfg));
        }

        [Fact]
        public void RadiusMode_MaintainsStrictProtection_ForGearRawMaterialsStorageAndCustomComps()
        {
            var radiusCfg = new ScrapSlotConfig
            {
                DesignatedZoneOnly = false,
                UseDefaultJunkFilter = true,
                ProtectHomeNormalStockpiles = true
            };

            var cleanGroundWeapon = new ItemSafetySnapshot
            {
                ItemId = "rad-clean-wpn",
                DefName = "Gun_AssaultRifle",
                StackCount = 1,
                TotalMarketValue = 500f,
                IsInDesignatedInputZone = false,
                IsTainted = false,
                UsesHitPoints = true,
                HitPointsRatio = 1.0f,
                Quality = ScrapItemQuality.Normal
            };
            Assert.Equal(SafetyRejectReason.FilteredOut_DefaultJunkFilter, ItemSafetyEvaluator.Evaluate(cleanGroundWeapon, radiusCfg));

            var groundSteel = new ItemSafetySnapshot
            {
                ItemId = "rad-steel",
                DefName = "Steel",
                StackCount = 75,
                TotalMarketValue = 142f,
                IsInDesignatedInputZone = false,
                IsProtectedCategoryOrResource = true
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(groundSteel, radiusCfg));

            var groundCustomComp = MakeEligibleTaintedApparel("rad-custom", inDesignatedZone: false);
            groundCustomComp.CompTypeNames = new[] { "SomeWeaponMod.CompBarrelHeatVisual" };
            Assert.Equal(SafetyRejectReason.HardExcluded_UnknownCustomComp, ItemSafetyEvaluator.Evaluate(groundCustomComp, radiusCfg));

            var homeStockpile = MakeEligibleTaintedApparel("rad-home", inDesignatedZone: false);
            homeStockpile.IsInHomeImportantStockpile = true;
            Assert.Equal(SafetyRejectReason.Protected_HomeImportantStockpile, ItemSafetyEvaluator.Evaluate(homeStockpile, radiusCfg));

            var deepStorage = MakeEligibleTaintedApparel("rad-ds", inDesignatedZone: false);
            deepStorage.StorageContainerTypeName = "LWM.DeepStorage.CompDeepStorage";
            Assert.Equal(SafetyRejectReason.Protected_StorageBuildingOrMod, ItemSafetyEvaluator.Evaluate(deepStorage, radiusCfg));
        }

        [Fact]
        public void DryRunReport_BuildRejectSummary_CountsEachReasonBucketAccurately()
        {
            var radiusCfg = new ScrapSlotConfig
            {
                DesignatedZoneOnly = false,
                UseDefaultJunkFilter = true
            };

            var candidates = new List<ItemSafetySnapshot>
            {
                MakeEligibleTaintedApparel("ok", inDesignatedZone: false),
                new ItemSafetySnapshot { ItemId = "r1", DefName = "Steel", StackCount = 10, TotalMarketValue = 20f },
                new ItemSafetySnapshot { ItemId = "s1", DefName = "Apparel_Parka", StackCount = 1, TotalMarketValue = 80f, IsTainted = true, StorageContainerTypeName = "AdaptiveStorage.ThingClass_Storage" },
                new ItemSafetySnapshot { ItemId = "f1", DefName = "Apparel_Parka", StackCount = 1, TotalMarketValue = 80f, IsTainted = false, UsesHitPoints = true, HitPointsRatio = 1f, Quality = ScrapItemQuality.Good },
                new ItemSafetySnapshot { ItemId = "fb1", DefName = "Apparel_Parka", StackCount = 1, TotalMarketValue = 80f, IsTainted = true, IsForbidden = true },
                new ItemSafetySnapshot { ItemId = "q1", DefName = "Apparel_Parka", StackCount = 1, TotalMarketValue = 80f, IsTainted = true, IsQuestRelated = true },
                new ItemSafetySnapshot { ItemId = "b1", DefName = "MeleeWeapon_PersonaMonosword", StackCount = 1, TotalMarketValue = 2000f, IsBonded = true },
                new ItemSafetySnapshot { ItemId = "c1", DefName = "Apparel_Parka", StackCount = 1, TotalMarketValue = 80f, IsTainted = true, CompTypeNames = new[] { "Mod.CompCustom" } }
            };

            var report = ItemSafetyEvaluator.EvaluateBatch(candidates, radiusCfg);
            var summary = report.BuildRejectSummary();

            Assert.Single(report.EligibleItems);
            Assert.Equal(7, report.RejectedItems.Count);
            Assert.Equal(1, summary.ResourceOrProtectedCount);
            Assert.Equal(1, summary.StorageProtectedCount);
            Assert.Equal(1, summary.DefaultFilterCount);
            Assert.Equal(1, summary.ForbiddenCount);
            Assert.Equal(2, summary.QuestBondedUniqueCount);
            Assert.Equal(1, summary.UnknownCustomCompCount);
            Assert.Equal(0, summary.OtherCount);
        }

        [Fact]
        public void MechanoidCorpses_AllowedInDesignatedZoneAsMechTech_WhileHumanAndAnimalCorpsesExcluded()
        {
            var defaultCfg = new ScrapSlotConfig();
            Assert.True(defaultCfg.AllowMechanoidCorpsesInDesignatedZone);

            var mechCorpseInZone = new ItemSafetySnapshot
            {
                ItemId = "mech-corpse-1",
                DefName = "Corpse_Mech_Scyther",
                Label = "Dead Scyther",
                StackCount = 1,
                TotalMarketValue = 120f,
                TagCategory = ScrapTagCategory.MechTech,
                IsCorpse = true,
                IsMechanoidCorpse = true,
                IsProtectedCategoryOrResource = true,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(mechCorpseInZone, defaultCfg));

            // Verify MechTech tag aggregation in Dry-Run report
            var report = ItemSafetyEvaluator.EvaluateBatch(new[] { mechCorpseInZone }, defaultCfg);
            Assert.Single(report.EligibleItems);
            Assert.Equal(1, report.MechTechCount);

            // Adjacent hopper also allowed
            var mechCorpseInHopper = new ItemSafetySnapshot
            {
                ItemId = "mech-corpse-hopper",
                DefName = "Corpse_Mech_Lancer",
                StackCount = 1,
                TotalMarketValue = 110f,
                TagCategory = ScrapTagCategory.MechTech,
                IsCorpse = true,
                IsMechanoidCorpse = true,
                IsProtectedCategoryOrResource = true,
                IsInAdjacentInputHopper = true
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(mechCorpseInHopper, defaultCfg));

            // Toggle OFF -> mechanoid corpse rejected
            var disabledCfg = new ScrapSlotConfig { AllowMechanoidCorpsesInDesignatedZone = false };
            Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(mechCorpseInZone, disabledCfg));

            // Radius mode (outside designated zone) -> mechanoid corpse rejected
            var radiusCfg = new ScrapSlotConfig { DesignatedZoneOnly = false };
            var mechCorpseOnGround = new ItemSafetySnapshot
            {
                ItemId = "mech-corpse-ground",
                DefName = "Corpse_Mech_Centipede",
                StackCount = 1,
                TotalMarketValue = 250f,
                TagCategory = ScrapTagCategory.MechTech,
                IsCorpse = true,
                IsMechanoidCorpse = true,
                IsProtectedCategoryOrResource = true,
                IsInDesignatedInputZone = false
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(mechCorpseOnGround, radiusCfg));

            // Human & animal corpses are ALWAYS excluded even in designated zone
            var humanCorpse = new ItemSafetySnapshot
            {
                ItemId = "human-corpse",
                DefName = "Corpse_Human",
                StackCount = 1,
                TotalMarketValue = 200f,
                IsCorpse = true,
                IsMechanoidCorpse = false,
                IsProtectedCategoryOrResource = true,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(humanCorpse, defaultCfg));

            var animalCorpse = new ItemSafetySnapshot
            {
                ItemId = "animal-corpse",
                DefName = "Corpse_Muffalo",
                StackCount = 1,
                TotalMarketValue = 180f,
                IsCorpse = true,
                IsMechanoidCorpse = false,
                IsProtectedCategoryOrResource = true,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource, ItemSafetyEvaluator.Evaluate(animalCorpse, defaultCfg));
        }

        [Fact]
        public void EnemyBiocodedItems_AllowedInDesignatedZone_WhileAllyBiocodedAndBladelinkAlwaysProtected()
        {
            var defaultCfg = new ScrapSlotConfig();
            Assert.True(defaultCfg.AllowEnemyBiocodedInDesignatedZone);

            // Enemy/other-faction biocoded weapon in designated zone -> Allowed
            var enemyBiocoded = new ItemSafetySnapshot
            {
                ItemId = "enemy-bio-1",
                DefName = "Gun_ChargeRifle",
                Label = "Biocoded Charge Rifle",
                StackCount = 1,
                TotalMarketValue = 800f,
                TagCategory = ScrapTagCategory.Weapon,
                IsBonded = false,
                IsEnemyBiocoded = true,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(enemyBiocoded, defaultCfg));

            // Toggle OFF -> enemy biocoded rejected
            var disabledCfg = new ScrapSlotConfig { AllowEnemyBiocodedInDesignatedZone = false };
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(enemyBiocoded, disabledCfg));

            // Radius mode (outside designated zone) -> enemy biocoded rejected
            var radiusCfg = new ScrapSlotConfig { DesignatedZoneOnly = false };
            var enemyBiocodedGround = new ItemSafetySnapshot
            {
                ItemId = "enemy-bio-ground",
                DefName = "Gun_ChargeRifle",
                StackCount = 1,
                TotalMarketValue = 800f,
                IsBonded = false,
                IsEnemyBiocoded = true,
                IsInDesignatedInputZone = false
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(enemyBiocodedGround, radiusCfg));

            // Player-faction (ally) biocoded item -> ALWAYS protected (IsBonded == true)
            var allyBiocoded = new ItemSafetySnapshot
            {
                ItemId = "ally-bio-1",
                DefName = "Gun_ChargeRifle",
                StackCount = 1,
                TotalMarketValue = 800f,
                IsBonded = true,
                IsEnemyBiocoded = false,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(allyBiocoded, defaultCfg));

            // CompBladelinkWeapon -> ALWAYS protected (IsBonded == true)
            var bladelink = new ItemSafetySnapshot
            {
                ItemId = "bladelink-1",
                DefName = "MeleeWeapon_PersonaMonosword",
                StackCount = 1,
                TotalMarketValue = 2500f,
                IsBonded = true,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_Bonded, ItemSafetyEvaluator.Evaluate(bladelink, defaultCfg));
        }

        [Fact]
        public void DesignatedZone_AllowsRawMaterialsFoodAndTaintedApparel_WhileProtectingMasterworkArtAndUnique()
        {
            var defaultCfg = new ScrapSlotConfig();

            var rawSteel = new ItemSafetySnapshot
            {
                ItemId = "dz-steel",
                DefName = "Steel",
                StackCount = 50,
                TotalMarketValue = 95f,
                IsProtectedCategoryOrResource = true,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(rawSteel, defaultCfg));

            var taintedGoodApparel = new ItemSafetySnapshot
            {
                ItemId = "dz-tainted-good",
                DefName = "Apparel_FlakJacket",
                StackCount = 1,
                TotalMarketValue = 160f,
                TagCategory = ScrapTagCategory.Apparel,
                IsTainted = true,
                UsesHitPoints = true,
                HitPointsRatio = 1.0f,
                Quality = ScrapItemQuality.Good,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.Allowed, ItemSafetyEvaluator.Evaluate(taintedGoodApparel, defaultCfg));

            var masterworkArt = new ItemSafetySnapshot
            {
                ItemId = "dz-masterwork-art",
                DefName = "Apparel_Parka",
                StackCount = 1,
                TotalMarketValue = 600f,
                IsUniqueOrNamed = true,
                Quality = ScrapItemQuality.Masterwork,
                IsInDesignatedInputZone = true
            };
            Assert.Equal(SafetyRejectReason.HardExcluded_UniqueOrNamed, ItemSafetyEvaluator.Evaluate(masterworkArt, defaultCfg));
        }
    }
}
