using System;

namespace ScrapSlot.Core
{
    /// <summary>
    /// Pure configuration model shared between RimWorld ModSettings and unit tests.
    /// Designated input zone + adjacent hopper only (radius mode removed for safety & simplicity).
    /// </summary>
    public sealed class ScrapSlotConfig
    {
        public float MarketValuePerSpin { get; set; } = 1000f;
        public float ExpectedValueCompression { get; set; } = 0.50f; // 40% - 60%
        public bool StrictFilterInDesignatedZone { get; set; } = false;
        public bool ProtectArchotechAndSerumsInDesignatedZone { get; set; } = true;
        public bool AllowMechanoidCorpsesInDesignatedZone { get; set; } = true;
        public bool AllowEnemyBiocodedInDesignatedZone { get; set; } = true;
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
            UndoTimeoutSeconds = UndoTimeoutSeconds <= 0 ? 0 : Math.Clamp(UndoTimeoutSeconds, 10, 120);
            MaxUndoBatches = Math.Clamp(MaxUndoBatches, 1, 2);
        }
    }
}
