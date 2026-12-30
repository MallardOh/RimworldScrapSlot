using System;
using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// Dynamically scans loaded vanilla + modded ThingDefs once per session to build the reward pool
    /// and spawns resolved SpinOutcomes into the RimWorld map.
    /// </summary>
    public static class RimWorldDefPoolBuilder
    {
        private static DynamicRewardPool _cachedPool;
        private static Dictionary<string, ThingDef> _defLookup;

        public static DynamicRewardPool GetOrBuildPool()
        {
            if (_cachedPool != null)
                return _cachedPool;

            var allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
            var candidates = new List<RewardDefCandidate>(allDefs.Count);
            _defLookup = new Dictionary<string, ThingDef>(allDefs.Count, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < allDefs.Count; i++)
            {
                var def = allDefs[i];
                if (def == null || def.category != ThingCategory.Item)
                    continue;

                _defLookup[def.defName] = def;

                // RimWorld 1.7 debug/non-spawnable Def filtering:
                // Odyssey unique trait weapons (CompUniqueWeapon) intentionally set generateAllowChance=0,
                // so allow them explicitly when they are not debug/unfinished/destroyOnDrop.
                bool isUniqueWeapon = def.HasComp(typeof(CompUniqueWeapon));
                bool hasDebugTag = def.thingSetMakerTags != null && def.thingSetMakerTags.Contains("Debug");
                bool isNonSpawnable = (!isUniqueWeapon && def.generateAllowChance <= 0f) || def.isUnfinishedThing || def.destroyOnDrop;
                bool isQuestOrDebug = hasDebugTag || isNonSpawnable ||
                                      (!isUniqueWeapon && def.tradeability == Tradeability.None && !def.isTechHediff && !def.IsWeapon && !def.IsApparel);
                bool isBuildingOrCorpse = def.building != null || def.IsCorpse || def.race != null || def.IsBlueprint || def.IsFrame;

                bool isCompactSupply =
                    def.defName == "ComponentIndustrial" ||
                    def.defName == "ComponentSpacer" ||
                    def.defName == "Plasteel" ||
                    def.defName == "Uranium" ||
                    def.defName == "Gold" ||
                    def.defName == "MedicineIndustrial" ||
                    def.defName == "MedicineUltratech" ||
                    def.defName == "Neutroamine" ||
                    (def.IsMedicine && def.BaseMarketValue >= 15f) ||
                    (def.IsMetal && def.BaseMarketValue >= 5f && def.stackLimit >= 25);

                bool isArchotechOrSerum =
                    def.defName.IndexOf("Archotech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    def.defName.IndexOf("MechSerum", StringComparison.OrdinalIgnoreCase) >= 0;

                bool isSingleUseArtifact =
                    def.thingCategories != null && def.thingCategories.Exists(c => c.defName == "Artifacts");

                bool isNaturalBodyPart =
                    def.thingCategories != null && def.thingCategories.Exists(c => c.defName == "BodyPartsNatural");

                bool isProstheticBodyPart =
                    def.thingCategories != null && def.thingCategories.Exists(c => c.defName == "BodyPartsProsthetic");

                bool isBionicOrImplant = def.isTechHediff && !isArchotechOrSerum && !isNaturalBodyPart && !isProstheticBodyPart;
                bool isRelicDef = def.defName.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0;

                // Account for DefaultStuffFor market value variance on stuff-made gear so EV matches actual spawned items
                float effectiveBaseMarketValue = def.BaseMarketValue;
                if (def.MadeFromStuff)
                {
                    var defaultStuff = GenStuff.DefaultStuffFor(def);
                    if (defaultStuff != null)
                    {
                        float stuffAdjusted = def.GetStatValueAbstract(StatDefOf.MarketValue, defaultStuff);
                        if (stuffAdjusted > 0f)
                            effectiveBaseMarketValue = stuffAdjusted;
                    }
                }

                candidates.Add(new RewardDefCandidate
                {
                    DefName = def.defName,
                    Label = def.label ?? def.defName,
                    BaseMarketValue = effectiveBaseMarketValue,
                    StackLimit = Math.Max(1, def.stackLimit),
                    TagCategory = RimWorldItemSnapshotBuilder.ClassifyTagCategory(def),
                    HasQuality = def.HasComp(typeof(CompQuality)),
                    IsCompactSupply = isCompactSupply,
                    IsWeapon = def.IsWeapon && !def.destroyOnDrop,
                    IsApparel = def.IsApparel && !def.destroyOnDrop,
                    IsBionicOrImplant = isBionicOrImplant,
                    IsArchotechOrSerum = isArchotechOrSerum,
                    IsUniqueWeapon = isUniqueWeapon,
                    IsSingleUseArtifact = isSingleUseArtifact,
                    IsQuestOnlyOrDebug = isQuestOrDebug,
                    IsUnstableOrBlacklisted = isRelicDef || def.IsCorpse || def.IsEgg || isNaturalBodyPart,
                    IsBuildingOrCorpseOrPawn = isBuildingOrCorpse,
                    IsTradeable = def.tradeability != Tradeability.None
                });
            }

            _cachedPool = DynamicRewardPool.BuildFromCandidates(candidates);
            return _cachedPool;
        }

        public static ThingDef ResolveThingDef(string defName)
        {
            if (string.IsNullOrEmpty(defName))
                return null;

            if (_defLookup != null && _defLookup.TryGetValue(defName, out var def))
                return def;

            return DefDatabase<ThingDef>.GetNamedSilentFail(defName);
        }

        public static List<Thing> SpawnOutcomeRewards(SpinOutcome outcome, Map map, IntVec3 dropCell)
        {
            var spawnedList = new List<Thing>();
            if (outcome == null || outcome.RewardDef == null)
                return spawnedList;

            var main = SpawnSingleDrop(outcome.RewardDef, outcome.StackCount, outcome.ForcedQuality, map, dropCell);
            if (main != null)
                spawnedList.Add(main);

            if (outcome.BonusDrops != null)
            {
                for (int i = 0; i < outcome.BonusDrops.Count; i++)
                {
                    var bonus = outcome.BonusDrops[i];
                    if (bonus?.RewardDef == null) continue;
                    var extra = SpawnSingleDrop(bonus.RewardDef, bonus.StackCount, bonus.ForcedQuality, map, dropCell);
                    if (extra != null)
                        spawnedList.Add(extra);
                }
            }

            return spawnedList;
        }

        public static Thing SpawnOutcomeReward(SpinOutcome outcome, Map map, IntVec3 dropCell)
        {
            if (outcome == null || outcome.RewardDef == null)
                return null;

            return SpawnSingleDrop(outcome.RewardDef, outcome.StackCount, outcome.ForcedQuality, map, dropCell);
        }

        private static Thing SpawnSingleDrop(
            RewardDefCandidate candidate,
            int stackCount,
            ScrapItemQuality forcedQuality,
            Map map,
            IntVec3 dropCell)
        {
            if (candidate == null)
                return null;

            if (map == null)
            {
                Log.Warning($"[ScrapSlot] SpawnSingleDrop failed: target map was null for {candidate.DefName}.");
                return null;
            }

            var def = ResolveThingDef(candidate.DefName);
            if (def == null)
            {
                Log.Warning($"[ScrapSlot] SpawnSingleDrop failed: could not resolve ThingDef '{candidate.DefName}'.");
                return null;
            }

            ThingDef stuff = def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null;
            Thing spawned = ThingMaker.MakeThing(def, stuff);
            if (spawned == null)
                return null;

            spawned.stackCount = Math.Clamp(stackCount, 1, Math.Max(1, def.stackLimit));

            if (forcedQuality != ScrapItemQuality.None)
            {
                var compQuality = spawned.TryGetComp<CompQuality>();
                if (compQuality != null)
                {
                    compQuality.SetQuality((QualityCategory)(int)forcedQuality, ArtGenerationContext.Outsider);
                }
            }

            IntVec3 safeCell = dropCell.IsValid && dropCell.InBounds(map) ? dropCell : map.Center;
            if (GenPlace.TryPlaceThing(spawned, safeCell, map, ThingPlaceMode.Near))
            {
                return spawned;
            }

            if (CellFinder.TryFindRandomCellNear(safeCell, map, 8, c => c.Standable(map) && !c.Fogged(map), out IntVec3 fallbackCell) &&
                GenPlace.TryPlaceThing(spawned, fallbackCell, map, ThingPlaceMode.Near))
            {
                return spawned;
            }

            Log.Warning($"[ScrapSlot] Could not place reward {spawned.LabelCap} near {safeCell}; destroying unplaceable reward.");
            spawned.Destroy(DestroyMode.Vanish);
            return null;
        }
    }
}
