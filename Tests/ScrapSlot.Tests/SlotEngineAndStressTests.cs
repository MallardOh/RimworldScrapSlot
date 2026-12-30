using System;
using System.Collections.Generic;
using System.Diagnostics;
using ScrapSlot.Core;
using Xunit;

namespace ScrapSlot.Tests
{
    public sealed class SlotEngineAndStressTests
    {
        private static DynamicRewardPool CreateSampleDynamicPool()
        {
            var defs = new List<RewardDefCandidate>
            {
                // Compact supplies (including high-unit-price ComponentSpacer)
                new RewardDefCandidate { DefName = "Plasteel", Label = "Plasteel", BaseMarketValue = 9f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "Uranium", Label = "Uranium", BaseMarketValue = 6f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "ComponentIndustrial", Label = "Component", BaseMarketValue = 32f, StackLimit = 50, IsCompactSupply = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "ComponentSpacer", Label = "Advanced Component", BaseMarketValue = 200f, StackLimit = 25, IsCompactSupply = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MedicineUltratech", Label = "Glitterworld Medicine", BaseMarketValue = 50f, StackLimit = 25, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },

                // Tactical Rares (vanilla + modded + DefaultStuffFor-adjusted gear)
                new RewardDefCandidate { DefName = "Gun_AssaultRifle", Label = "Assault Rifle", BaseMarketValue = 450f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Mod_PlasmaCarbine", Label = "Plasma Carbine", BaseMarketValue = 620f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "MeleeWeapon_TestamentBlade", Label = "Testament Blade", BaseMarketValue = 420f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon }, // Must NOT be falsely blacklisted by "Test"
                new RewardDefCandidate { DefName = "Apparel_PowerArmor", Label = "Marine Armor", BaseMarketValue = 580f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "Apparel_FlakVest", Label = "Flak Vest", BaseMarketValue = 320f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "Apparel_SteelPlateArmor", Label = "Steel Plate Armor (DefaultStuff)", BaseMarketValue = 480f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "BionicArm", Label = "Bionic Arm", BaseMarketValue = 520f, HasQuality = false, IsBionicOrImplant = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "PsychicShockLance", Label = "Psychic Shock Lance", BaseMarketValue = 550f, HasQuality = false, IsSingleUseArtifact = true, TagCategory = ScrapTagCategory.MechTech },

                // Prism Jackpots (vanilla + modded top tier)
                new RewardDefCandidate { DefName = "Gun_ChargeRifle", Label = "Charge Rifle", BaseMarketValue = 950f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Apparel_ArmorCataphract", Label = "Cataphract Armor", BaseMarketValue = 1100f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "ArchotechEye", Label = "Archotech Eye", BaseMarketValue = 1750f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MechSerumHealer", Label = "Healer Mech Serum", BaseMarketValue = 1600f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },

                // Overpriced modded weapon (> 4000 Prism cap) -> MUST be excluded from Prism pool
                new RewardDefCandidate { DefName = "Mod_SupernovaArchotechCannon", Label = "Supernova Cannon", BaseMarketValue = 18000f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Mod_OverpricedArchotechCore", Label = "Archotech Core", BaseMarketValue = 9500f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },

                // Blacklisted / Debug / Quest / Corpse items that MUST be excluded
                new RewardDefCandidate { DefName = "Debug_GodSword", Label = "Debug Sword", BaseMarketValue = 9999f, IsWeapon = true, HasQuality = true },
                new RewardDefCandidate { DefName = "Test_DummyGun", Label = "Test Gun", BaseMarketValue = 500f, IsWeapon = true, HasQuality = true },
                new RewardDefCandidate { DefName = "Quest_RoyalRelic", Label = "Quest Relic", BaseMarketValue = 3000f, IsQuestOnlyOrDebug = true },
                new RewardDefCandidate { DefName = "Corpse_Human", Label = "Corpse", BaseMarketValue = 100f, IsBuildingOrCorpseOrPawn = true }
            };

            return DynamicRewardPool.BuildFromCandidates(defs);
        }

        /// <summary>
        /// Verification (b): Prism pool excludes items exceeding MaxPrismBaseMarketValue (4000),
        /// excludes Debug/Test_/Quest/Corpse defs, and does NOT falsely exclude legitimate names like "Testament".
        /// </summary>
        [Fact]
        public void DynamicPoolScanner_EnforcesPrismValueCap_AndAvoidsTestFalsePositives()
        {
            var pool = CreateSampleDynamicPool();
            Assert.Equal(4, pool.ExcludedCandidates); // Debug_GodSword, Test_DummyGun, Quest_RoyalRelic, Corpse_Human
            Assert.Equal(5, pool.PracticalSupplies.Count);
            Assert.Contains(pool.TacticalRares, c => c.DefName == "MeleeWeapon_TestamentBlade");
            Assert.DoesNotContain(pool.PrismJackpots, c => c.BaseMarketValue > DynamicRewardPool.MaxPrismBaseMarketValue);
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName == "Mod_SupernovaArchotechCannon");
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName == "Mod_OverpricedArchotechCore");
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName.Contains("Debug") || c.DefName.Contains("Quest"));
        }

