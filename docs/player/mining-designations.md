# Mining Designations

*Current as of: v0.8.0*

## What it does

Auto Terrain Designations scans a mine tower's work area and places mining designations that follow the selected deposit. Separate patches can have their own dig orders without a corridor between them.

The core workflow has five parts:

1. **Scan** — Sample the terrain under the tower and decide which 4×4 designation cells are worth mining.
2. **Filter** — Exclude poor or isolated tiles according to the selected ore filter and purity settings.
3. **Connect** — Fill holes and add corridors where the amount of material in a patch justifies the extra digging.
4. **Ramp** — Try to add an access ramp from the tower area to the dig.
5. **Place** — Write the final mining designations into the world.

## Read a slope

Two small chevrons point uphill on each sloped mining, dumping or leveling designation. They follow the planned heights, so you can check a ramp in the placement preview before any digging starts. Flat cells have no arrows.

Arrows are on by default. To hide them across your saves, turn off **Mod Settings → Auto Terrain Designations → Player → Show uphill arrows**.

## Remove designations

Choose Mining, Dumping, Leveling, Farmland or Forestry. Hold the keys **before** starting a right-click or right-drag. Only matching cells turn red. Releasing a modifier during the drag keeps the original filter.

| Gesture | What it clears |
|---|---|
| Right-drag or the vanilla Ctrl + left-drag | All designation types |
| Shift + right-drag | Completed work across types |
| Ctrl + right-drag | Only the active tool's type |
| Ctrl + Shift + right-drag | Only completed work of that type |

During a filtered drag, small icons appear beside the vanilla broom cursor. Ctrl adds the active tool's icon and Shift adds a green checkmark. For example, in Mining, Ctrl + Shift shows the down arrow and checkmark beside the broom. This clears finished cuts while keeping unfinished cuts and all dumping orders.

Completed work includes fulfilled mining, dumping and leveling orders and ready farmland with no queued farm. Farm preparation and its temporary access work count as farmland. Forestry stays active through repeated harvests, so Ctrl + Shift in Forestry clears nothing. Use Ctrl + right-drag to remove forestry alone.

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

Predicted dumping spread uses the loosest material allowed by any mine tower that owns the designation, including paused towers and placed construction ghosts. You can compare rock alone with dirt and rock while the game is paused. If another owner still allows dirt, removing it from one tower may leave the markers unchanged. Forestry towers do not count. Designations without a mine tower use global dumping rules.

The preview shows the planned material mix. While all owners are inactive, trucks can still dump under global rules. The route planner accounts for both possibilities.

### `Max height diff`

Controls how much vertical difference ATD allows between neighboring designation cells.

- Lower values produce smoother, safer dig shapes.
- Higher values allow steeper excavation and can follow rougher deposits more aggressively.

### `Ramp width`

Controls the width of generated access ramps.

- `0` disables ramp generation.
- `1` (`AUTO`) sizes the mine corridors and the ramp for the same excavator. A T3/Mega excavator gets a two-lane approach.
- `2` (`T3`) generates a two-lane routed accessway for T3/Mega excavators.
- `3`–`5` use the legacy straight-ramp generator and reserve more width for vehicles.
- Routed accessways are enabled automatically for eligible modes; the old experimental toggle is no longer needed.

Routed accessways can cross tree planting designations wherever the selected excavator can drive. ATD leaves those designations in place. Trees, steep slopes and other obstacles can still block the route.

On steep hillsides, the single-lane guide looks for enough room to climb along the slope. The first pass favors cuts into the hillside where a raised road would spill far downhill. Later passes can try other heights, longer banks and a wider area.

Before offering a route, ATD checks whether projected dumping or collapse would reach the ground vehicles need to cross, including the approach to the ramp and the space needed around turns. Changing materials updates the markers. To change an already placed route, clear it and run the search again.

On a switchback, the upper bank needs room to settle without refilling the excavation below. ATD checks the spacing as it searches and projects cuts and fills along exposed edges and around outside corners before offering a route. It allows for the selected tower’s planned materials and the current dumping permissions in the search area. This safety margin can rule out a route that would work with a particular material.

### Finding blocked work

