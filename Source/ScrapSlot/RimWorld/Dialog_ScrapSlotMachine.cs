using System;
using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// 3x1 single horizontal reel UI supporting 1x spin, 10x fast-skip (pausing only on TacticalRare / PrismJackpot),
    /// sequential left->center->right stops (0.25-0.40s), and Near-Miss ease-out deceleration + border glow + rising pitch.
    /// Rewards are settled deterministically via SpinSettlementController on spin commit AND flushed on PostClose()
    /// so closing the window mid-animation or pressing ESC can never evaporate rewards.
    /// </summary>
    public sealed class Dialog_ScrapSlotMachine : Window
    {
        private readonly Building_ScrapSlot _machine;
        private readonly System.Random _rng = new System.Random();
        private readonly SpinSettlementController _settlement = new SpinSettlementController();
        private readonly Dictionary<SpinOutcome, Thing> _spawnedByOutcome = new Dictionary<SpinOutcome, Thing>();

        private SpinOutcome _activeOutcome;
        private bool _isAnimating;
        private float _animElapsed;
        private int _stoppedReels;
        private float _nextTickSoundAt;
        private float _reel0StopAt = 0.30f;
        private float _reel1StopAt = 0.65f;
        private float _reel2StopAt = 1.00f;

        private readonly ReelSymbolKind[] _displayedSymbols =
        {
            ReelSymbolKind.Scrap,
            ReelSymbolKind.Scrap,
            ReelSymbolKind.Scrap
        };

        private string _statusLine = string.Empty;
        private string _batchSummaryLine = string.Empty;

        private Texture2D _iconScrap;
        private Texture2D _iconPrism;

        public override Vector2 InitialSize => new Vector2(600f, 410f);

        public Dialog_ScrapSlotMachine(Building_ScrapSlot machine)
        {
            _machine = machine;
            doCloseX = true;
            forcePause = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;

            _iconScrap = ContentFinder<Texture2D>.Get("UI/ScrapSlot/Icon_Scrap", false) ?? BaseContent.BadTex;
            _iconPrism = ContentFinder<Texture2D>.Get("UI/ScrapSlot/Icon_Prism", false) ?? BaseContent.BadTex;
        }

        public override void PostClose()
        {
            base.PostClose();
            // Belt-and-suspenders: guarantee any unsettled active or queued outcomes are settled on ESC / Close
            _settlement.FlushAllUnsettled(SettleOutcomeReward);
            _isAnimating = false;
            _activeOutcome = null;
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();

            if (!_isAnimating)
            {
                if (_settlement.PendingCount > 0)
                {
                    var next = _settlement.DequeueNextForAnimation();
                    if (next != null)
                        StartAnimation(next);
                }
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _animElapsed += dt;

            bool nearMissPhase = _stoppedReels == 2 && _activeOutcome.TriggersNearMissTension;

            // Tick sound cadence (pitch rises during Near-Miss ease-out deceleration)
            if (_animElapsed >= _nextTickSoundAt && _stoppedReels < 3)
            {
                if (nearMissPhase)
                {
                    float progress = Mathf.Clamp01((_animElapsed - _reel1StopAt) / Mathf.Max(0.05f, _reel2StopAt - _reel1StopAt));
                    float easeOutInterval = Mathf.Lerp(0.055f, 0.22f, progress * progress);
                    float pitch = Mathf.Lerp(1.05f, 1.55f, progress);
                    ScrapSlotVfx.PlayTick(pitch);
                    _nextTickSoundAt = _animElapsed + easeOutInterval;
                }
                else
                {
                    ScrapSlotVfx.PlayTick(1.0f);
                    _nextTickSoundAt = _animElapsed + 0.06f;
                }

                // Cycle spinning reels visually
                for (int r = _stoppedReels; r < 3; r++)
                {
                    _displayedSymbols[r] = (ReelSymbolKind)((int)(_displayedSymbols[r] + 1) % 6);
                }
            }

            // Sequential Left -> Center -> Right stop
            if (_stoppedReels == 0 && _animElapsed >= _reel0StopAt)
            {
                _displayedSymbols[0] = _activeOutcome.Reels[0];
                _stoppedReels = 1;
                ScrapSlotVfx.PlayStop(0.95f);
            }
            if (_stoppedReels == 1 && _animElapsed >= _reel1StopAt)
            {
                _displayedSymbols[1] = _activeOutcome.Reels[1];
                _stoppedReels = 2;
                ScrapSlotVfx.PlayStop(_activeOutcome.TriggersNearMissTension ? 1.15f : 1.0f);
            }
            if (_stoppedReels == 2 && _animElapsed >= _reel2StopAt)
            {
                _displayedSymbols[2] = _activeOutcome.Reels[2];
                _stoppedReels = 3;
                _isAnimating = false;
                var finished = _activeOutcome;
                _settlement.CompleteActive(SettleOutcomeReward);
                PresentOutcomeFeedback(finished);
            }
        }

        private void StartAnimation(SpinOutcome outcome)
        {
            _activeOutcome = outcome;
            _isAnimating = true;
            _animElapsed = 0f;
            _stoppedReels = 0;
            _nextTickSoundAt = 0.05f;
            _reel0StopAt = 0.30f;
            _reel1StopAt = 0.65f;
            // Extend 3rd reel with ease-out deceleration when Near-Miss / Rare / Prism tension triggers
            _reel2StopAt = outcome.TriggersNearMissTension ? 1.55f : 0.98f;
            _statusLine = string.Empty;
        }

        /// <summary>
        /// Spawns the resolved reward safely with map-fallback and refund protection if no map exists.
        /// Invoked at most once per SpinOutcome via SpinSettlementController.
        /// </summary>
        private void SettleOutcomeReward(SpinOutcome outcome)
        {
            if (outcome == null || outcome.RewardDef == null)
                return;

            Map targetMap = (_machine != null && !_machine.Destroyed && _machine.Map != null)
                ? _machine.Map
                : (Find.CurrentMap ?? Find.AnyPlayerHomeMap);

            if (targetMap == null)
            {
                Log.Error($"[ScrapSlot] Cannot spawn reward '{outcome.RewardDef.DefName}' because machine map and fallback maps are null. Refunding 1 spin.");
                if (_machine != null)
                    _machine.Tracker.SpinCharge += 1f;
                Messages.Message("ScrapSlot_Spin_MapMissingRefund".Translate(), MessageTypeDefOf.RejectInput, false);
                return;
            }

            IntVec3 dropCell;
            if (_machine != null && !_machine.Destroyed && _machine.Map == targetMap)
            {
                dropCell = _machine.InteractionCell.IsValid && _machine.InteractionCell.InBounds(targetMap)
                    ? _machine.InteractionCell
                    : _machine.Position;
            }
            else
            {
                dropCell = targetMap.Center;
                Log.Warning($"[ScrapSlot] Machine was destroyed or despawned before reward '{outcome.RewardDef.DefName}' settled; dropping at fallback map center {dropCell}.");
            }

            Thing spawned = RimWorldDefPoolBuilder.SpawnOutcomeReward(outcome, targetMap, dropCell);
            if (spawned != null)
            {
                _spawnedByOutcome[outcome] = spawned;
            }
            else
            {
                Log.Warning($"[ScrapSlot] Failed to place reward '{outcome.RewardDef.DefName}' on map; refunding 1 spin.");
                if (_machine != null)
                    _machine.Tracker.SpinCharge += 1f;
                Messages.Message("ScrapSlot_Spin_MapMissingRefund".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        }

        private void PresentOutcomeFeedback(SpinOutcome outcome)
        {
            if (outcome == null)
                return;

            _spawnedByOutcome.TryGetValue(outcome, out Thing spawned);
            ScrapSlotVfx.TriggerWorldFeedback(_machine, outcome, spawned);

            string tierText = outcome.Tier switch
            {
                SlotRewardTier.Miss => "ScrapSlot_UI_Tier_Miss".Translate().ToString(),
                SlotRewardTier.PracticalSupply => "ScrapSlot_UI_Tier_Supply".Translate().ToString(),
                SlotRewardTier.TacticalRare => "ScrapSlot_UI_Tier_Rare".Translate().ToString(),
                SlotRewardTier.PrismJackpot => "ScrapSlot_UI_Tier_Prism".Translate().ToString(),
                _ => string.Empty
            };

            string itemText = spawned != null ? $" -> {spawned.LabelCap}" : (outcome.Tier == SlotRewardTier.Miss ? $" (+{outcome.PityDelta * 100f:F1}% pity)" : string.Empty);
            _statusLine = $"{tierText}{itemText}";
        }

        public override void DoWindowContents(Rect inRect)
        {
            var tracker = _machine.Tracker;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 32f), "ScrapSlot_UI_Title".Translate());
            Text.Font = GameFont.Small;

            float y = inRect.y + 38f;

            // Gauges (Spin Charge + Pity)
            Rect chargeBar = new Rect(inRect.x, y, inRect.width * 0.48f, 24f);
            Widgets.FillableBar(chargeBar, Mathf.Clamp01(tracker.SpinCharge - Mathf.Floor(tracker.SpinCharge) + (tracker.AvailableSpins > 0 ? 1f : 0f)));
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(chargeBar, "ScrapSlot_Inspect_Charge".Translate((tracker.SpinCharge * 100f).ToString("F0") + "%", tracker.AvailableSpins));

            Rect pityBar = new Rect(inRect.x + inRect.width * 0.52f, y, inRect.width * 0.48f, 24f);
            Widgets.FillableBar(pityBar, Mathf.Clamp01(tracker.PityGauge));
            Widgets.Label(pityBar, "ScrapSlot_Inspect_Pity".Translate((tracker.PityGauge * 100f).ToString("F1") + "%"));
            Text.Anchor = TextAnchor.UpperLeft;

            y += 34f;

            // 3x1 Single Horizontal Reel Frame
            Rect reelFrame = new Rect(inRect.x, y, inRect.width, 150f);
            Widgets.DrawBoxSolid(reelFrame, new Color(0.10f, 0.11f, 0.14f, 0.95f));

            bool nearMissGlow = _isAnimating && _stoppedReels == 2 && _activeOutcome != null && _activeOutcome.TriggersNearMissTension;
            if (nearMissGlow)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 18f);
                Color glowColor = _displayedSymbols[0] == ReelSymbolKind.Prism
                    ? Color.Lerp(Color.yellow, Color.magenta, pulse)
                    : Color.Lerp(Color.cyan, Color.yellow, pulse);
                GUI.color = glowColor;
                Widgets.DrawBox(reelFrame, 3);
                GUI.color = Color.white;
            }
            else
            {
                Widgets.DrawBox(reelFrame, 1);
            }

            float cellW = (reelFrame.width - 48f) / 3f;
            for (int r = 0; r < 3; r++)
            {
                Rect cellRect = new Rect(reelFrame.x + 12f + r * (cellW + 12f), reelFrame.y + 14f, cellW, reelFrame.height - 28f);
                DrawReelCell(cellRect, _displayedSymbols[r], r == 2 && nearMissGlow);
            }

            y += 160f;

            // Status / Near-Miss / Batch Summary
            if (nearMissGlow)
            {
                GUI.color = Color.yellow;
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), "ScrapSlot_UI_NearMiss".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
            }
            else if (!string.IsNullOrEmpty(_statusLine))
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), _statusLine);
                Text.Anchor = TextAnchor.UpperLeft;
            }

            y += 26f;
            if (!string.IsNullOrEmpty(_batchSummaryLine))
            {
                GUI.color = new Color(0.8f, 0.9f, 1f);
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), _batchSummaryLine);
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
            }

            // Tag ratios info
            y += 26f;
            var (w, a, m, o) = tracker.GetTagRatios();
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = Color.gray;
            Widgets.Label(
                new Rect(inRect.x, y, inRect.width, 22f),
                "ScrapSlot_Inspect_TagBias".Translate(
                    Mathf.RoundToInt(w * 100f),
                    Mathf.RoundToInt(a * 100f),
                    Mathf.RoundToInt(m * 100f),
                    Mathf.RoundToInt(o * 100f)));
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;

            // Spin buttons (1x and 10x Fast-Skip)
            float btnY = inRect.yMax - 42f;
            float btnW = (inRect.width - 24f) / 3f;

            bool canSpin = !_isAnimating && _settlement.PendingCount == 0 && tracker.AvailableSpins >= 1 && _machine.IsPowered;

            if (Widgets.ButtonText(new Rect(inRect.x, btnY, btnW, 36f), "ScrapSlot_UI_Spin1".Translate(), active: canSpin))
            {
                ExecuteSingleSpin();
            }

            if (Widgets.ButtonText(new Rect(inRect.x + btnW + 12f, btnY, btnW, 36f), "ScrapSlot_UI_Spin10".Translate(), active: canSpin))
            {
                ExecuteBatchFastSkip();
            }

            if (Widgets.ButtonText(new Rect(inRect.x + (btnW + 12f) * 2f, btnY, btnW, 36f), "ScrapSlot_UI_Close".Translate()))
            {
                Close();
            }
        }

        private void DrawReelCell(Rect rect, ReelSymbolKind symbol, bool highlight)
        {
            Widgets.DrawBoxSolid(rect, highlight ? new Color(0.24f, 0.20f, 0.10f, 0.95f) : new Color(0.16f, 0.17f, 0.21f, 0.95f));
            Widgets.DrawBox(rect, highlight ? 2 : 1);

            Texture2D icon = ResolveSymbolIcon(symbol);
            Rect iconRect = new Rect(rect.center.x - 32f, rect.y + 12f, 64f, 64f);
            if (icon != null)
            {
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
            }

            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(rect.x + 4f, rect.yMax - 28f, rect.width - 8f, 24f), symbol.ToString());
            Text.Anchor = TextAnchor.UpperLeft;
        }

        private Texture2D ResolveSymbolIcon(ReelSymbolKind symbol)
        {
            if (symbol == ReelSymbolKind.Scrap) return _iconScrap;
            if (symbol == ReelSymbolKind.Prism) return _iconPrism;

            if (!_isAnimating && _activeOutcome?.RewardDef != null)
            {
                var def = RimWorldDefPoolBuilder.ResolveThingDef(_activeOutcome.RewardDef.DefName);
                if (def?.uiIcon != null)
                    return def.uiIcon;
            }

            return symbol switch
            {
                ReelSymbolKind.Supply => RimWorldDefPoolBuilder.ResolveThingDef("ComponentIndustrial")?.uiIcon ?? _iconScrap,
                ReelSymbolKind.RareWeapon => RimWorldDefPoolBuilder.ResolveThingDef("Gun_AssaultRifle")?.uiIcon ?? _iconPrism,
                ReelSymbolKind.RareApparel => RimWorldDefPoolBuilder.ResolveThingDef("Apparel_FlakVest")?.uiIcon ?? _iconPrism,
                ReelSymbolKind.RareTech => RimWorldDefPoolBuilder.ResolveThingDef("BionicArm")?.uiIcon ?? _iconPrism,
                _ => _iconScrap
            };
        }

        private void ExecuteSingleSpin()
        {
            _machine.FinalizePendingUndoBeforeSpin();
            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var pool = RimWorldDefPoolBuilder.GetOrBuildPool();
            var outcome = SlotSpinEngine.ResolveSingleSpin(_machine.Tracker, pool, config, _rng);
            if (outcome != null)
            {
                _batchSummaryLine = string.Empty;
                // Settle reward immediately at spin-commit time; animation only delays visual reveal.
                _settlement.EnqueueForPresentation(outcome, SettleOutcomeReward);
                var next = _settlement.DequeueNextForAnimation();
                if (next != null)
                    StartAnimation(next);
            }
        }

        private void ExecuteBatchFastSkip()
        {
            _machine.FinalizePendingUndoBeforeSpin();
            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var pool = RimWorldDefPoolBuilder.GetOrBuildPool();
            var batch = SlotSpinEngine.ResolveBatchSpins(10, _machine.Tracker, pool, config, _rng);

            if (batch.SpinsExecuted == 0)
                return;

            // Settle ALL outcomes immediately at commit time (zero evaporation if window closes mid-queue)
            for (int i = 0; i < batch.AllOutcomes.Count; i++)
            {
                var o = batch.AllOutcomes[i];
                if (o.Tier == SlotRewardTier.PracticalSupply)
                {
                    SettleOutcomeReward(o);
                }
            }

            _batchSummaryLine = $"x{batch.SpinsExecuted} Fast-Skip: Miss {batch.MissCount} | Supply {batch.SupplyCount} | Rare {batch.RareCount} | Prism {batch.PrismCount}";

            if (batch.HighlightOutcomes.Count > 0)
            {
                for (int i = 0; i < batch.HighlightOutcomes.Count; i++)
                {
                    _settlement.EnqueueForPresentation(batch.HighlightOutcomes[i], SettleOutcomeReward);
                }

                var next = _settlement.DequeueNextForAnimation();
                if (next != null)
                    StartAnimation(next);
            }
            else
            {
                ScrapSlotVfx.PlayStop(1.0f);
                _statusLine = _batchSummaryLine;
            }
        }
    }
}
