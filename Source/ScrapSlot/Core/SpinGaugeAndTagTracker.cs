using System;
using System.Collections.Generic;

namespace ScrapSlot.Core
{
    public sealed class TagDelta
    {
        public float WeaponValue { get; set; }
        public float ApparelValue { get; set; }
        public float MechTechValue { get; set; }
        public float OtherValue { get; set; }

        public void Add(ScrapTagCategory category, float value)
        {
            if (value <= 0f) return;
            switch (category)
            {
                case ScrapTagCategory.Weapon: WeaponValue += value; break;
                case ScrapTagCategory.Apparel: ApparelValue += value; break;
                case ScrapTagCategory.MechTech: MechTechValue += value; break;
                default: OtherValue += value; break;
            }
        }
    }

    /// <summary>
    /// Tracks spin gauge (1.0 = 1 spin), pity gauge (0.0..1.0), lifetime spin stats,
    /// and absorbed tag ratios (Weapon / Apparel / MechTech / Other) for reward weighting.
    /// </summary>
    public sealed class SpinGaugeAndTagTracker
    {
        public float SpinCharge { get; set; }
        public float PityGauge { get; set; }
        public int TotalSpinsExecuted { get; set; }
        public int TotalJackpotsWon { get; set; }
        public string LastJackpotItemLabel { get; set; } = string.Empty;

        public float WeaponTagWeight { get; set; }
        public float ApparelTagWeight { get; set; }
        public float MechTechTagWeight { get; set; }
        public float OtherTagWeight { get; set; }

        public int AvailableSpins => (int)Math.Floor(SpinCharge + 1e-5f);

        public void AddAbsorption(float spinChargeDelta, TagDelta tags)
        {
            if (spinChargeDelta > 0f)
                SpinCharge += spinChargeDelta;

            if (tags != null)
            {
                WeaponTagWeight += tags.WeaponValue;
                ApparelTagWeight += tags.ApparelValue;
                MechTechTagWeight += tags.MechTechValue;
                OtherTagWeight += tags.OtherValue;
            }
        }

        public void RevertAbsorption(float spinChargeDelta, TagDelta tags)
        {
            SpinCharge = Math.Max(0f, SpinCharge - Math.Max(0f, spinChargeDelta));
            if (tags != null)
            {
                WeaponTagWeight = Math.Max(0f, WeaponTagWeight - tags.WeaponValue);
                ApparelTagWeight = Math.Max(0f, ApparelTagWeight - tags.ApparelValue);
                MechTechTagWeight = Math.Max(0f, MechTechTagWeight - tags.MechTechValue);
                OtherTagWeight = Math.Max(0f, OtherTagWeight - tags.OtherValue);
            }
        }

        public bool TryConsumeSpins(int count)
        {
            if (count <= 0 || AvailableSpins < count)
                return false;

            SpinCharge = Math.Max(0f, SpinCharge - count);
            TotalSpinsExecuted += count;
            return true;
        }

        public void AddPity(float amount)
        {
            if (amount <= 0f) return;
            PityGauge = Math.Clamp(PityGauge + amount, 0f, 1f);
        }

        public void ResetPity()
        {
            PityGauge = 0f;
            TotalJackpotsWon++;
        }

        public void RecordNaturalJackpotPreservingPity()
        {
            TotalJackpotsWon++;
        }

        /// <summary>
        /// Returns normalized ratios [0..1] for UI display.
        /// </summary>
        public (float weapon, float apparel, float mechTech, float other) GetTagRatios()
        {
            float sum = WeaponTagWeight + ApparelTagWeight + MechTechTagWeight + OtherTagWeight;
            if (sum <= 1e-5f)
                return (0.25f, 0.25f, 0.25f, 0.25f);

            return (
                WeaponTagWeight / sum,
                ApparelTagWeight / sum,
                MechTechTagWeight / sum,
                OtherTagWeight / sum
            );
        }

        /// <summary>
        /// Spec: dominant absorbed input category grants x2 weight bias on Tactical Rare / Prism rolls.
        /// </summary>
        public Dictionary<ScrapTagCategory, float> GetRewardCategoryMultipliers()
        {
            var result = new Dictionary<ScrapTagCategory, float>
            {
                [ScrapTagCategory.Weapon] = 1f,
                [ScrapTagCategory.Apparel] = 1f,
                [ScrapTagCategory.MechTech] = 1f,
                [ScrapTagCategory.Other] = 1f
            };

            var (w, a, m, _) = GetTagRatios();
            float sum = WeaponTagWeight + ApparelTagWeight + MechTechTagWeight + OtherTagWeight;
            if (sum <= 1e-5f)
                return result;

            // Dominant category (>= 35% share and strictly highest among the 3 targeted categories) gets x2.0
            if (w >= 0.35f && w >= a && w >= m)
                result[ScrapTagCategory.Weapon] = 2.0f;
            else if (a >= 0.35f && a >= w && a >= m)
                result[ScrapTagCategory.Apparel] = 2.0f;
            else if (m >= 0.35f && m >= w && m >= a)
                result[ScrapTagCategory.MechTech] = 2.0f;

            return result;
        }
    }
}
