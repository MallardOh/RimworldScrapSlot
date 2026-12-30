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

        public static void TriggerWorldFeedback(Building_ScrapSlot machine, SpinOutcome outcome, Thing spawnedReward)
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
                    FleckMaker.ThrowMicroSparks(drawPos, map);
                    FleckMaker.ThrowSmoke(drawPos, map, 1.0f);
                    PlayTick(0.85f);
                    break;

                case SlotRewardTier.PracticalSupply:
                    FleckMaker.ThrowDustPuffThick(dropPos, map, 1.2f, Color.white);
                    PlayStop(1.05f);
                    break;

                case SlotRewardTier.TacticalRare:
                    FleckMaker.ThrowLightningGlow(dropPos, map, 1.8f);
                    FleckMaker.ThrowMicroSparks(dropPos, map);
                    FleckMaker.ThrowMicroSparks(drawPos, map);
                    PlayStop(1.25f);
                    break;

                case SlotRewardTier.PrismJackpot:
                    // Multi-beam gold & rainbow light columns + spark/fire bursts + ~1.2s camera micro-shake
                    SpawnPrismLightColumns(drawPos, dropPos, map);
                    machine.StartJackpotWorldCelebration(72); // ~1.2s at 60 TPS
                    Find.CameraDriver?.shaker?.DoShake(0.55f);
                    PlayJackpot();

                    string rewardLabel = spawnedReward != null
                        ? spawnedReward.LabelCap
                        : (outcome.RewardDef?.Label ?? "ScrapSlot_UI_DefaultPrismReward".Translate().ToString());

                    int bonusCount = outcome.BonusDrops != null ? outcome.BonusDrops.Count : 0;
                    string bannerMsg = bonusCount > 0
                        ? "ScrapSlot_Jackpot_BannerBundle".Translate(rewardLabel, bonusCount).ToString()
                        : "ScrapSlot_Jackpot_Banner".Translate(rewardLabel).ToString();

                    Messages.Message(
                        bannerMsg,
                        new LookTargets(dropCell, map),
                        MessageTypeDefOf.PositiveEvent,
                        historical: true);
                    break;
            }
        }

        private static void SpawnPrismLightColumns(Vector3 machinePos, Vector3 dropPos, Map map)
        {
            // Stacked vertical glow + sparks simulating gold/rainbow light columns above the machine & reward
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
