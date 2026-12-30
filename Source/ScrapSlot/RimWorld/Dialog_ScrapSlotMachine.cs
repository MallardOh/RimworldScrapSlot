using System;
using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// 3x1 single horizontal reel UI with 1x spin, manual left->center->right STOP! button / Space key,
    /// exact dropped reward ThingDef.uiIcon on all 3 winning reels, 4-bracket pity feedback,
    /// and enhanced Prism Jackpot celebration (bounce zoom, gold/rainbow pulse, sparkle burst, large banner).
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

        private readonly Building_ScrapSlot _machine;
        private readonly System.Random _rng = new System.Random();
        private readonly SpinSettlementController _settlement = new SpinSettlementController();
        private readonly Dictionary<SpinOutcome, Thing> _spawnedByOutcome = new Dictionary<SpinOutcome, Thing>();
        private readonly SparkParticle[] _sparks = new SparkParticle[SparkCount];

        private SpinOutcome _activeOutcome;
        private SpinOutcome _lastFinishedOutcome;
        private bool _isAnimating;
        private float _animElapsed;
        private int _stoppedReels;
        private float _nextTickSoundAt;
        private float _reel0StopAt = 0.45f;
        private float _reel1StopAt = 0.90f;
        private float _reel2StopAt = 1.40f;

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

        public override Vector2 InitialSize => new Vector2(620f, 440f);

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
            // Belt-and-suspenders: guarantee any unsettled active outcome is settled on ESC / Close
            _settlement.FlushAllUnsettled(SettleOutcomeReward);
            _isAnimating = false;
            _activeOutcome = null;
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();

            float dt = Time.unscaledDeltaTime;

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
                        _sparks[i].Vel.y += 140f * dt; // subtle gravity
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

            // Automatic sequential Left -> Center -> Right stop fallback if user doesn't press STOP!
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
            _reel0StopAt = 0.50f;
            _reel1StopAt = 1.00f;
            // Extend 3rd reel with ease-out deceleration when Near-Miss / Rare / Prism tension triggers
            _reel2StopAt = outcome.TriggersNearMissTension ? 2.05f : 1.50f;
            _statusLine = string.Empty;
            _jackpotCelebrationTimer = 0f;
            _jackpotBannerText = string.Empty;
        }

        /// <summary>
        /// Player-triggered manual stop (STOP! button or Space key): stops left -> center -> right immediately.
        /// Purely visual reveal timing; reward settlement was already committed at spin start.
        /// </summary>
        private void StopNextReelManually()
        {
            if (!_isAnimating || _activeOutcome == null || _stoppedReels >= 3)
                return;

            int reelToStop = _stoppedReels;
            StopReelAtIndex(reelToStop);

            // Give the player a comfortable rhythm window to manually stop the next reel
            if (_stoppedReels == 1)
            {
                _reel1StopAt = _animElapsed + 0.65f;
                _reel2StopAt = _animElapsed + (_activeOutcome.TriggersNearMissTension ? 1.75f : 1.25f);
            }
            else if (_stoppedReels == 2)
            {
                _reel2StopAt = _animElapsed + (_activeOutcome.TriggersNearMissTension ? 1.25f : 0.65f);
            }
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
                PresentOutcomeFeedback(finished);
            }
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

            string itemLabel = spawned != null
                ? spawned.LabelCap
                : (RimWorldDefPoolBuilder.ResolveThingDef(outcome.RewardDef?.DefName)?.LabelCap.ToString() ?? outcome.RewardDef?.Label ?? string.Empty);

            _statusLine = "ScrapSlot_UI_WinLine".Translate(tierText, itemLabel).ToString();

            if (outcome.Tier == SlotRewardTier.PrismJackpot)
            {
                TriggerJackpotUiCelebration(itemLabel);
            }
        }

        private void TriggerJackpotUiCelebration(string itemLabel)
        {
            _jackpotCelebrationTimer = 3.0f;
            _jackpotCelebrationElapsed = 0f;
            _jackpotBannerText = "ScrapSlot_UI_JackpotBigBanner".Translate(itemLabel).ToString();

            // Spawn radial burst of gold/rainbow sparkles from reel center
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
            // Space key support for manual left->center->right STOP!
            if (_isAnimating && _stoppedReels < 3 &&
                Event.current.type == EventType.KeyDown &&
                Event.current.keyCode == KeyCode.Space)
            {
                Event.current.Use();
                StopNextReelManually();
            }

            var tracker = _machine.Tracker;
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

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
            else
            {
                Widgets.DrawBox(reelFrame, 1);
            }

            // Bounce zoom scale on all 3 reels during Prism Jackpot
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

            // Sparkle particle burst overlay during Jackpot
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

            y += 170f;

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
                y += 42f;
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
                y += 32f;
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

            // Bottom Action Bar: 1x Spin / STOP! (Space) + Close
            float btnY = inRect.yMax - 42f;
            float closeW = 140f;
            float mainBtnW = inRect.width - closeW - 12f;

            if (_isAnimating && _stoppedReels < 3)
            {
                GUI.color = new Color(1f, 0.78f, 0.35f);
                if (Widgets.ButtonText(new Rect(inRect.x, btnY, mainBtnW, 36f), "ScrapSlot_UI_Stop".Translate(_stoppedReels + 1)))
                {
                    StopNextReelManually();
                }
                GUI.color = Color.white;
            }
            else
            {
                bool canSpin = !_isAnimating && _settlement.PendingCount == 0 && tracker.AvailableSpins >= 1 && _machine.IsPowered;
                if (Widgets.ButtonText(new Rect(inRect.x, btnY, mainBtnW, 36f), "ScrapSlot_UI_Spin1".Translate(), active: canSpin))
                {
                    ExecuteSingleSpin();
                }
            }

            if (Widgets.ButtonText(new Rect(inRect.x + mainBtnW + 12f, btnY, closeW, 36f), "ScrapSlot_UI_Close".Translate()))
            {
                Close();
            }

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

        private void ExecuteSingleSpin()
        {
            _machine.FinalizePendingUndoBeforeSpin();
            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var pool = RimWorldDefPoolBuilder.GetOrBuildPool();
            var outcome = SlotSpinEngine.ResolveSingleSpin(_machine.Tracker, pool, config, _rng);
            if (outcome != null)
            {
                // Settle reward immediately at spin-commit time; manual STOP / animation only controls visual reveal.
                _settlement.EnqueueForPresentation(outcome, SettleOutcomeReward);
                var next = _settlement.DequeueNextForAnimation();
                if (next != null)
                    StartAnimation(next);
            }
        }
    }
}
