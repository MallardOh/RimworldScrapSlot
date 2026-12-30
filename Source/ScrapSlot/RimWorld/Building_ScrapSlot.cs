using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// Single-owner Scribe wrapper for a quarantined Undo batch.
    /// QuarantinedThings are DeSpawned (never destroyed) and serialized via LookMode.Deep
    /// so save/load cannot duplicate or evaporate items.
    /// </summary>
    public sealed class ScrapSlotUndoBatchScribe : IExposable
    {
        public int BatchId;
        public int CreatedTick;
        public int ExpiresAtTick;
        public float SpinChargeDelta;
        public float WeaponTagVal;
        public float ApparelTagVal;
        public float MechTechTagVal;
        public float OtherTagVal;
        public List<Thing> QuarantinedThings = new List<Thing>();

        public void ExposeData()
        {
            Scribe_Values.Look(ref BatchId, "batchId", 0);
            Scribe_Values.Look(ref CreatedTick, "createdTick", 0);
            Scribe_Values.Look(ref ExpiresAtTick, "expiresAtTick", 0);
            Scribe_Values.Look(ref SpinChargeDelta, "spinChargeDelta", 0f);
            Scribe_Values.Look(ref WeaponTagVal, "weaponTagVal", 0f);
            Scribe_Values.Look(ref ApparelTagVal, "apparelTagVal", 0f);
            Scribe_Values.Look(ref MechTechTagVal, "mechTechTagVal", 0f);
            Scribe_Values.Look(ref OtherTagVal, "otherTagVal", 0f);
            Scribe_Collections.Look(ref QuarantinedThings, "quarantinedThings", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.PostLoadInit && QuarantinedThings == null)
            {
                QuarantinedThings = new List<Thing>();
            }
        }
    }

    public sealed class Building_ScrapSlot : Building
    {
        private CompPowerTrader _powerComp;
        private readonly SpinGaugeAndTagTracker _tracker = new SpinGaugeAndTagTracker();
        private readonly UndoBufferManager<Thing> _undoBuffer = new UndoBufferManager<Thing>();
        private Zone_Stockpile _designatedInputZone;
        private int _designatedZoneId = -1;

        // Cached adjacent hopper cells to avoid per-frame allocations in GetGizmos()
        private readonly HashSet<IntVec3> _cachedHopperCells = new HashSet<IntVec3>();
        private int _hopperCacheTick = -9999;

        // Multi-tick world celebration counters (unpaused ticks)
        private int _jackpotVfxTicksRemaining;
        private int _rareShakeTicksRemaining;

        // Real-time expanding win wave ring state (animates smoothly even while game is paused)
        private float _winWaveStartRealtime = -100f;
        private float _winWaveDuration;
        private SimpleColor _winWaveColor = SimpleColor.White;
        private bool _winWaveRainbow;
        private int _winWaveRings;

        public SpinGaugeAndTagTracker Tracker => _tracker;
        public UndoBufferManager<Thing> UndoBuffer => _undoBuffer;
        public Zone_Stockpile DesignatedInputZone => ResolveDesignatedZone();

        public bool IsPowered => _powerComp == null || _powerComp.PowerOn;
        public bool IsPityGuaranteedReady => _tracker.PityGauge >= 0.9999f;

        public void StartJackpotWorldCelebration(int durationTicks = 72)
        {
            _jackpotVfxTicksRemaining = Math.Max(_jackpotVfxTicksRemaining, durationTicks);
        }

        public void StartRareWorldShake(int durationTicks = 21)
        {
            _rareShakeTicksRemaining = Math.Max(_rareShakeTicksRemaining, durationTicks);
        }

        public void TriggerWinWorldWave(SlotRewardTier tier, bool isLuckyNaturalPrism = false)
        {
            _winWaveRainbow = false;
            switch (tier)
            {
                case SlotRewardTier.PracticalSupply:
                    _winWaveColor = SimpleColor.Cyan;
                    _winWaveDuration = 0.65f;
                    _winWaveRings = 1;
                    break;
                case SlotRewardTier.TacticalRare:
                    _winWaveColor = SimpleColor.Magenta;
                    _winWaveDuration = 0.95f;
                    _winWaveRings = 2;
                    break;
                case SlotRewardTier.PrismJackpot:
                    if (isLuckyNaturalPrism)
                    {
                        _winWaveColor = SimpleColor.Yellow;
                        _winWaveRainbow = true;
                        _winWaveDuration = 1.75f;
                        _winWaveRings = 4;
                    }
                    else
                    {
                        _winWaveColor = SimpleColor.Yellow;
                        _winWaveDuration = 1.25f;
                        _winWaveRings = 2;
                    }
                    break;
                default:
                    return;
            }
            _winWaveStartRealtime = Time.realtimeSinceStartup;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            base.DrawAt(drawLoc, flip);
            float now = Time.realtimeSinceStartup;

            // 1. 100% Pity Guaranteed golden aura ring (realtimeSinceStartup -> animates even when paused)
            if (IsPityGuaranteedReady && IsPowered)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(now * 4.8f);
                float outerRadius = 1.18f + 0.14f * pulse;
                float innerRadius = 0.96f + 0.08f * (1f - pulse);
                Vector3 ringCenter = drawLoc + new Vector3(0f, 0.03f, 0f);
                GenDraw.DrawCircleOutline(ringCenter, outerRadius, SimpleColor.Yellow);
                GenDraw.DrawCircleOutline(ringCenter, innerRadius, SimpleColor.Yellow);
            }

            // 2. Tier-colored expanding win wave ring(s) (realtimeSinceStartup -> visible immediately even when paused)
            float waveElapsed = now - _winWaveStartRealtime;
            if (_winWaveDuration > 0f && waveElapsed >= 0f && waveElapsed < _winWaveDuration)
            {
                Vector3 waveCenter = drawLoc + new Vector3(0f, 0.04f, 0f);
                for (int i = 0; i < _winWaveRings; i++)
                {
                    float delay = i * 0.14f;
                    float localT = waveElapsed - delay;
                    float localDur = _winWaveDuration - delay;
                    if (localT < 0f || localDur <= 0.05f)
                        continue;

                    float u = Mathf.Clamp01(localT / localDur);
                    float eased = 1f - (1f - u) * (1f - u);
                    float radius = Mathf.Lerp(0.75f, 2.75f + i * 0.38f, eased);
                    SimpleColor ringColor = _winWaveRainbow
                        ? (i % 3 == 0 ? SimpleColor.Yellow : (i % 3 == 1 ? SimpleColor.Magenta : SimpleColor.Cyan))
                        : _winWaveColor;
                    GenDraw.DrawCircleOutline(waveCenter, radius, ringColor);
                }
            }
        }

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            _powerComp = GetComp<CompPowerTrader>();
            ResolveDesignatedZone();
            RefreshAdjacentHopperCache(force: true);
        }

        public override void TickRare()
        {
            base.TickRare();
            if (_undoBuffer.HasPendingUndo)
            {
                int currentTick = Find.TickManager?.TicksGame ?? 0;
                _undoBuffer.TickExpire(currentTick, FinalizeDestroyThing);
            }
        }

        protected override void Tick()
        {
            base.Tick();
            if (_undoBuffer.HasPendingUndo && this.IsHashIntervalTick(60))
            {
                int currentTick = Find.TickManager?.TicksGame ?? 0;
                _undoBuffer.TickExpire(currentTick, FinalizeDestroyThing);
            }

            if (_jackpotVfxTicksRemaining > 0)
            {
                _jackpotVfxTicksRemaining--;
                if (_jackpotVfxTicksRemaining % 14 == 0 && Spawned && Map != null)
                {
                    ScrapSlotVfx.PulseJackpotWorldBurst(this);
                }
            }
            else if (_rareShakeTicksRemaining > 0)
            {
                _rareShakeTicksRemaining--;
                if (_rareShakeTicksRemaining % 10 == 0 && Spawned && Map != null)
                {
                    Find.CameraDriver?.shaker?.DoShake(0.22f);
                }
            }
            else if (IsPityGuaranteedReady && IsPowered && this.IsHashIntervalTick(45) && Spawned && Map != null)
            {
                FleckMaker.ThrowLightningGlow(DrawPos, Map, 1.35f);
                FleckMaker.ThrowMicroSparks(DrawPos, Map);
            }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            // Safety: even on DestroyMode.Vanish (e.g. gravship/teleport/dev vanish) or deconstruction,
            // attempt to safely drop any quarantined Undo items back onto the map first.
            // Only destroy unplaceable items if dropping is impossible, and warn the player.
            if (_undoBuffer.HasPendingUndo)
            {
                int undroppedCount = 0;
                if (Map != null)
                {
                    IntVec3 dropCell = InteractionCell.IsValid && InteractionCell.InBounds(Map) ? InteractionCell : Position;
                    while (_undoBuffer.HasPendingUndo)
                    {
                        var res = _undoBuffer.TryUndoLatest(thing => RestoreThingToMap(thing, Map, dropCell));
                        if (res.ChargeToRevert > 0f)
                        {
                            _tracker.RevertAbsorption(res.ChargeToRevert, res.TagDeltaToRevert);
                        }

                        if (!res.BatchFullyRestored)
                        {
                            // Cannot keep buffer alive across DeSpawn if placement is impossible;
                            // finalize remaining unplaceable items and notify player.
                            undroppedCount += _undoBuffer.TotalQuarantinedItemCount;
                            _undoBuffer.FlushAllForSpin(FinalizeDestroyThing);
                            break;
                        }
                    }
                }
                else
                {
                    undroppedCount = _undoBuffer.TotalQuarantinedItemCount;
                    _undoBuffer.FlushAllForSpin(FinalizeDestroyThing);
                }

                if (undroppedCount > 0)
                {
                    Log.Warning($"[ScrapSlot] {undroppedCount} quarantined Undo item(s) could not be dropped during DeSpawn({mode}) and were finalized.");
                    Messages.Message("ScrapSlot_Undo_DeSpawnDroppedWarning".Translate(undroppedCount), MessageTypeDefOf.CautionInput, false);
                }
            }

            base.DeSpawn(mode);
        }

        public override void ExposeData()
        {
            base.ExposeData();

            float spinCharge = _tracker.SpinCharge;
            float pityGauge = _tracker.PityGauge;
            int totalSpins = _tracker.TotalSpinsExecuted;
            int totalJackpots = _tracker.TotalJackpotsWon;
            string lastJackpotLabel = _tracker.LastJackpotItemLabel ?? string.Empty;
            float wWeight = _tracker.WeaponTagWeight;
            float aWeight = _tracker.ApparelTagWeight;
            float mWeight = _tracker.MechTechTagWeight;
            float oWeight = _tracker.OtherTagWeight;
            int nextBatchId = _undoBuffer.NextBatchId;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                _designatedZoneId = _designatedInputZone != null ? _designatedInputZone.ID : -1;
            }

            Scribe_Values.Look(ref spinCharge, "spinCharge", 0f);
            Scribe_Values.Look(ref pityGauge, "pityGauge", 0f);
            Scribe_Values.Look(ref totalSpins, "totalSpinsExecuted", 0);
            Scribe_Values.Look(ref totalJackpots, "totalJackpotsWon", 0);
            Scribe_Values.Look(ref lastJackpotLabel, "lastJackpotItemLabel", string.Empty);
            Scribe_Values.Look(ref wWeight, "weaponTagWeight", 0f);
            Scribe_Values.Look(ref aWeight, "apparelTagWeight", 0f);
            Scribe_Values.Look(ref mWeight, "mechTechTagWeight", 0f);
            Scribe_Values.Look(ref oWeight, "otherTagWeight", 0f);
            Scribe_Values.Look(ref _designatedZoneId, "designatedZoneId", -1);
            Scribe_Values.Look(ref nextBatchId, "undoNextBatchId", 1);

            List<ScrapSlotUndoBatchScribe> scribeBatches = null;
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                scribeBatches = new List<ScrapSlotUndoBatchScribe>(_undoBuffer.BatchCount);
                for (int i = 0; i < _undoBuffer.Batches.Count; i++)
                {
                    var b = _undoBuffer.Batches[i];
                    scribeBatches.Add(new ScrapSlotUndoBatchScribe
                    {
                        BatchId = b.BatchId,
                        CreatedTick = b.CreatedTick,
                        ExpiresAtTick = b.ExpiresAtTick,
                        SpinChargeDelta = b.SpinChargeDelta,
                        WeaponTagVal = b.TagDelta.WeaponValue,
                        ApparelTagVal = b.TagDelta.ApparelValue,
                        MechTechTagVal = b.TagDelta.MechTechValue,
                        OtherTagVal = b.TagDelta.OtherValue,
                        QuarantinedThings = new List<Thing>(b.QuarantinedItems)
                    });
                }
            }

            Scribe_Collections.Look(ref scribeBatches, "undoBatches", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                _tracker.SpinCharge = spinCharge;
                _tracker.PityGauge = pityGauge;
                _tracker.TotalSpinsExecuted = totalSpins;
                _tracker.TotalJackpotsWon = totalJackpots;
                _tracker.LastJackpotItemLabel = lastJackpotLabel ?? string.Empty;
                _tracker.WeaponTagWeight = wWeight;
                _tracker.ApparelTagWeight = aWeight;
                _tracker.MechTechTagWeight = mWeight;
                _tracker.OtherTagWeight = oWeight;
            }

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                var restored = new List<UndoBatch<Thing>>();
                if (scribeBatches != null)
                {
                    for (int i = 0; i < scribeBatches.Count; i++)
                    {
                        var sb = scribeBatches[i];
                        if (sb == null || sb.QuarantinedThings == null) continue;
                        sb.QuarantinedThings.RemoveAll(t => t == null || t.Destroyed);
                        if (sb.QuarantinedThings.Count == 0) continue;

                        restored.Add(new UndoBatch<Thing>
                        {
                            BatchId = sb.BatchId,
                            CreatedTick = sb.CreatedTick,
                            ExpiresAtTick = sb.ExpiresAtTick,
                            SpinChargeDelta = sb.SpinChargeDelta,
                            TagDelta = new TagDelta
                            {
                                WeaponValue = sb.WeaponTagVal,
                                ApparelValue = sb.ApparelTagVal,
                                MechTechValue = sb.MechTechTagVal,
                                OtherValue = sb.OtherTagVal
                            },
                            QuarantinedItems = sb.QuarantinedThings
                        });
                    }
                }
                _undoBuffer.RestoreFromScribe(restored, nextBatchId);
            }
        }

        private Zone_Stockpile ResolveDesignatedZone()
        {
            if (_designatedInputZone != null)
            {
                if (Map != null && Map.zoneManager != null && Map.zoneManager.AllZones.Contains(_designatedInputZone))
                    return _designatedInputZone;

                _designatedInputZone = null;
                _designatedZoneId = -1;
            }

            if (_designatedZoneId >= 0 && Map?.zoneManager != null)
            {
                var zones = Map.zoneManager.AllZones;
                for (int i = 0; i < zones.Count; i++)
                {
                    if (zones[i] is Zone_Stockpile sp && sp.ID == _designatedZoneId)
                    {
                        _designatedInputZone = sp;
                        break;
                    }
                }
            }

            return _designatedInputZone;
        }

        public void SetDesignatedInputZone(Zone_Stockpile zone)
        {
            _designatedInputZone = zone;
            _designatedZoneId = zone != null ? zone.ID : -1;
        }

        private static bool IsHopperBuilding(Building building)
        {
            if (building == null || building.def == null)
                return false;

            if (string.Equals(building.def.defName, "Hopper", StringComparison.OrdinalIgnoreCase))
                return true;

            if (building.def.building != null && building.def.building.isHopper)
                return true;

            // Support modded hoppers (e.g. RimFridge/VFE/industrial hopper variants)
            if (building is Building_Storage &&
                building.def.defName.IndexOf("Hopper", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        private HashSet<IntVec3> GetAdjacentHopperCellsCached()
        {
            RefreshAdjacentHopperCache(force: false);
            return _cachedHopperCells;
        }

        private void RefreshAdjacentHopperCache(bool force)
        {
            int now = Find.TickManager?.TicksGame ?? 0;
            if (!force && now - _hopperCacheTick < 60 && now >= _hopperCacheTick)
                return;

            _hopperCacheTick = now;
            _cachedHopperCells.Clear();
            if (Map == null)
                return;

            foreach (IntVec3 adj in GenAdj.CellsAdjacentCardinal(this))
            {
                if (!adj.InBounds(Map)) continue;
                var building = adj.GetFirstBuilding(Map);
                if (IsHopperBuilding(building))
                {
                    _cachedHopperCells.Add(adj);
                }
            }
        }

        public (AbsorptionDryRunReport report, Dictionary<string, Thing> idToThing) RunDryRunScan()
        {
            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var idToThing = new Dictionary<string, Thing>();
            var snapshots = new List<ItemSafetySnapshot>();

            if (Map == null)
                return (new AbsorptionDryRunReport(), idToThing);

            RefreshAdjacentHopperCache(force: true);
            var designatedZone = ResolveDesignatedZone();
            var ctx = new RimWorldItemSnapshotBuilder.ScanContext(
                Map,
                designatedZone,
                _cachedHopperCells);

            // Designated input zone + adjacent hoppers only
            if (designatedZone != null)
            {
                var zoneCells = designatedZone.Cells;
                for (int i = 0; i < zoneCells.Count; i++)
                {
                    ScanCellIntoSnapshots(zoneCells[i], ctx, snapshots, idToThing);
                }
            }

            foreach (var hc in _cachedHopperCells)
            {
                ScanCellIntoSnapshots(hc, ctx, snapshots, idToThing);
            }

            var report = ItemSafetyEvaluator.EvaluateBatch(snapshots, config);
            return (report, idToThing);
        }

        private void ScanCellIntoSnapshots(
            IntVec3 cell,
            RimWorldItemSnapshotBuilder.ScanContext ctx,
            List<ItemSafetySnapshot> snapshots,
            Dictionary<string, Thing> idToThing)
        {
            var things = Map.thingGrid.ThingsListAtFast(cell);
            for (int i = 0; i < things.Count; i++)
            {
                var thing = things[i];
                if (thing == null || thing.def.category != ThingCategory.Item)
                    continue;

                if (idToThing.ContainsKey(thing.ThingID))
                    continue;

                var snap = RimWorldItemSnapshotBuilder.BuildSnapshot(thing, ctx);
                if (snap != null)
                {
                    idToThing[thing.ThingID] = thing;
                    snapshots.Add(snap);
                }
            }
        }

        /// <summary>
        /// Re-validates every Thing right at confirmation time (fresh BuildSnapshot + Evaluate)
        /// so items that became Forbidden, moved out of range/zone, received quest tags, or changed stack
        /// size since the Dry-Run scan are safely excluded and charged by current live value.
        /// </summary>
        public void ExecuteConfirmedAbsorption(AbsorptionDryRunReport report, Dictionary<string, Thing> idToThing)
        {
            if (report == null || report.EligibleItems.Count == 0 || Map == null)
                return;

            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            RefreshAdjacentHopperCache(force: true);
            var designatedZone = ResolveDesignatedZone();
            var freshCtx = new RimWorldItemSnapshotBuilder.ScanContext(
                Map,
                designatedZone,
                _cachedHopperCells);

            var quarantined = new List<Thing>(report.EligibleItems.Count);
            var tagDelta = new TagDelta();
            float actualMarketValue = 0f;
            int skippedOnRevalidate = 0;

            for (int i = 0; i < report.EligibleItems.Count; i++)
            {
                var staleSnap = report.EligibleItems[i];
                if (!idToThing.TryGetValue(staleSnap.ItemId, out var thing))
                    continue;

                if (thing == null || thing.Destroyed || !thing.Spawned || thing.Map != Map)
                {
                    skippedOnRevalidate++;
                    continue;
                }

                var freshSnap = RimWorldItemSnapshotBuilder.BuildSnapshot(thing, freshCtx);
                if (ItemSafetyEvaluator.Evaluate(freshSnap, config) != SafetyRejectReason.Allowed)
                {
                    skippedOnRevalidate++;
                    continue;
                }

                // Single-owner handoff: DeSpawn from map without destroying, move into Undo quarantine buffer
                thing.DeSpawn(DestroyMode.Vanish);
                quarantined.Add(thing);

                actualMarketValue += freshSnap.TotalMarketValue;
                tagDelta.Add(freshSnap.TagCategory, freshSnap.TotalMarketValue);
            }

            if (quarantined.Count == 0)
            {
                if (skippedOnRevalidate > 0)
                {
                    Messages.Message("ScrapSlot_DryRun_Empty".Translate(), this, MessageTypeDefOf.RejectInput, false);
                }
                return;
            }

            float actualChargeDelta = actualMarketValue / Math.Max(1f, config.MarketValuePerSpin);
            int currentTick = Find.TickManager?.TicksGame ?? 0;

            _undoBuffer.EnqueueBatch(
                quarantined,
                actualChargeDelta,
                tagDelta,
                currentTick,
                config.UndoTimeoutSeconds,
                config.MaxUndoBatches,
                FinalizeDestroyThing);

            _tracker.AddAbsorption(actualChargeDelta, tagDelta);
            ScrapSlotVfx.PlayStop(0.95f);
            FleckMaker.ThrowMicroSparks(DrawPos, Map);
        }

        public void ExecuteUndoLatest()
        {
            if (!_undoBuffer.HasPendingUndo || Map == null)
                return;

            IntVec3 dropCell = InteractionCell.IsValid && InteractionCell.InBounds(Map) ? InteractionCell : Position;
            var res = _undoBuffer.TryUndoLatest(thing => RestoreThingToMap(thing, Map, dropCell));

            if (res.ChargeToRevert > 0f)
            {
                _tracker.RevertAbsorption(res.ChargeToRevert, res.TagDeltaToRevert);
            }

            if (res.FailedCount > 0)
            {
                Messages.Message(
                    "ScrapSlot_Undo_DropFailedRetry".Translate(res.FailedCount),
                    this,
                    MessageTypeDefOf.RejectInput,
                    false);
            }
            else if (res.RestoredCount > 0)
            {
                ScrapSlotVfx.PlayTick(1.15f);
            }
        }

        /// <summary>
        /// Finalizes any pending Undo batches before spinning so absorbed items cannot be double-dipped.
        /// </summary>
        public void FinalizePendingUndoBeforeSpin()
        {
            if (_undoBuffer.HasPendingUndo)
            {
                _undoBuffer.FlushAllForSpin(FinalizeDestroyThing);
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos())
                yield return g;

            var config = ScrapSlotMod.Settings?.ToConfig() ?? new ScrapSlotConfig();
            var designatedZone = ResolveDesignatedZone();
            bool hasInputTarget = designatedZone != null || GetAdjacentHopperCellsCached().Count > 0;

            // 1. Absorb Scrap Gizmo
            var absorbCmd = new Command_Action
            {
                defaultLabel = "ScrapSlot_Gizmo_Absorb".Translate(),
                defaultDesc = "ScrapSlot_Gizmo_AbsorbDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/ScrapSlot/Icon_Scrap", false) ?? BaseContent.BadTex,
                action = () =>
                {
                    var (report, idToThing) = RunDryRunScan();
                    if (report.EligibleItems.Count == 0)
                    {
                        Messages.Message("ScrapSlot_DryRun_Empty".Translate(), this, MessageTypeDefOf.RejectInput, false);
                        return;
                    }

                    if (config.SkipDryRunConfirmation)
                    {
                        ExecuteConfirmedAbsorption(report, idToThing);
                    }
                    else
                    {
                        Find.WindowStack.Add(new Dialog_AbsorbDryRun(this, report, idToThing));
                    }
                }
            };
            if (!IsPowered)
                absorbCmd.Disable("ScrapSlot_Gizmo_NoPower".Translate());
            else if (!hasInputTarget)
                absorbCmd.Disable("ScrapSlot_Gizmo_NoZone".Translate());
            yield return absorbCmd;

            // 2. Open 3x1 Slot UI Gizmo
            var openSlotCmd = new Command_Action
            {
                defaultLabel = "ScrapSlot_Gizmo_OpenSlot".Translate(),
                defaultDesc = "ScrapSlot_Gizmo_OpenSlotDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/ScrapSlot/Icon_Prism", false) ?? BaseContent.BadTex,
                action = () => Find.WindowStack.Add(new Dialog_ScrapSlotMachine(this))
            };
            if (!IsPowered)
                openSlotCmd.Disable("ScrapSlot_Gizmo_NoPower".Translate());
            yield return openSlotCmd;

            // 3. Link Designated Input Zone Gizmo
            yield return new Command_Action
            {
                defaultLabel = "ScrapSlot_Gizmo_SelectZone".Translate(),
                defaultDesc = "ScrapSlot_Gizmo_SelectZoneDesc".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Designators/ZoneCreate_Stockpile", false) ?? BaseContent.BadTex,
                action = OpenZoneSelectionMenu
            };

            // 4. Undo Last Absorb Gizmo (shown whenever Undo quarantine buffer is non-empty)
            if (_undoBuffer.HasPendingUndo)
            {
                int count = _undoBuffer.Batches[_undoBuffer.BatchCount - 1].QuarantinedItems.Count;
                yield return new Command_Action
                {
                    defaultLabel = "ScrapSlot_Gizmo_Undo".Translate(count),
                    defaultDesc = "ScrapSlot_Gizmo_UndoDesc".Translate(),
                    icon = ContentFinder<Texture2D>.Get("UI/Buttons/Rename", false) ?? BaseContent.BadTex,
                    action = ExecuteUndoLatest
                };
            }
        }

        private void OpenZoneSelectionMenu()
        {
            if (Map?.zoneManager == null)
                return;

            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption("ScrapSlot_Inspect_ZoneNone".Translate(), () => SetDesignatedInputZone(null))
            };

            var zones = Map.zoneManager.AllZones;
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i] is Zone_Stockpile sp)
                {
                    var captured = sp;
                    options.Add(new FloatMenuOption(captured.label, () => SetDesignatedInputZone(captured)));
                }
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        public override string GetInspectString()
        {
            var sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!string.IsNullOrEmpty(baseStr))
            {
                sb.AppendLine(baseStr);
            }

            sb.AppendLine("ScrapSlot_Inspect_Charge".Translate((_tracker.SpinCharge * 100f).ToString("F0") + "%", _tracker.AvailableSpins));
            sb.AppendLine("ScrapSlot_Inspect_Pity".Translate((_tracker.PityGauge * 100f).ToString("F1") + "%"));

            var zone = ResolveDesignatedZone();
            sb.AppendLine("ScrapSlot_Inspect_Zone".Translate(zone != null ? zone.label : "ScrapSlot_Inspect_ZoneNone".Translate().ToString()));

            var (w, a, m, o) = _tracker.GetTagRatios();
            sb.AppendLine("ScrapSlot_Inspect_TagBias".Translate(
                Mathf.RoundToInt(w * 100f),
                Mathf.RoundToInt(a * 100f),
                Mathf.RoundToInt(m * 100f),
                Mathf.RoundToInt(o * 100f)));

            if (_undoBuffer.HasPendingUndo)
            {
                int currentTick = Find.TickManager?.TicksGame ?? 0;
                int secs = _undoBuffer.GetRemainingSecondsForLatest(currentTick);
                if (secs < 0)
                {
                    sb.Append("ScrapSlot_Inspect_UndoPendingUntilSpin".Translate(_undoBuffer.BatchCount, _undoBuffer.TotalQuarantinedItemCount));
                }
                else
                {
                    sb.Append("ScrapSlot_Inspect_UndoPending".Translate(_undoBuffer.BatchCount, _undoBuffer.TotalQuarantinedItemCount, secs));
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static void FinalizeDestroyThing(Thing thing)
        {
            if (thing != null && !thing.Destroyed)
            {
                thing.Destroy(DestroyMode.Vanish);
            }
        }

        /// <summary>
        /// Places a quarantined Thing back onto the map with nearby standable cell fallback.
        /// Returns false if placement fails so UndoBufferManager preserves the item and charge.
        /// </summary>
        private static bool RestoreThingToMap(Thing thing, Map map, IntVec3 dropCell)
        {
            if (thing == null || thing.Destroyed || map == null)
                return false;

            IntVec3 safeCell = dropCell.IsValid && dropCell.InBounds(map) ? dropCell : map.Center;
            if (GenPlace.TryPlaceThing(thing, safeCell, map, ThingPlaceMode.Near))
                return true;

            if (CellFinder.TryFindRandomCellNear(safeCell, map, 8, c => c.Standable(map) && !c.Fogged(map), out IntVec3 fallbackCell) &&
                GenPlace.TryPlaceThing(thing, fallbackCell, map, ThingPlaceMode.Near))
            {
                return true;
            }

            return false;
        }
    }
}