After you use **Create Designations** on a mine tower, ATD monitors its
mining, dumping and leveling work, including orders you draw by hand.
One warning counts the clusters that lack access across monitored towers.
**Click the warning** to move the camera to a blocked cluster and outline
it in orange. Click again to visit the next one.

ATD checks routes from the tower and from the positions of its assigned
excavators. An excavator already in a pit can keep working even if the
route from the tower has closed. Without an assigned excavator, ATD uses
the ramp planning settings. When ATD cannot prove access, it waits for
at least one simulated minute without progress toward the target heights
before warning you. Paused time does not count.
The tier you select still determines the size of new ramps.

An excavator can work from the side if it can reach every remaining
point. ATD accounts for boulders removed by digging and trees that will
fall as the ground drops. A landslide can leave the last part of a cut
out of reach. If the warning returns, check the approach near the cut.
The excavator needs a place to stand at the right height and enough
room to drive there. Two flat patches touching only at a corner can
leave a gap in the route.

Even a single square counts. To repair access, draw a corridor or ramp
that connects to ground the excavator can reach. Match both corners along
each shared edge and leave enough room for the tower's excavator along
the whole route, including bends. A single row of squares can still
leave a T3 excavator blocked. ATD can recognize a planned route before excavation
finishes if work can start at its entrance. Two ramps can share a stretch
of passable ground. Completing or removing work also updates the count.
The warning clears when no blocked clusters remain.

To silence one cluster, click its warning, open a covering Mine Tower,
then choose **Mute focused cluster** in the tower's gear menu. The mute
survives saving and loading. It follows the original orders as the cluster
shrinks. Completed, removed or reshaped orders lose their mute. Choose
**Unmute tower clusters** to restore warnings for muted work in that area.

Set **Accessway mode** to **OFF** to suspend monitoring and ramp generation
for that tower while keeping its designations. Choose another mode to resume
monitoring. **Clear** also removes the work. You can turn off alerts
under **Mod Settings → Auto Terrain Designations → Player → Notifications → Ramp warning notifications**.

### `Max layers to excavate`

Limits how many terrain layers ATD will dig down from the current surface.

- `∞` means no limit.
- Lower values are useful when you want a shallow surface pass instead of a full deep excavation.

### `Absolute depth limit`

Sets an absolute minimum elevation that ATD is allowed to dig to.

- `-∞` means no limit.
- Use this when you want to avoid digging below a known floor level.

### `Ore quality`

Controls how aggressively the scan rejects poor or contaminated ore. The scan counts only material within both depth limits. For example, with an absolute limit of 0, iron entirely below sea level cannot qualify a cell for mining. Connecting corridors and access ramps may still need to cut through rock.

Some deposits have a layer of bedrock between two seams of ore. ATD
looks below that layer for the selected resources, including in **Mixed**
scans. If the deeper ore is within your depth limits, the bedrock and
other material above it count toward contamination. A thin seam can be
worth digging through while a thick one can make the ore too poor for
your chosen quality. Selecting **Rock** directly still stops at the
first bedrock surface.

- `Off` considers all matching tiles within the depth limits.
- `Low` rejects only very weak ore.
- `Med` is a balanced setting for mixed deposits.
- `High` focuses on rich ore columns.
- `Max` is very selective and targets near-pure ore only.

When you create a mine, ATD checks whether ore along the outer edge will slide into the pit on its own. It can leave out a 4 × 4 square even at **Off** if it predicts that all the ore will still be recovered. The remaining floor heights stay the same. The **Include landslides** switch in Ore composition only changes the displayed estimate.

Both the plan and the estimate account for ore held back by retaining walls. The collapse and dumping spread overlays also follow the walls. Check for hazards at gaps and around the ends of a wall.

ATD checks each selected product separately against the original plan. Both limits below must hold in the normal forecast and in a second forecast with 25% steeper banks.

| Ore quality | Maximum predicted loss in any affected square | Maximum predicted loss across the mine |
|---|---:|---:|
| Off | 0% | 0% |
| Low | 2% | 0.1% |
| Med | 5% | 0.25% |
| High | 10% | 0.5% |
| Max | 20% | 1% |

