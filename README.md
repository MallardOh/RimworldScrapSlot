# RimworldScrapSlot (ScrapSlot — RimWorld 1.7)

Independent standalone RimWorld 1.7 mod (**Scrap Recombinator / Slot Shredder**). Completely separated from `MallardOh/RimworldAdvisor`.

## Overview

Late-game RimWorld colonies (10,000+ threat scale) accumulate thousands of tainted garments and damaged low-grade weapons after raids, causing both cleanup tedium and TPS/FPS drag. **ScrapSlot** turns that junk cleanup into a fast, safe, bounded reward loop:

- **1 Building (`ScrapSlot_Machine`)**: 2×2 powered recombinator (`Electricity` research, 250W).
- **Zero New Currencies / Zero Buff Cards / 3×1 Single Horizontal Reel**: Market value of absorbed junk converts directly into spin gauge (`100% = 1 spin`, configurable).
- **4-Layer Anti-Deletion Safety System**:
  1. **Dry-Run Preview Popup (ON by default)**: Shows exact item count, total silver value, category breakdown, and protected item count before anything is removed.
  2. **Hard Exclusion List (Cannot be bypassed)**: Quest-linked items, bonded/persona/biocoded gear, unique/named/relic items, pawn-equipped or carried items, trader inventory, buildings/minified furniture, raw resources (`Steel`, `Plasteel`, `Component`, etc.), serums, archotech, high-tier medicine, food, and mod items carrying unknown custom `ThingComp`s.
  3. **Single-Owner Undo Quarantine Buffer**: Keeps the last 1–2 absorption batches in temporary quarantine (5–10s, or until the next spin) using `DeSpawn` + `Scribe` `LookMode.Deep` single-owner serialization so save/load cannot duplicate or evaporate items.
  4. **Forbid, Zone & Storage Protection**: Respects `Forbidden`, defaults to **Designated Input Zone Only** (plus adjacent hoppers for `Pick Up And Haul` compatibility), and in radius mode strictly protects Home Area high-priority stockpiles, vanilla `Building_Storage`, `Neat Storage`, `Adaptive Storage`, and `LWM Deep Storage`.
- **Dynamic `ThingDef` Reward Pool**: Automatically scans loaded vanilla + modded items, compresses expected value to **40%–60%** of input value, applies ×2 dominant absorbed tag weighting, and uses a 4-tier table (`~45%` Absorb/+Pity, `~35%` Practical Supply, `~16%` Tactical Rare, `~4%` Prism Jackpot with 100% pity guarantee).
- **3×1 Reel UI**: Supports **1× Spin** and **10× Fast-Skip** (pausing only on `Tactical Rare` and `Prism Jackpot`), sequential reel stops, and **Near-Miss** ease-out deceleration + glow pulse + rising tick pitch.

## Save Compatibility

- **Adding mid-save**: Safe.
- **Removing from a save**: Deconstruct all `ScrapSlot` machines (and restore or flush any pending Undo buffers), save your game, then disable the mod.

## Building & Testing (RimWorld 1.7 / .NET 10.0)

```bash
# Build 1.7/Assemblies/ScrapSlot.dll
dotnet build Source/ScrapSlot/ScrapSlot.csproj -c Release

# Run safety, Scribe/Undo, EV compression, and 10,000-item stress tests
dotnet test Tests/ScrapSlot.Tests/ScrapSlot.Tests.csproj -c Release
```

## Technical Notes & Known Limitations

- **Quest indirect references**: `RimWorldItemSnapshotBuilder` checks `thing.questTags`, `Quest.QuestLookTargets`, and every active `QuestPart.QuestLookTargets`. Custom modded `QuestPart` subclasses that store private `Thing` references without exposing `QuestLookTargets` or `questTags` cannot be generically detected without Harmony/reflection; keep `DesignatedZoneOnly` enabled (default) for maximum safety.
- **RimWorld 1.7 Def filtering**: `RimWorldDefPoolBuilder` filters non-spawnable/debug defs via `generateAllowChance <= 0`, `isUnfinishedThing`, `destroyOnDrop`, `thingSetMakerTags` (`Debug`), and token-safe defName checks (`ThingDef.menuHidden` is not present in RimWorld 1.7.5041 reference assemblies).

## Phase 2 Roadmap (Next)

- Adjacent compact Core Modules (1–2 tiles): `Weapon Focus`, `Archotech/Implant Gamble`, `Safe Supply` (pure probability modifiers, no new currencies).
- Enhanced Prism Jackpot Skyfaller/banner VFX.
