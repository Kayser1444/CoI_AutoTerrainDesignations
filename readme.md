# :pick: Automatic Terrain Designations
One Mine — One Click.

## :clipboard: Overview
Kayser’s Automatic Terrain Designations is a quality-of-life mod for Captain of Industry that **generates tailored mining designations for your mine towers**. Instead of manually creating designations across complex ore deposits, the mod analyzes terrain depth and places connected mining orders that follow the contours of the deposit. **Once you play with it, you do not want to go back**.

## :gear: Features
- **Terrain clipboard** — Copy, cut and paste mining, dumping, leveling and farmland designations. In a mixed selection, turn on the terrain toggle to capture only designations. Rotate or flip a pattern, adjust its height and drag to repeat it in a line or grid.
- **Terrain blueprints** — Open **Blueprints → Terrain → New** and select existing designations to save a pattern for other worlds. Use **Update** to replace the pattern while keeping its name, description and folder. Export and import individual blueprints or whole folders as strings.
- **Create Designations** — Scan and plan on a dedicated worker thread, then place the complete mine in one fast batch
- **Bottom flattening** — Under **Player**, use 1–9 to smooth uneven mine floors while following the ore body. The default is 5. Use 0 to skip smoothing or 10 to level each connected area at its deepest point.
- **Excavation without a Mine Tower** — Free excavation is on by default in new worlds and lets unassigned excavators work eligible Mining designations outside tower areas using compatible global trucks
- **Terrain disturbance** — Predicted collapse (black and yellow) and dumping spread (brown and yellow) are enabled by default. Open the terrain designation overlay to see the predictions. Toggle either layer in This World. Leveling can contribute to either layer. With both enabled, checks mark overlap and red-and-yellow checks warn where dumping and digging may undo each other. Farm work is excluded. Nearby terrain changes refresh the predictions. Completed work and isolated hazard patches smaller than 16 terrain tiles are excluded.
- **Hazard fence** — **Show hazard fence** in **This World → Terrain disturbance** is on by default. It marks the exposed rim of a pit or pile with upright timber stakes and warning tape. Taller posts carry alternating stop-hand and falling-rock signs above the boards, facing people approaching from outside the hazard. The fence bridges small bays and stops at shorelines and map edges. A larger wooden post marks each open end. The cosmetic fence stays visible when terrain designations are hidden. Vehicles can drive through it, and you can build over it.
- **Filter ore spikes** — Correct isolated ultra-thin vanilla ore tails before they drag a mine deep into high-yield bedrock
- **Generate Ramps** — Generate access ramps to connect new dig areas to the surface. Experimental Hybrid access search previews and refines eligible worker-thread routes by default
- **Global Pathfinder** (experimental) — Enable it in **This World**. Draw an empty destination area away from the tower, select **None** and click **Create Designations**. ATD can place work outside the area. Move the area or use another tower if the work needs coverage.
- **Clear Designations** — Easily clear ATD mining designations within a tower's area
- **Ore composition** shows material quantities, percentages and estimated output per minute for the tower and each assigned excavator. **Include landslides** adds material expected to fall into the excavation.
- Open **Tower settings** with the gears beside **Create Designations** to change scanner limits, idle behavior and hazard visibility. Find **Dumping priority** above the dumpable products.
- Set **Mining Priority** on tower level
- **Ore Sorting Plant** — Drag a product to another output port to move it. Hold **Ctrl** when dropping to copy it. Route output to compatible storages and Mine Towers, set export priority, and assign trucks.
- **Mod Settings** — Steam Cloud can sync your personal settings and new-world defaults across PCs. Manage sync under **Player**. **This World** stays with the current save. See the [settings guide](docs/player/mining-designations.md#settings-and-console-commands) for local settings, resets and upgrades.
- **Corner Designations** for manual placement
- **Farmland designations** and **Farm Placement Assist** prepare plots and farm footprints with farmable soil

## :zap: Quick Start Guide
1. Select a mine tower
2. Ensure the tower area covers a body of some resource
3. Click **Create Designations** to generate designations
4. Adjust settings, clear designation, and recreate until happy
5. Watch your mining crews dig out the entire deposit

Leave a :heart: if you found this mod useful.

---

## Documentation

### Player guides
- [Copy, cut and save terrain designations](docs/player/terrain-blueprints.md)
- [Excavation without a Mine Tower](docs/player/default-mine.md)
- [Corner Designations](docs/player/corner-designations.md)
- [Mining Designations](docs/player/mining-designations.md)
- [Farmland preparation](docs/player/farming-designations.md)

### Modder/API docs
- [Mining Designations API](docs/api/mining-designations.md)
- [Farming API](docs/api/farming.md)

### Developer notes
- [Mining Designations Architecture](docs/dev/done/mining-designations.md)
- [Corner Designations Architecture](docs/dev/done/corner-designations.md)
- [Farmland preparation architecture](docs/dev/done/farming-designations.md)
- [Runtime State and Save-Detached Attachments](docs/dev/done/runtime-state.md)

## Installation

Update 4.3 compatibility remains **technical and experimental**, with extensive gameplay testing still outstanding. On Update 4.3, use **Build 625 or newer**. This version requires Update 4.3.
- Download the latest version of the mod from GitHub Releases
- Extract the mod folder into your Captain of Industry mods directory (`%AppData%\Captain of Industry\Mods`)
- Enable the mod when loading or starting a new game
- Can be safely removed from saves
- Removing ATD while unassigned excavation is active may discard transient cargo in excavator buckets or trucks
- Works with other mods that don't conflict with mining tower inspector
- Requires Captain of Industry `0.8.5` or newer; older versions may work but are not supported or tested.

## Build from source
- Install the .NET SDK with .NET Framework 4.8 targeting support
- Install PowerShell 7 and make sure `pwsh` is on your PATH
- Make sure Captain of Industry is installed, or set `CAPTAIN_INDUSTRY_MANAGED_PATH` to the game's `Captain of Industry_Data\Managed` directory
- Run `.\build.ps1 -Configuration Release`
- The release zip is created in the project root

Edit English UI text in `src/ATD.Localization.cs`. Debug and Release builds automatically update matching entries in `translations/en.json` and add new keys. Other languages and keys defined outside that file are preserved. Restart the game after building to see the changes.

## License
ATD bundles [Json.NET](https://www.nuget.org/packages/Newtonsoft.Json/13.0.4). The release includes its MIT notice in `Newtonsoft.Json.LICENSE.md`.

ATD code is licensed under the [MIT License](LICENSE). The fence posts use a reduced copy of Kayser1444's Rough Timber albedo from Kayser's Pre-Industrial Era, licensed under the [Captain of Industry Open License 1.0](assets/KPIE/LICENSE.md).

## Attribution and trademarks

Auto Terrain Designations is an unofficial, community-made mod for Captain of Industry.

Captain of Industry, MaFi Games, and related names, trademarks, game code, and assets are the property of MaFi Games. This mod is not affiliated with, endorsed by, or sponsored by MaFi Games.

This repository does not intentionally include Captain of Industry game code, game assets, or other MaFi Games intellectual property. If any such material is found to have been included by mistake, I intend to correct it promptly upon discovery or notice.

## Credits
@moriarty8501 for encouragement, testing, and general support

## User Testimonials
"THIS IS THE BEST DAM MOD EVER >:O"
