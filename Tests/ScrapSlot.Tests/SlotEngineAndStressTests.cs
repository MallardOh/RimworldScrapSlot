using System;
using System.Collections.Generic;
using System.Diagnostics;
using ScrapSlot.Core;
using Xunit;
using Xunit.Abstractions;

namespace ScrapSlot.Tests
{
    public sealed class SlotEngineAndStressTests
    {
        private readonly ITestOutputHelper _output;

        public SlotEngineAndStressTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static DynamicRewardPool CreateSampleDynamicPool()
        {
            var defs = new List<RewardDefCandidate>
            {
                // Compact supplies (including Gold & high-unit-price ComponentSpacer)
                new RewardDefCandidate { DefName = "Gold", Label = "Gold", BaseMarketValue = 10f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "Plasteel", Label = "Plasteel", BaseMarketValue = 9f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "Uranium", Label = "Uranium", BaseMarketValue = 6f, StackLimit = 75, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },
                new RewardDefCandidate { DefName = "ComponentIndustrial", Label = "Component", BaseMarketValue = 32f, StackLimit = 50, IsCompactSupply = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "ComponentSpacer", Label = "Advanced Component", BaseMarketValue = 200f, StackLimit = 25, IsCompactSupply = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MedicineUltratech", Label = "Glitterworld Medicine", BaseMarketValue = 50f, StackLimit = 25, IsCompactSupply = true, TagCategory = ScrapTagCategory.Other },

                // Tactical Rares (vanilla + modded + DefaultStuffFor-adjusted gear)
                new RewardDefCandidate { DefName = "Gun_AssaultRifle", Label = "Assault Rifle", BaseMarketValue = 550f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Mod_PlasmaCarbine", Label = "Plasma Carbine", BaseMarketValue = 780f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "MeleeWeapon_TestamentBlade", Label = "Testament Blade", BaseMarketValue = 480f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Apparel_PowerArmor", Label = "Marine Armor", BaseMarketValue = 740f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "Apparel_FlakVest", Label = "Flak Vest", BaseMarketValue = 320f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "Apparel_SteelPlateArmor", Label = "Steel Plate Armor (DefaultStuff)", BaseMarketValue = 480f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "BionicArm", Label = "Bionic Arm", BaseMarketValue = 720f, HasQuality = false, IsBionicOrImplant = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "PsychicShockLance", Label = "Psychic Shock Lance", BaseMarketValue = 650f, HasQuality = false, IsSingleUseArtifact = true, TagCategory = ScrapTagCategory.MechTech },

                // Prism Jackpots (vanilla + modded top tier + Odyssey unique trait weapons)
                new RewardDefCandidate { DefName = "Gun_ChargeRifle", Label = "Charge Rifle", BaseMarketValue = 1200f, HasQuality = true, IsWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Gun_ChargeRifle_Unique", Label = "Unique Charge Rifle", BaseMarketValue = 1450f, HasQuality = true, IsWeapon = true, IsUniqueWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Gun_BeamRepeater_Unique", Label = "Unique Beam Repeater", BaseMarketValue = 1550f, HasQuality = true, IsWeapon = true, IsUniqueWeapon = true, TagCategory = ScrapTagCategory.Weapon },
                new RewardDefCandidate { DefName = "Apparel_ArmorCataphract", Label = "Cataphract Armor", BaseMarketValue = 1650f, HasQuality = true, IsApparel = true, TagCategory = ScrapTagCategory.Apparel },
                new RewardDefCandidate { DefName = "ArchotechEye", Label = "Archotech Eye", BaseMarketValue = 2800f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MechSerumHealer", Label = "Healer Mech Serum", BaseMarketValue = 2400f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },
                new RewardDefCandidate { DefName = "MechSerumResurrector", Label = "Resurrector Mech Serum", BaseMarketValue = 3200f, HasQuality = false, IsArchotechOrSerum = true, TagCategory = ScrapTagCategory.MechTech },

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

        [Fact]
        public void DynamicPoolScanner_EnforcesPrismValueCap_AndAvoidsTestFalsePositives()
        {
            var pool = CreateSampleDynamicPool();
            Assert.Equal(4, pool.ExcludedCandidates);
            Assert.Equal(6, pool.PracticalSupplies.Count);
            Assert.Contains(pool.TacticalRares, c => c.DefName == "MeleeWeapon_TestamentBlade");
            Assert.DoesNotContain(pool.PrismJackpots, c => c.BaseMarketValue > DynamicRewardPool.MaxPrismBaseMarketValue);
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName == "Mod_SupernovaArchotechCannon");
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName == "Mod_OverpricedArchotechCore");
            Assert.DoesNotContain(pool.PrismJackpots, c => c.DefName.Contains("Debug") || c.DefName.Contains("Quest"));
        }

        /// <summary>
        /// Verification (a): Winning spins (Supply / Rare / Prism) populate all 3 ReelRewardDefNames
        /// with the exact RewardDef.DefName that will be spawned, while Miss leaves them null.
        /// </summary>
        [Fact]
        public void WinningSpins_AllThreeReelDefNamesMatchActualRewardDef_WhileMissHasNoRewardDef()
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig();
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 500f };
            var rng = new Random(777);

            int supplyWins = 0, rareWins = 0, prismWins = 0, misses = 0;

            for (int i = 0; i < 500; i++)
            {
                var outcome = SlotSpinEngine.ResolveSingleSpin(tracker, pool, cfg, rng);
                Assert.NotNull(outcome);
                Assert.Equal(3, outcome.ReelRewardDefNames.Length);

                if (outcome.Tier == SlotRewardTier.Miss)
                {
                    misses++;
                    Assert.Null(outcome.RewardDef);
                    Assert.All(outcome.ReelRewardDefNames, dn => Assert.Null(dn));
                }
                else
                {
                    Assert.NotNull(outcome.RewardDef);
                    Assert.False(string.IsNullOrEmpty(outcome.RewardDef.DefName));
                    Assert.Equal(outcome.RewardDef.DefName, outcome.ReelRewardDefNames[0]);
                    Assert.Equal(outcome.RewardDef.DefName, outcome.ReelRewardDefNames[1]);
                    Assert.Equal(outcome.RewardDef.DefName, outcome.ReelRewardDefNames[2]);

                    if (outcome.Tier == SlotRewardTier.PracticalSupply) supplyWins++;
                    else if (outcome.Tier == SlotRewardTier.TacticalRare) rareWins++;
                    else if (outcome.Tier == SlotRewardTier.PrismJackpot) prismWins++;
                }
            }

            Assert.True(supplyWins > 100 && rareWins > 40 && prismWins > 10 && misses > 150);
        }

