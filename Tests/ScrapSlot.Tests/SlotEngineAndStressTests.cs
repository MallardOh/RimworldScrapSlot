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
                // Compact supplies
                new RewardDefCandidate { DefName = "Plasteel", Label = "Plasteel", BaseMarketValue = 9f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "Uranium", Label = "Uranium", BaseMarketValue = 6f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "ComponentIndustrial", Label = "Component", BaseMarketValue = 32f, StackLimit = 50, IsCompactSupply = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "ComponentSpacer", Label = "Advanced Component", BaseMarketValue = 200f, StackLimit = 25, IsCompactSupply = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MedicineUltratech", Label = "Glitterworld Medicine", BaseMarketValue = 50f, StackLimit = 25, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },

                // Tactical Rares (vanilla + modded)
                new RewardDefCandidate { DefName = "Gun_AssaultRifle", Label = "Assault Rifle", BaseMarketValue = 450f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Mod_PlasmaCarbine", Label = "Plasma Carbine", BaseMarketValue = 620f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Apparel_PowerArmor", Label = "Marine Armor", BaseMarketValue = 580f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "Apparel_FlakVest", Label = "Flak Vest", BaseMarketValue = 320f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "BionicArm", Label = "Bionic Arm", BaseMarketValue = 520f, HasQuality = false, IsBionicOrImplant = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "PsychicShockLance", Label = "Psychic Shock Lance", BaseMarketValue = 550f, HasQuality = false, IsSingleUseArtifact = true, TagCategory = ScrapTagCategory.MechTech },

                // Prism Jackpots (vanilla + modded top tier)
                new RewardDefCandidate { DefName = "Gun_ChargeRifle", Label = "Charge Rifle", BaseMarketValue = 950f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Apparel_ArmorCataphract", Label = "Cataphract Armor", BaseMarketValue = 1100f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "ArchotechEye", Label = "Archotech Eye", BaseMarketValue = 1750f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MechSerumHealer", Label = "Healer Mech Serum", BaseMarketValue = 1600f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },

                // Blacklisted / Debug / Quest items that MUST be excluded
                new RewardDefCandidate { DefName = "Debug_GodSword", Label = "Debug Sword", BaseMarketValue = 9999f, IsWeapon = true, HasQuality = true },
                new RewardDefCandidate { DefName = "Quest_RoyalRelic", Label = "Quest Relic", BaseMarketValue = 3000f, IsQuestOnlyOrDebug = true },
                new RewardDefCandidate { DefName = "Corpse_Human", Label = "Corpse", BaseMarketValue = 100f, IsBuildingOrCorpseOrPawn = true }
            };

            return DynamicRewardPool.BuildFromCandidates(defs);
        }

        [Fact]
        public void DynamicPoolScanner_ExcludesDebugQuestAndCorpseDefs()
        {
            var pool = CreateSampleDynamicPool();
            Assert.Equal(3, pool.ExcludedCandidates);
            Assert.Equal(5, pool.PracticalSupplies.Count);
            Assert.True(pool.TacticalRares.Count >= 6);
            Assert.True(pool.PrismJackpots.Count >= 4);
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName.Contains("Debug") || c.DefName.Contains("Quest"));
        }

        [Fact]
        public void MonteCarlo_5000Spins_MaintainsExpectedValueWithin40To60PercentCompression()
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig
            {
                MarketValuePerSpin = 500f,
                ExpectedValueCompression = 0.50f,
                PityGainPerMiss = 0.075f
            };
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 5000f };
            var rng = new Random(42);

            double totalInputValue = 5000.0 * cfg.MarketValuePerSpin;
            double totalOutputValue = 0.0;
            int misses = 0, supplies = 0, rares = 0, prisms = 0, pityPrisms = 0;

            for (int i = 0; i < 5000; i++)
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
            // Spec requires 40% - 60% expected value compression
            Assert.InRange(evRatio, 0.40, 0.60);
            Assert.True(misses > 1800 && supplies > 1400 && rares > 600 && prisms > 180);
            Assert.True(pityPrisms > 0, "Pity guarantee should trigger over 5000 spins");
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

        [Fact]
        public void MassAbsorption_10000LateGameItems_CompletesWithoutFrameDrop()
        {
            // Simulate a 10,000+ threat-scale late-game battlefield with 10,000 mixed items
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
                    StorageContainerTypeName = bucket == 8 ? "NeatStorage.Building_Crate" : string.Empty,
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
            // Must finish well under a 16ms 60fps frame budget (allow generous 50ms ceiling for CI)
            Assert.True(sw.ElapsedMilliseconds < 50, $"10,000-item scan took {sw.ElapsedMilliseconds}ms, risking frame drop.");
        }
    }
}