Each removal must save rock or dirt. If it leaves any ore behind, it must save at least five times that volume in rock or dirt. Actual landslides can differ from the forecast, so small traces of ore may remain even at **Off**.

### `Bottom flattening`

In **ATD settings → Player**, choose how closely the floor follows the deposit.
This setting applies to newly generated plans across your towers.

- **0** skips the extra smoothing pass. Adjacent corners still follow the slope limit.
- **1–9** smooth local bumps and dips while keeping the overall shape of the deposit.
  Start at **5**. Lower it to keep more detail or raise it for a smoother floor.
- **10** levels each connected area at its deepest planned elevation. This can
  mean digging through extra rock under the shallower parts of a deposit.

With **Ore quality** set to **Off**, smoothing can dig deeper under bumps
to reach the selected ore. When scanning for **Rock**, the bedrock surface
takes priority at every strength. At **10**, the highest bedrock point can
raise the entire connected floor. To replace a plan made with an earlier
setting, use **Clear** and then **Create Designations**.

### `Corridor clearance`

Controls whether ATD connects separated ore regions with passable corridors.

- `Off` leaves components separate.
- `1` allows narrow corridors for small and medium vehicles.
- `2` uses wider corridors suitable for mega vehicles.

ATD starts with the patch containing the most selected material. For each
other patch, it counts the 4 × 4 squares needed to cross the gap at the
chosen width. A gap three squares long and two lanes wide requires at
least six cubic tiles of the selected material in that patch.

With automatic access enabled, ATD looks for a short flat route from the
mine floor to two or more nearby small patches before trying separate
ramps. The patches must share a target height. Each extension can cross
at most two empty rows. ATD counts the extra squares needed at the
vehicle's full width and skips a shared route if separate approaches
would cost fewer squares by its estimate. An isolated trace still gets
its own access check.

**Ore quality Off** keeps even traces eligible. A tiny patch can stay
separate from the main mine. With automatic access enabled, ATD checks
every patch and tries to provide a route where one is missing. Many
separate patches can take longer to plan. If terrain safety or vehicle
clearance rules prevent a route, the patch stays in the warning until
it has access or the work ends. To retry access planning for existing
orders, choose **None** under **Scanning filter** and click **Create
Designations**. Choose **Low** or higher under **Ore quality** to
filter out poor deposits.

### `Scanning filter`

- **Mixed mined material** is the default for new towers. It scans for useful products, excluding Dirt and Rock as targets, even when the tower area already has terrain designations.
- **None** plans accessways to existing terrain work or a planned Mine Tower. With **Global Pathfinder** enabled, an area away from the tower with no terrain work or tower ghosts can also serve as the destination.
- **An individual product** limits the scan to that product. Select **Dirt** to follow the soil layer. Select **Rock** to mine ordinary rock down to the bedrock surface. ATD checks the full square, including its shared edges. A high spot in the bedrock can leave some rock in nearby low spots. Debris cleanup uses the separate **Remove Debris** action.

### `Dumping priority`

Controls ATD's active input demand for dumping and leveling designations managed by this tower. Trucks can deliver material to either type when the game marks it ready to accept fill. In **Help dumping** mode, tower-assigned trucks can also fill those designations once excavation work is clear.

- **1–15** — actively request products accepted by the tower for every eligible designation that can take fill. The control uses vanilla import-priority labels (**1 - high** through **15 - low**) and competes with other importers and dumping jobs under the normal priority rules.
- **Passive** — use vanilla passive dumping outside farmland filling. During farmland filling, the dropdown shows a yellow **15** with an info icon. The saved setting stays **Passive**. Selecting a priority from **1** to **15** applies that priority during filling and afterward.

Neutral storage contents can be used as active sources without changing storage sliders. Explicit storage-to-tower routes, disabled outputs, protected quantities, reachability, truck filters, and vanilla partial-load and continuation rules still apply. A designation outside all tower areas remains governed by global dumping rules. During farmland filling, the tower's current dumpable products determine which materials can be delivered.

