# Mining Designations

*Current as of: v0.8.0*

## What it does

Auto Terrain Designations scans a mine tower's work area, finds the ore or material you want to target, and places mining designations automatically. Instead of drawing a large set of manual dig orders tile by tile, you let the mod build a connected designation region that follows the deposit.

The core workflow has five parts:

1. **Scan** — Sample the terrain under the tower and decide which 4×4 designation cells are worth mining.
2. **Filter** — Exclude poor or isolated tiles according to the selected ore filter and purity settings.
3. **Connect** — Fill holes and add corridors when needed so excavators and vehicles can reach the work.
4. **Ramp** — Try to add an access ramp from the tower area to the dig.
5. **Place** — Write the final mining designations into the world.

## How to use it

1. Select a mine tower.
2. Open the **Mining designations** panel in the inspector.
3. Adjust the per-tower settings if needed.
4. Leave **Scanning filter** on **Mixed mined material**, choose a specific product, or select **None** to plan accessways only.
5. Click **Create Designations**.
6. If needed, click **Clear** to remove the ATD mining designations and try again with different settings.

The panel also includes a **Remove Debris** action. This designates debris in the tower area for cleanup without running a full ore scan. This is useful to clean large areas of debris without spending Unity.

## Development build: queued creation

In the current unreleased build, requests for different towers wait in order.
Clicking Create Designations again for the same tower replaces its pending
request. Capture and calculation can be stopped before submission. Once the
mining batch is submitted to the game, it finishes without rollback; Clear can
remove the resulting ATD designations afterwards. Mining and access generation
remain separate phases.

## Inspector settings

Click the **gears** to the left of **Create Designations** to open **Tower settings**. **Scanner Limits** groups **Max layers to excavate** and **Absolute depth limit**. **Vehicle Behaviors** controls idle excavators and trucks. Click outside the popup or press Escape to close it.

Under **Visuals**, choose **Default**, **Yes** or **No** separately for predicted collapse, predicted dumping spread and the hazard fence. **Default** follows the current world setting. The game saves explicit choices with the tower and keeps them active when the inspector closes. They apply to hazards caused by the tower’s designations, including spillover beyond its area. If towers share a designation or their hazards overlap, a hazard remains visible wherever any contributing tower shows it. The two striped overlays still require visible terrain designations.

### `Max height diff`

Controls how much vertical difference ATD allows between neighboring designation cells.

- Lower values produce smoother, safer dig shapes.
- Higher values allow steeper excavation and can follow rougher deposits more aggressively.

### `Ramp width`

Controls the width of generated access ramps.

- `0` disables ramp generation.
- `1` (`AUTO`) generates a routed accessway using the largest suitable excavator.
- `2` (`T3`) generates a two-lane routed accessway for T3/Mega excavators.
- `3`–`5` use the legacy straight-ramp generator and reserve more width for vehicles.
- Routed accessways are enabled automatically for eligible modes; the old experimental toggle is no longer needed.

If ramp generation fails or produces a questionable result, ATD shows a warning notification on the tower.

### `Max layers to excavate`

Limits how many terrain layers ATD will dig down from the current surface.

- `∞` means no limit.
- Lower values are useful when you want a shallow surface pass instead of a full deep excavation.

### `Absolute depth limit`

Sets an absolute minimum elevation that ATD is allowed to dig to.

- `-∞` means no limit.
- Use this when you want to avoid digging below a known floor level.

### `Ore quality`

Controls how aggressively the scan rejects poor or contaminated ore.

- `Off` includes all matching tiles and digs to full depth.
- `Low` rejects only very weak ore.
- `Med` is a balanced setting for mixed deposits.
- `High` focuses on rich ore columns.
- `Max` is very selective and targets near-pure ore only.

### `Corridor clearance`

Controls whether ATD connects separated ore regions with passable corridors.

- `Off` leaves components separate.
- `1` allows narrow corridors for small and medium vehicles.
- `2` uses wider corridors suitable for mega vehicles.

### `Scanning filter`

- **Mixed mined material** is the default for new towers. It scans for useful products, excluding Dirt and Rock as targets, even when the tower area already has terrain designations.
- **None** plans accessways to existing terrain work or a planned Mine Tower. An empty area without a planned tower produces no designations.
- **An individual product** limits the scan to that product. Select **Dirt** directly to scan for it. Debris cleanup uses the separate **Remove Debris** action.

### `Dumping priority`

Controls ATD's active input demand for dumping and leveling designations managed by this tower. Trucks can deliver material to either type when the game marks it ready to accept fill. In **Help dumping** mode, tower-assigned trucks can also fill those designations once excavation work is clear.

- **1–15** — actively request products accepted by the tower for every eligible designation that can take fill. The control uses vanilla import-priority labels (**1 - high** through **15 - low**) and competes with other importers and dumping jobs under the normal priority rules.
- **Passive** — use vanilla passive dumping outside farmland filling. During farmland filling, the dropdown shows a yellow **15** with an info icon. The saved setting stays **Passive**. Selecting a priority from **1** to **15** applies that priority during filling and afterward.

