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

                bool isQuestOrDebug = def.tradeability == Tradeability.None && !def.isTechHediff && !def.IsWeapon && !def.IsApparel;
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

                bool isBionicOrImplant = def.isTechHediff && !isArchotechOrSerum;

                bool isRelicDef = def.defName.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0;

                candidates.Add(new RewardDefCandidate
                {
                    DefName = def.defName,
                    Label = def.label ?? def.defName,
                    BaseMarketValue = def.BaseMarketValue,
                    StackLimit = Math.Max(1, def.stackLimit),
                    TagCategory = RimWorldItemSnapshotBuilder.ClassifyTagCategory(def),
                    HasQuality = def.HasComp(typeof(CompQuality)),
                    IsCompactSupply = isCompactSupply,
                    IsWeapon = def.IsWeapon && !def.destroyOnDrop,
                    IsApparel = def.IsApparel && !def.destroyOnDrop,
                    IsBionicOrImplant = isBionicOrImplant,
                    IsArchotechOrSerum = isArchotechOrSerum,
                    IsSingleUseArtifact = isSingleUseArtifact,
                    IsQuestOnlyOrDebug = isQuestOrDebug || def.destroyOnDrop,
                    IsUnstableOrBlacklisted = isRelicDef || def.IsCorpse || def.IsEgg,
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

        public static Thing SpawnOutcomeReward(SpinOutcome outcome, Map map, IntVec3 dropCell)
        {
            if (outcome == null || outcome.RewardDef == null || map == null)
                return null;

            var def = ResolveThingDef(outcome.RewardDef.DefName);
            if (def == null)
                return null;

            ThingDef stuff = def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null;
            Thing spawned = ThingMaker.MakeThing(def, stuff);
            if (spawned == null)
                return null;

            spawned.stackCount = Math.Clamp(outcome.StackCount, 1, Math.Max(1, def.stackLimit));

            if (outcome.ForcedQuality != ScrapItemQuality.None)
            {
                var compQuality = spawned.TryGetComp<CompQuality>();
                if (compQuality != null)
                {
                    compQuality.SetQuality((QualityCategory)(int)outcome.ForcedQuality, ArtGenerationContext.Outsider);
                }
            }

            if (GenPlace.TryPlaceThing(spawned, dropCell, map, ThingPlaceMode.Near))
            {
                return spawned;
            }

            spawned.Destroy(DestroyMode.Vanish);
            return null;
        }
    }
}
