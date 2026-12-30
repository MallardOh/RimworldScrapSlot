using System;

namespace ScrapSlot.Core
{
    /// <summary>
    /// Pure configuration model shared between RimWorld ModSettings and unit tests.
    /// </summary>
    public sealed class ScrapSlotConfig
    {
        public float MarketValuePerSpin { get; set; } = 500f;
        public float ExpectedValueCompression { get; set; } = 0.50f; // 40% - 60%
        public float PityGainPerMiss { get; set; } = 0.075f;         // 5% - 10%
        public int AbsorptionRadius { get; set; } = 12;
        public bool DesignatedZoneOnly { get; set; } = true;
        public bool StrictFilterInDesignatedZone { get; set; } = false;
        public bool ProtectArchotechAndSerumsInDesignatedZone { get; set; } = true;
        public bool AllowMechanoidCorpsesInDesignatedZone { get; set; } = true;
        public bool AllowEnemyBiocodedInDesignatedZone { get; set; } = true;
        public bool ProtectHomeNormalStockpiles { get; set; } = true; // Protect Normal+ stockpiles in Home Area
        public bool UseDefaultJunkFilter { get; set; } = true;
        public bool SkipDryRunConfirmation { get; set; } = false;    // Default OFF (Dry-Run ON)
        /// <summary>
        /// Undo quarantine timeout in seconds. 0 means keep until next spin (no timer expiry).
        /// Default 30s so 3x-4x game speed does not expire the buffer too quickly.
        /// </summary>
        public int UndoTimeoutSeconds { get; set; } = 30;
        public int MaxUndoBatches { get; set; } = 2;                 // 1 - 2 batches

        public void Clamp()
        {
            MarketValuePerSpin = Math.Clamp(MarketValuePerSpin, 100f, 5000f);
            ExpectedValueCompression = Math.Clamp(ExpectedValueCompression, 0.40f, 0.60f);
            PityGainPerMiss = Math.Clamp(PityGainPerMiss, 0.05f, 0.10f);
            AbsorptionRadius = Math.Clamp(AbsorptionRadius, 3, 35);
            UndoTimeoutSeconds = UndoTimeoutSeconds <= 0 ? 0 : Math.Clamp(UndoTimeoutSeconds, 10, 120);
            MaxUndoBatches = Math.Clamp(MaxUndoBatches, 1, 2);
        }
    }
}
