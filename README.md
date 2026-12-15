# Glamourer Release Order

A small companion plugin for Glamourer. Type `/gro` in game to open a gear picker that lists every item for a slot in release order (newest first by default, grouped under patch headers). Clicking an item applies it through Glamourer, the same as picking it in Glamourer's own window, and keeps the dyes already on that slot.

## Install (custom plugin repository)

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into the empty box, click the **+**, make sure its **Enabled** box is ticked, then click **Save and Close**:

   ```
   https://raw.githubusercontent.com/CToss/GlamourerReleaseOrder/main/repo.json
   ```
3. Type `/xlplugins`, search for **Glamourer Release Order** under **All Plugins**, and click **Install**.
4. Type `/gro`.

Updates arrive through Dalamud like any other plugin. If you used the dev plugin before, remove it from **Dev Plugin Locations** first so the two copies don't clash.

## Releasing a new version

Bump `<Version>` in `GlamourerReleaseOrder.csproj`, build, put the built `latest.zip` (the `.dll`, `.json` and `.deps.json` at its root) in `dist/`, and set `AssemblyVersion` and `LastUpdate` in `repo.json` to match. Dalamud offers the update once that is on `main`.

## Install as a dev plugin

1. Put `GlamourerReleaseOrder.dll` and `GlamourerReleaseOrder.json` (from the `plugin` folder) together in a folder on your PC, for example `C:\FFXIV\DevPlugins\GlamourerReleaseOrder\`.
2. In game, type `/xlsettings`, open the **Experimental** tab, and under **Dev Plugin Locations** add the full path to the `.dll` (or its folder). Click the **+**, then **Save and Close**.
3. Type `/xlplugins`, go to **Dev Tools > Installed Dev Plugins**, and enable **Glamourer Release Order**.
4. Type `/gro`.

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

## Where the release order comes from

Patch data bundled from FFXIV Teamcraft's item-to-patch table (about 51,000 items, up to patch 7.57). Items released after that are listed under "Newer than bundled data", sorted by item ID. Within one patch, items are sorted by item ID.

## Build from source

Needs the .NET 10 SDK. In the `source` folder run `dotnet build -c Release`. On Windows with XIVLauncher installed the Dalamud SDK finds Dalamud on its own; elsewhere, set `DALAMUD_HOME` to a folder with Dalamud's files.

## Data credits

`Data/item-patch.tsv` and `Data/patches.tsv` are converted from FFXIV Teamcraft's `item-patch.json` and `patch-names.json` (github.com/ffxiv-teamcraft/ffxiv-teamcraft). Glamourer IPC labels match Glamourer.Api (Ottermandias).
