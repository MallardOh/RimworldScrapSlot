using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    /// <summary>
    /// Enforces all 4 anti-deletion safety layers deterministically.
    /// Hard exclusions and storage/forbid protections CANNOT be bypassed by user filter settings.
    /// </summary>
    public static class ItemSafetyEvaluator
    {
        /// <summary>
        /// Known benign vanilla ThingComp type names that do not carry custom mod state.
        /// CompUseEffect is intentionally NOT allowlisted so single-use artifacts/serums/trainers stay protected.
        /// Any Thing carrying a Comp NOT in this allowlist is conservatively excluded.
        /// </summary>
        private static readonly HashSet<string> BenignCompAllowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Verse.CompQuality",
            "Verse.CompColorable",
            "Verse.CompColorableUtility",
            "RimWorld.CompStyleable",
            "RimWorld.CompForbiddable",
            "Verse.CompEquippable",
            "RimWorld.CompApparelVerbOwner",
            "RimWorld.CompApparelVerbOwner_Charged",
            "RimWorld.CompApparelReloadable",
            "RimWorld.CompArt",
            "RimWorld.CompRottable",
            "RimWorld.CompGeneratedNames",
            "RimWorld.CompBiocodable",
            "Verse.CompHeatPusher",
            "RimWorld.CompInspectString",
            "RimWorld.CompQuality",
            "RimWorld.CompColorable",
            "CompQuality",
            "CompColorable",
            "CompStyleable",
            "CompForbiddable",
            "CompEquippable",
            "CompApparelVerbOwner",
            "CompArt",
            "CompRottable",
            "CompGeneratedNames",
            "CompBiocodable",
            "CompEquippableAbility",
            "CompEquippableAbilityReloadable",
            "CompApparelSmokepop",
            "CompShield"
        };

        /// <summary>
        /// Specific storage container and storage-mod type tokens (Adaptive Storage, LWM Deep Storage, etc.)
        /// without overly broad generic substrings.
        /// </summary>
        private static readonly string[] ProtectedStorageTypeTokens =
        {
            "Building_Storage",
            "AdaptiveStorage.",
            "AdaptiveStorageFramework",
            "CompDeepStorage",
            "LWM.DeepStorage",
            "DeepStorage",
            "ASF.",
            "CompStorage",
            "ThingClass_Storage",
            "StorageUnit"
        };

        /// <summary>
        /// Ultra-rare Archotech, healer/resurrector serums, and persona cores.
        /// Protected even in relaxed designated input zone/hopper mode unless explicitly disabled in settings.
        /// </summary>
        private static readonly HashSet<string> ArchotechAndSerumDefNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MechSerumHealer",
            "MechSerumResurrector",
            "ArchotechEye",
            "ArchotechArm",
            "ArchotechLeg",
            "AIPersonaCore",
            "TechprofSubpersonaCore"
        };

        /// <summary>
        /// Raw materials, components, medicine, and common supplies.
        /// Strictly protected in radius mode (and strict designated zone mode); allowed in relaxed designated zone/hopper mode.
        /// </summary>
        private static readonly HashSet<string> RawResourceAndSupplyDefNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Silver",
            "Gold",
            "Steel",
            "Plasteel",
            "Uranium",
            "Jade",
            "WoodLog",
            "Chemfuel",
            "Neutroamine",
            "ComponentIndustrial",
            "ComponentSpacer",
            "MedicineUltratech",
            "MedicineIndustrial",
            "MedicineHerbal",
            "Luciferium",
            "SubcoreBasic",
            "SubcoreRegular",
            "SubcoreHigh"
        };

        public static bool IsArchotechOrSerumDefName(string defName)
        {
            if (string.IsNullOrEmpty(defName))
                return false;

            if (ArchotechAndSerumDefNames.Contains(defName))
                return true;

            if (defName.IndexOf("Archotech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("MechSerum", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("Artifact", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("PersonaCore", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("PsychicShock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("PsychicInsanity", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("Vanometric", StringComparison.OrdinalIgnoreCase) >= 0 ||
                defName.IndexOf("InfiniteChemreactor", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        public static bool IsRawResourceOrSupplyDefName(string defName)
        {
            if (string.IsNullOrEmpty(defName))
                return false;

            return RawResourceAndSupplyDefNames.Contains(defName);
        }

        public static bool IsProtectedDefName(string defName)
        {
            if (string.IsNullOrEmpty(defName))
                return true;

            return IsArchotechOrSerumDefName(defName) || IsRawResourceOrSupplyDefName(defName);
        }

        public static bool HasUseEffectComp(IReadOnlyList<string> compTypeNames)
        {
            if (compTypeNames == null || compTypeNames.Count == 0)
                return false;

            for (int i = 0; i < compTypeNames.Count; i++)
            {
                string name = compTypeNames[i];
                if (!string.IsNullOrWhiteSpace(name) &&
                    name.IndexOf("CompUseEffect", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsBenignCompTypeName(string compName)
        {
            if (string.IsNullOrWhiteSpace(compName))
                return true;

            if (BenignCompAllowlist.Contains(compName))
                return true;

            int lastDot = compName.LastIndexOf('.');
            if (lastDot > 0)
            {
                string ns = compName.Substring(0, lastDot);
                string shortName = compName.Substring(lastDot + 1);
                if ((ns == "Verse" || ns == "RimWorld") && BenignCompAllowlist.Contains(shortName))
                    return true;
            }

            return false;
        }

        public static bool HasUnknownCustomComp(IReadOnlyList<string> compTypeNames)
        {
            if (compTypeNames == null || compTypeNames.Count == 0)
                return false;

            for (int i = 0; i < compTypeNames.Count; i++)
            {
                if (!IsBenignCompTypeName(compTypeNames[i]))
                    return true;
            }

            return false;
        }

        public static bool IsProtectedStorageContainerType(string storageContainerTypeName)
        {
            if (string.IsNullOrWhiteSpace(storageContainerTypeName))
                return false;

            for (int i = 0; i < ProtectedStorageTypeTokens.Length; i++)
            {
                if (storageContainerTypeName.IndexOf(ProtectedStorageTypeTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        public static SafetyRejectReason Evaluate(ItemSafetySnapshot item, ScrapSlotConfig config)
        {
            if (item == null)
                return SafetyRejectReason.HardExcluded_ZeroOrNegativeValue;

            bool inExplicitInput = item.IsInDesignatedInputZone || item.IsInAdjacentInputHopper;
            bool useRelaxedDesignatedRules = inExplicitInput && !config.StrictFilterInDesignatedZone;

            // --- Layer 2: Absolute Hard Exclusions (ALWAYS enforced in both Designated Zone/Hopper and Radius mode) ---
            if (item.IsQuestRelated)
                return SafetyRejectReason.HardExcluded_Quest;

            // Player-faction biocoded items and CompBladelinkWeapon (IsBonded == true) are ALWAYS protected.
            if (item.IsBonded)
                return SafetyRejectReason.HardExcluded_Bonded;

            // Enemy/other-faction biocoded items: allowed ONLY in designated zone/hopper when enabled (default ON).
            if (item.IsEnemyBiocoded && (!inExplicitInput || !config.AllowEnemyBiocodedInDesignatedZone))
                return SafetyRejectReason.HardExcluded_Bonded;

            if (item.IsUniqueOrNamed)
                return SafetyRejectReason.HardExcluded_UniqueOrNamed;

            if (item.IsHeldByPawn)
                return SafetyRejectReason.HardExcluded_HeldByPawn;

            if (item.IsTraderItem)
                return SafetyRejectReason.HardExcluded_TraderItem;

            if (item.IsBuildingOrMinified)
                return SafetyRejectReason.HardExcluded_BuildingOrMinified;

            // Corpses: human/animal corpses are ALWAYS excluded.
            // Dead mechanoid corpses (FleshType == Mechanoid) are allowed ONLY in designated zone/hopper when enabled (default ON).
            bool isAllowedMechanoidCorpse = false;
            if (item.IsCorpse || item.IsMechanoidCorpse)
            {
                isAllowedMechanoidCorpse = item.IsMechanoidCorpse && inExplicitInput && config.AllowMechanoidCorpsesInDesignatedZone;
                if (!isAllowedMechanoidCorpse)
                    return SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource;
            }

            bool isArchotechOrSerum = item.IsArchotechOrSerum || IsArchotechOrSerumDefName(item.DefName);
            bool hasUseEffect = HasUseEffectComp(item.CompTypeNames);

            if (!useRelaxedDesignatedRules)
            {
                // Radius mode (or strict designated zone mode): enforce full resource/category and custom Comp protections
                if (!isAllowedMechanoidCorpse &&
                    (isArchotechOrSerum || item.IsProtectedCategoryOrResource || IsProtectedDefName(item.DefName)))
                    return SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource;

                if (!isAllowedMechanoidCorpse && HasUnknownCustomComp(item.CompTypeNames))
                    return SafetyRejectReason.HardExcluded_UnknownCustomComp;
            }
            else if (config.ProtectArchotechAndSerumsInDesignatedZone)
            {
                // Relaxed designated zone/hopper mode: allow raw materials, food, medicine, and non-critical custom Comps,
                // while still guarding Archotech, healer/resurrector serums, artifacts, and CompUseEffect items (toggleable).
                if (isArchotechOrSerum)
                    return SafetyRejectReason.HardExcluded_ProtectedCategoryOrResource;

                if (hasUseEffect)
                    return SafetyRejectReason.HardExcluded_UnknownCustomComp;
            }

            if (item.TotalMarketValue <= 0f || item.StackCount <= 0)
                return SafetyRejectReason.HardExcluded_ZeroOrNegativeValue;

            // --- Layer 4: Forbid, Designated Zone & Storage Protection ---
            if (item.IsForbidden)
                return SafetyRejectReason.Protected_Forbidden;

            if (config.DesignatedZoneOnly && !inExplicitInput)
                return SafetyRejectReason.Protected_OutsideDesignatedZone;

            // Even in radius mode, NEVER touch items inside Adaptive Storage / Deep Storage / Building_Storage
            // unless it is explicitly an adjacent input hopper.
            if (!item.IsInAdjacentInputHopper)
            {
                if (item.IsInStorageBuilding || IsProtectedStorageContainerType(item.StorageContainerTypeName))
                    return SafetyRejectReason.Protected_StorageBuildingOrMod;
            }

            // Never touch protected Home Area stockpiles in radius mode
            // unless the user explicitly designated that exact zone as the input zone.
            if (!inExplicitInput && item.IsInHomeImportantStockpile)
                return SafetyRejectReason.Protected_HomeImportantStockpile;

            // --- Default Junk Filter ---
            // Relaxed in designated zone/hopper unless StrictFilterInDesignatedZone is enabled.
            // Enforced in radius mode whenever UseDefaultJunkFilter is ON.
            if (config.UseDefaultJunkFilter && !useRelaxedDesignatedRules && !isAllowedMechanoidCorpse)
            {
                bool matchesTainted = item.IsTainted;
                bool matchesLowHpLowQuality =
                    item.UsesHitPoints &&
                    item.HitPointsRatio <= 0.6001f &&
                    item.Quality >= ScrapItemQuality.Awful &&
                    item.Quality <= ScrapItemQuality.Normal;

                if (!matchesTainted && !matchesLowHpLowQuality)
                    return SafetyRejectReason.FilteredOut_DefaultJunkFilter;
            }

            return SafetyRejectReason.Allowed;
        }

        /// <summary>
        /// Layer 1: Pure Dry-Run evaluation of a candidate batch with zero side effects.
        /// </summary>
        public static AbsorptionDryRunReport EvaluateBatch(IEnumerable<ItemSafetySnapshot> candidates, ScrapSlotConfig config)
        {
            var report = new AbsorptionDryRunReport();
            if (candidates == null || config == null)
                return report;

            float valuePerSpin = Math.Max(1f, config.MarketValuePerSpin);

            foreach (var item in candidates)
            {
                var reason = Evaluate(item, config);
                if (reason == SafetyRejectReason.Allowed)
                {
                    report.EligibleItems.Add(item);
                    report.TotalMarketValue += item.TotalMarketValue;
                    switch (item.TagCategory)
                    {
                        case ScrapTagCategory.Weapon:
                            report.WeaponCount += item.StackCount;
                            break;
                        case ScrapTagCategory.Apparel:
                            report.ApparelCount += item.StackCount;
                            break;
                        case ScrapTagCategory.MechTech:
                            report.MechTechCount += item.StackCount;
                            break;
                        default:
                            report.OtherCount += item.StackCount;
                            break;
                    }
                }
                else
                {
                    report.RejectedItems.Add(new SafetyEvaluationResult
                    {
                        Snapshot = item,
                        Reason = reason
                    });
                }
            }

            report.SpinChargeDelta = report.TotalMarketValue / valuePerSpin;
            return report;
        }

        /// <summary>
        /// Re-validates fresh snapshots at Dry-Run confirmation time so items that became Forbidden,
        /// moved out of the input zone, received a quest tag, or changed stack size are accurately handled.
        /// </summary>
        public static AbsorptionDryRunReport RevalidateConfirmedBatch(IEnumerable<ItemSafetySnapshot> freshSnapshots, ScrapSlotConfig config)
        {
            return EvaluateBatch(freshSnapshots, config);
        }
    }
}
