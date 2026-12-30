using System;
using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// 3x1 single horizontal reel UI with automatic left->center->right stop,
    /// spoiler-free pity gauge snapshot + smooth reveal on reel 3 stop,
    /// 1x/3x/5x bet lever (with 100% pity over-spend guard), 100% pity golden/rainbow highlight,
    /// Prism Jackpot 2-3 item bundle celebration, and persistent mini-stats line.
    /// Rewards are settled deterministically via SpinSettlementController at spin-commit time AND flushed
    /// on PostClose() so closing the window mid-animation or pressing ESC can never evaporate rewards.
    /// </summary>
    public sealed class Dialog_ScrapSlotMachine : Window
    {
        private struct SparkParticle
        {
            public Vector2 Pos;
            public Vector2 Vel;
            public float Age;
            public float Lifetime;
            public float Size;
            public Color Color;
        }

        private const int SparkCount = 28;
        private const float PityAnimDuration = 0.55f;

        private readonly Building_ScrapSlot _machine;
        private readonly System.Random _rng = new System.Random();
        private readonly SpinSettlementController _settlement = new SpinSettlementController();
        private readonly Dictionary<SpinOutcome, List<Thing>> _spawnedByOutcome = new Dictionary<SpinOutcome, List<Thing>>();
        private readonly SparkParticle[] _sparks = new SparkParticle[SparkCount];

        private SpinOutcome _activeOutcome;
        private SpinOutcome _lastFinishedOutcome;
        private bool _isAnimating;
        private float _animElapsed;
        private int _stoppedReels;
        private float _nextTickSoundAt;
        private float _reel0StopAt = 0.32f;
        private float _reel1StopAt = 0.68f;
        private float _reel2StopAt = 1.05f;

        // Bet multiplier lever (1x / 3x / 5x)
        private int _selectedBetMultiplier = 1;

        // Spoiler-free visual snapshots (actual Tracker values update immediately at spin commit)
        private float _displayedPity;
        private float _pityAnimStart;
        private float _pityAnimTarget;
        private float _pityAnimElapsed;
        private bool _isPityAnimating;
        private float _pityPopupTimer;
        private string _pityPopupText = string.Empty;

        private int _displayedTotalSpins;
        private int _displayedTotalJackpots;
        private string _displayedLastJackpotLabel = string.Empty;

        private float _jackpotCelebrationTimer;
        private float _jackpotCelebrationElapsed;
        private string _jackpotBannerText = string.Empty;

        private readonly ReelSymbolKind[] _displayedSymbols =
        {
            ReelSymbolKind.Scrap,
            ReelSymbolKind.Scrap,
            ReelSymbolKind.Scrap
        };

        private string _statusLine = string.Empty;

        private readonly Texture2D _iconScrap;
        private readonly Texture2D _iconPrism;

        public override Vector2 InitialSize => new Vector2(620f, 495f);

        public Dialog_ScrapSlotMachine(Building_ScrapSlot machine)
        {
            _machine = machine;
            doCloseX = true;
            forcePause = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;

            _iconScrap = ContentFinder<Texture2D>.Get("UI/ScrapSlot/Icon_Scrap", false) ?? BaseContent.BadTex;
            _iconPrism = ContentFinder<Texture2D>.Get("UI/ScrapSlot/Icon_Prism", false) ?? BaseContent.BadTex;

            SyncVisualSnapshotsFromTracker();
        }

        private void SyncVisualSnapshotsFromTracker()
        {
            if (_machine?.Tracker == null)
                return;

            _displayedPity = _machine.Tracker.PityGauge;
            _displayedTotalSpins = _machine.Tracker.TotalSpinsExecuted;
            _displayedTotalJackpots = _machine.Tracker.TotalJackpotsWon;
            _displayedLastJackpotLabel = _machine.Tracker.LastJackpotItemLabel ?? string.Empty;
        }

        public override void PostClose()
        {
            base.PostClose();
            _settlement.FlushAllUnsettled(SettleOutcomeReward);
            _isAnimating = false;
            _activeOutcome = null;
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();

            float dt = Time.unscaledDeltaTime;

            // Smooth pity gauge animation after reel 3 stops
            if (_isPityAnimating)
            {
                _pityAnimElapsed += dt;
                float t = Mathf.Clamp01(_pityAnimElapsed / PityAnimDuration);
                float eased = 1f - (1f - t) * (1f - t); // ease-out quad
                _displayedPity = Mathf.Lerp(_pityAnimStart, _pityAnimTarget, eased);
                if (t >= 1f)
                {
                    _displayedPity = _pityAnimTarget;
                    _isPityAnimating = false;
                }
            }
            else if (!_isAnimating && _machine?.Tracker != null)
            {
                _displayedPity = _machine.Tracker.PityGauge;
            }

            if (_pityPopupTimer > 0f)
            {
                _pityPopupTimer = Mathf.Max(0f, _pityPopupTimer - dt);
            }

            // Update jackpot celebration timer and sparkle particles
            if (_jackpotCelebrationTimer > 0f)
            {
                _jackpotCelebrationTimer = Mathf.Max(0f, _jackpotCelebrationTimer - dt);
                _jackpotCelebrationElapsed += dt;
                for (int i = 0; i < SparkCount; i++)
                {
                    if (_sparks[i].Age < _sparks[i].Lifetime)
                    {
                        _sparks[i].Age += dt;
                        _sparks[i].Pos += _sparks[i].Vel * dt;
                        _sparks[i].Vel.y += 140f * dt;
                    }
                }
            }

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

            _animElapsed += dt;

            bool nearMissPhase = _stoppedReels == 2 && _activeOutcome.TriggersNearMissTension;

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

                for (int r = _stoppedReels; r < 3; r++)
                {
                    _displayedSymbols[r] = (ReelSymbolKind)((int)(_displayedSymbols[r] + 1) % 6);
                }
            }

            // Automatic sequential Left -> Center -> Right stop
            if (_stoppedReels == 0 && _animElapsed >= _reel0StopAt)
            {
                StopReelAtIndex(0);
            }
            if (_stoppedReels == 1 && _animElapsed >= _reel1StopAt)
            {
                StopReelAtIndex(1);
            }
            if (_stoppedReels == 2 && _animElapsed >= _reel2StopAt)
            {
                StopReelAtIndex(2);
            }
        }

        private void StartAnimation(SpinOutcome outcome)
        {
            _activeOutcome = outcome;
            _lastFinishedOutcome = null;
            _isAnimating = true;
            _animElapsed = 0f;
            _stoppedReels = 0;
            _nextTickSoundAt = 0.05f;
            _reel0StopAt = 0.32f;
            _reel1StopAt = 0.68f;
            _reel2StopAt = outcome.TriggersNearMissTension ? 1.78f : 1.05f;
            _statusLine = string.Empty;
            _jackpotCelebrationTimer = 0f;
            _jackpotBannerText = string.Empty;
            _isPityAnimating = false;
            _pityPopupTimer = 0f;
        }

        private void StopReelAtIndex(int reelIndex)
        {
            if (_activeOutcome == null || reelIndex != _stoppedReels)
                return;

            _displayedSymbols[reelIndex] = _activeOutcome.Reels[reelIndex];
            _stoppedReels = reelIndex + 1;

            if (reelIndex == 0)
            {
                ScrapSlotVfx.PlayStop(0.95f);
            }
            else if (reelIndex == 1)
            {
                ScrapSlotVfx.PlayStop(_activeOutcome.TriggersNearMissTension ? 1.15f : 1.0f);
                if (_activeOutcome.TriggersNearMissTension)
                {
                    ScrapSlotVfx.PlayTension();
                }
            }
            else if (reelIndex == 2)
            {
                _isAnimating = false;
                var finished = _activeOutcome;
                _lastFinishedOutcome = finished;
                _settlement.CompleteActive(SettleOutcomeReward);

                // Trigger smooth pity reveal ONLY after reel 3 has stopped (zero spoiler!)
                _pityAnimStart = _displayedPity;
                _pityAnimTarget = finished.PityAfter;
                _pityAnimElapsed = 0f;
                _isPityAnimating = true;

                if (finished.Tier == SlotRewardTier.Miss && finished.PityDelta > 0f)
                {
                    _pityPopupText = $"+{Mathf.RoundToInt(finished.PityDelta * 100f)}%";
                    _pityPopupTimer = 1.9f;
                }
                else if (finished.Tier == SlotRewardTier.PrismJackpot)
                {
                    _pityPopupText = "ScrapSlot_UI_PityReset".Translate().ToString();
                    _pityPopupTimer = 1.9f;
                }

                // Reveal updated mini-stats now that reel 3 has stopped
                if (_machine?.Tracker != null)
                {
                    _displayedTotalSpins = _machine.Tracker.TotalSpinsExecuted;
                    _displayedTotalJackpots = _machine.Tracker.TotalJackpotsWon;
                    _displayedLastJackpotLabel = _machine.Tracker.LastJackpotItemLabel ?? string.Empty;
                }

                PresentOutcomeFeedback(finished);
            }
        }

        /// <summary>
        /// Spawns the resolved reward bundle safely with map-fallback and bet-aware refund protection.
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
                Log.Error($"[ScrapSlot] Cannot spawn reward '{outcome.RewardDef.DefName}' because machine map and fallback maps are null. Refunding {outcome.BetMultiplier} spin(s).");
                if (_machine != null)
                    _machine.Tracker.SpinCharge += outcome.BetMultiplier;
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

            List<Thing> spawnedList = RimWorldDefPoolBuilder.SpawnOutcomeRewards(outcome, targetMap, dropCell);
            if (spawnedList.Count > 0)
            {
                _spawnedByOutcome[outcome] = spawnedList;
                if (outcome.Tier == SlotRewardTier.PrismJackpot && _machine?.Tracker != null)
                {
                    _machine.Tracker.LastJackpotItemLabel = spawnedList[0].LabelCap;
                }
            }
            else
            {
                Log.Warning($"[ScrapSlot] Failed to place reward '{outcome.RewardDef.DefName}' on map; refunding {outcome.BetMultiplier} spin(s).");
                if (_machine != null)
                    _machine.Tracker.SpinCharge += outcome.BetMultiplier;
                Messages.Message("ScrapSlot_Spin_MapMissingRefund".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        }

        private void PresentOutcomeFeedback(SpinOutcome outcome)
        {
            if (outcome == null)
                return;

            _spawnedByOutcome.TryGetValue(outcome, out List<Thing> spawnedList);
            Thing mainSpawned = (spawnedList != null && spawnedList.Count > 0) ? spawnedList[0] : null;
            ScrapSlotVfx.TriggerWorldFeedback(_machine, outcome, mainSpawned);

            if (outcome.Tier == SlotRewardTier.Miss)
            {
                int pityPct = Mathf.RoundToInt(outcome.PityDelta * 100f);
                _statusLine = outcome.MissCategory switch
                {
                    MissPityCategory.PrismNearMiss => "ScrapSlot_UI_Miss_PrismNear".Translate(pityPct).ToString(),
                    MissPityCategory.NormalNearMiss => "ScrapSlot_UI_Miss_NormalNear".Translate(pityPct).ToString(),
                    MissPityCategory.AllDifferentWithOnePrism => "ScrapSlot_UI_Miss_OnePrism".Translate(pityPct).ToString(),
                    _ => "ScrapSlot_UI_Miss_NoPrism".Translate(pityPct).ToString()
                };
                return;
            }

            string tierText = outcome.Tier switch
            {
                SlotRewardTier.PracticalSupply => "ScrapSlot_UI_Tier_Supply".Translate().ToString(),
                SlotRewardTier.TacticalRare => "ScrapSlot_UI_Tier_Rare".Translate().ToString(),
                SlotRewardTier.PrismJackpot => "ScrapSlot_UI_Tier_Prism".Translate().ToString(),
                _ => string.Empty
            };

            string itemLabel = mainSpawned != null
                ? mainSpawned.LabelCap
                : (RimWorldDefPoolBuilder.ResolveThingDef(outcome.RewardDef?.DefName)?.LabelCap.ToString() ?? outcome.RewardDef?.Label ?? string.Empty);

            int bonusCount = outcome.BonusDrops != null ? outcome.BonusDrops.Count : 0;
            _statusLine = bonusCount > 0
                ? "ScrapSlot_UI_WinLineBundle".Translate(tierText, itemLabel, bonusCount).ToString()
                : "ScrapSlot_UI_WinLine".Translate(tierText, itemLabel).ToString();

            if (outcome.Tier == SlotRewardTier.PrismJackpot)
            {
                TriggerJackpotUiCelebration(itemLabel, bonusCount);
            }
        }

        private void TriggerJackpotUiCelebration(string itemLabel, int bonusCount)
        {
            _jackpotCelebrationTimer = 3.0f;
            _jackpotCelebrationElapsed = 0f;
            _jackpotBannerText = bonusCount > 0
                ? "ScrapSlot_UI_JackpotBigBannerBundle".Translate(itemLabel, bonusCount).ToString()
                : "ScrapSlot_UI_JackpotBigBanner".Translate(itemLabel).ToString();

            Vector2 origin = new Vector2(290f, 148f);
            for (int i = 0; i < SparkCount; i++)
            {
                float angle = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float speed = 90f + (float)_rng.NextDouble() * 210f;
                float hue = (float)(i % 6) / 6f;
                Color c = (i % 2 == 0)
                    ? Color.Lerp(Color.yellow, new Color(1f, 0.85f, 0.2f), (float)_rng.NextDouble())
                    : Color.HSVToRGB(hue, 0.85f, 1f);

                _sparks[i] = new SparkParticle
                {
                    Pos = origin + new Vector2((float)(_rng.NextDouble() - 0.5) * 180f, (float)(_rng.NextDouble() - 0.5) * 40f),
                    Vel = new Vector2(Mathf.Cos(angle) * speed, Mathf.Sin(angle) * speed - 60f),
                    Age = 0f,
                    Lifetime = 0.75f + (float)_rng.NextDouble() * 1.15f,
                    Size = 5f + (float)_rng.NextDouble() * 6f,
                    Color = c
                };
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            var tracker = _machine.Tracker;
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 32f), "ScrapSlot_UI_Title".Translate());
            Text.Font = GameFont.Small;

            float y = inRect.y + 38f;

            // Gauges (Spin Charge + Spoiler-free Pity)
            Rect chargeBar = new Rect(inRect.x, y, inRect.width * 0.48f, 24f);
            Widgets.FillableBar(chargeBar, Mathf.Clamp01(tracker.SpinCharge - Mathf.Floor(tracker.SpinCharge) + (tracker.AvailableSpins > 0 ? 1f : 0f)));
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(chargeBar, "ScrapSlot_Inspect_Charge".Translate((tracker.SpinCharge * 100f).ToString("F0") + "%", tracker.AvailableSpins));

            Rect pityBar = new Rect(inRect.x + inRect.width * 0.52f, y, inRect.width * 0.48f, 24f);
            bool pityReadyVisual = !_isAnimating && _displayedPity >= 0.9999f;
            if (pityReadyVisual)
            {
                float hue = (Time.realtimeSinceStartup * 1.2f) % 1f;
                GUI.color = Color.Lerp(new Color(1f, 0.85f, 0.2f), Color.HSVToRGB(hue, 0.8f, 1f), 0.5f);
            }
            Widgets.FillableBar(pityBar, Mathf.Clamp01(_displayedPity));
            GUI.color = Color.white;
            string pityText = "ScrapSlot_Inspect_Pity".Translate((_displayedPity * 100f).ToString("F1") + "%").ToString();
            if (_pityPopupTimer > 0f && !string.IsNullOrEmpty(_pityPopupText))
            {
                pityText = $"{pityText} ({_pityPopupText})";
            }
            Widgets.Label(pityBar, pityText);
            Text.Anchor = TextAnchor.UpperLeft;

            y += 34f;

            // 3x1 Single Horizontal Reel Frame
            Rect reelFrame = new Rect(inRect.x, y, inRect.width, 160f);
            Widgets.DrawBoxSolid(reelFrame, new Color(0.10f, 0.11f, 0.14f, 0.95f));

            bool nearMissGlow = _isAnimating && _stoppedReels == 2 && _activeOutcome != null && _activeOutcome.TriggersNearMissTension;
            bool jackpotActive = _jackpotCelebrationTimer > 0f;

            if (jackpotActive)
            {
                float hue = (Time.realtimeSinceStartup * 1.4f) % 1f;
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 16f);
                Color rainbowGold = Color.Lerp(new Color(1f, 0.85f, 0.15f), Color.HSVToRGB(hue, 0.85f, 1f), pulse);
                GUI.color = rainbowGold;
                Widgets.DrawBox(reelFrame, 4);
                GUI.color = Color.white;
            }
            else if (nearMissGlow)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 18f);
                Color glowColor = _displayedSymbols[0] == ReelSymbolKind.Prism
                    ? Color.Lerp(Color.yellow, Color.magenta, pulse)
                    : Color.Lerp(Color.cyan, Color.yellow, pulse);
                GUI.color = glowColor;
                Widgets.DrawBox(reelFrame, 3);
                GUI.color = Color.white;
            }
            else if (pityReadyVisual)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 6f);
                GUI.color = Color.Lerp(new Color(0.95f, 0.78f, 0.20f), Color.yellow, pulse);
                Widgets.DrawBox(reelFrame, 2);
                GUI.color = Color.white;
            }
            else
            {
                Widgets.DrawBox(reelFrame, 1);
            }

            float bounceScale = 1f;
            if (jackpotActive)
            {
                bounceScale = 1f + 0.16f * Mathf.Sin(_jackpotCelebrationElapsed * 15f) * Mathf.Exp(-_jackpotCelebrationElapsed * 1.8f);
            }

            float cellW = (reelFrame.width - 48f) / 3f;
            for (int r = 0; r < 3; r++)
            {
                Rect cellRect = new Rect(reelFrame.x + 12f + r * (cellW + 12f), reelFrame.y + 14f, cellW, reelFrame.height - 28f);
                DrawReelCell(cellRect, r, _displayedSymbols[r], (r == 2 && nearMissGlow) || jackpotActive, jackpotActive ? bounceScale : 1f);
            }

            if (jackpotActive)
            {
                for (int i = 0; i < SparkCount; i++)
                {
                    var p = _sparks[i];
                    if (p.Age >= p.Lifetime) continue;
                    float alpha = 1f - (p.Age / p.Lifetime);
                    GUI.color = new Color(p.Color.r, p.Color.g, p.Color.b, alpha);
                    float sz = p.Size * (0.5f + 0.5f * alpha);
                    Widgets.DrawBoxSolid(new Rect(p.Pos.x - sz * 0.5f, p.Pos.y - sz * 0.5f, sz, sz), GUI.color);
                }
                GUI.color = Color.white;
            }

            y += 168f;

            // Jackpot Large Banner OR Near-Miss / Status Line
            if (jackpotActive && !string.IsNullOrEmpty(_jackpotBannerText))
            {
                Rect bannerRect = new Rect(inRect.x, y, inRect.width, 36f);
                float hue = (Time.realtimeSinceStartup * 1.2f) % 1f;
                Color border = Color.Lerp(new Color(1f, 0.85f, 0.15f), Color.HSVToRGB(hue, 0.8f, 1f), 0.5f);
                Widgets.DrawBoxSolid(bannerRect, new Color(0.22f, 0.17f, 0.05f, 0.96f));
                GUI.color = border;
                Widgets.DrawBox(bannerRect, 2);
                Text.Font = GameFont.Medium;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = new Color(1f, 0.95f, 0.55f);
                Widgets.Label(bannerRect, _jackpotBannerText);
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                y += 40f;
            }
            else
            {
                if (nearMissGlow)
                {
                    GUI.color = Color.yellow;
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(new Rect(inRect.x, y, inRect.width, 26f), "ScrapSlot_UI_NearMiss".Translate());
                    Text.Anchor = TextAnchor.UpperLeft;
                    GUI.color = Color.white;
                }
                else if (!string.IsNullOrEmpty(_statusLine))
                {
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(new Rect(inRect.x, y, inRect.width, 26f), _statusLine);
                    Text.Anchor = TextAnchor.UpperLeft;
                }
                y += 30f;
            }

            // Tag ratios info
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
            y += 26f;

            // Bet Multiplier Lever (1x / 3x / 5x)
            bool guaranteedPity = tracker.PityGauge >= 0.9999f;
            if (guaranteedPity || tracker.AvailableSpins < _selectedBetMultiplier)
            {
                if (guaranteedPity)
                    _selectedBetMultiplier = 1;
                else if (tracker.AvailableSpins >= 3 && _selectedBetMultiplier == 5)
                    _selectedBetMultiplier = 3;
                else if (tracker.AvailableSpins < 3)
                    _selectedBetMultiplier = 1;
            }

            float betLabelW = 130f;
            float betBtnW = 86f;
            float betGap = 8f;
            float betRowX = inRect.x;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(betRowX, y, betLabelW, 28f), "ScrapSlot_UI_BetLever".Translate());
            Text.Anchor = TextAnchor.UpperLeft;

            int[] bets = { 1, 3, 5 };
            for (int i = 0; i < bets.Length; i++)
            {
                int mult = bets[i];
                Rect bRect = new Rect(betRowX + betLabelW + i * (betBtnW + betGap), y, betBtnW, 28f);
                bool enabled = !_isAnimating && (!guaranteedPity || mult == 1) && (mult == 1 || tracker.AvailableSpins >= mult);
                bool selected = _selectedBetMultiplier == mult;

                if (selected)
                    GUI.color = new Color(1f, 0.88f, 0.42f);
                else if (!enabled)
                    GUI.color = new Color(0.55f, 0.55f, 0.55f);
                else
                    GUI.color = Color.white;

                if (Widgets.ButtonText(bRect, $"{mult}×", active: enabled))
                {
                    _selectedBetMultiplier = mult;
                }
            }
            GUI.color = Color.white;

            if (guaranteedPity)
            {
                float noteX = betRowX + betLabelW + 3 * (betBtnW + betGap) + 6f;
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleLeft;
                GUI.color = new Color(1f, 0.90f, 0.40f);
                Widgets.Label(new Rect(noteX, y, inRect.xMax - noteX, 28f), "ScrapSlot_UI_Pity1xNote".Translate());
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
            }

            // Bottom Action Bar: Spin (or Guaranteed Prism!) + Close
            float btnY = inRect.yMax - 64f;
            float closeW = 140f;
            float mainBtnW = inRect.width - closeW - 12f;

            int effectiveBet = guaranteedPity ? 1 : _selectedBetMultiplier;
            bool canSpin = !_isAnimating && _settlement.PendingCount == 0 && tracker.AvailableSpins >= effectiveBet && _machine.IsPowered;

            Rect spinBtnRect = new Rect(inRect.x, btnY, mainBtnW, 36f);
            string spinBtnLabel = pityReadyVisual
                ? "ScrapSlot_UI_GuaranteedPrism".Translate().ToString()
                : (effectiveBet > 1
                    ? "ScrapSlot_UI_SpinBet".Translate(effectiveBet).ToString()
                    : "ScrapSlot_UI_Spin1".Translate().ToString());

            if (pityReadyVisual && canSpin)
            {
                float hue = (Time.realtimeSinceStartup * 1.4f) % 1f;
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 10f);
                GUI.color = Color.Lerp(new Color(1f, 0.85f, 0.25f), Color.HSVToRGB(hue, 0.75f, 1f), pulse * 0.55f);
            }

            if (Widgets.ButtonText(spinBtnRect, spinBtnLabel, active: canSpin))
            {
                ExecuteSpin(effectiveBet);
            }

            if (pityReadyVisual && canSpin)
            {
                Widgets.DrawBox(spinBtnRect, 2);
                GUI.color = Color.white;
            }

            if (Widgets.ButtonText(new Rect(inRect.x + mainBtnW + 12f, btnY, closeW, 36f), "ScrapSlot_UI_Close".Translate()))
            {
                Close();
            }

            // Mini stats one-liner (persistent via Scribe)
            string lastJpDisplay = string.IsNullOrEmpty(_displayedLastJackpotLabel)
                ? "ScrapSlot_UI_StatsNone".Translate().ToString()
                : _displayedLastJackpotLabel;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = new Color(0.72f, 0.76f, 0.82f);
            Widgets.Label(
                new Rect(inRect.x, inRect.yMax - 22f, inRect.width, 20f),
                "ScrapSlot_UI_MiniStats".Translate(_displayedTotalSpins, _displayedTotalJackpots, lastJpDisplay));

            Text.Font = prevFont;
            Text.Anchor = prevAnchor;
            GUI.color = prevColor;
        }

        private void DrawReelCell(Rect rect, int reelIndex, ReelSymbolKind symbol, bool highlight, float bounceScale)
        {
            if (Mathf.Abs(bounceScale - 1f) > 0.001f)
            {
                float w = rect.width * bounceScale;
                float h = rect.height * bounceScale;
                rect = new Rect(rect.center.x - w * 0.5f, rect.center.y - h * 0.5f, w, h);
            }

            Widgets.DrawBoxSolid(rect, highlight ? new Color(0.24f, 0.20f, 0.10f, 0.95f) : new Color(0.16f, 0.17f, 0.21f, 0.95f));
            Widgets.DrawBox(rect, highlight ? 2 : 1);

            Texture2D icon;
            Color iconColor = Color.white;
            string label;

            var outcomeForDisplay = _isAnimating ? _activeOutcome : _lastFinishedOutcome;
            bool reelStopped = !_isAnimating || reelIndex < _stoppedReels;
            string matchedDefName = (reelStopped && outcomeForDisplay != null &&
                                     outcomeForDisplay.Tier != SlotRewardTier.Miss &&
                                     outcomeForDisplay.ReelRewardDefNames != null &&
                                     reelIndex < outcomeForDisplay.ReelRewardDefNames.Length)
                ? outcomeForDisplay.ReelRewardDefNames[reelIndex]
                : null;

            if (!string.IsNullOrEmpty(matchedDefName))
            {
                var def = RimWorldDefPoolBuilder.ResolveThingDef(matchedDefName);
                icon = def?.uiIcon ?? ResolveFallbackSymbolIcon(symbol);
                iconColor = def != null ? def.uiIconColor : Color.white;
                label = def != null ? def.LabelCap.ToString() : (outcomeForDisplay.RewardDef?.Label ?? LocalizeSymbol(symbol));
            }
            else
            {
                icon = ResolveFallbackSymbolIcon(symbol);
                label = LocalizeSymbol(symbol);
            }

            float iconSize = 64f * bounceScale;
            Rect iconRect = new Rect(rect.center.x - iconSize * 0.5f, rect.y + 12f, iconSize, iconSize);
            if (icon != null)
            {
                Color prev = GUI.color;
                GUI.color = iconColor;
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
                GUI.color = prev;
            }

            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(rect.x + 4f, rect.yMax - 28f, rect.width - 8f, 24f), label);
            Text.Anchor = TextAnchor.UpperLeft;
        }

        private Texture2D ResolveFallbackSymbolIcon(ReelSymbolKind symbol)
        {
            return symbol switch
            {
                ReelSymbolKind.Scrap => _iconScrap,
                ReelSymbolKind.Prism => _iconPrism,
                ReelSymbolKind.Supply => RimWorldDefPoolBuilder.ResolveThingDef("ComponentIndustrial")?.uiIcon ?? _iconScrap,
                ReelSymbolKind.RareWeapon => RimWorldDefPoolBuilder.ResolveThingDef("Gun_AssaultRifle")?.uiIcon ?? _iconPrism,
                ReelSymbolKind.RareApparel => RimWorldDefPoolBuilder.ResolveThingDef("Apparel_FlakVest")?.uiIcon ?? _iconPrism,
                ReelSymbolKind.RareTech => RimWorldDefPoolBuilder.ResolveThingDef("BionicArm")?.uiIcon ?? _iconPrism,
                _ => _iconScrap
            };
        }

        private static string LocalizeSymbol(ReelSymbolKind symbol)
        {
            return symbol switch
            {
                ReelSymbolKind.Scrap => "ScrapSlot_Sym_Scrap".Translate().ToString(),
                ReelSymbolKind.Supply => "ScrapSlot_Sym_Supply".Translate().ToString(),
                ReelSymbolKind.RareWeapon => "ScrapSlot_Sym_RareWeapon".Translate().ToString(),
                ReelSymbolKind.RareApparel => "ScrapSlot_Sym_RareApparel".Translate().ToString(),
                ReelSymbolKind.RareTech => "ScrapSlot_Sym_RareTech".Translate().ToString(),
                ReelSymbolKind.Prism => "ScrapSlot_Sym_Prism".Translate().ToString(),
                _ => "ScrapSlot_Sym_Scrap".Translate().ToString()
            };
        }

        private void ExecuteSpin(int betMultiplier)
        {
            _machine.FinalizePendingUndoBeforeSpin();

            // Freeze pre-spin visual snapshots BEFORE committing the spin so nothing spoils the result mid-reel
            SyncVisualSnapshotsFromTracker();

            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var pool = RimWorldDefPoolBuilder.GetOrBuildPool();
            var outcome = SlotSpinEngine.ResolveSingleSpin(_machine.Tracker, pool, config, _rng, betMultiplier);
            if (outcome != null)
            {
                // Settle reward bundle immediately at spin-commit time; animation only delays visual reveal.
                _settlement.EnqueueForPresentation(outcome, SettleOutcomeReward);
                var next = _settlement.DequeueNextForAnimation();
                if (next != null)
                    StartAnimation(next);
            }
        }
    }
}
