using RimWorld;
using ScrapSlot.Core;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ScrapSlot
{
    public static class ScrapSlotVfx
    {
        public static void PlayTick(float pitchFactor = 1f)
        {
            if (ScrapSlotDefOf.ScrapSlot_ReelTick == null)
                return;

            var info = SoundInfo.OnCamera();
            info.pitchFactor = Mathf.Clamp(pitchFactor, 0.7f, 1.8f);
            ScrapSlotDefOf.ScrapSlot_ReelTick.PlayOneShot(info);
        }

        public static void PlayStop(float pitchFactor = 1f)
        {
            if (ScrapSlotDefOf.ScrapSlot_ReelStop == null)
                return;

            var info = SoundInfo.OnCamera();
            info.pitchFactor = Mathf.Clamp(pitchFactor, 0.8f, 1.5f);
            ScrapSlotDefOf.ScrapSlot_ReelStop.PlayOneShot(info);
        }

        public static void PlayTension()
        {
            if (ScrapSlotDefOf.ScrapSlot_ReelTension == null)
                return;

            ScrapSlotDefOf.ScrapSlot_ReelTension.PlayOneShotOnCamera();
        }

        public static void PlaySupplyWin()
        {
            if (ScrapSlotDefOf.ScrapSlot_SupplyWin == null)
                return;

            ScrapSlotDefOf.ScrapSlot_SupplyWin.PlayOneShotOnCamera();
        }

        public static void PlayRareWin()
        {
            if (ScrapSlotDefOf.ScrapSlot_RareWin == null)
                return;

            ScrapSlotDefOf.ScrapSlot_RareWin.PlayOneShotOnCamera();
        }

        public static void PlayJackpot()
        {
            if (ScrapSlotDefOf.ScrapSlot_Jackpot == null)
                return;

            ScrapSlotDefOf.ScrapSlot_Jackpot.PlayOneShotOnCamera();
        }

        /// <summary>
        /// Periodic burst invoked by Building_ScrapSlot.Tick() over ~1.2s (72 ticks) during Prism Jackpot.
        /// </summary>
        public static void PulseJackpotWorldBurst(Building_ScrapSlot machine)
        {
            if (machine == null || !machine.Spawned || machine.Map == null)
                return;

            Map map = machine.Map;
            Vector3 center = machine.DrawPos;
            Vector3 offset = new Vector3(Rand.Range(-0.9f, 0.9f), 0f, Rand.Range(-0.9f, 0.9f));

            FleckMaker.ThrowMicroSparks(center + offset, map);
            FleckMaker.ThrowLightningGlow(center + offset * 0.5f, map, Rand.Range(1.6f, 2.4f));
            FleckMaker.ThrowFireGlow(center - offset * 0.5f, map, Rand.Range(1.4f, 2.0f));
            Find.CameraDriver?.shaker?.DoShake(0.32f);
        }

        public static void TriggerWorldFeedback(Building_ScrapSlot machine, SpinOutcome outcome, System.Collections.Generic.IReadOnlyList<Thing> spawnedRewards)
        {
            if (machine == null || !machine.Spawned || machine.Map == null || outcome == null)
                return;

            Map map = machine.Map;
            Vector3 drawPos = machine.DrawPos;
            IntVec3 dropCell = machine.InteractionCell.IsValid ? machine.InteractionCell : machine.Position;
            Vector3 dropPos = dropCell.ToVector3Shifted();

            switch (outcome.Tier)
            {
                case SlotRewardTier.Miss:
                    // Subdued miss feedback: soft smoke + muted reel_stop only
                    FleckMaker.ThrowSmoke(drawPos, map, 0.9f);
                    PlayStop(0.88f);
                    break;

                case SlotRewardTier.PracticalSupply:
                    // Crisp teal wave ring (works even while paused) + light sparkles in front of machine + coin chime
                    machine.TriggerWinWorldWave(SlotRewardTier.PracticalSupply);
                    FleckMaker.ThrowDustPuffThick(dropPos, map, 1.15f, new Color(0.55f, 0.95f, 0.95f));
                    FleckMaker.ThrowMicroSparks(dropPos, map);
                    FleckMaker.ThrowLightningGlow(dropPos, map, 1.15f);
                    PlaySupplyWin();
                    break;

                case SlotRewardTier.TacticalRare:
                    // Magenta/blue wave rings (works even while paused) + short vertical light column + 0.35s micro shake + rare synth chime
                    machine.TriggerWinWorldWave(SlotRewardTier.TacticalRare);
                    SpawnRareLightColumn(drawPos, dropPos, map);
                    machine.StartRareWorldShake(21); // ~0.35s at 60 TPS
                    Find.CameraDriver?.shaker?.DoShake(0.28f);
                    PlayRareWin();
                    break;

                case SlotRewardTier.PrismJackpot:
                    bool isLuckyNatural = outcome.IsNaturalLuckyPrism;
                    machine.TriggerWinWorldWave(SlotRewardTier.PrismJackpot, isLuckyNatural);
                    SpawnPrismLightColumns(drawPos, dropPos, map);
                    machine.StartJackpotWorldCelebration(isLuckyNatural ? 96 : 66);
                    Find.CameraDriver?.shaker?.DoShake(isLuckyNatural ? 0.68f : 0.48f);
                    PlayJackpot();

                    string rewardLabel = (spawnedRewards != null && spawnedRewards.Count > 0 && spawnedRewards[0] != null)
                        ? spawnedRewards[0].LabelCap.ToString()
                        : (outcome.RewardDef?.Label ?? "ScrapSlot_UI_DefaultPrismReward".Translate().ToString());

                    string bonusNames = BuildBonusNamesText(outcome, spawnedRewards);
                    string bannerMsg;
                    if (isLuckyNatural)
                    {
                        bannerMsg = !string.IsNullOrEmpty(bonusNames)
                            ? "ScrapSlot_Jackpot_LuckyBannerBundleNames".Translate(rewardLabel, bonusNames).ToString()
                            : "ScrapSlot_Jackpot_LuckyBanner".Translate(rewardLabel).ToString();
                    }
                    else
                    {
                        bannerMsg = !string.IsNullOrEmpty(bonusNames)
                            ? "ScrapSlot_Jackpot_PityBannerBundleNames".Translate(rewardLabel, bonusNames).ToString()
                            : "ScrapSlot_Jackpot_Banner".Translate(rewardLabel).ToString();
                    }

                    LookTargets targets = BuildDropLookTargets(spawnedRewards, dropCell, map);
                    Messages.Message(
                        bannerMsg,
                        targets,
                        MessageTypeDefOf.PositiveEvent,
                        historical: true);
                    break;
            }
        }

        public static string BuildBonusNamesText(SpinOutcome outcome, System.Collections.Generic.IReadOnlyList<Thing> spawnedRewards)
        {
            var names = new System.Collections.Generic.List<string>();
            if (spawnedRewards != null && spawnedRewards.Count > 1)
            {
                for (int i = 1; i < spawnedRewards.Count; i++)
                {
                    if (spawnedRewards[i] != null)
                        names.Add(spawnedRewards[i].LabelCap.ToString());
                }
            }
            else if (outcome?.BonusDrops != null && outcome.BonusDrops.Count > 0)
            {
                for (int i = 0; i < outcome.BonusDrops.Count; i++)
                {
                    var b = outcome.BonusDrops[i];
                    if (b?.RewardDef == null) continue;
                    var def = RimWorldDefPoolBuilder.ResolveThingDef(b.RewardDef.DefName);
                    names.Add(def != null ? def.LabelCap.ToString() : b.RewardDef.Label);
                }
            }

            return names.Count > 0 ? string.Join(", ", names) : string.Empty;
        }

        private static LookTargets BuildDropLookTargets(System.Collections.Generic.IReadOnlyList<Thing> spawnedRewards, IntVec3 fallbackCell, Map map)
        {
            if (spawnedRewards != null && spawnedRewards.Count > 0)
            {
                var list = new System.Collections.Generic.List<Thing>(spawnedRewards.Count);
                for (int i = 0; i < spawnedRewards.Count; i++)
                {
                    if (spawnedRewards[i] != null && !spawnedRewards[i].Destroyed)
                        list.Add(spawnedRewards[i]);
                }
                if (list.Count > 0)
                    return new LookTargets(list);
            }
            return new LookTargets(fallbackCell, map);
        }

        private static void SpawnRareLightColumn(Vector3 machinePos, Vector3 dropPos, Map map)
        {
            for (int i = 0; i < 2; i++)
            {
                Vector3 beamPos = dropPos + new Vector3(0f, 0f, i * 0.40f);
                FleckMaker.ThrowLightningGlow(beamPos, map, 1.9f - i * 0.25f);
                FleckMaker.ThrowMicroSparks(beamPos, map);
            }
            FleckMaker.ThrowMicroSparks(machinePos, map);
        }

        private static void SpawnPrismLightColumns(Vector3 machinePos, Vector3 dropPos, Map map)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector3 beamPos = machinePos + new Vector3(0f, 0f, i * 0.45f);
                FleckMaker.ThrowLightningGlow(beamPos, map, 2.6f - i * 0.25f);
                FleckMaker.ThrowFireGlow(beamPos, map, 2.2f - i * 0.2f);
                FleckMaker.ThrowMicroSparks(beamPos, map);
            }

            FleckMaker.ThrowLightningGlow(dropPos, map, 2.6f);
            FleckMaker.ThrowFireGlow(dropPos, map, 2.2f);
            FleckMaker.ThrowMicroSparks(dropPos, map);
            FleckMaker.ThrowMicroSparks(machinePos + new Vector3(-0.7f, 0f, 0.3f), map);
            FleckMaker.ThrowMicroSparks(machinePos + new Vector3(0.7f, 0f, 0.3f), map);
        }
    }
}
