using System;
using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// Fast, allocation-conscious RimWorld 1.7 adapter that converts live Things into ItemSafetySnapshots
    /// for ItemSafetyEvaluator, with O(1) quest lookup caching for 10,000+ late-game maps.
    /// </summary>
    public static class RimWorldItemSnapshotBuilder
    {
        public sealed class ScanContext
        {
            public Map Map { get; }
            public Zone_Stockpile DesignatedZone { get; }
            public HashSet<IntVec3> AdjacentHopperCells { get; }
            public HashSet<Thing> QuestReferencedThings { get; }

            public ScanContext(Map map, Zone_Stockpile designatedZone, HashSet<IntVec3> adjacentHopperCells)
            {
                Map = map;
                DesignatedZone = designatedZone;
                AdjacentHopperCells = adjacentHopperCells ?? new HashSet<IntVec3>();
                QuestReferencedThings = BuildQuestThingSet();
            }

            private static HashSet<Thing> BuildQuestThingSet()
            {
                var set = new HashSet<Thing>();
                var qm = Find.QuestManager;
                if (qm == null)
                    return set;

                var quests = qm.QuestsListForReading;
                for (int i = 0; i < quests.Count; i++)
                {
                    var q = quests[i];
                    if (q == null || q.Historical)
                        continue;

                    foreach (var target in q.QuestLookTargets)
                    {
                        if (target.HasThing && target.Thing != null)
                            set.Add(target.Thing);
                    }
                }
                return set;
            }
        }

        public static ItemSafetySnapshot BuildSnapshot(Thing thing, ScanContext ctx)
        {
            if (thing == null || thing.def == null)
                return null;

            IntVec3 pos = thing.Position;
            Map map = ctx.Map;

            // Zone & storage container inspection
            Zone zoneAtCell = map != null && pos.InBounds(map) ? pos.GetZone(map) : null;
            bool inDesignatedZone = ctx.DesignatedZone != null && ReferenceEquals(zoneAtCell, ctx.DesignatedZone);
            bool inAdjacentHopper = ctx.AdjacentHopperCells.Contains(pos);

            bool inHomeImportantStockpile = false;
            if (map != null && pos.InBounds(map) && zoneAtCell is Zone_Stockpile sp && !ReferenceEquals(sp, ctx.DesignatedZone))
            {
                bool inHome = map.areaManager?.Home?[pos] ?? false;
                if (inHome && sp.settings != null && sp.settings.Priority >= StoragePriority.Preferred)
                {
                    inHomeImportantStockpile = true;
                }
            }

            bool inStorageBuilding = false;
            string storageTypeName = string.Empty;
            if (map != null && pos.InBounds(map))
            {
                var cellThings = map.thingGrid.ThingsListAtFast(pos);
                for (int i = 0; i < cellThings.Count; i++)
                {
                    var other = cellThings[i];
                    if (other == null || ReferenceEquals(other, thing))
                        continue;

                    if (other is Building_Storage)
                    {
                        inStorageBuilding = true;
                        storageTypeName = other.GetType().FullName ?? other.GetType().Name;
                        break;
                    }

                    if (other is Building b)
                    {
                        string tName = b.GetType().FullName ?? b.GetType().Name;
                        if (other is ISlotGroupParent || ItemSafetyEvaluator.IsProtectedStorageContainerType(tName))
                        {
                            inStorageBuilding = true;
                            storageTypeName = tName;
                            break;
                        }

                        if (b is ThingWithComps bwc && bwc.AllComps != null)
                        {
                            for (int c = 0; c < bwc.AllComps.Count; c++)
                            {
                                string cName = bwc.AllComps[c].GetType().FullName ?? bwc.AllComps[c].GetType().Name;
                                if (ItemSafetyEvaluator.IsProtectedStorageContainerType(cName))
                                {
                                    inStorageBuilding = true;
                                    storageTypeName = cName;
                                    break;
                                }
                            }
                            if (inStorageBuilding) break;
                        }
                    }
                }
            }

            // Comp inspection (Bonded, Unique, Unknown custom comps)
            bool isBonded = false;
            bool isUniqueOrNamed = false;
            List<string> compNames = null;

            if (thing is ThingWithComps twc && twc.AllComps != null && twc.AllComps.Count > 0)
            {
                compNames = new List<string>(twc.AllComps.Count);
                for (int i = 0; i < twc.AllComps.Count; i++)
                {
                    var comp = twc.AllComps[i];
                    if (comp == null) continue;
                    string fullName = comp.GetType().FullName ?? comp.GetType().Name;
                    compNames.Add(fullName);

                    if (comp is CompBladelinkWeapon bladelink)
                    {
                        if (bladelink.CodedPawn != null || bladelink.Biocoded)
                            isBonded = true;
                    }
                    else if (comp is CompBiocodable biocodable && biocodable.Biocoded)
                    {
                        isBonded = true;
                    }
                    else if (fullName.IndexOf("UniqueWeapon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             fullName.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isUniqueOrNamed = true;
                    }
                }
            }

            // Art-titled or Legendary/Relic/Generated-name items are treated as unique/named
            if (thing.TryGetComp<CompGeneratedNames>() != null)
                isUniqueOrNamed = true;

            if (thing.IsRelic())
                isUniqueOrNamed = true;

            // Quality
            ScrapItemQuality quality = ScrapItemQuality.None;
            if (thing.TryGetQuality(out QualityCategory qc))
            {
                quality = (ScrapItemQuality)(int)qc;
            }

            // Tainted apparel
            bool isTainted = thing is Apparel apparel && apparel.WornByCorpse;

            // Quest check
            bool isQuest = (thing.questTags != null && thing.questTags.Count > 0) ||
                           ctx.QuestReferencedThings.Contains(thing);

            // Held by pawn or trader
            bool isHeldByPawn = !thing.Spawned ||
                                thing.ParentHolder is Pawn ||
                                thing.ParentHolder is Pawn_EquipmentTracker ||
                                thing.ParentHolder is Pawn_ApparelTracker ||
                                thing.ParentHolder is Pawn_InventoryTracker;

            bool isTraderItem = thing.ParentHolder is ITrader;

            // Building / minified
            bool isBuildingOrMinified = thing is Building || thing is MinifiedThing || thing.def.building != null;

            // Protected categories (food, medicine, raw resources, artifacts, archotech, drugs)
            bool isProtectedCategory = IsProtectedThingDef(thing.def);

            // Hit points
            bool usesHp = thing.def.useHitPoints && thing.MaxHitPoints > 0;
            float hpRatio = usesHp ? (float)thing.HitPoints / thing.MaxHitPoints : 1f;

            return new ItemSafetySnapshot
            {
                ItemId = thing.ThingID,
                DefName = thing.def.defName,
                Label = thing.LabelCap,
                StackCount = thing.stackCount,
                TotalMarketValue = thing.MarketValue * thing.stackCount,
                TagCategory = ClassifyTagCategory(thing.def),
                IsQuestRelated = isQuest,
                IsBonded = isBonded,
                IsUniqueOrNamed = isUniqueOrNamed,
                IsHeldByPawn = isHeldByPawn,
                IsTraderItem = isTraderItem,
                IsBuildingOrMinified = isBuildingOrMinified,
                IsProtectedCategoryOrResource = isProtectedCategory,
                CompTypeNames = compNames ?? (IReadOnlyList<string>)Array.Empty<string>(),
                IsForbidden = thing.IsForbidden(Faction.OfPlayer),
                IsInDesignatedInputZone = inDesignatedZone,
                IsInAdjacentInputHopper = inAdjacentHopper,
                IsInHomeImportantStockpile = inHomeImportantStockpile,
                IsInStorageBuilding = inStorageBuilding,
                StorageContainerTypeName = storageTypeName,
                IsTainted = isTainted,
                UsesHitPoints = usesHp,
                HitPointsRatio = hpRatio,
                Quality = quality
            };
        }

        public static ScrapTagCategory ClassifyTagCategory(ThingDef def)
        {
            if (def == null)
                return ScrapTagCategory.Other;

            if (def.IsWeapon)
                return ScrapTagCategory.Weapon;

            if (def.IsApparel)
                return ScrapTagCategory.Apparel;

            if (def.techLevel >= TechLevel.Spacer ||
                def.isTechHediff ||
                (def.thingCategories != null && def.thingCategories.Exists(c =>
                    c.defName.IndexOf("BodyParts", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.defName.IndexOf("Mech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.defName.IndexOf("Manufactured", StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                return ScrapTagCategory.MechTech;
            }

            return ScrapTagCategory.Other;
        }

        private static bool IsProtectedThingDef(ThingDef def)
        {
            if (def == null)
                return true;

            if (def.IsIngestible || def.IsMedicine || def.IsDrug || def.IsMetal || def.IsStuff || def.IsCorpse || def.IsBlueprint || def.IsFrame)
                return true;

            if (def.category != ThingCategory.Item)
                return true;

            if (def.thingCategories != null)
            {
                for (int i = 0; i < def.thingCategories.Count; i++)
                {
                    var cat = def.thingCategories[i];
                    if (cat == null) continue;
                    string dn = cat.defName;
                    if (dn == "ResourcesRaw" || dn == "StoneBlocks" || dn == "Foods" || dn == "FoodMeals" ||
                        dn == "Medicine" || dn == "Artifacts" || dn == "BodyPartsArchotech" ||
                        dn == "Manufactured" || dn == "ItemsMisc")
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
