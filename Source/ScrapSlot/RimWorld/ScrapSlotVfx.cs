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

        public static void PlayJackpot()
        {
            if (ScrapSlotDefOf.ScrapSlot_Jackpot == null)
                return;

            ScrapSlotDefOf.ScrapSlot_Jackpot.PlayOneShotOnCamera();
        }

        public static void TriggerWorldFeedback(Building_ScrapSlot machine, SpinOutcome outcome, Thing spawnedReward)
        {
            if (machine == null || !machine.Spawned || machine.Map == null || outcome == null)
                return;

            Map map = machine.Map;
            Vector3 drawPos = machine.DrawPos;
            IntVec3 dropCell = machine.InteractionCell.IsValid ? machine.InteractionCell : machine.Position;

            switch (outcome.Tier)
            {
                case SlotRewardTier.Miss:
                    FleckMaker.ThrowMicroSparks(drawPos, map);
                    FleckMaker.ThrowSmoke(drawPos, map, 1.0f);
                    PlayTick(0.85f);
                    break;

                case SlotRewardTier.PracticalSupply:
                    FleckMaker.ThrowDustPuffThick(dropCell.ToVector3Shifted(), map, 1.2f, Color.white);
                    PlayStop(1.05f);
                    break;

                case SlotRewardTier.TacticalRare:
                    FleckMaker.ThrowLightningGlow(dropCell.ToVector3Shifted(), map, 1.6f);
                    FleckMaker.ThrowMicroSparks(dropCell.ToVector3Shifted(), map);
                    PlayStop(1.25f);
                    break;

                case SlotRewardTier.PrismJackpot:
                    FleckMaker.ThrowLightningGlow(drawPos, map, 2.8f);
                    FleckMaker.ThrowLightningGlow(dropCell.ToVector3Shifted(), map, 2.4f);
                    FleckMaker.ThrowFireGlow(dropCell.ToVector3Shifted(), map, 2.0f);
                    Find.CameraDriver?.shaker?.DoShake(0.85f);
                    PlayJackpot();

                    string rewardLabel = spawnedReward != null
                        ? spawnedReward.LabelCap
                        : (outcome.RewardDef?.Label ?? "Prism Reward");

                    Messages.Message(
                        "ScrapSlot_Jackpot_Banner".Translate(rewardLabel),
                        new LookTargets(dropCell, map),
                        MessageTypeDefOf.PositiveEvent,
                        historical: true);
                    break;
            }
        }
    }
}
