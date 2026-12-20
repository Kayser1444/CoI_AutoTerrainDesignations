# Farmland intent on mine towers

With Terrain Leveling researched, use **Farmland designations** on the main toolbar or press J
to open or close the tool. The shortcut is remappable in Controls.
The Terrain Leveling research card includes the Farmland icon. Select the card
and hover over **Farmland designations** in the unlock list for its description.

Drag with the primary action to paint a flat rectangle. The preview shows the
target level. By default, the brush and pending farmland use light clay
(`#E3AA84`). A cell turns muted brown (`#BC8866`) when its soil and shared
edges reach the target.
The Farmland toolbox shows only the **+1** and **−1**
controls. You can set a target below sea level in a dry mining pit. During a
paint drag, all cells use the starting cell as the height reference.
Right-click or right-drag to clear farmland intent and ordinary
terrain designations. Both the Farmland tool and the ordinary terrain tools
highlight the cells they will clear in red. Cleared cells stay free of automatic
farmland support until you repaint that area or clear the remaining intent.

The console commands `atd_farmland_intent_paint x y endX endY height` and
`atd_farmland_intent_clear x y endX endY` use the same edit queue as the
tool. `atd_farmland_intent_status` reports the latest simulation pass.

The brush uses the vanilla per-drag reach. Separate drags and farm footprints
accumulate without a world-wide cell limit. A vanilla mine
tower can service a cell when its area contains the cell's center. Towers that
share a cell finish preparation across their shared group before filling, and
each tower's normal dump rules return afterward. Painted farmland runs
automatically. On a tower that covers it, the inspector shows an
automatic-work message in place of the legacy Farmland Preparation switch.
ATD uses vanilla terrain designations and the existing farmland soil analysis,
access planner, and dumping logistics. The save contains the vanilla
designations and the player's ordinary dump rules. ATD's mod cache records
the intent and the expected terrain and accessway work.

## Overlapping-tower regression check

On 2026-12-06, the Debug ATD build loaded `Save 2026-12-06, 10-46-07`
in `Community Products Test`. Towers 2001 and 335509 covered 44 of the same
intent cells and initially managed 22 of the same vanilla preparation
designations. Cells that could already accept topsoil waited while preparation
ran. Both towers switched to dirt-only rules when filling began.

For the live delivery check, one truck was temporarily assigned to tower
335509. Both towers dispatched dirt trips, including trips to the same rim
origin at `(412, 1344)`. All 88 covered cells reached Ready. The remaining 39
cells waited for tower coverage. Both towers restored Dirt, Rock, Slag, and
Waste as their accepted materials. The original fixture was left intact.

Use `atd_farmland_tower_status` to inspect native shared ownership, the
current work roles, and each tower's effective dump rules.

## In-game regression check

On 2026-12-05, Captain of Industry build 633 (0.8.8d) ran the Debug ATD
0.10.6 build on `ATD test 2/access-03-max-vanilla-area.save`. The test used
origin `(676, 1456)` in mine tower 35.

1. Painted a target height of 5 over ground at height 3. ATD created
   preparation leveling at height 4. Saved as
   `FarmlandOverlayProbe-Dec05FarmlandPrep.save`. On reload ATD restored one
   intent cell, adopted one matching record, and reported `Preparing`.
2. Used the game's native quick fulfillment on the existing sandbox fixture
   to advance terrain. Repainted at target 6 to isolate topsoil filling, and
   saved while ATD reported `Filling` as
   `FarmlandOverlayProbe-Dec05FarmlandFill.save`. On reload ATD restored one
   intent cell, adopted one record, and resumed `Filling`. Native quick
   fulfillment completed the dumping designation and ATD reported `Ready`.
3. Repainted at target 8 to create another preparation designation, then
   cleared it while the work was active. ATD reported no farmland intent and
   the vanilla designation query confirmed the origin was empty. Saved as
   `FarmlandOverlayProbe-Dec05FarmlandCleared.save`. The cleared save
   reloaded with zero intent cells and zero owned work records.
