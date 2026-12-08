# Genshin Material Planner

[简体中文](README.md)

A Windows desktop planner for Genshin Impact character and weapon upgrades, shared material inventory, and weekly domain schedules.

**[Download v0.6.5](https://github.com/shmilyfuu/genshin-material-planner/releases/tag/desktop-v0.6.5)**

[GitHub download](https://github.com/shmilyfuu/genshin-material-planner/releases/tag/desktop-v0.6.5) · [CNB formal releases](https://cnb.cool/ethanshmily/github-mirror/-/releases/tag/genshin-material-planner) · [CNB test releases](https://cnb.cool/ethanshmily/github-mirror/-/releases/tag/genshin-material-planner-test) · [Development builds](https://github.com/shmilyfuu/genshin-material-planner/actions/workflows/build-webview2.yml)

![Genshin Material Planner desktop interface](docs/images/screenshot.png)

## Features

- A workspace combining the weekly domain schedule, active goals, material inventory, and cultivation calculations, with drag-and-drop goal ordering.
- An integrated goal editor with character and weapon catalogs, name search, rarity, element, and weapon type filters. Ascension controls display stage numbers 0–6 (0 before ascension), capped at stage 4 for one- and two-star weapons.
- Multiple upgrade goals with level, ascension, talent, pause, and completion settings; level and talent values can also be edited directly on cultivation cards.
- Independent instances of identical weapons, with options to link existing weapons or create new instances. All five weapon rarities are supported; one- and two-star weapons cap at Lv.70.
- Catalog ordering by goal and ownership status, preview status, release date, and rarity; preview objects are marked with an asterisk.
- Shared inventory calculations for ascension, talents, character EXP books, weapon enhancement ores, and Mora across goals.
- Combined and individual cultivation calculations. Click the combined goal heading to expand or collapse it; the shortage-only filter retains remaining shortages after crafting and unknown inventory and remembers its setting.
- Weekly domain schedules for active upgrade goals.
- Manual inventory fields select their contents when clicked; quick-add quantities with a live preview and confirmation or Enter.
- Separate local planner accounts, goals, manual inventory, and synchronized inventory.
- GGScanner GOOD v3 imports for character and weapon progression, plus planner configuration import/export.
- Local game data is loaded first, with remote checks in the background. Lunaris is a fallback when Nanoka is unavailable; valid cached data remains available offline.
- Game artwork uses Snap Hutao as the preferred source, with multiple fallback sources, persistent caching by original icon name, and background prefetching of character, weapon, inventory, and goal material artwork. Confirmed missing artwork is retried after 24 hours or an application upgrade.
- A centered waiting indicator during blocking synchronization, loading, and import tasks.

### Miyoushe inventory synchronization

QR login, saved accounts, token refresh, and mainland China Genshin UID selection. Material requests use the complete official character and weapon calculator catalogs.

Raw inventory is recovered per crafting family using demand, shortages and direct surplus observations. Additional requests resolve uncertain tiers; proven lower bounds are marked separately. Each planner account stores separate manual and synchronized inventories. The selected mode controls shortages and the weekly schedule. Synchronized inventory is read-only; manual inventory is editable. Compare the two inventories and apply all confirmed quantities to manual inventory, including zero. Lower bounds and unknown quantities leave manual records intact. Unknown quantities remain empty. A completed synchronization replaces the synchronized inventory snapshot. Some material quantities may remain unknown or available only as lower bounds.

## Installation and updates

Download the Windows x64 ZIP from [GitHub Releases](https://github.com/shmilyfuu/genshin-material-planner/releases/tag/desktop-v0.6.5) or [CNB Releases](https://cnb.cool/ethanshmily/github-mirror/-/releases/tag/genshin-material-planner), extract it to a writable folder, and run `GenshinPlanner.exe`.

Requires Windows 10/11 x64 and Microsoft Edge WebView2 Runtime. The .NET runtime is included.

Select Add Goal to open the integrated editor, choose a character or weapon, configure its current and target levels, ascension, talents, and linked weapon as applicable, then save. Select an active goal to view its materials, edit ranges on the cultivation cards, or use the completion and pause controls to manage calculation.

The app checks for updates on startup or from Settings. Choose GitHub or CNB as the preferred update source and optionally enable test releases in Settings. GitHub and formal releases are selected by default. The alternate source is used on timeout or request failure. Update preferences are saved locally. Failed downloads can be retried from the other source for the same version. Download progress shows the active source and current speed; sustained slow downloads offer a choice to continue or switch sources. Updates are verified using SHA-256.

Back up the `data/` folder before updating. Replace application files with the new release while retaining this folder.

Planner data and caches are stored locally. Miyoushe credentials are encrypted using Windows DPAPI for the current Windows user and stored under `data/Miyoushe/`. Planner exports contain planner and inventory data only. Signing in again is required after moving to another Windows user or computer.

## Data sources

- [Nanoka](https://nanoka.cc/): character, weapon, material, and live/preview data.
- [Lunaris](https://api.lunaris.moe/): fallback character, weapon, and material data, subject to available version information.
- [Snap Hutao](https://static-tiny.snapgenshin.cn/): preferred game artwork source.
- [Enka Network](https://enka.network/) and [Yatta](https://gi.yatta.moe/): fallback game artwork.
- [GachaTracker](https://www.gachatracker.app/games/genshin/): release dates.
- [Snap.Metadata](https://github.com/SnapHutaoRemasteringProject/Snap.Metadata): historical banner data.
- Miyoushe enhancement calculator: inventory observations.
- [SeelieEx](https://github.com/KeyPJ/seelieEx): reference for material requests.

Changes to external services may affect data loading and synchronization. Valid local data is retained when online checks fail; new data and missing artwork require network access.

## Development

The [desktop/GenshinPlanner/](desktop/GenshinPlanner/) application uses WPF, WebView2, and JavaScript ES modules. Install the .NET 10 SDK and Node.js, then run from the repository root:

```powershell
node --test desktop/GenshinPlanner/tests/*.test.mjs
dotnet publish desktop/GenshinPlanner/GenshinPlanner.csproj -c Release -r win-x64 --self-contained true -o desktop/publish
```

The primary development branch is `main`. GitHub Actions produces Windows ZIP archives and SHA-256 checksums. Explicit releases publish identical ZIP and SHA-256 assets to GitHub and the public CNB repository. CNB uses separate fixed release and test categories, retaining the latest three versions of each with a verified project manifest. Formal versions use three components (e.g. `0.6.5`); test versions append a fourth component (e.g. `0.6.5.1`). GitHub formal releases use `desktop-vX.Y.Z` and test prereleases use `desktop-vX.Y.Z.N`. Automatic updates include test releases when the corresponding setting is enabled. Historical browser extension source is archived at [release/v1.5.1](https://github.com/shmilyfuu/genshin-material-planner/tree/release/v1.5.1).

## Feedback and copyright

Include the application version, Windows version, relevant character or weapon, and error details when reporting issues.

This is an unofficial project, unaffiliated with HoYoverse, miHoYo, or third-party data providers. This repository does not provide an open-source license. Except where applicable law permits otherwise, copying, modification, redistribution, or reuse requires permission from the copyright holder. Third-party names, data, and images are subject to their respective owners' terms.