Set the tower’s priority above the product picker in **What can be dumped here**. The default is **Passive**. Change this world’s default in **Mod Settings → This World**. Use **Defaults** for future worlds. Existing towers keep their concrete priority when the world default changes. The console command `atd_set_dumping_priority 1..15|Passive` changes the current world's default (omitting the argument reports it).

## Ore composition panel

Open a mine tower or an assigned excavator to see the remaining quantity, percentage and estimated units per minute (`/m`) for each material. The scan covers all 16 tiles of each managed mining or leveling designation, including ramps and partially completed cuts.

**Include landslides** is on by default. Turn it off to count only material directly above the target surfaces. With it on, ATD also estimates material from the surrounding banks using the collapse predictor. A bank can extend beyond the managed area. ATD counts overlapping cuts once within each tower. Separate towers may count the same ground, so avoid adding their forecasts together if their areas or slopes overlap. Planned dumping is ignored. The checkbox saves this preference immediately for all worlds on this device.

The tower total includes every assigned excavator except those manually paused. Each excavator shows its own potential output even while paused. Unassigned excavators have no composition panel. Use the vanilla selector for individual priorities. Tower cards still let you set a common priority. Priorities change the extraction order and leave the long-term forecast unchanged.

ATD gives each compatible truck equal weight. A 20-unit bucket fills a 20-unit pickup in one load and a 60-unit truck in three. Both get the same forecast because the excavator can top up its bucket between trucks. A 6-unit bucket leaves a remainder with pickups, so ATD allows extra unloading time. Without compatible trucks, ATD shows the planning rate for a fleet that takes whole buckets. The excavator can still be stuck with a full bucket.

The forecast assumes a typical working face, continuous operation and adequate hauling and sorting. Doubling a fleet of identical trucks leaves the estimate unchanged. Local terrain, traffic, fuel and maintenance can change actual production. Unsupported excavators are flagged and excluded. A dash means no estimate is available. Zero means no active capacity.

ATD scans mine towers one at a time in the background. Opening a tower or an assigned excavator shows the last available forecast immediately. If there is no forecast yet, the panel shows placeholder cards and gives that tower priority.

When you open a large mine without a cached forecast, edit its designations or press refresh, you may see **Rough estimate…** first. ATD samples the center of each 4 × 4 designation and estimates the quantities and rates for the direct cut. Narrow seams can fall between samples. The full count checks all 16 tiles in each designation.

**Direct cut only…** means the full direct count is ready and ATD is still estimating landslides. When that estimate is ready, the heading returns to **Ore composition** and the amounts and rates include the surrounding banks. Turning off **Include landslides** skips that calculation.

While the panel is open, it also refreshes about every ten seconds. These automatic refreshes keep the last complete forecast visible until the next one is ready. The refresh button is disabled while a scan is running.

## Ore Sorting Plant outputs and exports

Drag an assigned product icon to another output to move it. Hold **Ctrl**
when dropping to copy it instead. A faded icon previews the destination.
A small **+** on that icon indicates copy mode. To see **Move** or **Copy**
before dropping, hover over the empty symbol on an unused output or the
**+** button on an occupied output.
Dropping on another product shares its output and keeps that product in place.
Drop outside the outputs or back on the original output to cancel. A simple
click still removes the assignment.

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

## Settings and console commands

Open **Mod Settings → Auto Terrain Designations**. Changes on **Player**,
**Defaults**, **Ore quality** and **Pathfinder** tuning save immediately on this PC. The **This World** section of **Pathfinder** stays with the current save.
**Player → Sync via Steam Cloud** is on by default. When Steam Cloud is
available, ATD syncs these preferences and resets between PCs. Logging,
debris requests per frame and Pathfinder resource limits stay on each PC.

ATD, AFD and BDT share one Steam Cloud file. At the file limit an older save
may become local only. Disabling sync affects only ATD on this PC. Switch
it back on and load a world to resume. On first sync a valid cloud value
takes precedence over a local setting without an edit time. Later changes
are compared separately for each setting. If Steam is offline, ATD keeps
your edits locally and tries again when you load a world with Steam online.