        /// <summary>
        /// Verification (b): 4-bracket randomized pity system accurately classifies all 4 miss patterns
        /// and rolls strictly within each bracket's exact percentage bounds.
        /// </summary>
        [Fact]
        public void MissPityBrackets_ClassifyAndRollWithinExactRanges()
        {
            // Direct classification checks
            Assert.Equal(MissPityCategory.AllDifferentNoPrism,
                SlotSpinEngine.ClassifyMissReels(new[] { ReelSymbolKind.Scrap, ReelSymbolKind.Supply, ReelSymbolKind.RareWeapon }));
            Assert.Equal(MissPityCategory.AllDifferentWithOnePrism,
                SlotSpinEngine.ClassifyMissReels(new[] { ReelSymbolKind.Scrap, ReelSymbolKind.Prism, ReelSymbolKind.RareApparel }));
            Assert.Equal(MissPityCategory.NormalNearMiss,
                SlotSpinEngine.ClassifyMissReels(new[] { ReelSymbolKind.RareWeapon, ReelSymbolKind.RareWeapon, ReelSymbolKind.Scrap }));
            Assert.Equal(MissPityCategory.PrismNearMiss,
                SlotSpinEngine.ClassifyMissReels(new[] { ReelSymbolKind.Prism, ReelSymbolKind.Prism, ReelSymbolKind.Scrap }));

            // Direct range checks across 500 rolls per category
            var rng = new Random(2026);
            for (int i = 0; i < 500; i++)
            {
                Assert.InRange(SlotSpinEngine.RollPityDeltaForMissCategory(MissPityCategory.AllDifferentNoPrism, rng), 0.04f, 0.07f);
                Assert.InRange(SlotSpinEngine.RollPityDeltaForMissCategory(MissPityCategory.AllDifferentWithOnePrism, rng), 0.07f, 0.10f);
                Assert.InRange(SlotSpinEngine.RollPityDeltaForMissCategory(MissPityCategory.NormalNearMiss, rng), 0.10f, 0.15f);
                Assert.InRange(SlotSpinEngine.RollPityDeltaForMissCategory(MissPityCategory.PrismNearMiss, rng), 0.18f, 0.25f);
            }

            // End-to-end verification on actual ResolveSingleSpin Miss outcomes
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig();
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 1000f };
            var counts = new Dictionary<MissPityCategory, int>
            {
                [MissPityCategory.AllDifferentNoPrism] = 0,
                [MissPityCategory.AllDifferentWithOnePrism] = 0,
                [MissPityCategory.NormalNearMiss] = 0,
                [MissPityCategory.PrismNearMiss] = 0
            };