Neutral storage contents can be used as active sources without changing storage sliders. Explicit storage-to-tower routes, disabled outputs, protected quantities, reachability, truck filters, and vanilla partial-load and continuation rules still apply. A designation outside all tower areas remains governed by global dumping rules. During farmland filling, the tower's current dumpable products determine which materials can be delivered.

Set the tower’s priority above the product picker in **What can be dumped here**. The default is **Passive**. The world default is in **Mod Settings → Defaults**. **Save as global default** writes that world default to `ATDsettings.json` for future worlds. Existing towers keep their concrete priority when the world default changes. The console command `atd_set_dumping_priority 1..15|Passive` changes the current world's default (omitting the argument reports it).

## Ore composition panel

Open a mine tower or an assigned excavator to see the remaining quantity, percentage and estimated units per minute (`/m`) for each material. The scan covers all 16 tiles of each managed mining or leveling designation, including ramps and partially completed cuts.

**Include landslides** is on by default. Turn it off to count only material directly above the target surfaces. With it on, ATD also estimates material from the surrounding banks using the collapse predictor. A bank can extend beyond the managed area. ATD counts overlapping cuts once within each tower. Separate towers may count the same ground, so avoid adding their forecasts together if their areas or slopes overlap. Planned dumping is ignored. The checkbox saves immediately to `ATDsettings.json` for all games.

The tower total includes every assigned excavator except those manually paused. Each excavator shows its own potential output even while paused. Unassigned excavators have no composition panel. Use the vanilla selector for individual priorities. Tower cards still let you set a common priority. Priorities change the extraction order and leave the long-term forecast unchanged.

Truck capacity affects unloading time. ATD checks compatibility separately for each excavator model and gives every assigned compatible truck equal weight. For example, a Standard Excavator with eight pickups and eight standard trucks uses the average of the two unloading times. A Mega ignores those pickups. If no compatible trucks are assigned, the panel uses the original reference estimate for planning. An excavator in that situation can still be stuck with a full bucket.

The forecast assumes a typical working face, continuous operation and adequate hauling and sorting. Doubling a fleet of identical trucks leaves the estimate unchanged. Local terrain, traffic, fuel and maintenance can change actual production. Unsupported excavators are flagged and excluded. A dash means no estimate is available. Zero means no active capacity.

ATD scans mine towers one at a time in the background. Opening a tower or an assigned excavator shows the last available forecast immediately. If there is no forecast yet, the panel shows placeholder cards and gives that tower priority.

While the panel is open, it refreshes about every ten seconds and after designation edits. The previous results stay visible during a scan. The refresh button is disabled until the new figures are ready.

## Ore Sorting Plant exports

ATD adds export controls to **Ore Sorting Plant** inspectors. Use the export
route panel to assign a destination building for all sorted products or for a
specific output, then set the plant's export priority alongside the normal
import controls. Routes are saved per plant.

The optional **assigned trucks only** control limits cargo collection and
delivery at that plant to its assigned trucks (and trucks assigned to
participating mine towers). Leave it disabled to keep vanilla truck selection.

## Excavator priority

When you set a mining priority from the ore composition cards, ATD stores it per tower and reapplies it to newly assigned excavators.

This means:

- you do not need to re-set the same priority every time a new excavator is assigned
- resetting the tower priority to none lets excavators use their normal behavior again

## Corner designations

ATD also adds manual **Corner Designations** for terrain tools, but they are useful well beyond the automatic mining workflow.

See [Corner Designations](corner-designations.md) for the standalone guide.

## Global settings and console commands

The per-tower settings in the inspector are separate from the global defaults. On Windows, ATD keeps those defaults in `%APPDATA%\Captain of Industry\ModConfigs\AutoTerrainDesignations\ATDsettings.json`. If the old file is still in the mod folder on first load, ATD copies it to the new location.

### Vanilla fixes

The per-world **Filter ore spikes** option is enabled by default. It detects
isolated, ultra-thin ore columns that extend far below the surrounding vanilla
deposit and prevents those anomalous tails from pulling the mine floor down.
The correction changes only how ATD interprets selected ore while planning;
it does not alter terrain or existing designations.

Bedrock is mineable and produces 2.5 times as much Rock as ordinary rock for
the same excavated volume. In captured spike-affected mines, this correction
reduced planned bedrock excavation by up to 99% locally and 36% across entire
designation plans.

Spike filtering runs before **Ore quality**, connectivity, bottom flattening,
and corner smoothing. Turning it off restores the unfiltered ore interpretation
for newly created Mining Designations.

### Terrain safety

The per-world **Avoid ocean** and **Avoid buildings** options also apply to regular mining plans. ATD removes mine cells that directly overlap ocean or a building safety perimeter before evaluating the remaining mine edge. It then avoids exterior terrain work that would reach protected ocean or buildings. **Safety policy** controls the combined landslide prediction and protected-area buffer from `MIN` through `MAX`; `MED` is the default. **Harvest disrupted trees** marks trees in the final mine body and its disturbance zone only when enabled; disabling it creates no ATD tree harvest orders.

