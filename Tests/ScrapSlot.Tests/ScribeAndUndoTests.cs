using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using ScrapSlot.Core;
using Xunit;

namespace ScrapSlot.Tests
{
    public sealed class ScribeAndUndoTests
    {
        /// <summary>
        /// Simulates a RimWorld Thing with single-owner Map vs Quarantine lifecycle flags.
        /// </summary>
        public sealed class SimulatedWorldThing
        {
            public string ThingId { get; set; }
            public string DefName { get; set; }
            public float MarketValue { get; set; }
            public bool IsDestroyed { get; set; }
            public int DestroyCallCount { get; set; }
        }

        public sealed class ScribeSavePayload
        {
            public float SpinCharge { get; set; }
            public float PityGauge { get; set; }
            public int TotalSpinsExecuted { get; set; }
            public int TotalJackpotsWon { get; set; }
            public float WeaponTagWeight { get; set; }
            public float ApparelTagWeight { get; set; }
            public float MechTechTagWeight { get; set; }
            public float OtherTagWeight { get; set; }
            public int NextBatchId { get; set; }
            public List<UndoBatch<SimulatedWorldThing>> UndoBatches { get; set; } = new List<UndoBatch<SimulatedWorldThing>>();
        }

        [Fact]
        public void ScribeRoundtrip_PreservesGaugesTagCountersAndUndoBuffer_WithoutDuplicationOrEvaporation()
        {
            // World map owns items before absorption
            var mapThings = new Dictionary<string, SimulatedWorldThing>
            {
                ["T1"] = new SimulatedWorldThing { ThingId = "T1", DefName = "Apparel_Parka", MarketValue = 250f },
                ["T2"] = new SimulatedWorldThing { ThingId = "T2", DefName = "Gun_PumpShotgun", MarketValue = 250f },
                ["T3"] = new SimulatedWorldThing { ThingId = "T3", DefName = "BionicEye_Damaged", MarketValue = 500f }
            };

            var tracker = new SpinGaugeAndTagTracker();
            var undoBuffer = new UndoBufferManager<SimulatedWorldThing>();

            // Simulate Batch 1 absorption (DeSpawn from map -> move into Undo quarantine)
            var batch1Items = new List<SimulatedWorldThing> { mapThings["T1"], mapThings["T2"] };
            mapThings.Remove("T1");
            mapThings.Remove("T2");
            var tagDelta1 = new TagDelta();
            tagDelta1.Add(ScrapTagCategory.Apparel, 250f);
            tagDelta1.Add(ScrapTagCategory.Weapon, 250f);

            undoBuffer.EnqueueBatch(batch1Items, spinChargeDelta: 1.0f, tagDelta1, currentTick: 1000, timeoutSeconds: 10, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            tracker.AddAbsorption(1.0f, tagDelta1);
            tracker.AddPity(0.225f);
            tracker.TotalSpinsExecuted = 7;

            // Invariant before save: T1 & T2 are NOT on map, exist strictly once in Undo buffer; T3 is on map
            Assert.Single(mapThings);
            Assert.Equal(2, undoBuffer.TotalQuarantinedItemCount);

            // --- Serialize to XML (simulating Scribe LookMode.Deep single-owner save) ---
            var payload = new ScribeSavePayload
            {
                SpinCharge = tracker.SpinCharge,
                PityGauge = tracker.PityGauge,
                TotalSpinsExecuted = tracker.TotalSpinsExecuted,
                TotalJackpotsWon = tracker.TotalJackpotsWon,
                WeaponTagWeight = tracker.WeaponTagWeight,
                ApparelTagWeight = tracker.ApparelTagWeight,
                MechTechTagWeight = tracker.MechTechTagWeight,
                OtherTagWeight = tracker.OtherTagWeight,
                NextBatchId = undoBuffer.NextBatchId,
                UndoBatches = undoBuffer.Batches.ToList()
            };

            var serializer = new XmlSerializer(typeof(ScribeSavePayload));
            string xml;
            using (var sw = new StringWriter())
            {
                serializer.Serialize(sw, payload);
                xml = sw.ToString();
            }

            // --- Deserialize into fresh instances (simulating game reload) ---
            ScribeSavePayload loaded;
            using (var sr = new StringReader(xml))
            {
                loaded = (ScribeSavePayload)serializer.Deserialize(sr);
            }

            var loadedTracker = new SpinGaugeAndTagTracker
            {
                SpinCharge = loaded.SpinCharge,
                PityGauge = loaded.PityGauge,
                TotalSpinsExecuted = loaded.TotalSpinsExecuted,
                TotalJackpotsWon = loaded.TotalJackpotsWon,
                WeaponTagWeight = loaded.WeaponTagWeight,
                ApparelTagWeight = loaded.ApparelTagWeight,
                MechTechTagWeight = loaded.MechTechTagWeight,
                OtherTagWeight = loaded.OtherTagWeight
            };
            var loadedUndo = new UndoBufferManager<SimulatedWorldThing>();
            loadedUndo.RestoreFromScribe(loaded.UndoBatches, loaded.NextBatchId);

            // Verify all Scribe fields survived losslessly
            Assert.Equal(1.0f, loadedTracker.SpinCharge, 3);
            Assert.Equal(0.225f, loadedTracker.PityGauge, 3);
            Assert.Equal(7, loadedTracker.TotalSpinsExecuted);
            Assert.Equal(250f, loadedTracker.WeaponTagWeight, 2);
            Assert.Equal(250f, loadedTracker.ApparelTagWeight, 2);
            Assert.Equal(1, loadedUndo.BatchCount);
            Assert.Equal(2, loadedUndo.TotalQuarantinedItemCount);

            // Verify Undo after reload restores exact items without duplication
            var restoredIds = new HashSet<string>();
            var undoneBatch = loadedUndo.UndoLatest(item =>
            {
                Assert.True(restoredIds.Add(item.ThingId), "Duplicate item restored from Undo buffer!");
                Assert.False(mapThings.ContainsKey(item.ThingId), "Item existed both on map and in Undo buffer!");
                mapThings[item.ThingId] = item;
            });

            loadedTracker.RevertAbsorption(undoneBatch.SpinChargeDelta, undoneBatch.TagDelta);

            Assert.Equal(3, mapThings.Count); // T1, T2, T3 — zero duplication, zero evaporation
            Assert.Equal(0f, loadedTracker.SpinCharge, 3);
            Assert.Equal(0f, loadedTracker.WeaponTagWeight, 2);
            Assert.Equal(0f, loadedTracker.ApparelTagWeight, 2);
            Assert.False(loadedUndo.HasPendingUndo);
        }

        [Fact]
        public void UndoBuffer_FlushBeforeSpin_And_Expiration_FinalizeEachItemExactlyOnce()
        {
            var undoBuffer = new UndoBufferManager<SimulatedWorldThing>();
            var t1 = new SimulatedWorldThing { ThingId = "A1" };
            var t2 = new SimulatedWorldThing { ThingId = "A2" };
            var t3 = new SimulatedWorldThing { ThingId = "A3" };

            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t1 }, 0.5f, new TagDelta(), currentTick: 0, timeoutSeconds: 5, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t2 }, 0.5f, new TagDelta(), currentTick: 120, timeoutSeconds: 10, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });

            // Batch 1 expires at tick 300 (5s * 60 ticks)
            int expired = undoBuffer.TickExpire(300, t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            Assert.Equal(1, expired);
            Assert.True(t1.IsDestroyed);
            Assert.Equal(1, t1.DestroyCallCount);
            Assert.False(t2.IsDestroyed);

            // Enqueue Batch 3 then flush all before spin
            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t3 }, 0.5f, new TagDelta(), currentTick: 350, timeoutSeconds: 10, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            int flushed = undoBuffer.FlushAllForSpin(t => { t.IsDestroyed = true; t.DestroyCallCount++; });

            Assert.Equal(2, flushed);
            Assert.False(undoBuffer.HasPendingUndo);
            Assert.Equal(1, t1.DestroyCallCount);
            Assert.Equal(1, t2.DestroyCallCount);
            Assert.Equal(1, t3.DestroyCallCount);
        }
    }
}