            for (int i = 0; i < 1000; i++)
            {
                var outcome = SlotSpinEngine.ResolveSingleSpin(tracker, pool, cfg, rng);
                if (outcome.Tier != SlotRewardTier.Miss) continue;

                // Miss must never produce 3-of-a-kind
                Assert.False(outcome.Reels[0] == outcome.Reels[1] && outcome.Reels[1] == outcome.Reels[2]);
                Assert.Equal(SlotSpinEngine.ClassifyMissReels(outcome.Reels), outcome.MissCategory);
                counts[outcome.MissCategory]++;

                switch (outcome.MissCategory)
                {
                    case MissPityCategory.AllDifferentNoPrism:
                        Assert.InRange(outcome.PityDelta, 0.04f, 0.07f);
                        break;
                    case MissPityCategory.AllDifferentWithOnePrism:
                        Assert.InRange(outcome.PityDelta, 0.07f, 0.10f);
                        break;
                    case MissPityCategory.NormalNearMiss:
                        Assert.InRange(outcome.PityDelta, 0.10f, 0.15f);
                        break;
                    case MissPityCategory.PrismNearMiss:
                        Assert.InRange(outcome.PityDelta, 0.18f, 0.25f);
                        break;
                }
            }

            // All 4 brackets must occur naturally
            Assert.All(counts.Values, c => Assert.True(c > 15));
        }

        /// <summary>
        /// Verification (c): Monte Carlo 10,000-spin simulation with the Prism 2-3 item bundle and 4-bracket pity
        /// maintains realized EV strictly within 40%-60% across 40% / 50% / 60% compression and 1x / 3x / 5x bet levers.
        /// </summary>
        [Theory]
        [InlineData(1000f, 0.40f, 1)]
        [InlineData(1000f, 0.50f, 1)]
        [InlineData(1000f, 0.60f, 1)]
        [InlineData(1000f, 0.50f, 3)]
        [InlineData(1000f, 0.50f, 5)]
        public void MonteCarlo_10000Spins_New4TierPity_MaintainsRealizedEvWithin40To60Percent(float marketValuePerSpin, float compression, int betMultiplier)
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig
            {
                MarketValuePerSpin = marketValuePerSpin,
                ExpectedValueCompression = compression
            };
            var tracker = new SpinGaugeAndTagTracker { SpinCharge = 10000f * betMultiplier };
            var rng = new Random(42 + (int)marketValuePerSpin + (int)(compression * 1000) + betMultiplier * 17);

            double totalInputValue = 0.0;
            double totalOutputValue = 0.0;
            int misses = 0, supplies = 0, rares = 0, prisms = 0, pityPrisms = 0;

            for (int i = 0; i < 10000; i++)
            {
                var outcome = SlotSpinEngine.ResolveSingleSpin(tracker, pool, cfg, rng, betMultiplier);
                Assert.NotNull(outcome);
                totalInputValue += outcome.BetMultiplier * cfg.MarketValuePerSpin;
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
            _output.WriteLine($"[MC 10k @ {marketValuePerSpin} silver, comp={compression:F2}, bet={betMultiplier}x] EV={evRatio * 100.0:F2}% | Miss={misses} Supply={supplies} Rare={rares} Prism={prisms} (Pity={pityPrisms})");

            Assert.InRange(evRatio, 0.40, 0.60);
            Assert.True(misses > 3000 && supplies > 2500 && rares > 1100 && prisms > 450);
            Assert.True(pityPrisms > 0, "Pity guarantee should trigger over 10,000 spins");
        }

