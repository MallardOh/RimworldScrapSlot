using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    public sealed class UndoBatch<TItem>
    {
        public int BatchId { get; set; }
        public int CreatedTick { get; set; }
        /// <summary>
        /// Tick when this batch expires. int.MaxValue means "keep until next spin" (no timer expiry).
        /// </summary>
        public int ExpiresAtTick { get; set; }
        public float SpinChargeDelta { get; set; }
        public TagDelta TagDelta { get; set; } = new TagDelta();
        public List<TItem> QuarantinedItems { get; set; } = new List<TItem>();
    }

    public sealed class UndoRestoreResult<TItem>
    {
        public bool BatchFullyRestored { get; set; }
        public int RestoredCount { get; set; }
        public int FailedCount { get; set; }
        public float ChargeToRevert { get; set; }
        public TagDelta TagDeltaToRevert { get; set; } = new TagDelta();
        public UndoBatch<TItem> CompletedBatch { get; set; }
    }

    /// <summary>
    /// Layer 3 Safety: Single-owner temporary quarantine buffer for the last 1-2 absorption batches.
    /// Items live strictly inside this buffer (never both on-map and in-buffer) until either:
    ///   (a) Restored via UndoLatest (ownership moves back to map ONLY when placement succeeds), OR
    ///   (b) Finalized via expiration, batch overflow, or FlushAllForSpin (explicitly destroyed once).
    /// This single-owner lifecycle guarantees zero duplication and zero evaporation across Scribe save/load.
    /// </summary>
    public sealed class UndoBufferManager<TItem>
    {
        public const int TicksPerSecond = 60;

        private readonly List<UndoBatch<TItem>> _batches = new List<UndoBatch<TItem>>();
        private int _nextBatchId = 1;

        public IReadOnlyList<UndoBatch<TItem>> Batches => _batches;
        public int BatchCount => _batches.Count;

        public int TotalQuarantinedItemCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < _batches.Count; i++)
                    total += _batches[i].QuarantinedItems.Count;
                return total;
            }
        }

        public bool HasPendingUndo => _batches.Count > 0;

        public int NextBatchId
        {
            get => _nextBatchId;
            set => _nextBatchId = Math.Max(1, value);
        }

        public UndoBatch<TItem> EnqueueBatch(
            List<TItem> items,
            float spinChargeDelta,
            TagDelta tagDelta,
            int currentTick,
            int timeoutSeconds,
            int maxBatches,
            Action<TItem> onFinalizeDestroy)
        {
            if (items == null || items.Count == 0)
                return null;

            int clampedMax = Math.Clamp(maxBatches, 1, 2);
            int expiresAtTick = timeoutSeconds <= 0
                ? int.MaxValue
                : currentTick + Math.Clamp(timeoutSeconds, 5, 120) * TicksPerSecond;

            // Evict oldest batch(es) if at capacity, finalizing their items exactly once.
            while (_batches.Count >= clampedMax)
            {
                FinalizeBatch(_batches[0], onFinalizeDestroy);
                _batches.RemoveAt(0);
            }

            var batch = new UndoBatch<TItem>
            {
                BatchId = _nextBatchId++,
                CreatedTick = currentTick,
                ExpiresAtTick = expiresAtTick,
                SpinChargeDelta = spinChargeDelta,
                TagDelta = tagDelta ?? new TagDelta(),
                QuarantinedItems = new List<TItem>(items)
            };

            _batches.Add(batch);
            return batch;
        }

        public int TickExpire(int currentTick, Action<TItem> onFinalizeDestroy)
        {
            int finalizedBatches = 0;
            for (int i = _batches.Count - 1; i >= 0; i--)
            {
                if (_batches[i].ExpiresAtTick != int.MaxValue && currentTick >= _batches[i].ExpiresAtTick)
                {
                    FinalizeBatch(_batches[i], onFinalizeDestroy);
                    _batches.RemoveAt(i);
                    finalizedBatches++;
                }
            }

            return finalizedBatches;
        }

        public int FlushAllForSpin(Action<TItem> onFinalizeDestroy)
        {
            int count = _batches.Count;
            for (int i = 0; i < _batches.Count; i++)
            {
                FinalizeBatch(_batches[i], onFinalizeDestroy);
            }
            _batches.Clear();
            return count;
        }

        /// <summary>
        /// Safely attempts to restore the latest batch. If any item fails placement,
        /// failed items remain in the batch and the batch/remaining charge are preserved for retry.
        /// </summary>
        public UndoRestoreResult<TItem> TryUndoLatest(Func<TItem, bool> tryRestoreToWorld)
        {
            var result = new UndoRestoreResult<TItem>();
            if (_batches.Count == 0 || tryRestoreToWorld == null)
                return result;

            int lastIndex = _batches.Count - 1;
            var batch = _batches[lastIndex];
            int originalCount = batch.QuarantinedItems.Count;
            if (originalCount == 0)
            {
                _batches.RemoveAt(lastIndex);
                result.BatchFullyRestored = true;
                result.CompletedBatch = batch;
                return result;
            }

            var remaining = new List<TItem>();
            int restoredCount = 0;

            for (int i = 0; i < batch.QuarantinedItems.Count; i++)
            {
                var item = batch.QuarantinedItems[i];
                if (tryRestoreToWorld(item))
                {
                    restoredCount++;
                }
                else
                {
                    remaining.Add(item);
                }
            }

            result.RestoredCount = restoredCount;
            result.FailedCount = remaining.Count;

            if (remaining.Count == 0)
            {
                _batches.RemoveAt(lastIndex);
                result.BatchFullyRestored = true;
                result.CompletedBatch = batch;
                result.ChargeToRevert = batch.SpinChargeDelta;
                result.TagDeltaToRevert = batch.TagDelta;
            }
            else if (restoredCount == 0)
            {
                // Complete failure: keep batch and charge completely intact for retry
                result.BatchFullyRestored = false;
                result.ChargeToRevert = 0f;
                result.TagDeltaToRevert = new TagDelta();
            }
            else
            {
                // Partial restore: keep unplaced items in batch and pro-rate reverted charge/tags
                float restoredRatio = (float)restoredCount / originalCount;
                float remainRatio = 1f - restoredRatio;

                result.BatchFullyRestored = false;
                result.ChargeToRevert = batch.SpinChargeDelta * restoredRatio;
                result.TagDeltaToRevert = new TagDelta
                {
                    WeaponValue = batch.TagDelta.WeaponValue * restoredRatio,
                    ApparelValue = batch.TagDelta.ApparelValue * restoredRatio,
                    MechTechValue = batch.TagDelta.MechTechValue * restoredRatio,
                    OtherValue = batch.TagDelta.OtherValue * restoredRatio
                };

                batch.QuarantinedItems = remaining;
                batch.SpinChargeDelta *= remainRatio;
                batch.TagDelta.WeaponValue *= remainRatio;
                batch.TagDelta.ApparelValue *= remainRatio;
                batch.TagDelta.MechTechValue *= remainRatio;
                batch.TagDelta.OtherValue *= remainRatio;
            }

            return result;
        }

        /// <summary>
        /// Convenience wrapper assuming every restore succeeds.
        /// </summary>
        public UndoBatch<TItem> UndoLatest(Action<TItem> onRestoreToWorld)
        {
            var res = TryUndoLatest(item =>
            {
                onRestoreToWorld?.Invoke(item);
                return true;
            });
            return res.CompletedBatch;
        }

        /// <summary>
        /// Returns remaining seconds for the latest batch, or -1 if configured to keep until next spin.
        /// </summary>
        public int GetRemainingSecondsForLatest(int currentTick)
        {
            if (_batches.Count == 0)
                return 0;

            int expires = _batches[_batches.Count - 1].ExpiresAtTick;
            if (expires == int.MaxValue)
                return -1;

            int ticksLeft = Math.Max(0, expires - currentTick);
            return (int)Math.Ceiling(ticksLeft / (double)TicksPerSecond);
        }

        /// <summary>
        /// Replaces internal batch list during Scribe LoadData.
        /// </summary>
        public void RestoreFromScribe(List<UndoBatch<TItem>> loadedBatches, int nextBatchId)
        {
            _batches.Clear();
            if (loadedBatches != null)
            {
                for (int i = 0; i < loadedBatches.Count; i++)
                {
                    if (loadedBatches[i] != null && loadedBatches[i].QuarantinedItems != null)
                        _batches.Add(loadedBatches[i]);
                }
            }
            _nextBatchId = Math.Max(1, nextBatchId);
        }

        private static void FinalizeBatch(UndoBatch<TItem> batch, Action<TItem> onFinalizeDestroy)
        {
            if (batch?.QuarantinedItems == null)
                return;

            for (int i = 0; i < batch.QuarantinedItems.Count; i++)
            {
                onFinalizeDestroy?.Invoke(batch.QuarantinedItems[i]);
            }
            batch.QuarantinedItems.Clear();
        }
    }
}