        /// <summary>
        /// Verification (a): Monte Carlo 10,000-spin simulation across ALL pity settings (5% / 7.5% / 10%)
        /// including quality multipliers (Excellent 1.20x, Masterwork 1.45x, Legendary 1.85x),
        /// high-unit-price supplies, and DefaultStuffFor gear keeps realized EV strictly within 40%-60%.
        /// </summary>
        [Theory]
        [InlineData(0.050f)]
        [InlineData(0.075f)]
        [InlineData(0.100f)]
        public void MonteCarlo_10000Spins_AllPityRates_MaintainRealizedEvWithin40To60Percent(float pityGain)
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig
            {
                MarketValuePerSpin = 500f,
                ExpectedValueCompression = 0.50f,
                PityGainPerMiss = pityGain
            };
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 10000f };
            var rng = new Random(42 + (int)(pityGain * 1000));

            double totalInputValue = 10000.0 * cfg.MarketValuePerSpin;
            double totalOutputValue = 0.0;
            int misses = 0, supplies = 0, rares = 0, prisms = 0, pityPrisms = 0;

            for (int i = 0; i < 10000; i++)
            {
                var outcome = SlotSpinEngine.ResolveSingleSpin(tracker, pool, cfg, rng);
                Assert.NotNull(outcome);
                totalOutputValue += outcome.EstimatedMarketValue;

                switch (outcome.Tier)
                {
                    case SlotRewardTier.Miss: misses++; break;
                    case SlotRewardTier.PracticalSupply: supplies++; break;
                    case SlotRewardTier.TacticalRare: rares++; break;
                    case SlotRewardTier.PrismJackpot:
                        prisms++;
                        if (outcome.WasPityTriggered) pityPrisms++;
                        break;
                }
            }