        /// <summary>
        /// Verification (a): Guaranteed Pity Prism drops a 2-item bundle and resets pity;
        /// Natural Lucky Prism drops a 3-4 item bundle with a 100% guaranteed Legendary Unique Weapon main drop
        /// and preserves the accumulated pity gauge intact.
        /// </summary>
        [Fact]
        public void PrismJackpot_DifferentiatesPityVsLuckyNatural_WithUniqueWeaponAndPityPreservation()
        {
            var pool = CreateSampleDynamicPool();
            Assert.Equal(2, pool.UniqueWeapons.Count);
            var cfg = new ScrapSlotConfig();
            var rng = new Random(9001);

            // 1. Guaranteed Pity Prism: 2-item bundle (1 main + 1 bonus), resets pity to 0
            for (int i = 0; i < 20; i++)
            {
                var pityTracker = new SpinGaugeAndTagTracker { SpinCharge = 2f, PityGauge = 1.0f };
                var outcome = SlotSpinEngine.ResolveSingleSpin(pityTracker, pool, cfg, rng, betMultiplier: 1);

                Assert.Equal(SlotRewardTier.PrismJackpot, outcome.Tier);
                Assert.True(outcome.WasPityTriggered);
                Assert.False(outcome.IsNaturalLuckyPrism);
                Assert.Equal(0f, pityTracker.PityGauge, 4);
                Assert.Equal(2, outcome.TotalDropCount);
                Assert.Single(outcome.BonusDrops);
                Assert.All(outcome.ReelRewardDefNames, dn => Assert.Equal(outcome.RewardDef.DefName, dn));
            }

            // 2. Natural Lucky Prism: 3-4 item bundle, main drop is 100% UniqueWeapon + Legendary, preserves pity!
            int luckySeen = 0, seen3 = 0, seen4 = 0;
            for (int i = 0; i < 2500 && luckySeen < 40; i++)
            {
                var tracker = new SpinGaugeAndTagTracker { SpinCharge = 2f, PityGauge = 0.72f };
                var outcome = SlotSpinEngine.ResolveSingleSpin(tracker, pool, cfg, rng, betMultiplier: 1);
                if (outcome.Tier != SlotRewardTier.PrismJackpot) continue;

                luckySeen++;
                Assert.False(outcome.WasPityTriggered);
                Assert.True(outcome.IsNaturalLuckyPrism);
                Assert.Equal(0.72f, tracker.PityGauge, 4); // Pity preserved!
                Assert.Equal(0.72f, outcome.PityAfter, 4);
                Assert.True(outcome.RewardDef.IsUniqueWeapon, "Lucky Natural Prism main drop must be a Unique Trait Weapon when available.");
                Assert.Equal(ScrapItemQuality.Legendary, outcome.ForcedQuality);
                Assert.InRange(outcome.TotalDropCount, 3, 4);
                Assert.All(outcome.ReelRewardDefNames, dn => Assert.Equal(outcome.RewardDef.DefName, dn));

                if (outcome.TotalDropCount == 3) seen3++;
                else if (outcome.TotalDropCount == 4) seen4++;
            }

            Assert.True(luckySeen >= 30 && seen3 > 5 && seen4 > 5);
        }

