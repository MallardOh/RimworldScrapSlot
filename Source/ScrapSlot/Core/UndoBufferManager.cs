using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    public sealed class UndoBatch<TItem>
    {
        public int BatchId { get; set; }
        public int CreatedTick { get; set; }
        public int ExpiresAtTick { get; set; }
        public float SpinChargeDelta { get; set; }
        public TagDelta TagDelta { get; set; } = new TagDelta();
        public List<TItem> QuarantinedItems { get; set; } = new List<TItem>();
    }

    /// <summary>
    /// Layer 3 Safety: Single-owner temporary quarantine buffer for the last 1-2 absorption batches.
    /// Items live strictly inside this buffer (never both on-map and in-buffer) until either:
    ///   (a) Restored via UndoLatest (ownership moves back to map), OR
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
            int clampedTimeout = Math.Clamp(timeoutSeconds, 5, 10);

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
                ExpiresAtTick = currentTick + clampedTimeout * TicksPerSecond,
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
                if (currentTick >= _batches[i].ExpiresAtTick)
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

        public UndoBatch<TItem> UndoLatest(Action<TItem> onRestoreToWorld)
        {
            if (_batches.Count == 0)
                return null;

            int lastIndex = _batches.Count - 1;
            var batch = _batches[lastIndex];
            _batches.RemoveAt(lastIndex);

            for (int i = 0; i < batch.QuarantinedItems.Count; i++)
            {
                onRestoreToWorld?.Invoke(batch.QuarantinedItems[i]);
            }

            return batch;
        }

        public int GetRemainingSecondsForLatest(int currentTick)
        {
            if (_batches.Count == 0)
                return 0;

            int ticksLeft = Math.Max(0, _batches[_batches.Count - 1].ExpiresAtTick - currentTick);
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
