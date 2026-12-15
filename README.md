# Glamourer Reforged

<img src="images/icon.png" width="96" align="right" alt="Glamourer Reforged icon">

Formerly **Glamourer Release Order**. A small companion plugin for Glamourer. Type `/gro` in game to open a gear picker that lists every item for a slot in release order (newest first by default, grouped under patch headers). Clicking an item applies it through Glamourer, the same as picking it in Glamourer's own window, and keeps the dyes already on that slot.

## Install (custom plugin repository)

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into the empty box, click the **+**, make sure its **Enabled** box is ticked, then click **Save and Close**:

   ```
   https://raw.githubusercontent.com/CToss/CTossFFXIVRepos/main/repo.json
   ```

   This is CToss's plugin list, which also offers [Submarine Route Planner](https://github.com/CToss/Submarine-Route-Planner-FFXIV). The older link `https://raw.githubusercontent.com/CToss/GlamourerReleaseOrder/main/repo.json` still works, but the link above is preferred. If you have the old one, swap it for the new one (keeping both shows the plugin twice).
3. Type `/xlplugins`, search for **Glamourer Reforged** under **All Plugins**, and click **Install**.
4. Type `/gro`.

Updates arrive through Dalamud like any other plugin. If you used the dev plugin before, remove it from **Dev Plugin Locations** first so the two copies don't clash.

## Releasing a new version

Bump `<Version>` in `GlamourerReleaseOrder.csproj`, build, put the built `latest.zip` (the `.dll`, `.json` and `.deps.json` at its root, plus `images/icon.png`) in `dist/`, and set `AssemblyVersion` and `LastUpdate` to match in both `repo.json` here (the older link) and the Glamourer Reforged entry of `repo.json` in [CToss/CTossFFXIVRepos](https://github.com/CToss/CTossFFXIVRepos). Dalamud offers the update once that is on `main`.

## Install as a dev plugin

1. Put `GlamourerReleaseOrder.dll` and `GlamourerReleaseOrder.json` (from the `plugin` folder) together in a folder on your PC, for example `C:\FFXIV\DevPlugins\GlamourerReleaseOrder\`.
2. In game, type `/xlsettings`, open the **Experimental** tab, and under **Dev Plugin Locations** add the full path to the `.dll` (or its folder). Click the **+**, then **Save and Close**.
3. Type `/xlplugins`, go to **Dev Tools > Installed Dev Plugins**, and enable **Glamourer Reforged**.
4. Type `/gro`.

For the plugin icon to show for a dev plugin, keep the `images` folder (with `icon.png`) next to the `.dll`.

Glamourer must be installed and enabled. Built against Dalamud API 15 (Dalamud 15.0.4.2, December 2026).

## Window

- **Left side**: one row per slot, like Glamourer's Equipment panel, with the item's icon, name and patch. Left-click a slot to browse it, right-click to remove the item, middle-click to remove its dyes. The color squares on the right of each row are its dye channels: click one to pick a dye.
- **Right side**: every item for that slot with its icon, grouped under patch headers, newest first. Click one to apply it. **Remove item** clears the slot.
- **Apply to**: you or your current target.
- **Search** and **expansion** filters, **Newest first**, and **By item ID** (sorts by the game's item ID instead of patch data; about one in five items is out of patch order that way).
- **Same weapon type** (weapons): only list weapons of the type in that slot now, like Glamourer.

### Customization tab

- **Hairstyle** and **Face Paint**, listed for your character's race and gender with their preview pictures. Styles you get at character creation are grouped first; unlockable ones (Modern Aesthetics / Modern Cosmetics) are grouped by the patch their unlock item came out in. Click one to apply it through Glamourer; nothing else about your character changes.
- **Open Glamourer** for height, face, colors and the rest.

### Dyes tab

- **Dyes** (left): every dye, grouped like the game's dye window (whites and greys, reds, browns, yellows, greens, blues, purples, special), with a search box. Click a dye to set your **main** dye, right-click to set the **accent**. Turn off **Include metallic dyes** to hide those.
- **Your palette**: click **Main** or **Accent** to choose which one a dye click changes (the other one is on right-click). **Swap** and **Clear** are next to them.
- Tick the slots to dye (head, body, hands, legs, feet, weapons). With **Dye the ticked slots as soon as I click a dye** on (the default) every pick is tried on straight away; otherwise use **Apply main + accent**, **Main dye only** or **Remove dyes**. Applied through Glamourer, so nothing is spent.
- **Dyes that go with your main dye**: pick a scheme (similar shades, complementary, analogous, triadic, split complementary) and it lists the closest real dyes for it (measured in CIE Lab, so "closest" is what the eye sees), plus neutrals. Click them like any other dye.
- **Advanced: match any color** (folded away): enter any color and see the closest dyes.

### Fashion Report tab

- Shows this week's theme and the hint for each of the 11 slots once the game has loaded them: talk to the Masked Rose at the Gold Saucer (or open the Fashion Report) once.
- Pick a slot to list the gear you own for it, grouped by patch, with a search box. Click a piece to try it on through Glamourer.
- "Gear you own" counts your bags, armoury chest and saddlebags, plus the glamour dresser and armoire once you have opened them (they are remembered per character).
- **Preview my best outfit this week** puts on the outfit the Masked Rose scored highest.
- Limit: the game only gives the hint names, not which items match them (that is decided on the server), so the tab can't pick the right pieces for you. **Find this week's answers online** opens the community guides (Kaiyoko Star's weekly posts); search for the item names they list.

### Collections tab

- **Minions, Mounts, Emotes, Orchestrion Rolls**, each with how many you have and a progress bar. Collected status comes from the game.
- The list is grouped by the patch each one was released in, newest first, with **All / Missing / Collected**, search, and **Market board only** (only things whose unlock item can be bought).
- **What's next to farm** lists only what you are missing, oldest patch first. Hover a row to see the unlock item and whether it can be traded.

## Where the release order comes from

Patch data bundled from FFXIV Teamcraft's item-to-patch table (about 51,000 items, up to patch 7.57). Items released after that are listed under "Newer than bundled data", sorted by item ID. Within one patch, items are sorted by item ID.

## Build from source

Needs the .NET 10 SDK. In the `source` folder run `dotnet build -c Release`. On Windows with XIVLauncher installed the Dalamud SDK finds Dalamud on its own; elsewhere, set `DALAMUD_HOME` to a folder with Dalamud's files.

## Data credits

`Data/item-patch.tsv` and `Data/patches.tsv` are converted from FFXIV Teamcraft's `item-patch.json` and `patch-names.json` (github.com/ffxiv-teamcraft/ffxiv-teamcraft). `Data/collect-patch.tsv` (minion, mount, emote and orchestrion patches) is converted from xivapi's ffxiv-datamining-patches (`Companion`, `Mount`, `Emote`, `Orchestrion`), the same tables Teamcraft builds its patch data from. Glamourer IPC labels match Glamourer.Api (Ottermandias).

## Name and icon

The plugin is shown as **Glamourer Reforged**, but its internal name, assembly and repository stay `GlamourerReleaseOrder` on purpose: Dalamud identifies a plugin by its internal name, so changing it would make Dalamud treat it as a new plugin, break updates for existing installs and drop saved settings. The slash command is still `/gro`.

The icon (`images/icon.png`, 512x512) is generated by `images/make_icon.py` (needs Pillow): `python3 images/make_icon.py images/icon.png icon64.png`.