### PERFORMANCE

The per-world **Use worker thread** option is enabled by default. It runs
pure access and mining planning on ATD's dedicated worker thread to reduce
game-thread stalls. Disable it for compatibility troubleshooting. Planning
then runs on the game thread and may cause pauses, especially in large mines.
The execution-mode change applies to new planning requests; an active request
finishes using its selected backend.

The per-world **Reduce oversized areas** option is also enabled by default.
If the normal access snapshot would exceed its configured memory ceiling, ATD
tries one smaller, geometry-only corridor around the current access sources
and goals. Its purpose is to find some usable route in very large modded tower
areas; it may choose a different route than a full-area search. A failed
reduced search is inconclusive and does not prove that the full area has no
route.
**Save as global default** makes the current world settings the defaults for new worlds.

### Hybrid access search (experimental)

**Hybrid access search (experimental)** is on by default. Change it in ATD's
**Accessways** tab. It requires **Use worker thread** under **World settings**.
Existing worlds keep their saved choice. **Create Designations** uses it for narrow T1/T2 routes
and wide T3/Mega routes. **AUTO** picks the width from the excavators as
usual. Without excavators, AUTO stays off. Straight-only modes and automatic
farming keep their usual behavior.

When a route is ready, use the map pin to jump to its start. The cyan
line follows the route on the current surface, even above a deep mine.
Yellow squares mark proposed terrain work and cleanup. The panel shows
travel, weighted landscaping and total cost, which also includes fixed
charges. A cheaper route replaces the preview as soon as it is ready.

- **Accept route** stops refinement and sends the displayed route through
  the usual placement and vehicle access checks. If a check fails, ATD
  won't substitute an unseen straight ramp.
- **Cancel search** discards the preview and stops the remaining access
  search. Mining designations and routes already placed stay in the world.
- **If you wait**, ATD automatically accepts the cheapest valid route as
  soon as the search finishes. All three passes share the search timeout,
  normally 60 seconds. If time runs out during refinement, ATD keeps the
  best route found so far. Placement still has to pass the usual checks.

Changes to designations in the search area can invalidate the preview.
Run **Create Designations** again if that happens. Saving the game preserves
the setting. An unaccepted preview disappears on reload.

Useful console commands:

| Command | What it does |
|---|---|
| `atd_get_settings` | Prints the current global defaults and purity arrays. |
| `atd_set_max_height_diff n` | Sets the global default maximum height difference between adjacent designation cells. |
| `atd_set_ramp_width n` | Sets the global default ramp width. |
| `atd_set_max_layers_to_excavate n` | Sets the global default surface-depth limit. `0` means no limit. |
| `atd_set_max_depth_to_dig_to n` | Sets the global default minimum elevation. Use `-` for no limit. |
| `atd_set_ore_purity_level n` | Sets the global default ore purity preset. |
| `atd_set_bottom_flattening on\|off` | Toggles the extra bottom-flattening pass. |
| `atd_set_bottom_flattening_strength n` | Sets how aggressively the bottom-flattening pass levels the designation floor (1–10). 1 = mildest (few tiles affected), 5 = median target (default), 10 = strongest (everything pulled to the deepest tile). |
| `atd_set_safety_policy MIN\|LOW\|MED\|HIGH\|MAX` | Applies a World safety preset. |
| `atd_set_landslide_predictor_slope_factor n` | Sets the expert slope factor behind **Safety policy**. |
| `atd_set_landslide_buffer n` | Sets the expert protected-area buffer behind **Safety policy**. |
| `atd_set_min_corridor_clearance n` | Sets the global default corridor clearance. |
| `atd_set_ramp_notifications on\|off` | Enables or disables ramp access warning notifications on mine towers (Failed, Truncated, NotAccessible icons). |
| `atd_set_auto_release_when_idle on\|off` | Sets the global default for the **Auto-release when idle** feature; individual towers can override this via the inspector toggle. |
| `atd_set_dumping_priority 1..15\|Passive` | Sets the current world's default dumping priority. Lower numbers are more urgent; `Passive` uses vanilla dumping and only imports from active exporters. |
| `atd_set_access_astar on\|off` | Switches the access-search algorithm for the current session. A* is enabled by default and this choice is not saved. |
| `atd_save_settings` | Writes the current in-memory defaults to `ATDsettings.json`. |
| `atd_reset_to_defaults` | Resets the in-memory defaults to the built-in values. |

For setter commands, omit the value (or values) to print the currently set value to the console and ATD log without changing it.

## Things to know

- ATD only clears mining designations that it recognizes as mining work. It does not bulk-remove unrelated designation types when using the clear action.
- Placing new mining designations can still overwrite other designation types if they occupy the same origin tile.
- Ramp generation tries to avoid buildings, but steep terrain or poor access can still require manual adjustment.
