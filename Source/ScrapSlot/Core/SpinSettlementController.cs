using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    /// <summary>
    /// Guarantees that every resolved SpinOutcome is settled (spawned/dropped) exactly once,
    /// even if the slot UI is closed mid-animation (ESC / Close / PostClose) or during a 10x queue.
    /// </summary>
    public sealed class SpinSettlementController
    {
        private readonly Queue<SpinOutcome> _pendingQueue = new Queue<SpinOutcome>();
        private readonly HashSet<SpinOutcome> _settled = new HashSet<SpinOutcome>();
        private SpinOutcome _active;

        public bool HasActive => _active != null;
        public SpinOutcome ActiveOutcome => _active;
        public int PendingCount => _pendingQueue.Count;

        public void EnqueueForPresentation(SpinOutcome outcome, Action<SpinOutcome> settleImmediatelyIfDesired = null)
        {
            if (outcome == null) return;
            if (settleImmediatelyIfDesired != null)
            {
                SettleOnce(outcome, settleImmediatelyIfDesired);
            }
            _pendingQueue.Enqueue(outcome);
        }

        public SpinOutcome DequeueNextForAnimation()
        {
            if (_pendingQueue.Count == 0)
            {
                _active = null;
                return null;
            }

            _active = _pendingQueue.Dequeue();
            return _active;
        }

        public void CompleteActive(Action<SpinOutcome> settleAction)
        {
            if (_active == null) return;
            SettleOnce(_active, settleAction);
            _active = null;
        }

        /// <summary>
        /// Called on Window.Close() / PostClose() / ESC to ensure zero unsettled outcomes are ever lost.
        /// </summary>
        public int FlushAllUnsettled(Action<SpinOutcome> settleAction)
        {
            int settledNow = 0;

            if (_active != null)
            {
                if (SettleOnce(_active, settleAction))
                    settledNow++;
                _active = null;
            }

            while (_pendingQueue.Count > 0)
            {
                var next = _pendingQueue.Dequeue();
                if (SettleOnce(next, settleAction))
                    settledNow++;
            }

            return settledNow;
        }

        public bool IsSettled(SpinOutcome outcome) => outcome != null && _settled.Contains(outcome);

        private bool SettleOnce(SpinOutcome outcome, Action<SpinOutcome> settleAction)
        {
            if (outcome == null || !_settled.Add(outcome))
                return false;

            settleAction?.Invoke(outcome);
            return true;
        }
    }
}
