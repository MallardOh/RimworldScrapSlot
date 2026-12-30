using System;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    public sealed class ScrapSlotSettings : ModSettings
    {
        public float MarketValuePerSpin = 500f;
        public float ExpectedValueCompression = 0.50f;
        public float PityGainPerMiss = 0.075f;
        public int AbsorptionRadius = 12;
        public bool DesignatedZoneOnly = true;
        public bool StrictFilterInDesignatedZone = false;
        public bool ProtectArchotechAndSerumsInDesignatedZone = true;
        public bool AllowMechanoidCorpsesInDesignatedZone = true;
        public bool AllowEnemyBiocodedInDesignatedZone = true;
        public bool ProtectHomeNormalStockpiles = true;
        public bool UseDefaultJunkFilter = true;
        public bool SkipDryRunConfirmation = false;
        /// <summary>
        /// 0 = keep until next spin; 10..120 = timer in seconds (default 30s for 3x-4x speed comfort).
        /// </summary>
        public int UndoTimeoutSeconds = 30;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref MarketValuePerSpin, "marketValuePerSpin", 500f);
            Scribe_Values.Look(ref ExpectedValueCompression, "expectedValueCompression", 0.50f);
            Scribe_Values.Look(ref PityGainPerMiss, "pityGainPerMiss", 0.075f);
            Scribe_Values.Look(ref AbsorptionRadius, "absorptionRadius", 12);
            Scribe_Values.Look(ref DesignatedZoneOnly, "designatedZoneOnly", true);
            Scribe_Values.Look(ref StrictFilterInDesignatedZone, "strictFilterInDesignatedZone", false);
            Scribe_Values.Look(ref ProtectArchotechAndSerumsInDesignatedZone, "protectArchotechAndSerumsInDesignatedZone", true);
            Scribe_Values.Look(ref AllowMechanoidCorpsesInDesignatedZone, "allowMechanoidCorpsesInDesignatedZone", true);
            Scribe_Values.Look(ref AllowEnemyBiocodedInDesignatedZone, "allowEnemyBiocodedInDesignatedZone", true);
            Scribe_Values.Look(ref ProtectHomeNormalStockpiles, "protectHomeNormalStockpiles", true);
            Scribe_Values.Look(ref UseDefaultJunkFilter, "useDefaultJunkFilter", true);
            Scribe_Values.Look(ref SkipDryRunConfirmation, "skipDryRunConfirmation", false);
            Scribe_Values.Look(ref UndoTimeoutSeconds, "undoTimeoutSeconds", 30);
        }

        public ScrapSlotConfig ToConfig()
        {
            var cfg = new ScrapSlotConfig
            {
                MarketValuePerSpin = MarketValuePerSpin,
                ExpectedValueCompression = ExpectedValueCompression,
                PityGainPerMiss = PityGainPerMiss,
                AbsorptionRadius = AbsorptionRadius,
                DesignatedZoneOnly = DesignatedZoneOnly,
                StrictFilterInDesignatedZone = StrictFilterInDesignatedZone,
                ProtectArchotechAndSerumsInDesignatedZone = ProtectArchotechAndSerumsInDesignatedZone,
                AllowMechanoidCorpsesInDesignatedZone = AllowMechanoidCorpsesInDesignatedZone,
                AllowEnemyBiocodedInDesignatedZone = AllowEnemyBiocodedInDesignatedZone,
                ProtectHomeNormalStockpiles = ProtectHomeNormalStockpiles,
                UseDefaultJunkFilter = UseDefaultJunkFilter,
                SkipDryRunConfirmation = SkipDryRunConfirmation,
                UndoTimeoutSeconds = UndoTimeoutSeconds,
                MaxUndoBatches = 2
            };
            cfg.Clamp();
            return cfg;
        }
    }

    public sealed class ScrapSlotMod : Mod
    {
        public static ScrapSlotSettings Settings { get; private set; }

        public ScrapSlotMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<ScrapSlotSettings>();
        }

        public override string SettingsCategory() => "ScrapSlot_ModName".Translate();

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);

            listing.Label("ScrapSlot_Setting_MarketValuePerSpin".Translate(Mathf.RoundToInt(Settings.MarketValuePerSpin)));
            Settings.MarketValuePerSpin = Mathf.Round(listing.Slider(Settings.MarketValuePerSpin, 100f, 2000f) / 25f) * 25f;

            listing.Gap(6f);
            listing.Label("ScrapSlot_Setting_Compression".Translate(Mathf.RoundToInt(Settings.ExpectedValueCompression * 100f)));
            Settings.ExpectedValueCompression = Mathf.Clamp((float)Math.Round(listing.Slider(Settings.ExpectedValueCompression, 0.40f, 0.60f), 2), 0.40f, 0.60f);

            listing.Gap(6f);
            listing.Label("ScrapSlot_Setting_PityGain".Translate((Settings.PityGainPerMiss * 100f).ToString("F1")));
            Settings.PityGainPerMiss = Mathf.Clamp((float)Math.Round(listing.Slider(Settings.PityGainPerMiss, 0.05f, 0.10f), 3), 0.05f, 0.10f);

            listing.Gap(6f);
            listing.Label("ScrapSlot_Setting_Radius".Translate(Settings.AbsorptionRadius));
            Settings.AbsorptionRadius = Mathf.RoundToInt(listing.Slider(Settings.AbsorptionRadius, 3f, 35f));

            listing.Gap(6f);
            string undoLabel = Settings.UndoTimeoutSeconds <= 0
                ? "ScrapSlot_Setting_UndoUntilNextSpin".Translate().ToString()
                : "ScrapSlot_Setting_UndoSeconds".Translate(Settings.UndoTimeoutSeconds).ToString();
            listing.Label(undoLabel);
            float rawUndo = listing.Slider(Settings.UndoTimeoutSeconds, 0f, 120f);
            Settings.UndoTimeoutSeconds = rawUndo < 5f ? 0 : Mathf.Clamp(Mathf.RoundToInt(rawUndo / 5f) * 5, 10, 120);

            listing.Gap(10f);
            listing.CheckboxLabeled("ScrapSlot_Setting_DesignatedOnly".Translate(), ref Settings.DesignatedZoneOnly);
            listing.CheckboxLabeled("ScrapSlot_Setting_StrictDesignatedZone".Translate(), ref Settings.StrictFilterInDesignatedZone);
            listing.CheckboxLabeled("ScrapSlot_Setting_ProtectArchotechInDesignatedZone".Translate(), ref Settings.ProtectArchotechAndSerumsInDesignatedZone);
            listing.CheckboxLabeled("ScrapSlot_Setting_AllowMechanoidCorpses".Translate(), ref Settings.AllowMechanoidCorpsesInDesignatedZone);
            listing.CheckboxLabeled("ScrapSlot_Setting_AllowEnemyBiocoded".Translate(), ref Settings.AllowEnemyBiocodedInDesignatedZone);
            listing.CheckboxLabeled("ScrapSlot_Setting_ProtectHomeNormal".Translate(), ref Settings.ProtectHomeNormalStockpiles);
            listing.CheckboxLabeled("ScrapSlot_Setting_DefaultFilter".Translate(), ref Settings.UseDefaultJunkFilter);
            listing.CheckboxLabeled("ScrapSlot_Setting_InstantAbsorb".Translate(), ref Settings.SkipDryRunConfirmation);

            listing.End();
            base.DoSettingsWindowContents(inRect);
        }
    }
}
