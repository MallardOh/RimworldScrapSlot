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
            public string LastJackpotItemLabel { get; set; } = string.Empty;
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
            var mapThings = new Dictionary<string, SimulatedWorldThing>
            {
                ["T1"] = new SimulatedWorldThing { ThingId = "T1", DefName = "Apparel_Parka", MarketValue = 250f },
                ["T2"] = new SimulatedWorldThing { ThingId = "T2", DefName = "Gun_PumpShotgun", MarketValue = 250f },
                ["T3"] = new SimulatedWorldThing { ThingId = "T3", DefName = "BionicEye_Damaged", MarketValue = 500f }
            };

            var tracker = new SpinGaugeAndTagTracker();
            var undoBuffer = new UndoBufferManager<SimulatedWorldThing>();

            var batch1Items = new List<SimulatedWorldThing> { mapThings["T1"], mapThings["T2"] };
            mapThings.Remove("T1");
            mapThings.Remove("T2");
            var tagDelta1 = new TagDelta();
            tagDelta1.Add(ScrapTagCategory.Apparel, 250f);
            tagDelta1.Add(ScrapTagCategory.Weapon, 250f);

            undoBuffer.EnqueueBatch(batch1Items, spinChargeDelta: 1.0f, tagDelta1, currentTick: 1000, timeoutSeconds: 30, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            tracker.AddAbsorption(1.0f, tagDelta1);
            tracker.AddPity(0.225f);
            tracker.TotalSpinsExecuted = 7;
            tracker.TotalJackpotsWon = 2;
            tracker.LastJackpotItemLabel = "아코텍 눈";

            Assert.Single(mapThings);
            Assert.Equal(2, undoBuffer.TotalQuarantinedItemCount);

            var payload = new ScribeSavePayload
            {
                SpinCharge = tracker.SpinCharge,
                PityGauge = tracker.PityGauge,
                TotalSpinsExecuted = tracker.TotalSpinsExecuted,
                TotalJackpotsWon = tracker.TotalJackpotsWon,
                LastJackpotItemLabel = tracker.LastJackpotItemLabel,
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
                LastJackpotItemLabel = loaded.LastJackpotItemLabel,
                WeaponTagWeight = loaded.WeaponTagWeight,
                ApparelTagWeight = loaded.ApparelTagWeight,
                MechTechTagWeight = loaded.MechTechTagWeight,
                OtherTagWeight = loaded.OtherTagWeight
            };
            var loadedUndo = new UndoBufferManager<SimulatedWorldThing>();
            loadedUndo.RestoreFromScribe(loaded.UndoBatches, loaded.NextBatchId);

            Assert.Equal(1.0f, loadedTracker.SpinCharge, 3);
            Assert.Equal(0.225f, loadedTracker.PityGauge, 3);
            Assert.Equal(7, loadedTracker.TotalSpinsExecuted);
            Assert.Equal(2, loadedTracker.TotalJackpotsWon);
            Assert.Equal("아코텍 눈", loadedTracker.LastJackpotItemLabel);
            Assert.Equal(250f, loadedTracker.WeaponTagWeight, 2);
            Assert.Equal(250f, loadedTracker.ApparelTagWeight, 2);
            Assert.Equal(1, loadedUndo.BatchCount);
            Assert.Equal(2, loadedUndo.TotalQuarantinedItemCount);

            var restoredIds = new HashSet<string>();
            var undoneBatch = loadedUndo.UndoLatest(item =>
            {
                Assert.True(restoredIds.Add(item.ThingId), "Duplicate item restored from Undo buffer!");
                Assert.False(mapThings.ContainsKey(item.ThingId), "Item existed both on map and in Undo buffer!");
                mapThings[item.ThingId] = item;
            });

            loadedTracker.RevertAbsorption(undoneBatch.SpinChargeDelta, undoneBatch.TagDelta);

            Assert.Equal(3, mapThings.Count);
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

            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t1 }, 0.5f, new TagDelta(), currentTick: 0, timeoutSeconds: 10, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t2 }, 0.5f, new TagDelta(), currentTick: 120, timeoutSeconds: 0, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });

            // Batch 1 expires at tick 600 (10s * 60 ticks); Batch 2 has timeoutSeconds=0 (until next spin) so it MUST NOT expire
            int expired = undoBuffer.TickExpire(60000, t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            Assert.Equal(1, expired);
            Assert.True(t1.IsDestroyed);
            Assert.Equal(1, t1.DestroyCallCount);
            Assert.False(t2.IsDestroyed);
            Assert.Equal(-1, undoBuffer.GetRemainingSecondsForLatest(60000));

            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t3 }, 0.5f, new TagDelta(), currentTick: 60050, timeoutSeconds: 30, maxBatches: 2, onFinalizeDestroy: t => { t.IsDestroyed = true; t.DestroyCallCount++; });
            int flushed = undoBuffer.FlushAllForSpin(t => { t.IsDestroyed = true; t.DestroyCallCount++; });

            Assert.Equal(2, flushed);
            Assert.False(undoBuffer.HasPendingUndo);
            Assert.Equal(1, t1.DestroyCallCount);
            Assert.Equal(1, t2.DestroyCallCount);
            Assert.Equal(1, t3.DestroyCallCount);
        }

        /// <summary>
        /// Verification (e): When TryPlaceThing fails during Undo, the batch and spin charge are preserved
        /// so the player can clear space and retry without losing items or charge.
        /// </summary>
        [Fact]
        public void UndoDropFailure_PreservesBatchAndCharge_AndAllowsRetry()
        {
            var tracker = new SpinGaugeAndTagTracker();
            var undoBuffer = new UndoBufferManager<SimulatedWorldThing>();

            var t1 = new SimulatedWorldThing { ThingId = "U1", MarketValue = 250f };
            var t2 = new SimulatedWorldThing { ThingId = "U2", MarketValue = 250f };
            var tags = new TagDelta { WeaponValue = 500f };

            undoBuffer.EnqueueBatch(new List<SimulatedWorldThing> { t1, t2 }, spinChargeDelta: 1.0f, tags, currentTick: 0, timeoutSeconds: 30, maxBatches: 2, onFinalizeDestroy: t => t.IsDestroyed = true);
            tracker.AddAbsorption(1.0f, tags);

            // Attempt 1: Complete placement failure (map cells blocked)
            var failRes = undoBuffer.TryUndoLatest(_ => false);
            if (failRes.ChargeToRevert > 0f)
                tracker.RevertAbsorption(failRes.ChargeToRevert, failRes.TagDeltaToRevert);

            Assert.False(failRes.BatchFullyRestored);
            Assert.Equal(0, failRes.RestoredCount);
            Assert.Equal(2, failRes.FailedCount);
            Assert.Equal(0f, failRes.ChargeToRevert, 4);
            Assert.Equal(1, undoBuffer.BatchCount);
            Assert.Equal(2, undoBuffer.TotalQuarantinedItemCount);
            Assert.Equal(1.0f, tracker.SpinCharge, 3); // Charge preserved!

            // Attempt 2: Partial placement (U1 succeeds, U2 fails)
            var partialRes = undoBuffer.TryUndoLatest(item => item.ThingId == "U1");
            tracker.RevertAbsorption(partialRes.ChargeToRevert, partialRes.TagDeltaToRevert);

            Assert.False(partialRes.BatchFullyRestored);
            Assert.Equal(1, partialRes.RestoredCount);
            Assert.Equal(1, partialRes.FailedCount);
            Assert.Equal(0.5f, partialRes.ChargeToRevert, 3);
            Assert.Equal(1, undoBuffer.BatchCount);
            Assert.Equal(1, undoBuffer.TotalQuarantinedItemCount);
            Assert.Equal(0.5f, tracker.SpinCharge, 3);

            // Attempt 3: Space cleared -> remaining U2 succeeds
            var retryRes = undoBuffer.TryUndoLatest(_ => true);
            tracker.RevertAbsorption(retryRes.ChargeToRevert, retryRes.TagDeltaToRevert);

            Assert.True(retryRes.BatchFullyRestored);
            Assert.Equal(1, retryRes.RestoredCount);
            Assert.Equal(0, retryRes.FailedCount);
            Assert.False(undoBuffer.HasPendingUndo);
            Assert.Equal(0f, tracker.SpinCharge, 3);
        }
    }
}