| Tab | What changes |
| --- | --- |
| **Player** | Steam Cloud sync, initial panel state, uphill arrows, landslide estimates, notifications, debris requests per frame and bottom flattening. |
| **Defaults** | Rules and tower defaults for future worlds. |
| **This World** | Rules and tower defaults in the current save. Save the game to keep changes. |
| **Ore quality** | The thresholds used by each quality level across worlds. Each tower keeps its chosen level. |
| **Pathfinder** | Hybrid access search and Global Pathfinder for this world and new worlds. Search limits, costs and safety tuning apply across worlds. |

Choose **Use for new worlds** on **This World** to copy its rules and tower
defaults to **Defaults**. Free excavation stays with this world. The reset
arrow restores one setting. The button at the bottom asks for confirmation
before resetting a tab. **This World** restores your new-world defaults.
Other tabs restore the built-in values. A tab’s reset button is disabled
when every resettable row matches its target. Resetting **Player** leaves
the Steam Cloud switch alone.

**Debris requests per frame** (formerly **Batch size**) controls how many
requests **Remove Debris** queues before waiting for the next frame. The
default is 30. Pausing removes this delay. Mining plans and farmland use
separate placement commands.

Each save keeps its tower overrides, Ore Sorting Plant priorities, routes
and truck assignments, depot queues and farmland designations. An older save
may omit some tower defaults. ATD fills those gaps from your preferences
when you first load it and records the result when you save.

On upgrade, ATD imports settings from
`%APPDATA%\Captain of Industry\ModConfigs\AutoTerrainDesignations\ATDsettings.json`
on Windows. Your existing preferences and explicit resets take precedence.
ATD removes the external file only after a later game launch verifies the
import and the unchanged file. It leaves files in the mod folder alone.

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

### Global Pathfinder (experimental)

To connect two plateaus, enable **Global Pathfinder** in ATD's **Pathfinder**
tab. This setting is off by default.

1. Use a built or planned Mine Tower on the starting plateau. Choose **AUTO**
   with excavators or select **T1**, **T2** or **T3** explicitly. **T3** plans
   a two-lane accessway.
2. Draw the tower's area on the destination plateau. Keep the tower itself
   outside the area. Leave the area free of terrain work and tower ghosts.
3. Set **Scanning filter** to **None** and click **Create Designations**.

ATD looks for a route from the tower to drivable ground anywhere inside the
polygon. **It can place digging, filling and cleanup work outside the area.**
The tower's work area stays where you drew it. You may need to move the area
or use additional towers to carry out the work along the route.

You can leave forestry designations around the tower, along the route and
inside the destination. Vehicles can cross them wherever the selected vehicle
has clearance. ATD leaves those cells alone when planning digging, filling
and cleanup.

The first pass samples terrain in 8×8 blocks. When it finds a corridor,
ATD automatically draws the **coarse route in gold** and outlines the
**search area for new terrain work in purple**. The detailed search can
follow existing drivable ground beyond the purple line. With hybrid search
enabled, the cyan route and yellow work markers replace this overlay when
the first route is ready for review.

Reaching the area only counts if the whole drive stays clear after the
planned work. On single-lane routes ATD tries to drive around any ground
that a later cut or fill would disturb. With hybrid search on, ATD tries
a wider corridor to improve the preview, then finishes after local
refinement. It runs a full search only if neither guided pass found a
valid route. Use **Accept route** to take the displayed route sooner.

For T3 vehicles, the first guided pass tries one continuous climb with
room for both lanes. ATD then adjusts the ramp and turns near that route.
Once a valid route is available, the wider pass spends up to eight
seconds looking for a cheaper crossing.

ATD aims to stay within 10% of the cheapest route. The estimate can
miss a better crossing, especially when memory limits narrow the search.
An unsuccessful search can also miss a usable route.

### Hybrid access search (experimental)

**Hybrid access search (experimental)** is on by default. Change it in ATD's
**Pathfinder** tab. It requires **Use worker thread** in **This World**.
Existing worlds keep their saved choice. **Create Designations** uses it for narrow T1/T2 routes
and wide T3/Mega routes. **AUTO** picks the width from the excavators as
usual. Without excavators, AUTO stays off. Straight-only modes and automatic
farming keep their usual behavior.

