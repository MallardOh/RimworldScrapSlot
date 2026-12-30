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
    /// strong tier-differentiated feedback (Miss dim+shake / Supply teal pop / Rare purple wave+sparks / Prism blackout+flash+28 sparks),
    /// 1x/3x/5x bet lever, 100% pity golden/rainbow highlight, and persistent mini-stats line.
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

        private const int MaxSparks = 28;
        private const float PityAnimDuration = 0.55f;

        private readonly Building_ScrapSlot _machine;
        private readonly System.Random _rng = new System.Random();
        private readonly SpinSettlementController _settlement = new SpinSettlementController();
        private readonly Dictionary<SpinOutcome, List<Thing>> _spawnedByOutcome = new Dictionary<SpinOutcome, List<Thing>>();
        private readonly SparkParticle[] _sparks = new SparkParticle[MaxSparks];

        private SpinOutcome _activeOutcome;
        private SpinOutcome _lastFinishedOutcome;
        private bool _isAnimating;
        private float _animElapsed;
        private int _stoppedReels;
        private float _nextTickSoundAt;
        private float _reel0StopAt = 0.32f;
        private float _reel1StopAt = 0.68f;
        private float _reel2StopAt = 1.05f;

        // Spoiler-free visual snapshots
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

        // Tier-differentiated celebration state
        private SlotRewardTier _celebrationTier = SlotRewardTier.Miss;
        private bool _celebrationIsLuckyNatural;
        private float _celebrationTimer;
        private float _celebrationDuration;
        private float _celebrationElapsed;
        private int _activeSparkCount;
        private string _bannerText = string.Empty;
        private string _bonusDetailLine = string.Empty;

        private readonly ReelSymbolKind[] _displayedSymbols =
        {
            ReelSymbolKind.Scrap,
            ReelSymbolKind.Scrap,
            ReelSymbolKind.Scrap
        };

        private string _statusLine = string.Empty;

        private readonly Texture2D _iconScrap;
        private readonly Texture2D _iconPrism;

        public override Vector2 InitialSize => new Vector2(640f, 480f);

        public Dialog_ScrapSlotMachine(Building_ScrapSlot machine)
        {
            _machine = machine;
            doCloseX = true;
            draggable = true;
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
                float eased = 1f - (1f - t) * (1f - t);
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

            // Update tier celebration timer and sparkle particles
            if (_celebrationTimer > 0f)
            {
                _celebrationTimer = Mathf.Max(0f, _celebrationTimer - dt);
                _celebrationElapsed += dt;
                for (int i = 0; i < _activeSparkCount; i++)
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
            _celebrationTimer = 0f;
            _celebrationDuration = 0f;
            _celebrationElapsed = 0f;
            _celebrationIsLuckyNatural = false;
            _activeSparkCount = 0;
            _bannerText = string.Empty;
            _bonusDetailLine = string.Empty;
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

                // Smooth pity reveal strictly after reel 3 stops (zero spoiler)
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
                    _pityPopupText = finished.IsNaturalLuckyPrism
                        ? "ScrapSlot_UI_PityPreserved".Translate().ToString()
                        : "ScrapSlot_UI_PityReset".Translate().ToString();
                    _pityPopupTimer = 2.2f;
                }

                if (_machine?.Tracker != null)
                {
                    _displayedTotalSpins = _machine.Tracker.TotalSpinsExecuted;
                    _displayedTotalJackpots = _machine.Tracker.TotalJackpotsWon;
                    _displayedLastJackpotLabel = _machine.Tracker.LastJackpotItemLabel ?? string.Empty;
                }

                PresentOutcomeFeedback(finished);
            }
        }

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

            _spawnedByOutcome.TryGetValue(outcome, out List<Thing> spawnedList);
            Thing mainSpawned = (spawnedList != null && spawnedList.Count > 0) ? spawnedList[0] : null;
            ScrapSlotVfx.TriggerWorldFeedback(_machine, outcome, spawnedList);

            _celebrationTier = outcome.Tier;
            _celebrationIsLuckyNatural = outcome.IsNaturalLuckyPrism;
            _celebrationElapsed = 0f;
            _activeSparkCount = 0;
            _bannerText = string.Empty;
            _bonusDetailLine = string.Empty;

            if (outcome.Tier == SlotRewardTier.Miss)
            {
                _celebrationDuration = 0.28f;
                _celebrationTimer = 0.28f;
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
                SlotRewardTier.PrismJackpot => outcome.IsNaturalLuckyPrism
                    ? "ScrapSlot_UI_Tier_LuckyPrism".Translate().ToString()
                    : "ScrapSlot_UI_Tier_PityPrism".Translate().ToString(),
                _ => string.Empty
            };

            string itemLabel = mainSpawned != null
                ? mainSpawned.LabelCap.ToString()
                : (RimWorldDefPoolBuilder.ResolveThingDef(outcome.RewardDef?.DefName)?.LabelCap.ToString() ?? outcome.RewardDef?.Label ?? string.Empty);

            string bonusNames = ScrapSlotVfx.BuildBonusNamesText(outcome, spawnedList);
            if (!string.IsNullOrEmpty(bonusNames))
            {
                _bonusDetailLine = "ScrapSlot_UI_BonusListLine".Translate(bonusNames).ToString();
            }

            _statusLine = !string.IsNullOrEmpty(bonusNames)
                ? "ScrapSlot_UI_WinLineBundleNames".Translate(tierText, itemLabel, bonusNames).ToString()
                : "ScrapSlot_UI_WinLine".Translate(tierText, itemLabel).ToString();

            if (outcome.Tier == SlotRewardTier.PracticalSupply)
            {
                _celebrationDuration = 0.65f;
                _celebrationTimer = 0.65f;
            }
            else if (outcome.Tier == SlotRewardTier.TacticalRare)
            {
                _celebrationDuration = 1.65f;
                _celebrationTimer = 1.65f;
                _bannerText = "ScrapSlot_UI_WinLine".Translate(tierText, itemLabel).ToString();
                SpawnSparks(14, isPrism: false);
            }
            else if (outcome.Tier == SlotRewardTier.PrismJackpot)
            {
                if (outcome.IsNaturalLuckyPrism)
                {
                    _celebrationDuration = 3.6f;
                    _celebrationTimer = 3.6f;
                    _bannerText = "ScrapSlot_UI_LuckyJackpotBigBanner".Translate(itemLabel).ToString();
                    SpawnSparks(MaxSparks, isPrism: true);
                }
                else
                {
                    _celebrationDuration = 2.8f;
                    _celebrationTimer = 2.8f;
                    _bannerText = "ScrapSlot_UI_PityJackpotBigBanner".Translate(itemLabel).ToString();
                    SpawnSparks(22, isPrism: true);
                }
            }
        }

        private void SpawnSparks(int count, bool isPrism)
        {
            _activeSparkCount = Math.Min(count, MaxSparks);
            Vector2 origin = new Vector2(290f, 148f);
            for (int i = 0; i < _activeSparkCount; i++)
            {
                float angle = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float speed = (isPrism ? 95f : 70f) + (float)_rng.NextDouble() * (isPrism ? 215f : 155f);
                Color c;
                if (isPrism)
                {
                    float hue = (float)(i % 6) / 6f;
                    c = (i % 2 == 0)
                        ? Color.Lerp(Color.yellow, new Color(1f, 0.85f, 0.2f), (float)_rng.NextDouble())
                        : Color.HSVToRGB(hue, 0.85f, 1f);
                }
                else
                {
                    // Blue / violet / cyan palette for TacticalRare
                    float t = (float)_rng.NextDouble();
                    c = (i % 3 == 0)
                        ? Color.Lerp(new Color(0.35f, 0.78f, 1.0f), new Color(0.55f, 0.90f, 1.0f), t)
                        : Color.Lerp(new Color(0.45f, 0.42f, 1.0f), new Color(0.82f, 0.40f, 1.0f), t);
                }

                _sparks[i] = new SparkParticle
                {
                    Pos = origin + new Vector2((float)(_rng.NextDouble() - 0.5) * 180f, (float)(_rng.NextDouble() - 0.5) * 40f),
                    Vel = new Vector2(Mathf.Cos(angle) * speed, Mathf.Sin(angle) * speed - (isPrism ? 65f : 45f)),
                    Age = 0f,
                    Lifetime = (isPrism ? 0.75f : 0.55f) + (float)_rng.NextDouble() * (isPrism ? 1.15f : 0.65f),
                    Size = (isPrism ? 5f : 4f) + (float)_rng.NextDouble() * (isPrism ? 6f : 4f),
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

            bool celebrating = _celebrationTimer > 0f;
            bool missActive = celebrating && _celebrationTier == SlotRewardTier.Miss;
            bool supplyActive = celebrating && _celebrationTier == SlotRewardTier.PracticalSupply;
            bool rareActive = celebrating && _celebrationTier == SlotRewardTier.TacticalRare;
            bool jackpotActive = celebrating && _celebrationTier == SlotRewardTier.PrismJackpot;
            bool pityReadyVisual = !_isAnimating && _displayedPity >= 0.9999f;
            bool nearMissGlow = _isAnimating && _stoppedReels == 2 && _activeOutcome != null && _activeOutcome.TriggersNearMissTension;

            // Real-time multi-layer window aura around the entire slot UI (works identically while paused!)
            DrawWindowAura(inRect, pityReadyVisual, nearMissGlow, supplyActive, rareActive, jackpotActive);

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

            // Miss subtle horizontal shake (first 0.15s)
            float shakeX = 0f;
            if (missActive && _celebrationElapsed < 0.15f)
            {
                float decay = 1f - (_celebrationElapsed / 0.15f);
                shakeX = Mathf.Sin(_celebrationElapsed * 68f) * 5.5f * decay;
            }

            // 3x1 Single Horizontal Reel Frame
            Rect reelFrame = new Rect(inRect.x + shakeX, y, inRect.width, 160f);

            // Prism momentary blackout before highlight (first 0.14s)
            Color frameBg = (jackpotActive && _celebrationElapsed < 0.14f)
                ? new Color(0.02f, 0.02f, 0.03f, 0.98f)
                : new Color(0.10f, 0.11f, 0.14f, 0.95f);
            Widgets.DrawBoxSolid(reelFrame, frameBg);

            if (jackpotActive)
            {
                if (_celebrationIsLuckyNatural)
                {
                    float hue = (Time.realtimeSinceStartup * 1.8f) % 1f;
                    Color rainbow = Color.HSVToRGB(hue, 0.90f, 1f);
                    GUI.color = rainbow;
                    Widgets.DrawBox(reelFrame, 4);
                }
                else
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 12f);
                    GUI.color = Color.Lerp(new Color(0.95f, 0.72f, 0.12f), new Color(1f, 0.94f, 0.45f), pulse);
                    Widgets.DrawBox(reelFrame, 4);
                }
                GUI.color = Color.white;
            }
            else if (rareActive)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 12f);
                Color rareGlow = Color.Lerp(new Color(0.30f, 0.58f, 1.0f), new Color(0.76f, 0.34f, 1.0f), pulse);
                GUI.color = rareGlow;
                Widgets.DrawBox(reelFrame, 3);
                GUI.color = Color.white;
            }
            else if (supplyActive && _celebrationElapsed < 0.45f)
            {
                float fade = 1f - (_celebrationElapsed / 0.45f);
                Color teal = new Color(0.22f, 0.90f, 0.86f, 0.55f + 0.45f * fade);
                GUI.color = teal;
                Widgets.DrawBox(reelFrame, 3);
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

            // Draw the 3 reel cells with tier-specific bounce/pop scales
            float cellW = (reelFrame.width - 48f) / 3f;
            for (int r = 0; r < 3; r++)
            {
                float scale = 1f;
                if (jackpotActive)
                {
                    scale = 1f + 0.16f * Mathf.Sin(_celebrationElapsed * 15f) * Mathf.Exp(-_celebrationElapsed * 1.8f);
                }
                else if (rareActive)
                {
                    // Staggered sequential zoom pop left -> center -> right
                    float localT = Mathf.Max(0f, _celebrationElapsed - r * 0.08f);
                    scale = 1f + 0.11f * Mathf.Sin(localT * 16f) * Mathf.Exp(-localT * 3.6f);
                }
                else if (supplyActive)
                {
                    // Crisp light bounce pop
                    scale = 1f + 0.065f * Mathf.Sin(_celebrationElapsed * 16f) * Mathf.Exp(-_celebrationElapsed * 4.8f);
                }

                bool cellHighlight = (r == 2 && nearMissGlow) || jackpotActive || rareActive || (supplyActive && _celebrationElapsed < 0.45f);
                Color? cellTint = jackpotActive
                    ? new Color(0.26f, 0.21f, 0.08f, 0.96f)
                    : (rareActive
                        ? new Color(0.15f, 0.14f, 0.28f, 0.96f)
                        : (supplyActive && _celebrationElapsed < 0.45f
                            ? new Color(0.10f, 0.22f, 0.23f, 0.96f)
                            : (Color?)null));

                Rect cellRect = new Rect(reelFrame.x + 12f + r * (cellW + 12f), reelFrame.y + 14f, cellW, reelFrame.height - 28f);
                DrawReelCell(cellRect, r, _displayedSymbols[r], cellHighlight, scale, cellTint);
            }

            // Tier-specific frame overlays
            if (missActive)
            {
                // Gray dimming overlay to visually calm Miss results
                float dimAlpha = 0.34f * Mathf.Clamp01(_celebrationTimer / Mathf.Max(0.01f, _celebrationDuration));
                Widgets.DrawBoxSolid(reelFrame, new Color(0.07f, 0.07f, 0.09f, dimAlpha));
            }
            else if (supplyActive && _celebrationElapsed < 0.35f)
            {
                // Subtle teal flash
                float flashAlpha = 0.22f * (1f - _celebrationElapsed / 0.35f);
                Widgets.DrawBoxSolid(reelFrame, new Color(0.25f, 0.95f, 0.92f, flashAlpha));
            }
            else if (jackpotActive)
            {
                // Single white-gold flash for Pity Prism; double impact flash for Lucky Natural Prism!
                if (_celebrationElapsed < 0.15f)
                {
                    float flashAlpha = 0.62f * (1f - _celebrationElapsed / 0.15f);
                    Widgets.DrawBoxSolid(reelFrame, new Color(1.0f, 0.96f, 0.78f, flashAlpha));
                }
                else if (_celebrationIsLuckyNatural && _celebrationElapsed >= 0.24f && _celebrationElapsed < 0.38f)
                {
                    float flashAlpha = 0.52f * (1f - (_celebrationElapsed - 0.24f) / 0.14f);
                    Widgets.DrawBoxSolid(reelFrame, new Color(1.0f, 0.92f, 1.0f, flashAlpha));
                }
            }

            // Sparkle particles (14 for TacticalRare, 28 for PrismJackpot)
            if ((jackpotActive || rareActive) && _activeSparkCount > 0)
            {
                for (int i = 0; i < _activeSparkCount; i++)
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

            // Outcome Banner / Tag / Status Line
            if (jackpotActive && !string.IsNullOrEmpty(_bannerText))
            {
                Rect bannerRect = new Rect(inRect.x, y, inRect.width, 34f);
                Color border;
                Color bg;
                if (_celebrationIsLuckyNatural)
                {
                    float hue = (Time.realtimeSinceStartup * 1.6f) % 1f;
                    border = Color.HSVToRGB(hue, 0.85f, 1f);
                    bg = new Color(0.24f, 0.12f, 0.28f, 0.96f);
                }
                else
                {
                    border = new Color(1f, 0.85f, 0.20f);
                    bg = new Color(0.22f, 0.17f, 0.05f, 0.96f);
                }
                Widgets.DrawBoxSolid(bannerRect, bg);
                GUI.color = border;
                Widgets.DrawBox(bannerRect, 2);
                Text.Font = GameFont.Medium;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = _celebrationIsLuckyNatural ? new Color(1f, 0.96f, 0.72f) : new Color(1f, 0.92f, 0.50f);
                Widgets.Label(bannerRect, _bannerText);
                Text.Font = GameFont.Small;
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                y += 36f;
            }
            else if (rareActive && !string.IsNullOrEmpty(_bannerText))
            {
                Rect bannerRect = new Rect(inRect.x + 24f, y + 2f, inRect.width - 48f, 30f);
                Widgets.DrawBoxSolid(bannerRect, new Color(0.14f, 0.12f, 0.28f, 0.95f));
                GUI.color = new Color(0.55f, 0.48f, 1.0f);
                Widgets.DrawBox(bannerRect, 2);
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = new Color(0.84f, 0.80f, 1.0f);
                Widgets.Label(bannerRect, _bannerText);
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                y += 34f;
            }
            else if (supplyActive && !string.IsNullOrEmpty(_statusLine))
            {
                Rect tagRect = new Rect(inRect.x + 40f, y + 2f, inRect.width - 80f, 26f);
                Widgets.DrawBoxSolid(tagRect, new Color(0.08f, 0.20f, 0.21f, 0.92f));
                GUI.color = new Color(0.25f, 0.88f, 0.85f);
                Widgets.DrawBox(tagRect, 1);
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = new Color(0.76f, 0.98f, 0.96f);
                Widgets.Label(tagRect, _statusLine);
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                y += 30f;
            }
            else
            {
                if (nearMissGlow)
                {
                    GUI.color = Color.yellow;
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(new Rect(inRect.x, y, inRect.width, 26f), "ScrapSlot_UI_ReachTension".Translate());
                    Text.Anchor = TextAnchor.UpperLeft;
                    GUI.color = Color.white;
                }
                else if (!string.IsNullOrEmpty(_statusLine))
                {
                    GUI.color = (_lastFinishedOutcome?.Tier == SlotRewardTier.Miss)
                        ? new Color(0.72f, 0.74f, 0.78f)
                        : Color.white;
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(new Rect(inRect.x, y, inRect.width, 26f), _statusLine);
                    Text.Anchor = TextAnchor.UpperLeft;
                    GUI.color = Color.white;
                }
                y += 28f;
            }

            // Explicit bonus item names line (shown whenever bonus items dropped)
            if (!string.IsNullOrEmpty(_bonusDetailLine) && !_isAnimating)
            {
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = new Color(0.95f, 0.90f, 0.68f);
                Widgets.Label(new Rect(inRect.x, y, inRect.width, 20f), _bonusDetailLine);
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;
                GUI.color = Color.white;
                y += 22f;
            }
            else
            {
                y += 6f;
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

            // Bottom Action Bar: 1x Spin (or Guaranteed Prism!) + Close
            float btnY = inRect.yMax - 64f;
            float closeW = 140f;
            float mainBtnW = inRect.width - closeW - 12f;

            bool canSpin = !_isAnimating && _settlement.PendingCount == 0 && tracker.AvailableSpins >= 1 && _machine.IsPowered;

            Rect spinBtnRect = new Rect(inRect.x, btnY, mainBtnW, 36f);
            string spinBtnLabel = pityReadyVisual
                ? "ScrapSlot_UI_GuaranteedPrism".Translate().ToString()
                : "ScrapSlot_UI_Spin1".Translate().ToString();

            if (pityReadyVisual && canSpin)
            {
                float hue = (Time.realtimeSinceStartup * 1.4f) % 1f;
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.realtimeSinceStartup * 10f);
                GUI.color = Color.Lerp(new Color(1f, 0.85f, 0.25f), Color.HSVToRGB(hue, 0.75f, 1f), pulse * 0.55f);
            }

            if (Widgets.ButtonText(spinBtnRect, spinBtnLabel, active: canSpin))
            {
                ExecuteSpin();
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

            // Mini stats one-liner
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

        /// <summary>
        /// Draws a multi-layer real-time glowing aura around the entire slot window perimeter
        /// so every tier, reach tension, and 100% pity state is unmistakably vivid even while paused.
        /// </summary>
        private void DrawWindowAura(
            Rect inRect,
            bool pityReadyVisual,
            bool nearMissGlow,
            bool supplyActive,
            bool rareActive,
            bool jackpotActive)
        {
            float now = Time.realtimeSinceStartup;
            Color prev = GUI.color;

            if (jackpotActive)
            {
                int layers = _celebrationIsLuckyNatural ? 5 : 4;
                float fade = Mathf.Clamp01(_celebrationTimer / 0.6f);
                for (int i = 0; i < layers; i++)
                {
                    float expand = 14f - i * 3f;
                    float alpha = (0.16f + i * 0.12f) * fade;
                    Color c;
                    if (_celebrationIsLuckyNatural)
                    {
                        float hue = (now * 1.5f + i * 0.14f) % 1f;
                        c = Color.HSVToRGB(hue, 0.90f, 1f);
                    }
                    else
                    {
                        float pulse = 0.5f + 0.5f * Mathf.Sin(now * 11f + i);
                        c = Color.Lerp(new Color(0.95f, 0.72f, 0.10f), new Color(1f, 0.95f, 0.45f), pulse);
                    }
                    GUI.color = new Color(c.r, c.g, c.b, alpha);
                    Widgets.DrawBox(inRect.ExpandedBy(expand), 3);
                }

                // Soft full-window tint wash
                Color wash = _celebrationIsLuckyNatural
                    ? Color.HSVToRGB((now * 1.2f) % 1f, 0.75f, 1f)
                    : new Color(1f, 0.86f, 0.25f);
                Widgets.DrawBoxSolid(inRect.ExpandedBy(12f), new Color(wash.r, wash.g, wash.b, 0.07f * fade));
            }
            else if (rareActive)
            {
                float fade = Mathf.Clamp01(_celebrationTimer / 0.45f);
                float pulse = 0.5f + 0.5f * Mathf.Sin(now * 12f);
                Color baseCol = Color.Lerp(new Color(0.28f, 0.56f, 1.0f), new Color(0.76f, 0.34f, 1.0f), pulse);
                for (int i = 0; i < 4; i++)
                {
                    float expand = 13f - i * 3f;
                    float alpha = (0.14f + i * 0.11f) * fade;
                    GUI.color = new Color(baseCol.r, baseCol.g, baseCol.b, alpha);
                    Widgets.DrawBox(inRect.ExpandedBy(expand), 2);
                }
                Widgets.DrawBoxSolid(inRect.ExpandedBy(10f), new Color(baseCol.r, baseCol.g, baseCol.b, 0.055f * fade));
            }
            else if (supplyActive)
            {
                float fade = Mathf.Clamp01(_celebrationTimer / Mathf.Max(0.01f, _celebrationDuration));
                Color teal = new Color(0.22f, 0.90f, 0.86f);
                for (int i = 0; i < 3; i++)
                {
                    float expand = 12f - i * 3f;
                    float alpha = (0.14f + i * 0.12f) * fade;
                    GUI.color = new Color(teal.r, teal.g, teal.b, alpha);
                    Widgets.DrawBox(inRect.ExpandedBy(expand), 2);
                }
            }
            else if (nearMissGlow)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(now * 18f);
                Color col = _displayedSymbols[0] == ReelSymbolKind.Prism
                    ? Color.Lerp(Color.yellow, Color.magenta, pulse)
                    : Color.Lerp(Color.cyan, Color.yellow, pulse);
                for (int i = 0; i < 3; i++)
                {
                    float expand = 12f - i * 3f;
                    float alpha = (0.15f + i * 0.12f) * (0.55f + 0.45f * pulse);
                    GUI.color = new Color(col.r, col.g, col.b, alpha);
                    Widgets.DrawBox(inRect.ExpandedBy(expand), 2);
                }
            }
            else if (pityReadyVisual)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(now * 5.0f);
                Color gold = Color.Lerp(new Color(0.95f, 0.72f, 0.12f), new Color(1f, 0.94f, 0.42f), pulse);
                for (int i = 0; i < 3; i++)
                {
                    float expand = 12f - i * 3f;
                    float alpha = (0.12f + i * 0.10f) * (0.50f + 0.50f * pulse);
                    GUI.color = new Color(gold.r, gold.g, gold.b, alpha);
                    Widgets.DrawBox(inRect.ExpandedBy(expand), 2);
                }
            }

            GUI.color = prev;
        }

        private void DrawReelCell(Rect rect, int reelIndex, ReelSymbolKind symbol, bool highlight, float bounceScale, Color? customBg = null)
        {
            if (Mathf.Abs(bounceScale - 1f) > 0.001f)
            {
                float w = rect.width * bounceScale;
                float h = rect.height * bounceScale;
                rect = new Rect(rect.center.x - w * 0.5f, rect.center.y - h * 0.5f, w, h);
            }

            Color bg = customBg ?? (highlight ? new Color(0.24f, 0.20f, 0.10f, 0.95f) : new Color(0.16f, 0.17f, 0.21f, 0.95f));
            Widgets.DrawBoxSolid(rect, bg);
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

        private void ExecuteSpin()
        {
            _machine.FinalizePendingUndoBeforeSpin();
            SyncVisualSnapshotsFromTracker();

            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var pool = RimWorldDefPoolBuilder.GetOrBuildPool();
            var outcome = SlotSpinEngine.ResolveSingleSpin(_machine.Tracker, pool, config, _rng);
            if (outcome != null)
            {
                _settlement.EnqueueForPresentation(outcome, SettleOutcomeReward);
                var next = _settlement.DequeueNextForAnimation();
                if (next != null)
                    StartAnimation(next);
            }
        }
    }
}