4. Opened the active fill checkpoint with ATD omitted from the game's mod
   selection. The game created a new session for the same playthrough,
   initialized without an ATD banner, and ran from tick 224709 to 224740.
   Closed the managed test game normally.

The in-game checks used the console edit commands. Pointer gestures and a
complete excavator and truck delivery cycle still need a manual playtest.

## Manual playtest with vehicles

Use a small plot served by one mine control tower with an excavator, trucks,
and an available source of farmable soil. Paint an uneven patch and let it run at normal
speed. Check that the tower completes preparation before placing topsoil, that
the finished ground accepts a farm, and that the tower's usual dump rules
return. Use `atd_farmland_intent_status` to see which phase a cell is in if
work stalls.

For a ramp check, use a plot the tower's vehicles cannot reach by their normal
route and enable ramp generation on the tower. While the excavator cuts the
ramp, check that the connected plot reports `Waiting for ramp excavation`.
Save and reload during this wait. Check that ATD adopts the ramp and resumes
the plot cuts once the approach is open. Clear the intent during a second
run and check that ATD removes only its matching unfinished access work.

For a rim check, paint a plot at the surrounding ground's height and let
excavation dig out the topsoil band. At the start of filling, check for dumping
designations just outside the plot where excavation lowered the adjacent
ground. Save and reopen while a rim designation is pending. ATD should adopt
it and keep importing soil until the rim and the plot are complete.

## Manual playtest for Farm Placement Assist

With Terrain Leveling researched, hover a
farm on uneven or infertile terrain. Check that the colored footprint follows
the ghost and disappears on cancel. Hovering alone should leave no standing
intent. Click to commit, then check that the farmland intent remains while the
tower prepares the site. Save and reopen while work is pending. The farm
should be placed once the site accepts it, and its footprint intent should
disappear after successful placement.

In a second attempt, clear one required intent cell or repaint it at a different
height while work is pending. That cancels the queued farm. Placement blocked
by an existing building or another vanilla restriction should still fail
normally. The development path handles farms and farm-only batches. Mixed
blueprints use normal placement while the intent feature is enabled.

## Large plots and replacement

On a fresh, paused **ATD test 2** fixture with the Debug Replay Lab build,
run `atd_farmland_placement_test` in the game console. The test uses empty
sites and restores an empty farmland queue before returning. Look for
`[ATD Regression] farmland-placement OK` in the log.

- Paint over mining, dumping, leveling, forestry and surface work, including
  same-height repaints. Matching work owned by the active farm must survive.
- Check a preview leaves mining alone and confirmation replaces it. Queue
  two separate farms and validate their combined blueprint footprint.
- Paint four large plots. Reload the farmland cache and pending farm records
  in memory and compare the queued footprints, origins and heights. Changing a
  required height cancels only the affected farm.
- Submit a 2×2 farm grid at the default drag spacing and a common height.
  Check for one queued placement with all four farms and the combined footprint.
  These checks exercise the game's placement commands. To check pointer input,
  Shift-click two separate sites, then Shift-drag a grid and check the preview
  follows all copies before releasing the mouse.

### Results on 2026-12-17

On 0.8.8d build 633, the original placement code left mining, dumping and
leveling in place and queued one of two disjoint 176-cell farms on both
attempts. After the fix the New Haven check queued both farms and restored
4,448 cells with zero skipped records, including the 352 farm cells. The four
1,024-cell edits took 52 ms combined on that paused run. This measures
the simulation edits without UI rendering or vehicle work.

Two more paused runs through the game's command processor queued two
independent farms covering 352 cells and a single 2×2 group covering 651
cells. Both runs restored the 4,448 cells. These results cover queueing and
painting. They do not measure pointer input or construction time.

In a separate run, four adjacent plots from (128, 128) through (380, 380)
at height 2 reported 4,096 distinct cells waiting for coverage after 53 ticks.
The overlapping-tower fixture finished all 88 covered cells and restored both
towers' dump rules. The short ramp fixture created access work for the new
16-cell plot at height −3.