        /// <summary>
        /// Verification (b): 1x / 3x / 5x bet lever consumes exact spins, scales rewards and pity proportionally,
        /// and prevents over-spending when PityGauge is already 100% (forces 1x).
        /// </summary>
        [Fact]
        public void BetMultiplierLever_1x3x5x_ConsumesScalesRewardsAndPity_AndGuards100PercentPity()
        {
            var pool = CreateSampleDynamicPool();
            var cfg = new ScrapSlotConfig();

            // 1. Guard: At 100% pity, requesting 5x MUST only consume 1 spin (no wasted spins)
            var pityTracker = new SpinGaugeAndTagTracker { SpinCharge = 10f, PityGauge = 1.0f };
            var pityOutcome = SlotSpinEngine.ResolveSingleSpin(pityTracker, pool, cfg, new Random(11), betMultiplier: 5);
            Assert.Equal(SlotRewardTier.PrismJackpot, pityOutcome.Tier);
            Assert.True(pityOutcome.WasPityTriggered);
            Assert.Equal(1, pityOutcome.BetMultiplier);
            Assert.Equal(9f, pityTracker.SpinCharge, 3);
            Assert.Equal(0f, pityTracker.PityGauge, 4);

            // 2. Insufficient spins for 5x returns null without consuming charge
            var lowTracker = new SpinGaugeAndTagTracker { SpinCharge = 3f };
            Assert.Null(SlotSpinEngine.ResolveSingleSpin(lowTracker, pool, cfg, new Random(22), betMultiplier: 5));
            Assert.Equal(3f, lowTracker.SpinCharge, 3);

            // 3. 3x and 5x consume exact spins and scale Rare drops (3 items / 5 items) & Miss pity (>= 12% / >= 20%)
            var rng = new Random(333);
            bool saw3xRare = false, saw3xMiss = false, saw5xRare = false, saw5xMiss = false;

            for (int i = 0; i < 300 && !(saw3xRare && saw3xMiss && saw5xRare && saw5xMiss); i++)
            {
                var t3 = new SpinGaugeAndTagTracker { SpinCharge = 3f };
                var o3 = SlotSpinEngine.ResolveSingleSpin(t3, pool, cfg, rng, betMultiplier: 3);
                Assert.Equal(3, o3.BetMultiplier);
                Assert.Equal(0f, t3.SpinCharge, 3);
                if (o3.Tier == SlotRewardTier.TacticalRare)
                {
                    Assert.Equal(3, o3.TotalDropCount);
                    saw3xRare = true;
                }
                else if (o3.Tier == SlotRewardTier.Miss)
                {
                    Assert.InRange(o3.PityDelta, 0.12f, 0.75f);
                    saw3xMiss = true;
                }

                var t5 = new SpinGaugeAndTagTracker { SpinCharge = 5f };
                var o5 = SlotSpinEngine.ResolveSingleSpin(t5, pool, cfg, rng, betMultiplier: 5);
                Assert.Equal(5, o5.BetMultiplier);
                Assert.Equal(0f, t5.SpinCharge, 3);
                if (o5.Tier == SlotRewardTier.TacticalRare)
                {
                    Assert.Equal(5, o5.TotalDropCount);
                    saw5xRare = true;
                }
                else if (o5.Tier == SlotRewardTier.Miss)
                {
                    Assert.InRange(o5.PityDelta, 0.20f, 1.0f);
                    saw5xMiss = true;
                }
            }

            Assert.True(saw3xRare && saw3xMiss && saw5xRare && saw5xMiss);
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
            Assert.All(outcome.ReelRewardDefNames, dn => Assert.Equal(outcome.RewardDef.DefName, dn));
        }

        /// <summary>
        /// Verification (d): Interrupting manual STOP mid-spin via window Close / ESC settles the reward
        /// strictly once (zero evaporation, zero double-spawn).
        /// </summary>
        [Fact]
        public void SpinSettlementController_ManualStopInterruptedByCloseOrEsc_SettlesRewardExactlyOnce()
        {
            // Case 1: Immediate settlement at spin commit (Dialog_ScrapSlotMachine flow),
            // user manually stops reel 0 -> presses ESC / closes window before reel 1 & 2 stop
            var settled = new List<SpinOutcome>();
            var controller = new SpinSettlementController();
            var o1 = new SpinOutcome
            {
                Tier = SlotRewardTier.PrismJackpot,
                RewardDef = new RewardDefCandidate { DefName = "ArchotechEye" },
                ReelRewardDefNames = new[] { "ArchotechEye", "ArchotechEye", "ArchotechEye" }
            };

            controller.EnqueueForPresentation(o1, o => settled.Add(o));
            var active = controller.DequeueNextForAnimation();
            Assert.Same(o1, active);
            Assert.Single(settled);

            // PostClose flushes unsettled -> already settled, so count remains strictly 1
            int flushed = controller.FlushAllUnsettled(o => settled.Add(o));
            Assert.Equal(0, flushed);
            Assert.Single(settled);
            Assert.False(controller.HasActive);

            // Case 2: Deferred settlement + abrupt ESC mid-manual-stop -> Flush settles strictly once
            var deferredSettled = new List<SpinOutcome>();
            var controller2 = new SpinSettlementController();
            var o2 = new SpinOutcome
            {
                Tier = SlotRewardTier.TacticalRare,
                RewardDef = new RewardDefCandidate { DefName = "Gun_AssaultRifle" }
            };

            controller2.EnqueueForPresentation(o2);
            controller2.DequeueNextForAnimation();
            Assert.Empty(deferredSettled);

            Assert.Equal(1, controller2.FlushAllUnsettled(o => deferredSettled.Add(o)));
            Assert.Single(deferredSettled);
            Assert.Equal(0, controller2.FlushAllUnsettled(o => deferredSettled.Add(o)));
            Assert.Single(deferredSettled);
        }

        [Fact]
        public void MassAbsorption_10000LateGameItems_CompletesWithoutFrameDrop()
        {
            var cfg = new ScrapSlotConfig
            {
                StrictFilterInDesignatedZone = true,
                UseDefaultJunkFilter = true,
                MarketValuePerSpin = 1000f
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
                    IsInDesignatedInputZone = true,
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
