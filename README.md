![MeadMastery](https://raw.githubusercontent.com/dotsenkodima04/MeadMastery/main/thunderstore/images/meadmastery.png)

# MeadMastery

Brew a stronger mead for a boss fight or split your best bottle with a friend. MeadMastery adds **1★–5★ meads**, a **Fermenting** skill and two stations that let you trade quantity for quality.

**Valheim 1.0+** · Single-player and multiplayer · English, Ukrainian, Russian and Polish

[GitHub](https://github.com/dotsenkodima04/MeadMastery) · [Report a bug or suggest a mod](https://github.com/dotsenkodima04/MeadMastery/issues)

## Your first batch

1. Craft a mead base at the **Mead Ketill** and fill a **Fermenter** as usual.
2. Collect the bottles. Each rolls its own quality using the Fermenting skill of the player who **filled** the fermenter. Anyone in your group can collect the batch.
3. Check the tooltip to see what the stars changed. Your existing 1★ meads still stack with new 1★ bottles.

## Brewing stations

Use the **Hammer** near a **Workbench** to build either station. Both need shelter and a roof. Losing shelter can reset a batch. Each conversion takes **10 minutes** by default.

### Evaporator

![Evaporator with a Thickening Base. Three 2-star bottles become one 3-star bottle.](https://raw.githubusercontent.com/dotsenkodima04/MeadMastery/main/thunderstore/images/evaporator.png)

Turn **3 bottles of the same mead and quality** (1★–4★) into **1 bottle one star higher**. For example, three 2★ bottles make one 3★ bottle.

**Build the Evaporator** with 20 fine wood, 3 bronze, 4 copper and 5 resin. Leave a vent for smoke from the coals.

**Craft one Thickening Base** at the Mead Ketill with 5 honey, 2 dandelion and 2 thistle. Each batch uses one base.

### Bottling Cask

![Bottling Cask with a Dilution Base. One 3-star bottle becomes two 2-star bottles.](https://raw.githubusercontent.com/dotsenkodima04/MeadMastery/main/thunderstore/images/bottling-cask.png)

Split **1 bottle** (2★–5★) into **2 bottles one star lower**. For example, one 3★ bottle makes two 2★ bottles.

**Build the Bottling Cask** with 15 fine wood, 2 bronze, 2 tin and 5 resin.

**Craft one Dilution Base** at the Mead Ketill with 5 honey, 3 blueberries and 3 raspberries. Each batch uses one base.

### Using either station

| Default controls | Action |
| --- | --- |
| **Shift + E** | Cycle through eligible drinks before loading. The prompt shows what the station will take. |
| **E** | Load the selected mead and its base from your inventory. |
| **E** when ready | Collect the finished drinks. |

Dismantling a station returns the ingredients of an unfinished batch or the drinks from a completed one.

## Fermenting and quality

Gain experience by crafting mead bases, filling fermenters and collecting from either station. Higher skill improves each bottle’s chances. New star tiers become possible **above** skill levels 0, 25, 50 and 75. At level 100, about **one bottle in eight** rolls 5★.

![Bottle quality chances at five Fermenting skill levels](https://raw.githubusercontent.com/dotsenkodima04/MeadMastery/main/thunderstore/images/quality.png)

| Quality | Buff duration | Amount restored |
| --- | ---: | ---: |
| 1★ | Unchanged | Unchanged |
| 2★ | +20% | +10% |
| 3★ | +40% | +20% |
| 4★ | +60% | +30% |
| 5★ | +80% | +40% |

Resistance meads last longer. Healing, stamina and eitr meads restore more without changing their cooldowns. Supported shield potions last longer and absorb more damage.

## Mod compatibility

### [ValheimCuisine](https://thunderstore.io/c/valheim/p/Xutz/ValheimCuisine/) — tested and supported

MeadMastery includes specific support for ValheimCuisine. **It’s optional.** Install both mods in the same profile and launch the game. No separate compatibility patch is needed.

- **Fermenter and Great Fermenter** — brew meads, ales and blaand as usual. Each bottle rolls for stars. Fermented foods stay unchanged.
- **Dvergr Cauldron** — eligible potions roll for stars too.
- **Crafted, purchased or looted potions** — supported 1★ potions can be concentrated in the Evaporator. From 2★ onward, you can split them in the Bottling Cask.
- **Cooking with mead** — recipes count different star levels together and use the lowest quality first.

Empty your stations before removing a mod that supplies drinks stored inside them.

### Other drink and brewing mods

MeadMastery can detect eligible drinks from other fermenters, but **other content mods haven’t been tested**. Want support for a favorite mod? [Open a GitHub issue](https://github.com/dotsenkodima04/MeadMastery/issues/new) with its Thunderstore link, version, drink name and how you make it. For a bug, include what happened and what you expected.

## Installation

Install MeadMastery with [r2modman](https://thunderstore.io/c/valheim/p/ebkr/r2modman/) or your preferred mod manager. Required dependencies are [BepInExPack Valheim](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/) and [Jötunn](https://thunderstore.io/c/valheim/p/ValheimModding/Jotunn/).

**Manual installation** — Install both dependencies. Copy the contents of the archive’s `plugins` folder into `BepInEx/plugins/MeadMastery/`. Keep `MeadMastery.dll` and `Assets` together.

**Multiplayer** — Install the same release on the server and every client. The server syncs balance settings.

After the first launch, look for `com.valmods.meadmastery` in your mod manager’s config editor. Each setting includes a description.

[Source code](https://github.com/dotsenkodima04/MeadMastery) · [Changelog](https://github.com/dotsenkodima04/MeadMastery/blob/main/thunderstore/CHANGELOG.md) · [Feedback and support](https://github.com/dotsenkodima04/MeadMastery/issues)