            double evRatio = totalOutputValue / totalInputValue;
            Assert.InRange(evRatio, 0.40, 0.60);
            Assert.True(misses > 3800 && supplies > 3000 && rares > 1300 && prisms > 400);
            Assert.True(pityPrisms > 0, "Pity guarantee should trigger over 10,000 spins");
        }

        [Fact]
        public void PityGauge_At100Percent_GuaranteesPrismJackpotAndResets()
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig();
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 2f, PityGauge = 1.0f };

            var outcome = SlotSpinEngine.ResolveSingleSpin(tracker, pool, cfg, new Random(123));
            Assert.Equal(SlotRewardTier.PrismJackpot, outcome.Tier);
            Assert.True(outcome.WasPityTriggered);
            Assert.Equal(0f, tracker.PityGauge, 4);
            Assert.Equal(1, tracker.TotalJackpotsWon);
            Assert.All(outcome.Reels, sym => Assert.Equal(ReelSymbolKind.Prism, sym));
        }

        [Fact]
        public void FastSkip10x_OnlyHighlightsRareAndPrismOutcomes()
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig();
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 10f };

            var batch = SlotSpinEngine.ResolveBatchSpins(10, tracker, pool, cfg, new Random(7));
            Assert.Equal(10, batch.SpinsExecuted);
            Assert.Equal(0, tracker.AvailableSpins);
            Assert.Equal(batch.RareCount + batch.PrismCount, batch.HighlightOutcomes.Count);
            Assert.All(batch.HighlightOutcomes, o =>
                Assert.True(o.Tier == SlotRewardTier.TacticalRare || o.Tier == SlotRewardTier.PrismJackpot));
        }

        /// <summary>
        /// Verification (c): Closing the slot window mid-animation or interrupting a 10x highlight queue
        /// guarantees every resolved reward is settled exactly once (zero evaporation, zero double-spawn).
        /// </summary>
        [Fact]
        public void SpinSettlementController_WindowCloseMidAnimation_SettlesAllOutcomesExactlyOnce()
        {
            var controller = new SpinSettlementController();
            var settledOutcomes = new List<SpinOutcome>();

            var o1 = new SpinOutcome { Tier = SlotRewardTier.TacticalRare, RewardDef = new RewardDefCandidate { DefName = "Gun_AssaultRifle" } };
            var o2 = new SpinOutcome { Tier = SlotRewardTier.PrismJackpot, RewardDef = new RewardDefCandidate { DefName = "ArchotechEye" } };
            var o3 = new SpinOutcome { Tier = SlotRewardTier.TacticalRare, RewardDef = new RewardDefCandidate { DefName = "BionicArm" } };

            // Case 1: Deferred settlement + abrupt window close mid-animation of o1 with o2 & o3 still queued
            controller.EnqueueForPresentation(o1);
            controller.EnqueueForPresentation(o2);
            controller.EnqueueForPresentation(o3);

            var active = controller.DequeueNextForAnimation();
            Assert.Same(o1, active);
            Assert.Equal(2, controller.PendingCount);

            // User hits ESC / Close mid-animation -> PostClose calls FlushAllUnsettled
            int flushed = controller.FlushAllUnsettled(o => settledOutcomes.Add(o));
            Assert.Equal(3, flushed);
            Assert.Equal(3, settledOutcomes.Count);
            Assert.False(controller.HasActive);
            Assert.Equal(0, controller.PendingCount);

            // Second Flush call must be a no-op (zero duplicate spawns)
            Assert.Equal(0, controller.FlushAllUnsettled(o => settledOutcomes.Add(o)));
            Assert.Equal(3, settledOutcomes.Count);

            // Case 2: Immediate settlement on spin commit + PostClose flush -> still settled strictly once
            var immediateSettled = new List<SpinOutcome>();
            var controller2 = new SpinSettlementController();
            var o4 = new SpinOutcome { Tier = SlotRewardTier.PrismJackpot, RewardDef = new RewardDefCandidate { DefName = "MechSerumHealer" } };
            controller2.EnqueueForPresentation(o4, o => immediateSettled.Add(o));
            controller2.DequeueNextForAnimation();
            Assert.Single(immediateSettled);
            Assert.Equal(0, controller2.FlushAllUnsettled(o => immediateSettled.Add(o)));
            Assert.Single(immediateSettled);
        }

        [Fact]
        public void MassAbsorption_10000LateGameItems_CompletesWithoutFrameDrop()
        {
            var cfg = new ScrapSlotConfig
            {
                DesignatedZoneOnly = false,
                UseDefaultJunkFilter = true,
                MarketValuePerSpin = 500f
            };

            var items = new List<ItemSafetySnapshot>(10000);
            for (int i = 0; i < 10000; i++)
            {
                int bucket = i % 10;
                items.Add(new ItemSafetySnapshot
                {
                    ItemId = "raid-" + i,
                    DefName = bucket == 9 ? "Steel" : (bucket % 2 == 0 ? "Apparel_Parka" : "Gun_Autopistol"),
                    Label = "Item " + i,
                    StackCount = 1,
                    TotalMarketValue = 60f,
                    TagCategory = bucket % 2 == 0 ? ScrapTagCategory.Apparel : ScrapTagCategory.Weapon,
                    IsTainted = bucket < 5,
                    UsesHitPoints = true,
                    HitPointsRatio = bucket < 7 ? 0.45f : 0.95f,
                    Quality = bucket < 7 ? ScrapItemQuality.Poor : ScrapItemQuality.Good,
                    IsBonded = bucket == 7,
                    StorageContainerTypeName = bucket == 8 ? "LWM.DeepStorage.CompDeepStorage" : string.Empty,
                    CompTypeNames = new[] { "Verse.CompQuality", "RimWorld.CompForbiddable" }
                });
            }

            // Warmup JIT
            ItemSafetyEvaluator.EvaluateBatch(items.GetRange(0, 100), cfg);

            var sw = Stopwatch.StartNew();
            var report = ItemSafetyEvaluator.EvaluateBatch(items, cfg);
            sw.Stop();

            Assert.Equal(7000, report.EligibleItems.Count);
            Assert.Equal(3000, report.RejectedItems.Count);
            Assert.True(sw.ElapsedMilliseconds < 50, $"10,000-item scan took {sw.ElapsedMilliseconds}ms, risking frame drop.");
        }
    }
}