When a route is ready, use the map pin to jump to its start. The cyan
line follows the route on the current surface, even above a deep mine.
Yellow squares mark proposed terrain work and cleanup. The panel shows
travel, weighted landscaping and total cost, which also includes fixed
charges. A cheaper route replaces the preview as soon as it is ready.

The toast shows the active search stage, even when the preview stays the same.

- **Guided search** looks for a first route in a narrow corridor.
- **Local refinement** tries cheaper changes along a valid route. For a
  single lane it adjusts short sections of the grade and moves turns. If
  projected dumping or collapse covers the approach, it can try driving
  around the affected ground. The total includes extra travel and cleanup.
  Two-lane routes keep both lanes together and search close to the preview.
- **Wider guided search** explores a broader corridor. A better route can
  trigger another round of local refinement.
- **Full search** drops the corridor limits. The toast names the algorithm,
  A* or Dijkstra, according to the active search.

The preview stays available throughout these stages.

- **Accept route** stops refinement and sends the displayed route through
  the usual placement and vehicle access checks. If a check fails, ATD
  won't substitute an unseen straight ramp.
- **Cancel search** discards the preview and stops the remaining access
  search. Mining designations and routes already placed stay in the world.
- **If you wait**, ATD automatically accepts the cheapest valid route as
  soon as the search finishes. All passes share the search timeout,
  normally 60 seconds. If time runs out during refinement, ATD keeps the
  best route found so far. Placement still has to pass the usual checks.

Changes to designations in the search area can invalidate the preview.
Run **Create Designations** again if that happens. Saving the game preserves
the setting. An unaccepted preview disappears on reload.

Useful console commands:

| Command | What it does |
|---|---|
| `atd_get_settings` | Prints the current player settings, world settings and ore quality tables. |
| `atd_set_max_height_diff n` | Sets this world’s default maximum height difference between adjacent designation cells. |
| `atd_set_ramp_width n` | Sets this world’s default ramp width. |
| `atd_set_max_layers_to_excavate n` | Sets this world’s default surface-depth limit. `0` means no limit. |
| `atd_set_max_depth_to_dig_to n` | Sets this world’s default minimum elevation. Use `-` for no limit. |
| `atd_set_ore_purity_level n` | Sets this world’s default ore purity preset. |
| `atd_set_bottom_flattening on\|off` | Toggles the extra bottom-flattening pass. |
| `atd_set_bottom_flattening_strength n` | Sets local smoothing strength from 1 to 9 (default 5). Use 10 to level each connected area at its deepest target. |
| `atd_set_safety_policy MIN\|LOW\|MED\|HIGH\|MAX` | Applies a Pathfinder safety preset. |
| `atd_set_landslide_predictor_slope_factor n` | Sets the expert slope factor behind **Safety policy**. |
| `atd_set_landslide_buffer n` | Sets the expert protected-area buffer behind **Safety policy**. |
| `atd_set_min_corridor_clearance` | Shows the clearance derived from the accessway mode. |
| `atd_set_ramp_notifications on\|off` | Enables or disables the blocked cluster alert and access planning warnings. |
| `atd_set_auto_release_when_idle on\|off` | Sets this world’s default for the **Auto-release when idle** feature; individual towers can override this via the inspector toggle. |
| `atd_set_dumping_priority 1..15\|Passive` | Sets the current world's default dumping priority. Lower numbers are more urgent; `Passive` uses vanilla dumping and only imports from active exporters. |
| `atd_set_access_astar on\|off` | Switches the access-search algorithm for the current session. A* is enabled by default and this choice is not saved. |
| `atd_save_settings` | Saves player, ore quality and pathfinder settings locally and queues eligible changes for sync when enabled. |
| `atd_reset_to_defaults` | Resets those same settings in memory. Run `atd_save_settings` to keep the reset. |

For setter commands, omit the value (or values) to print the currently set value to the console and ATD log without changing it.

## Things to know

- ATD only clears mining designations that it recognizes as mining work. It does not bulk-remove unrelated designation types when using the clear action.
- Placing new mining designations can still overwrite other designation types if they occupy the same origin tile.
- Ramp generation tries to avoid buildings, but steep terrain or poor access can still require manual adjustment.
