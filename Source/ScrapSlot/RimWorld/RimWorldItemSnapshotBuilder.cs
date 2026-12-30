using System;
using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// Fast, allocation-conscious RimWorld 1.7 adapter that converts live Things into ItemSafetySnapshots
    /// for ItemSafetyEvaluator, with O(1) quest lookup caching and reusable Comp buffers for 10,000+ late-game maps.
    /// </summary>
    public static class RimWorldItemSnapshotBuilder
    {
        public sealed class ScanContext
        {
            public Map Map { get; }
            public Zone_Stockpile DesignatedZone { get; }
            public HashSet<IntVec3> AdjacentHopperCells { get; }
            public HashSet<Thing> QuestReferencedThings { get; }
            /// <summary>
            /// Reusable scratch buffer to avoid allocating a List&lt;string&gt; per item on 10,000+ scans.
            /// </summary>
            internal List<string> ReusableUnknownCompBuffer { get; } = new List<string>(4);

            public ScanContext(
                Map map,
                Zone_Stockpile designatedZone,
                HashSet<IntVec3> adjacentHopperCells)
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

                    // Also inspect each QuestPart's QuestLookTargets for indirect quest-part references.
                    // Note: QuestPart subclasses storing private Thing fields without exposing QuestLookTargets
                    // or thing.questTags cannot be generically introspected without Harmony/reflection.
                    var parts = q.PartsListForReading;
                    if (parts != null)
                    {
                        for (int p = 0; p < parts.Count; p++)
                        {
                            var part = parts[p];
                            if (part == null) continue;
                            foreach (var pTarget in part.QuestLookTargets)
                            {
                                if (pTarget.HasThing && pTarget.Thing != null)
                                    set.Add(pTarget.Thing);
                            }
                        }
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
            bool inHomeProtectedStockpile = false;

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

            // Quality (read early so CompArt guard can inspect it)
            ScrapItemQuality quality = ScrapItemQuality.None;
            if (thing.TryGetQuality(out QualityCategory qc))
            {
                quality = (ScrapItemQuality)(int)qc;
            }

            // Comp inspection (Bonded, EnemyBiocoded, Unique, CompArt, CompUseEffect, Unknown custom comps)
            // Uses ScanContext.ReusableUnknownCompBuffer to avoid per-item List allocations on benign vanilla items.
            bool isBonded = false;
            bool isEnemyBiocoded = false;
            bool isUniqueOrNamed = false;
            bool hasUseEffect = false;
            IReadOnlyList<string> unknownComps = Array.Empty<string>();

            if (thing is ThingWithComps twc && twc.AllComps != null && twc.AllComps.Count > 0)
            {
                ctx.ReusableUnknownCompBuffer.Clear();
                for (int i = 0; i < twc.AllComps.Count; i++)
                {
                    var comp = twc.AllComps[i];
                    if (comp == null) continue;
                    string fullName = comp.GetType().FullName ?? comp.GetType().Name;

                    if (comp is CompBladelinkWeapon bladelink)
                    {
                        if (bladelink.CodedPawn != null || bladelink.Biocoded)
                            isBonded = true;
                    }
                    else if (comp is CompBiocodable biocodable && biocodable.Biocoded)
                    {
                        // Protect biocoded gear ONLY when coded to an ally/player-owned pawn
                        // (colonist, slave, prisoner, quest lodger, or player faction).
                        // All other biocoded gear (dead/GC'd null CodedPawn, hostile/neutral/factionless outsiders)
                        // cannot be equipped by colonists and is eligible as biocoded scrap in designated zones.
                        Pawn coded = biocodable.CodedPawn;
                        bool isPlayerOrProtectedPawn =
                            coded != null &&
                            (coded.IsColonist ||
                             coded.IsSlaveOfColony ||
                             coded.IsPrisonerOfColony ||
                             coded.IsQuestLodger() ||
                             coded.Faction == Faction.OfPlayer);

                        if (isPlayerOrProtectedPawn)
                            isBonded = true;
                        else
                            isEnemyBiocoded = true;
                    }
                    else if (comp is CompArt art)
                    {
                        // Protect masterwork/legendary or titled art pieces from accidental absorption
                        if (art.Active && (quality >= ScrapItemQuality.Masterwork || !string.IsNullOrEmpty(art.Title)))
                            isUniqueOrNamed = true;
                    }
                    else if (comp is CompUseEffect)
                    {
                        // Protect single-use artifacts, skilltrainers, psytrainers, and serums
                        hasUseEffect = true;
                    }
                    else if (fullName.IndexOf("UniqueWeapon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             fullName.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isUniqueOrNamed = true;
                    }

                    if (!ItemSafetyEvaluator.IsBenignCompTypeName(fullName))
                    {
                        ctx.ReusableUnknownCompBuffer.Add(fullName);
                    }
                }

                if (ctx.ReusableUnknownCompBuffer.Count > 0)
                {
                    unknownComps = ctx.ReusableUnknownCompBuffer.ToArray();
                }
            }

            // Generated-name or Relic items are treated as unique/named
            if (thing.TryGetComp<CompGeneratedNames>() != null)
                isUniqueOrNamed = true;

            if (thing.IsRelic())
                isUniqueOrNamed = true;

            // Tainted apparel
            bool isTainted = thing is Apparel apparel && apparel.WornByCorpse;

            // Quest check (tags + Quest/QuestPart LookTargets)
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

            // Corpse inspection: separate dead mechanoid corpses (FleshType == Mechanoid) from human/animal corpses
            bool isCorpse = thing is Corpse || thing.def.IsCorpse;
            bool isMechanoidCorpse = false;
            if (thing is Corpse corpse)
            {
                var raceProps = corpse.InnerPawn?.RaceProps;
                isMechanoidCorpse = raceProps != null &&
                    (raceProps.FleshType == FleshTypeDefOf.Mechanoid || raceProps.IsMechanoid);
            }

            // Slag chunks (e.g. ChunkSlagSteel, ChunkMechanoidSlag) have 0 MarketValue in vanilla;
            // allow them in designated input zones and estimate scrap value from smeltProducts.
            bool isSlagChunk = IsSlagChunkThingDef(thing.def);

            // Archotech / serums / artifacts / single-use CompUseEffect items
            bool isArchotechOrSerum = hasUseEffect || IsArchotechOrSerumThingDef(thing.def);

            // General protected categories (food, medicine, raw resources, drugs, etc.)
            bool isProtectedCategory = IsProtectedThingDef(thing.def);

            // Hit points
            bool usesHp = thing.def.useHitPoints && thing.MaxHitPoints > 0;
            float hpRatio = usesHp ? (float)thing.HitPoints / thing.MaxHitPoints : 1f;

            // Market value (dead mechanoid corpses, slag chunks, and biocoded gear report 0 MarketValue in vanilla)
            float totalMarketValue = thing.MarketValue * thing.stackCount;
            if (isMechanoidCorpse && totalMarketValue <= 0f && thing is Corpse mechCorpse)
            {
                totalMarketValue = EstimateMechanoidCorpseScrapValue(mechCorpse) * thing.stackCount;
            }
            else if (isSlagChunk && totalMarketValue <= 0f)
            {
                totalMarketValue = EstimateSlagChunkScrapValue(thing.def) * thing.stackCount;
            }
            else if (isEnemyBiocoded && totalMarketValue <= 0f)
            {
                totalMarketValue = EstimateEnemyBiocodedScrapValue(thing, hpRatio) * thing.stackCount;
            }

            return new ItemSafetySnapshot
            {
                ItemId = thing.ThingID,
                DefName = thing.def.defName,
                Label = thing.LabelCap,
                StackCount = thing.stackCount,
                TotalMarketValue = totalMarketValue,
                TagCategory = isMechanoidCorpse
                    ? ScrapTagCategory.MechTech
                    : (isSlagChunk && thing.def.defName.IndexOf("Mech", StringComparison.OrdinalIgnoreCase) >= 0
                        ? ScrapTagCategory.MechTech
                        : ClassifyTagCategory(thing.def)),
                IsQuestRelated = isQuest,
                IsBonded = isBonded,
                IsEnemyBiocoded = isEnemyBiocoded,
                IsUniqueOrNamed = isUniqueOrNamed,
                IsHeldByPawn = isHeldByPawn,
                IsTraderItem = isTraderItem,
                IsBuildingOrMinified = isBuildingOrMinified,
                IsCorpse = isCorpse,
                IsMechanoidCorpse = isMechanoidCorpse,
                IsSlagChunk = isSlagChunk,
                IsArchotechOrSerum = isArchotechOrSerum,
                IsProtectedCategoryOrResource = isProtectedCategory,
                CompTypeNames = unknownComps,
                IsForbidden = thing.IsForbidden(Faction.OfPlayer),
                IsInDesignatedInputZone = inDesignatedZone,
                IsInAdjacentInputHopper = inAdjacentHopper,
                IsInHomeImportantStockpile = inHomeProtectedStockpile,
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

        private static float EstimateMechanoidCorpseScrapValue(Corpse corpse)
        {
            Pawn inner = corpse?.InnerPawn;
            if (inner == null)
                return 50f;

            float sum = 0f;
            var products = inner.def?.butcherProducts;
            if (products != null)
            {
                for (int i = 0; i < products.Count; i++)
                {
                    var prod = products[i];
                    if (prod?.thingDef != null && prod.count > 0)
                    {
                        sum += prod.thingDef.BaseMarketValue * prod.count;
                    }
                }
            }

            if (sum > 0f)
                return sum;

            return Math.Max(25f, inner.BodySize * 60f);
        }

        private static bool IsSlagChunkThingDef(ThingDef def)
        {
            if (def == null)
                return false;

            if (string.Equals(def.defName, "ChunkSlagSteel", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(def.defName, "ChunkMechanoidSlag", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Support modded smeltable slag chunks under Chunks (excluding StoneChunks)
            if (def.thingCategories != null)
            {
                bool inChunks = false;
                bool inStoneChunks = false;
                for (int i = 0; i < def.thingCategories.Count; i++)
                {
                    var cat = def.thingCategories[i];
                    if (cat == null) continue;
                    if (string.Equals(cat.defName, "Chunks", StringComparison.OrdinalIgnoreCase))
                        inChunks = true;
                    else if (string.Equals(cat.defName, "StoneChunks", StringComparison.OrdinalIgnoreCase))
                        inStoneChunks = true;
                }

                if (inChunks && !inStoneChunks && def.smeltable && def.smeltProducts != null && def.smeltProducts.Count > 0)
                    return true;
            }

            return false;
        }

        private static float EstimateSlagChunkScrapValue(ThingDef def)
        {
            if (def == null)
                return 25f;

            float sum = 0f;
            var products = def.smeltProducts;
            if (products != null)
            {
                for (int i = 0; i < products.Count; i++)
                {
                    var prod = products[i];
                    if (prod?.thingDef != null && prod.count > 0)
                    {
                        sum += prod.thingDef.BaseMarketValue * prod.count;
                    }
                }
            }

            return sum > 0f ? sum : 25f;
        }

        private static float EstimateEnemyBiocodedScrapValue(Thing thing, float hpRatio)
        {
            ThingDef def = thing?.def;
            if (def == null)
                return 25f;

            // Biocoded gear returns 0 MarketValue in vanilla RimWorld.
            // Estimate un-biocoded base value from abstract MarketValue (including Stuff),
            // falling back to BaseMarketValue, costList, or smeltProducts.
            float baseVal = def.GetStatValueAbstract(StatDefOf.MarketValue, thing.Stuff);
            if (baseVal <= 0f)
            {
                baseVal = def.BaseMarketValue;
            }

            if (baseVal <= 0f)
            {
                float materialSum = 0f;
                if (def.costList != null)
                {
                    for (int i = 0; i < def.costList.Count; i++)
                    {
                        var cost = def.costList[i];
                        if (cost?.thingDef != null && cost.count > 0)
                        {
                            materialSum += cost.thingDef.BaseMarketValue * cost.count;
                        }
                    }
                }

                if (thing.Stuff != null && def.costStuffCount > 0)
                {
                    materialSum += thing.Stuff.BaseMarketValue * def.costStuffCount;
                }

                if (materialSum <= 0f && def.smeltProducts != null)
                {
                    for (int i = 0; i < def.smeltProducts.Count; i++)
                    {
                        var prod = def.smeltProducts[i];
                        if (prod?.thingDef != null && prod.count > 0)
                        {
                            materialSum += prod.thingDef.BaseMarketValue * prod.count;
                        }
                    }
                }

                baseVal = materialSum;
            }

            if (baseVal <= 0f)
                return 25f;

            float hpFactor = Math.Clamp(hpRatio, 0.2f, 1.0f);
            return Math.Max(25f, baseVal * hpFactor * 0.5f);
        }

        private static bool IsArchotechOrSerumThingDef(ThingDef def)
        {
            if (def == null)
                return false;

            if (ItemSafetyEvaluator.IsArchotechOrSerumDefName(def.defName))
                return true;

            if (def.thingCategories != null)
            {
                for (int i = 0; i < def.thingCategories.Count; i++)
                {
                    var cat = def.thingCategories[i];
                    if (cat == null) continue;
                    string dn = cat.defName;
                    if (dn == "Artifacts" || dn == "BodyPartsArchotech")
                        return true;
                }
            }

            return false;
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
