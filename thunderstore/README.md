# MeadMastery

Mead quality from 1★ to 5★, a new **Fermenting** skill, and two small brewing stations that turn weak meads into strong ones and back.

Requires **Valheim 1.0** or newer.

## What it adds

### Star quality for meads

Every bottle that comes out of a fermenter rolls its own quality. The roll uses the Fermenting skill of the player who filled the fermenter.

| Fermenting skill | What opens |
|---|---|
| 0 | 2★ becomes possible |
| 25 | 3★ |
| 50 | 4★ |
| 75 | 5★ |

Every skill level raises the chances, with the biggest jump right after each milestone. At skill 100 an average bottle is a little over 3★ and about one in eight is 5★.

Each star above the first gives **+20% duration** and **+10% amount**:

- Buff meads (resistances, stamina regeneration and similar) last longer.
- Healing, stamina and eitr meads restore more. Their cooldown stays vanilla.
- Potions that restore instantly (health, stamina, eitr, adrenaline) restore more.
- Shield potions last longer and absorb more.

1★ meads are identical to vanilla ones and stack with your old supplies. The tooltip shows the real values for the bottle's quality.

### Fermenting skill

A regular 0–100 skill. You gain experience for crafting mead bases, filling fermenters and collecting from the new stations.

### Two stations

Both are built with the hammer near a workbench and are smaller than the vanilla fermenter.

| Station | Cost |
|---|---|
| Evaporator | 20 fine wood, 3 bronze, 4 copper, 5 resin |
| Bottling cask | 15 fine wood, 2 bronze, 2 tin, 5 resin |

| Station | In | Out |
|---|---|---|
| **Evaporator** | 3 identical meads of N★ + 1 thickening base | 1 mead of (N+1)★ |
| **Bottling cask** | 1 mead of N★ (2★ or better) + 1 dilution base | 2 meads of (N−1)★ |

- Press **E** to load meads and the base from your inventory in one go. The hover text shows what will be taken.
- **Shift + E** switches to another mead kind if several fit.
- Processing takes 10 minutes. Press **E** again to collect.
- Like the vanilla fermenter, both stations **need a roof**.
- The evaporator burns coals and makes **real smoke**: indoors it needs a vent, just like a fire.
- If a station is destroyed, its contents drop to the ground.

### Two bases

Crafted at the **Mead Ketill**, stack up to 10.

| Base | Recipe |
|---|---|
| Thickening base | 5 honey, 2 dandelion, 2 thistle |
| Dilution base | 5 honey, 3 blueberries, 3 raspberries |

## Other mods

Any drink with a status effect that comes out of a fermenter counts as a mead, including meads from other mods and from modded fermenters. Fermented food does not get stars. Extra items can be added or excluded in the config (`ExtraMeadPrefabs`, `ExcludedPrefabs`).

Meads used as ingredients in other recipes are counted across all star levels, and the lowest stars are consumed first.

### ValheimCuisine

No dependency: if ValheimCuisine is installed the two mods work together, otherwise nothing changes.

- Meads, ales and blaand from the fermenter and the Great Fermenter roll stars like vanilla meads.
- Dvergr Cauldron potions roll stars too.
- Fermented food stays plain food.
- Potions that are crafted, bought or dropped (Völva's Cauldron, Fuling Cauldron, Eldhrímnir, Haldor's philters) are always 1★. They can be raised in the evaporator and split in the bottling cask. The list is the `StarPotionPrefabs` setting.

## Configuration

`BepInEx/config/com.valmods.meadmastery.cfg` is created on first launch. Balance settings are synced from the server.

| Setting | Default | Meaning |
|---|---|---|
| `DurationBonusPerStar` / `AmountBonusPerStar` | 0.2 / 0.1 | Bonus per star |
| `StarThresholds` | 0,25,50,75 | Skill levels that open 2★–5★ |
| `StarCaps` | 1,0.75,0.55,0.3 | Chance of each step at skill 100 |
| `StarCurveExponent` | 0.7 | Curve shape |
| `StarChanceScale` | 1 | Global chance multiplier |
| `ThickenInputCount` / `DiluteOutputCount` | 3 / 2 | Station ratios |
| `BarrelProcessTimeSeconds` | 600 | Processing time |
| `RequireRoof` | true | Stations work only under a roof |
| `StarPotionPrefabs` | ValheimCuisine potions | Non-fermented potions that may carry stars through the stations |
| `RealSmoke` | true | Real smoke from the evaporator; `false` leaves a small cosmetic wisp |
| `ThickenBaseRecipe` / `DiluteBaseRecipe` | see above | Base recipes |
| `XpCauldron` / `XpFermenter` / `XpBarrel` | 0.5 / 1.5 / 1 | Skill experience |
| `BarrelModelScale` | 1 | Station model size, local setting |

## Languages

English, Ukrainian, Russian and Polish, worded after the game's own texts. Other languages show English. Extra translations can be added as Jotunn translation files (`Translations/<Language>/*.json` in the plugin folder) without changing the mod.

## Installation

Install with a mod manager, or copy the contents of `plugins` into `BepInEx/plugins/MeadMastery`. Requires BepInExPack Valheim and Jotunn.

In multiplayer the mod must be installed on the server and on every client.

## For mod authors

```csharp
MeadMastery.API.RegisterMead("MyCustomMead");
MeadMastery.API.UnregisterMead("SomePrefab");
bool isMead = MeadMastery.API.IsMead("MeadHealthMinor");
```
