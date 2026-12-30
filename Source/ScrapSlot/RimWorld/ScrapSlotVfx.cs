using System.Collections.Generic;
using RimWorld;
using ScrapSlot.Core;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace ScrapSlot
{
    /// <summary>
    /// Handles all ScrapSlot SFX playback and jackpot message/LookTargets notifications.
    /// Visual aura & celebration effects are rendered directly on Dialog_ScrapSlotMachine so they work
    /// identically while paused or unpaused without world-tile Fleck clutter.
    /// </summary>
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

        public static void TriggerWorldFeedback(Building_ScrapSlot machine, SpinOutcome outcome, IReadOnlyList<Thing> spawnedRewards)
        {
            if (outcome == null)
                return;

            switch (outcome.Tier)
            {
                case SlotRewardTier.Miss:
                    PlayStop(0.88f);
                    break;

                case SlotRewardTier.PracticalSupply:
                    PlaySupplyWin();
                    break;

                case SlotRewardTier.TacticalRare:
                    PlayRareWin();
                    break;

                case SlotRewardTier.PrismJackpot:
                    PlayJackpot();

                    bool isLuckyNatural = outcome.IsNaturalLuckyPrism;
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

                    IntVec3 fallbackCell = (machine != null && machine.InteractionCell.IsValid) ? machine.InteractionCell : (machine?.Position ?? IntVec3.Invalid);
                    LookTargets targets = BuildDropLookTargets(spawnedRewards, fallbackCell, machine?.Map);
                    Messages.Message(
                        bannerMsg,
                        targets,
                        MessageTypeDefOf.PositiveEvent,
                        historical: true);
                    break;
            }
        }

        public static string BuildBonusNamesText(SpinOutcome outcome, IReadOnlyList<Thing> spawnedRewards)
        {
            var names = new List<string>();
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

        private static LookTargets BuildDropLookTargets(IReadOnlyList<Thing> spawnedRewards, IntVec3 fallbackCell, Map map)
        {
            if (spawnedRewards != null && spawnedRewards.Count > 0)
            {
                var list = new List<Thing>(spawnedRewards.Count);
                for (int i = 0; i < spawnedRewards.Count; i++)
                {
                    if (spawnedRewards[i] != null && !spawnedRewards[i].Destroyed)
                        list.Add(spawnedRewards[i]);
                }
                if (list.Count > 0)
                    return new LookTargets(list);
            }
            return (map != null && fallbackCell.IsValid) ? new LookTargets(fallbackCell, map) : LookTargets.Invalid;
        }
    }
}
