# Terrain designation pattern fixtures

The [capture fixtures](../../src/Clipboard/TerrainDesignationPatternFixtures.cs),
[layout fixtures](../../src/Clipboard/TerrainPatternLayoutFixtures.cs),
[selection fixtures](../../src/Clipboard/TerrainSelectionFixtures.cs),
[history fixtures](../../src/Clipboard/ClipboardHistoryFixtures.cs),
[placement fixtures](../../src/Clipboard/TerrainPlacementFixtures.cs),
[drag fixtures](../../src/Clipboard/TerrainDragFixtures.cs)
and [blueprint library fixtures](../../src/Blueprints/TerrainLibraryFixtures.cs)
run together in the Replay Lab's embedded suite. To run just these checks
from the ATD root on Windows, use PowerShell with the local game assemblies
available. No game session or saved terrain snapshots are needed.

```powershell
$managed = $env:CAPTAIN_INDUSTRY_MANAGED_PATH
if (!$managed) {
    $managed = 'C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed'
}
dotnet build AutoTerrainDesignations.csproj -c Debug -p:EnableReplayLab=true -p:SkipModDeployment=true
if ($LASTEXITCODE) { throw 'Replay Lab build failed.' }
dotnet build tools/AccessV2FixtureRunner/AccessV2FixtureRunner.csproj -c Debug
if ($LASTEXITCODE) { throw 'Fixture runner build failed.' }
.\tools\AccessV2FixtureRunner\bin\Debug\net48\AccessV2FixtureRunner.exe clipboard-fixture `
    .\bin\ReplayLab\Debug\net48\AutoTerrainDesignations.dll $managed
if ($LASTEXITCODE) { throw 'Terrain designation pattern fixtures failed.' }
```

Expect `TerrainDesignationPatternFixtures.ValidateAll` to print
`success=True`. The fixtures are excluded from regular mod builds.

## Phase 1A. Capture and equality

| Case | Expected result |
| --- | --- |
| 5×5 ring and a separate Farmland cell | 40 outer endpoint votes plus eight from Farmland. Changing only the targets around the hole leaves the reference unchanged. |
| Unequal corner weights and ties | Each exterior edge contributes both endpoints. Six votes beat four. A 6–6 tie at 16 and 10 selects 10. |
| Nested and diagonal islands | A separate cell inside a hole contributes its own perimeter. Cells touching only at a corner belong to separate islands. A point contact with the exterior leaves a hole enclosed. |
| Sparse mixed selection | Tight tile bounds, relative positions in X then Y order and signed NW, NE, SE, SW deltas survive translation and input reordering. Changes to gaps, types or corners produce distinct patterns. |
| Empty or invalid selection | Empty input returns no pattern. Reject duplicate or off-grid origins, unknown types, sloped Farmland and overflowing bounds or deltas. |

During Phase 1A verification, a separate flood-fill calculation agreed
with the contour walk on endpoint count and reference elevation for all
65,535 nonempty 4×4 footprints with seeded corner heights. Additional
checks of 16,384 cells gave 1,024 endpoints for a solid 128×128 square
and 131,072 for isolated cells. These one-time checks cover capture only.
In-game preview and placement benchmarks belong to phase 2.

## Phase 1B. Orientation and cursor placement

| Case | Expected result |
| --- | --- |
| Asymmetric 3×4 pattern | All eight orientations preserve four distinct cells, gaps and signed corner deltas. The raised NW corner moves to NE on the first clockwise turn. Four turns or two identical flips restore the initial layout. |
| Turn and flip | A clockwise turn followed by a horizontal flip produces the same layout as a vertical flip followed by a clockwise turn. Both flips together equal a half turn. |
| Cursor at tile (101, 202) | The 3×4 center is (102, 204). After a quarter turn it is (100, 202). Each axis snaps independently, with exact midpoint ties going to the higher coordinate. Negative coordinates follow the same rule. |
| Translated heights and origins | Every island uses the same base. Moving the cursor preserves earlier results. Overflowing world origins and target heights throw before a wrapped value can be used. |
| Filtered snapshot | The right half of a 10×10 pattern keeps its 40-tile width, 20-tile X offset and +6 delta. A fresh capture of those cells has width 20, X offset 0 and delta 0. Rotation and reflection preserve the full alignment. |
| Vanilla geometry | Sample at the fractional cursor position. Heights 10.5 and −2.5 round to 11 and −3. Check all four native target fields in NW, NE, SE, SW order, including a rotated planar corner. |

Both the standalone .NET Framework runner and the .NET 8 embedded suite
passed. A separate check rotated individual corner points around the pattern
center and searched for the nearest grid position. Across 1×1 through 8×8
dimensions, eight orientations and cursor coordinates from −4 to 4, all
41,472 placements and 1,327,104 corner comparisons agreed. This check
used synthetic terrain heights.

## Phase 1C. Selection and highlighting

| Offline case | Expected result |
| --- | --- |
| Select a reversed row with all four types | Every filter starts enabled. Enabling one at a time gives exactly the corresponding origin and pattern. Disabling all gives no pattern. |
| Farmland under preparation | Read the intended flat target first, even with Farmland disabled. The underlying work must never appear in another filter. |
| Reopen the tools | Copy and Cut retain separate terrain toggles and filters. A fresh HUD starts in automatic mode with all terrain types enabled. The .NET 8 suite serializes and reloads the vanilla HUD in memory. The standalone .NET Framework runner uses an in-memory preference dictionary. |
| Initial click and long drags | A zero-size starting rectangle selects one 4×4 origin. A 1,024-tile displacement includes 257 origins. A constrained 1,024×256 drag visits 257×65 origins, including both endpoints on either axis in either direction. |
| Moving a selection | Motion within a cell preserves its highlight. Adding a column to a 256×65 selection reads and draws 65 cells. Shrinking and reversing direction leave only the current rectangle highlighted. |
| Stationary changes and release | A filter or a removal inside the selection updates the preview. An unrelated edit leaves it alone. Release rereads the final rectangle, including a replacement Farmland intent. |

### In-game checks

Deploy a Replay Lab build by omitting `-p:SkipModDeployment=true` from the
build above. Load a paused test world with both tools unlocked, existing
terrain designations and no other tool open. Run `atd_terrain_selection_fixture`
and check the log for `terrain-selection OK`. The [live fixture](../../src/ATD.TerrainSelectionFixtures.cs)
activates the controllers, clicks the mode and filter buttons, inspects
the renderer's preview slots and checks cleanup. It uses a temporary HUD
for filter preferences. On maps with enough room it feeds cursor positions
to the native area tool for one-row, 1,024×256 and 1,024×257 drags. Expect
`drags=12` on a large map. The last two drags must stop at the same origin.
Expect `modes=OK icons=OK` after both tools reopen. The check verifies the
pressed state, green tint, filter visibility and primary action toolbox.
The terrain toggle must stay at the right edge beside the tool icon as
the filters switch and the selection count changes.
Both tools must start in automatic mode from idle, Mining, Dumping,
Leveling and Farmland on a fresh HUD. Switching from Mining must also
respect an explicit terrain-only preference for Cut independently of Copy.
Check for `frameFeedback=OK` as well. The fixture checks hover continuity
on mouse-down and changes the selection between synchronization callbacks,
then compares it to a fresh capture.

On CoI 0.8.9 build 638 the fixture passed six activation routes and all
12 drag checks on three paused saves in `ATD test 2`. The first had Mining,
Dumping and Leveling. The two [Farmland test saves](farmland-intent-single-tower.md#in-game-regression-check),
`FarmlandOverlayProbe-Dec05FarmlandPrep` and `FarmlandOverlayProbe-Dec05FarmlandFill`,
also exercised Farmland at its final target. Disabling Farmland cleared
the selection even with the underlying work type enabled. No terrain
revision changed and no Cut was queued. The fixture drives controller
callbacks and inspects renderer state.

On build 638 the toggle checks passed for Copy and Cut on the paused
test save. A separate inspection of the four rendered toolbar states at
1920×1080 with UI scale 0.8 confirmed the green designation icon, the
divider and the primary action icon in both modes. Physical input and
Corner mode still need a manual check.

For a manual check in Release or Debug, open Copy and Cut both from idle and from
each terrain tool, including Corner mode. Confirm that the previous tool
never turns on the terrain toggle. Automatic mode keeps
the native filters and Terrain shows only the four designation types. Hover,
drag and release near a building and a pending surface order. Only eligible
cells should be highlighted, in green for Copy and amber for Cut. Choose
the filters before release and compare the count to the visible cells.
Use disposable orders for Cut. Releasing a nonempty Cut now removes the
matching source cells. Switch back to automatic and check native hover.
With the button off, select only terrain, then include an eligible ghost
at the last instant before release. The second gesture must capture only
the ghost. Force terrain over the same rectangle and verify the ghost
survives. Repeat with a surface or decal and with each filter excluded.
Set different Copy and Cut preferences, save and reload the test world,
then check the defaults in a fresh world. The selection fixture stops at
the highlight and checks the capture directly to keep existing orders safe.

## Phase 2A. Paste preview and unified history

The offline suite checks an empty history, terrain as the first entry,
movement without wrapping, building checksum deduplication and a translated
terrain duplicate at capacity. The next two additions evict a terrain entry
and then a building. The combined count stays at 50.

In a fresh paused Replay Lab world with an empty clipboard, Copy and
Farmland unlocked, and at least one ordinary terrain designation, run
`atd_terrain_clipboard_fixture`. Check for `terrain-clipboard OK`. The
[live fixture](../../src/ATD.TerrainClipboardFixtures.cs) uses a temporary
filter state and clears the test entries on exit. It leaves the map untouched.

| Case | Expected result |
| --- | --- |
| Release a one-cell Copy | The renderer stays active while the selector closes. A paste plan is ready in the same synchronized callback. The registered Paste action recalls it even with zero entries in the native queue. |
| Release over a building and terrain before the native picker updates | Automatic Copy opens building placement. Forcing terrain over the same rectangle opens only the terrain preview. Enable the building filter and use a world with a copyable building. |
| Add a farm building, repeat the terrain copy and copy a vehicle ramp | Three distinct entries remain. The original ramp handoff keeps the start foot as its height anchor. |
| Browse backward and forward | The farm and ramp use native previews. Each crossing waits for sync. A second request while switching has no effect. Recalling the ramp leaves the one-time anchor unset. |
| Cancel during a pending switch | No controller reopens and no terrain ghost remains. Paste always starts at the newest entry. |
| Move a mixed preview across the playable boundary | The red blocked cell, Farmland and native Mining corner appear together. Moving clears their previous renderer slots. |

On CoI 0.8.9 build 638 the clipboard and selection fixtures passed on
`ATD test 2/26-12-16_19-08-autosave-paused` and again after loading
`FarmlandOverlayProbe-Dec05FarmlandPrep` in the same game process.
Both runs checked the registered Paste callback, both navigation directions,
the ramp's start foot, preview slots and the unchanged designation revision.
The fixture starts and ends with an empty clipboard. This reload checks
controller registration. A reload with a populated queue remains untested.

For a manual check, copy an asymmetric terrain selection and move over
uneven ground. Confirm the shape follows the cursor at the rounded terrain
height. Try the remapped Previous and Next actions and the history scroll
modifier (Ctrl+Shift by default). Right-click or Escape should close the
preview. To check a left-click, use the [phase 2C tests](#phase-2c-single-paste).

## Phase 2B. Placement planning

The offline checks exercise the same planner used by the preview.

| Case | Expected result |
| --- | --- |
| Corner compatibility and score | Check all 16 ordered higher/lower pairs. Compare 2,000 seeded sets of contacts against exhaustive integer searches, including equal heights, earlier copies, clamped intervals and ties. |
| Surviving neighbors | A previous designation at the destination cannot attract its replacement. A diagonal contact moves both islands. A hole still contributes contacts. An occupied end is skipped, but work beneath it remains a neighbor. |
| Locks and overrides | A mixed pattern with Leveling and Farmland locked gains two eligible cells under Mining. Original restores both blocked cells and the initial alignment. |
| Identity | Changing just one corner requires a replacement. A matching Farmland intent needs no write. Flat Leveling at the same height is a different type. |
| Height limits | Reject the whole cell when one corner overflows. At the lower limit Farmland needs two extra levels. Check the native limits, stable rescoring and the case where rescoring makes the excluded cell eligible again. |
| Manual offset | Ground 10, neighbor 15 and offset +1 give 16, 11, 16 through a suppression cycle. A connected second copy receives the offset only once. |
| Camera flip | Compare all four rotations across nine camera angles, including exact quadrant boundaries, with and without Left Shift. |

The Replay Lab command `atd_terrain_clipboard_fixture` also exercises the
live toolbox and logs `terrain-planner OK`. Use a paused save with the
three native types and Farmland unlocked, mapped controls and at least one
designation beside a site where snapping changes the elevation.

The fixture checks that the group contains exactly three force buttons.
It verifies the selected state, tooltip and shortcut hint for every button
when switching types, clicking again or mixing clicks and shortcuts.
All three buttons must be off when the copied types are restored.

On CoI 0.8.9 build 638 both phase 2A saves passed. The fixture fed
registered chords into the game's shortcut manager, checked each override
and Original, rotated and flipped the layout, and tested one-level height
changes with Shift. At tile (1696, 2224) with offset +1 the planned
elevation went from 9 to 8 and back to 9. Suppression left Corner mode
inactive. The clipboard and selection fixtures also passed in both saves.
The test did not simulate physical keyboard events or inspect screen layout.

After switching to the vanilla No Snap button, the paused ATD test 2 run
again gave 9, 8 and 9. The paste controller consumed the lift shortcut,
kept snapping disabled after release and stayed active with Farmland
closed. Clicking the button restored alignment. Remapping the lift action
in memory and pressing it twice also passed. The drag fixture toggled
snapping both ways during grid fill. The roundtrip fixture kept No Snap
selected through repeat and an identical retry, then cleared it on Paste.

For manual verification, use a locked world to check disabled override
buttons and their missing-unlock tooltips. Rebind **Toggle snapping (lifts)**
and confirm the new binding appears above the No Snap button. Toggle it
by click and shortcut, check that repeat keeps it pressed and that a fresh
paste clears it. Verify J opens Farmland again after exiting paste. Move a
mixed preview over pending surface work and check that neither the work
nor the hazard layers change.

## Phase 2C. Single paste

The offline fixture changes the world after the planner returns. A blocked
site becomes free, an identical cell disappears and three destinations
become occupied, identical or locked. A rejected write contributes zero.
Only the two successful writes count. A new neighbor cannot pull the
displayed slope to another elevation. Retrying the plan changes nothing.

Use a disposable game with Mining, Leveling and Farmland available, an
empty clipboard and no active tools. Run the following Replay Lab commands
one at a time and wait for each result in the game log.

| Command | Setup and checks |
| --- | --- |
| `atd_terrain_paste_fixture` | Pause with no Farmland intent or pending farms. The simulation checks sparse replacement, preservation of a matching order, a single paving tile, save suspension, queue order and stale-world rejection. It creates a twelve-cell dependency and an unrelated farm, then checks same-height preparation, identical geometry after transfer to ordinary work, the mutation journal, remaining support and retargeting. |
| `atd_terrain_paste_roundtrip` | Run once paused and once running. Check two plain placements, an unchanged retry, overlay visibility, right-click exit and a late success after reopening. Each result must cross the normal simulation and synchronized updates. |

On CoI 0.8.9 build 638, `ATD test 2/26-12-16_19-08-autosave-paused`
preserved one assigned job on the identical order. The mixed batch made
one change. A rejected Farmland height and a stale request made none.
Ordinary Leveling replaced the exact preparation shape and became
eligible for the ordinary hazard calculation. Eleven other cells, the
unrelated farm and the rim survived. The existing farm placement,
selection, planning and clipboard fixtures also passed.

The [roundtrip fixture](../../src/ATD.TerrainPasteFixtures.cs) supplies
the registered shortcut chords and simulates whether the pointer is over
terrain at press and release. On 2026-12-20 the build 638 Replay Lab run
stamped 09:15:08 passed on paused New Haven. Two clicks with no modifier
placed work. The overlay, rotation, reflection, override, offset and snap
choice survived both clicks and an identical retry. Right-click cleared
the preview and left both orders intact. A fresh paste restored snapping.
A late result left the new session active.

For a manual input check, press and release over the map, then start
or end the click over the toolbox.
Only the first gesture should place work. Move the preview away to inspect
the first copy. Place a second copy with no modifier,
then click an entirely blocked pattern. Expect one invalid-operation sound
and an active preview. Look for ordinary work in the hazard overlays after
placement and confirm unplaced cells still use their previous orders.

## Phase 2D. Cut and history

The offline fixture freezes a hundred cells and changes a type, a corner
and a Farmland height before execution. The changed cells survive. A
partial paste places 95 cells and history still recalls all 100.

Use an unsaved, paused Replay Lab session with no Farmland intent, no open
tool, an empty clipboard, all four designation types and Copy and Cut
unlocked. Run each command separately and check the game log.

| Command | Coverage |
| --- | --- |
| [`atd_terrain_cut_fixture`](../../src/ATD.TerrainCutFixtures.cs) | Inject the registered actions and cursor coordinates. Check that switching from a designation tool preserves the native first pick and uses the original cursor when the picker finds nothing. Cover hidden Copy and Cut, forced Copy, empty Copy, excluded Cut, automatic terrain-only areas, independent filters, instant Farmland Cut, rapid Paste, cancellation and browsing after recreating a source. |
| [`atd_terrain_paste_fixture`](../../src/ATD.TerrainPasteFixtures.cs) | Change preparation to filling after capture. Retarget another plot and replace two ordinary orders before the cut executes. Check the surviving work, unrelated farm, support and dependent farm cancellation. |
| [`atd_terrain_clipboard_fixture`](../../src/ATD.TerrainClipboardFixtures.cs) | Switch from Mining to Copy and check that a mixed area captures buildings. Force terrain over the same area and check the opposite result. Recall a building with a surface and decal. Browse with the history modifier and scroll. Promote translated terrain and a duplicate building, evict each kind at capacity and verify vanilla cannot recall a displaced building. |

On CoI 0.8.9 build 638, the first instant-action run exposed a cursor
handoff issue. The native tool clears its cursor on deactivation. Capturing
the hovered tile before the switch fixed the failure. On a fresh load of
`ATD test 2/26-12-16_19-08-autosave-paused`, all three checks passed,
including instant Cut from the Farmland tool. The placement roundtrip,
six selection routes, twelve drags and farm placement regression passed too.
After switching to `FarmlandOverlayProbe-Dec05FarmlandPrep` in the same
process, the clipboard and selection checks passed with all four types
present and one adopted preparation order.

The automatic selection checks also passed on the paused ATD test 2
world. Automatic Copy opened building placement when the final rectangle
included a nearby building and terrain. Forcing terrain over the same
rectangle opened terrain placement. With the button off, Copy captured
both cells in a terrain-only area. Cut removed only the enabled Dumping
cell and left the excluded Mining cell intact. The fixture used controller
callbacks and temporary orders without saving.

On CoI 0.8.9 build 638, the visibility check reproduced instant Copy of a
hidden Mining cell on the previous code. With the fix, the paused New Haven
fixture opened the selector for hidden Mining Copy and Dumping Cut, kept
both source cells and left history empty. Instant Copy still worked with
the overlay visible during Paste. Instant Farmland Cut also passed. The
fixture simulated a first native pick with no building under the cursor.

For manual verification, rebind instant and area actions and try them
both in and outside designation tools. With designations hidden, hover an
eligible cell away from buildings and press the instant shortcut. Check
that the overlay appears, the selector stays open and history and the
source are unchanged. Repeat with the overlay already visible and confirm
the shortcut captures the cell. Check the physical cursor, toolbar
buttons and scroll in both preview types. Cancel a Cut, press Paste and
verify that the full pattern is still available.

## Phase 2E. Drag placement

| Offline check | Expected result |
| --- | --- |
| Sparse pattern after rotation and reflection | Axis choice uses the transformed dimensions. Free angle keeps each copy upright. A one-cell gap adds four tiles in both grid directions. |
| Filtered snapshot and trimmed capture in history | Both retain 50 cells. After recall they repeat at 40 and 20 tiles respectively, including along Y after a quarter turn. |
| Three +4 ramps at 10 with offset +1 | Targets run from 11 to 15, 15 to 19 and 19 to 23. Suppression gives three identical ramps from 11 to 15. |
| Missing or replaced neighbor | A blocked join restores local sampling. Surviving work under a later obstruction or height rejection counts. A later replacement hides the previous order. |
| 40×40 cells in a requested 4×4 grid | Every drag direction yields columns of four, four and two. Only the nine additional centers get sampled. |
| Gesture state | Check both accessibility settings, grid priority over free angle, partial scroll steps, minimum zero spacing, repeat, cancellation in both release orders and simultaneous release. |

The .NET 8 embedded suite and the live game run vanilla's free-angle
calculator. The standalone .NET Framework runner skips that calculator
because the game's `Lyst.Clear` uses `RuntimeHelpers.IsReferenceOrContainsReferences`.
It still runs the axis, grid, gesture and alignment checks.

Run [`atd_terrain_drag_fixture`](../../src/ATD.TerrainDragFixtures.cs)
on a disposable paused save with an empty clipboard, no active tool,
Terrain Leveling unlocked and a vacant 7×5 designation plot. The fixture
feeds shortcut chords, wheel deltas and cursor positions to the controller.
It checks renderer slots and compares every placed cell with its displayed
type and four target heights. It temporarily separates the grid and repeat
bindings in memory, restores them and schedules cleanup of the plot.
Close without saving.

On CoI 0.8.9 build 638, the paused `ATD test 2/26-12-16_19-08-autosave-paused`
world showed five copies in each line mode, six in the spaced grid and
15 in the adjacent grid. Cancellation placed nothing. All 15 targets
matched the submitted grid. With the building repeat action bound separately,
the overlay stayed visible and the tool returned to one preview copy.
The single-paste regression exposed a lost retry when a press ended over
the toolbar. Keeping the displayed single copy available until the next
draw fixed that case. The drag, selection, history, Cut, single-paste
and Farmland replacement checks passed together on a fresh load.

For a manual check, start a drag with Shift and release it to get a line.
Press Y to toggle free angle, then hold Shift again and use Ctrl+scroll.
Check the spacing on the ground and verify the toolbar keeps its width.
Rotate, flip and change the height during a drag.
Right-click once to return to a single preview,
then again to exit. Try a fresh placement with the accessibility setting
enabled and verify that starting without the grid key places one copy.

## Phase 2F. Clipboard verification

### Offline results

The embedded runner exercises the clipboard with the rest of the offline
suite. The [budget checks](../../src/Clipboard/TerrainDragFixtures.cs) also
run in the standalone runner. They require a complete ordered plan and one
write per distinct destination, including for a single oversized pattern.

In .NET 8 a warmed planner rechecking the positions and eligibility allocated
zero bytes in all four cases. Changing the height offset allocated 917,584
bytes for each 16,384-cell plan and 924,752 bytes for 16,512 cells. These
are per-thread allocations in the planner with in-memory sites. Unity's
Mono build returned zero even on allocating paths. Use the live heap
measurements below to assess the renderer and simulation in that runtime.

### Integrated game checks

The [New Haven regression](gameplay-regression.md#managed-game) checks the Terrain tab with a temporary library, then runs selection,
toolbar position, mixed history, Cut, single-paste, drag and partial placement
checks on a paused disposable session before the existing farm placement check.
The separate benchmark and save commands below need an isolated folder and
are intentionally excluded from the automated release run.

In the paused build 638 run, the force-terrain button's center stayed at
X = 1570 in all eight Copy and Cut states, including after widening the
count to 16,384. The [toolbar check](../../src/ATD.TerrainSelectionFixtures.cs)
compares each tool with its starting position and the adjacent tool icon.
The absolute coordinate depends on the display. The drag preview left both
hazard revisions alone. Applying Leveling invalidated the combined layer
and left the mining-only layer unchanged.

On 2026-12-20 the build 638 toolbar check also measured the rendered
Paste controls against Copy and vanilla building paste. The Copy filters
and terrain overrides both measured 53.75 UI units high on this display.
All six vanilla buttons matched in size and position with No Snap on
the left. The clipboard fixture exercised the rotate, flip and height
buttons, checked the inactive settings slot and verified the grid
indicator while holding and releasing Drag fill grid. Single placement,
toolbar click suppression, drag spacing and cancellation passed in the
same paused New Haven session.

### Large placement measurements

Use a fresh copy of the New Haven checkpoint in a separate world folder
whose name starts with `ATD-Clipboard-Lab-`. Load with the Debug Replay Lab
build, keep paused, close all tools and leave the clipboard empty. Run
[`atd_terrain_bench`](../../src/ATD.TerrainClipboardBenchmarks.cs) once per
shape in table order. Wait for `terrain-bench OK` after each command.
Each command validates the empty plot, applies the actual preview plan and
cuts its matching targets after the timer stops. Discard the session after
testing. The scenarios assume an empty test plot at the map's low X/Y corner.

CoI 0.8.9 build 638 on an Intel Core i7-9700K at 3.60 GHz, 2026-12-20.
Paused copy of `ATD test 2/26-12-16_19-08-autosave-paused`, tick 224779,
origin (96, 96). The table shows the second pass in a single session.
Times are milliseconds for the synchronous preview call, a stationary
recheck, a one-level offset change and the simulation write. They exclude
capture, screen presentation and fixture cleanup.

| Shape | Layout | Cells | Initial | Stationary | Offset | Apply |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| dense | 128×128 single Leveling cells | 16,384 | 57.53 | 10.56 | 54.58 | 161.14 |
| sparse | 128×64 copies of two diagonal cells | 16,384 | 56.76 | 10.30 | 50.94 | 172.97 |
| mixed | 64×64 copies containing all four types | 16,384 | 48.02 | 9.77 | 51.33 | 156.12 |
| oversize | One complete 129×128 Leveling pattern | 16,512 | 41.56 | 9.17 | 36.44 | 195.50 |

Every case applied and cleared its full cell count. The first dense draw
took 76.77 ms. In table order, managed heap growth in MiB for the second
pass was 5.88, 4.93, 4.13 and 3.82 on initial draw, zero on stationary
rechecks, 2.69, 1.69, 1.19 and 0.70 on offset changes and 13.57, 13.57,
11.52 and 13.68 on apply. No collection was recorded during those samples.
The deltas include other managed activity. A collection during the first
sparse write made its heap delta negative.

Keep the 16,384-cell budget provisional. Large changes can stall the
preview and committing a maximum drag can pause the simulation visibly.
Profile occupancy checks and bulk writes before raising the limit.

### Save, autosave and removal

1. Start a fresh paused copy of the same checkpoint in a new
   `ATD-Clipboard-Lab-<suffix>` folder under Saves. Use
   `ah_load_game 26-12-16_19-08-autosave-paused ATD-Clipboard-Lab-<suffix>`.
   Leave the tools closed and clipboard empty.
2. Run [`atd_terrain_save_fixture prepare`](../../src/ATD.TerrainClipboardSaveFixtures.cs).
   Wait for `terrain-save OK active=True history=2`. The fixture chooses
   distinct Copy and Cut preferences, adds a farm configuration to history,
   places two Leveling cells at (376, 200) and (380, 200), cuts both and
   pastes at the eastern edge. Only (2488, 200) fits. The preview stays open.
3. Run `atd_farmland_probe_save Clipboard2F`. Wait for the game to finish
   saving `FarmlandOverlayProbe-Clipboard2F.save` before running
   `atd_terrain_save_fixture auto`. Wait for the normal paused autosave to
   finish. Neither save should require dismissing the preview.
4. Reload each file in the same process with `ah_load_game <stem> <folder>`.
   After each initialization run `atd_terrain_save_fixture verify`. Require
   `terrain-save OK active=False history=0` and `filters=OK` for both.
5. Run [`atd_farmland_probe_load_without_atd Clipboard2F`](../../src/ATD.FarmlandOverlayProbeSaveCommands.cs).
   This uses the game's loader with ATD omitted from the active mod list.
   Check the new session, world ID, tick and initialization log. Close
   without saving, then move the isolated folder out of Saves.

On build 638 both files reloaded with the two source designations gone,
the Leveling target at +8 intact, and independent filters and force toggles.
Both histories were empty. No active preview, pending Cut, pending paste,
queued edit or ghost remained. The controls and mixed building history
checks passed again after loading the autosave.

The manual file initialized again with ATD omitted at tick 224779 in a
new session with the same game ID. The loader removed eight ATD notification
unlock references. The game API confirmed the world was ready and paused.
The per-cell and building tool checks ran with ATD loaded. Recheck the
world targets and building interactions manually after removal. Also check
translated text, locked research in a progressing game and physical input
combinations at different camera headings.

## Phase 3. Terrain blueprint library

Run the [clipboard suite](#terrain-designation-pattern-fixtures) above.
The [library fixtures](../../src/Blueprints/TerrainLibraryFixtures.cs)
create a new temporary directory for each file test. They exercise the
[Phase 3 library](../dev/in-progress/terrain-blueprint-library.md) with
no player files or game session.

| Scenario | Expected result |
| --- | --- |
| Sparse, mixed blueprint | Names, Unicode description, IDs, empty folders, ordering, four original types and relative corner heights survive reopening. |
| Invalid item or future version | Reject invalid cells and hybrid fields. A newer library format blocks restoration, even if the version follows the root. Higher creation versions alone remain readable. |
| First edit and rotation | Opening creates nothing. After eight edits only the terrain and placeholder vanilla libraries match `*.data`. Five local backups contain the previous five states in order. |
| Recovery | Skip a damaged newest backup. Declining writes nothing. Reject changed backup bytes, failed replacement, stale edits and writes without a valid recovery. Restoring preserves the good copy. |
| Folder management | Scope queries by folder. Keep IDs through edits and moves. Reject cycles and root deletion. Moving a child up and deleting its old parent preserves the moved child. |
| Sharing | Decode a folder independently as GZip and UTF-8. Repeated imports of a folder and single item keep names, create independent IDs and survive reopening. Reject a bad second sibling by path and position, unsupported version, bad encoding, truncation, checksum failure and trailing bytes. |
| Large pattern | A complete 129×128 capture remains intact through save, export, import and reopening. The combined operations stay below 96 MiB of managed allocations on the offline runners. |

### Offline results on 2026-12-20

The standalone clipboard checks passed on .NET Framework 4.8 and .NET 8.
The .NET 8 embedded suite passed all 14 groups. Capture and reduction
checks passed separately. The 16,512-cell file and share round trip used
41,085,136 bytes and 229 ms in the isolated .NET 8 run and 41,951,432
bytes and 174 ms on .NET Framework. These are single offline samples
including temporary disk I/O. They exclude capture, placement and rendering.

### Live library check

Run `atd_terrain_clipboard_fixture` on the paused disposable New Haven
checkpoint in a fresh Replay Lab session. The [live fixture](../../src/ATD.TerrainClipboardFixtures.cs)
checks the library directory against the vanilla file path, then uses a
temporary library to save, export, import and reopen a three-cell pattern.
The history must remain unchanged during sharing. The preview must show
a red blocked cell, Farmland and a sloped Mining designation together.
Look for `terrain-clipboard OK` with `library round trip` in the same log line.
The managed `nh` regression already invokes this fixture.

This check passed on build 638 at tick 224779 on 2026-12-20. The Replay
Lab build stamped 09:06:00 used a temporary directory for the round trip.

The filename check covers eligibility for the game's cloud rule. Prove
actual upload, second-PC download, editing and local-only backups with
the [Steam Cloud checks](../dev/planned/terrain-designation-clipboard-blueprints.md#research-answers-to-open-questions)
on a test account.

## Phase 4. Terrain tab

The offline clipboard suite checks independent per-tool filters, angled
thumbnail bounds, transparent gaps, relative corner extremes, changes
in silhouette, the two Leveling colors and isolated Farmland cells in the
configured color. The full embedded runner verifies that loading the
offline simulation does not require the Unity UI. Building geometry
tests live in DesignerToolkit's Update43Contracts.

Run `atd_terrain_book_fixture` on a fresh paused New Haven Replay Lab
session with no active tool and an empty clipboard. The [book fixture](../../src/ATD.TerrainBookFixtures.cs)
uses a temporary library and a separate set of filter values. It drives
the book controls through capture, naming, inline rename and description
edits, placement row and footer bounds, reopening, the share dialogs,
folder import, wrong-tab routing, placement, cancellation, recovery and
newer-version protection. It reorders same-name terrain entries and
moves one into a folder named `<b>Ramps</b>` and back, checking literal
text and cancellation first. With three siblings, one left click must
move the last blueprint to the middle. One right click must return it
to the end. The fixture checks icon alignment and clearance between
Dimensions and the description editor. It supplies text at the import
handler, leaving the system clipboard alone. It cancels the proposed
switch in both directions and checks that the terrain file is unchanged.
For building, folder and Hub text it also accepts the switch, verifies
the retained string and cancels the pending import. See the
[installation checks](blueprint-book-migration.md) for the separate
native import and Hub dispatch tests.

The fixture cancels Update on the mixed ring and checks that the file
is unchanged. It then replaces the ring with one captured designation
and checks the refreshed dimensions, original identity, folder position,
description and backup. A temporary file lock must trigger **Failed to
save** and a successful retry must restore **Synchronized**. Offline
cases cover duplicate names, unchanged patterns, stale writes and
the backup count. At 80% UI scale, compare the two tabs with a blueprint
selected. Check the dividers, Place, Update, rightmost filter, Export,
Delete and status label. Hover the status to verify the terrain file path.

The drag test sends UI Toolkit pointer events to the tiles with a
separate touch pointer so desktop mouse movement cannot interrupt it. It checks
the gap and insertion marker, the grab position, cancellation, reordering
across a folder edge, moving a blueprint and a populated folder into
another folder, and moving both back via Up. It also checks that the
two identically named entries end up in the expected order. Offline
cases check the persisted order and verify that adjacent and invalid
drops leave the data file and rotating backups unchanged.

For visual inspection, start the game with `coi-game.ps1 -Action Start -Visible`,
keep the window visible, set UI scale to 80% and run
`atd_terrain_book_visual_fixture` in place of the ordinary fixture.
It requests three screenshots in a new temporary directory. Find the paths
and scale in the `Book screenshot` log lines. Inspect the picker with
literal angle brackets, the floating tile with its placeholder and
gold insertion marker, and the mixed terrain ring with counts 5, 5, 3, 3,
a 20 × 20 footprint and zero height.
Require `terrain-book OK`, inspect the game log for UI exceptions and
compare both player library file hashes before and after the run.

Repeat with these [installation combinations](../dev/planned/blueprint-book-migration.md#4-transfer-ownership-and-combine-the-mods).

- **ATD alone.** Run the terrain fixture. Selecting a building in Library
  should show the game's ordinary controls, with no added Dimensions or
  move row. Both wrong-tab prompts should still work.
- **ATD with BDT.** Run BDT's `bdt_library_fixture capture` before the
  terrain fixture and `bdt_library_fixture` after it. Require two
  `Library fixture OK` results. The separate memory-only Library checks
  one Dimensions section and one move row across assemblies, one step
  per click, folder order, nested results, the picker and research refresh.
  Compare `library.png` against the BDT-only reference. Closing and
  reopening either tab should leave each selection with one set of controls.

On 2026-12-20 the .NET Framework clipboard suite and all 14 .NET 8
embedded groups passed. The deployed Debug library also exported and
reimported a 36-cell pyramid and a folder with that pyramid, a pit and
a 16-cell ring containing all four types. Each import reopened from a
temporary file. The 11:30:58 Replay Lab build passed `atd_terrain_book_fixture`
at tick 224779 on the paused New Haven checkpoint. The 11:47:20 build
also passed at 80% UI scale. The Move icon and button each measured
24 × 24 screen pixels and all three icons passed the centering check.
Both player library files had identical hashes before and after the check.

During migration phase 2, the pre-migration and migrated Debug assemblies
opened the same disposable copy of the terrain file. All seven blueprints
and both folders exported identical strings. Importing those original
strings into fresh libraries and reopening yielded the same data apart
from newly assigned IDs. All fourteen preview pixel buffers matched at
the thumbnail and detail sizes using the renderer's default colors.

On 2026-12-20 the 13:42:49 Replay Lab build passed the visual fixture
and then the ordinary fixture at tick 224779 on paused New Haven with
BDT 0.16.2. At 1920 × 1080 and 80% UI scale, both panels matched the
24 × 24 Move button and icon baseline. The three screenshots showed
centered arrows, both dimension icons clear of the description editor,
the expected ring counts and literal folder markup. The native test
library keeps the initial “Loading…” footer because it skips file
loading. Both player library hashes were unchanged. A hidden window
had produced a 32 × 32 render target, so the visual fixture now also
checks that Unity wrote all three files.

**Migration phase 4, 2026-12-20.** On game 0.8.9 b638, the paired run
passed both BDT checks and the ATD visual fixture. At 1920 × 1080 and 80%
UI scale, the Library detail matched all 128,877 pixels of the BDT-only
reference (x 1145–1467, y 298–696). Terrain matched all 176,681 pixels of
the phase 2 reference (x 1145–1467, y 298–844). Both Move buttons and
icons measured 24 × 24 pixels. Both tabs passed the three-sibling move
checks. With ATD alone, the ordinary terrain fixture passed and Library
had no extra rows. The log showed no UI errors. The paused checkpoint
and both player libraries retained their original SHA-256 hashes.

**Terrain footer, 2026-12-20.** On game 0.8.9 b638 with BDT 0.16.2
at 1920 × 1080 and 80% scale, the placement row, Place, Update,
rightmost filter, Export, Delete and status label had the same screen
bounds as Library. The four Terrain filters extend farther left than
the three Library filters. On the first visit to Library its Export
and Delete glyphs rendered one screen pixel taller. After switching
back and forth with both selections active, the compared Place and
Update region, bottom buttons, divider and status region matched pixel
for pixel. Both tabs use the game's standard small icon size.

The 17:24:10 Replay Lab build passed the visual check, BDT Library
check and two more terrain runs in the same paused New Haven session
at tick 224779. The terrain checks included a blocked update and retry,
the file path and five-backup tooltip, cancellation and deletion.
The session logged no UI errors. The player save and both library files
retained their original hashes.

For manual testing in Release or Debug, follow the [book walkthrough](../dev/in-progress/terrain-blueprint-library.md#using-the-book).
Check Copy string and Paste string with both buttons and Ctrl+C / Ctrl+V.
Cancel a drag with Escape and by releasing outside the list. Switch tabs
or close the book during a drag and verify no tile remains floating.
Check that search results and Up cannot start drags and that reordering
on the second page leaves earlier pages unchanged.
Verify that importing the same string twice selects two independent entries,
changing the system clipboard after switching tabs preserves the pending text,
and the library still opens in a different save. Inspect a sparse pyramid,
a pit and corner slopes at tile and detail size. Compare folder tint,
selection outlines, the root icon and slash-separated path with Library.
At 80% UI scale, check that the four-way Move arrow has distinct arrowheads
and all three icons fill their buttons and sit in the center. Repeat in
Library when BDT is present.
The fixture checks the icon bounds and allows one screen pixel of rounding
at the center. Select a nested search result, move
it to another folder and check that it stays selected. Move it one place
in each direction. Reopen the book and verify the order. BDT's Library
arrows should stop at the boundary between folders and blueprints.
Check that **Designations:** and its counts appear below the preview,
followed by **Dimensions:** and the size icons. Check the clearance below
Place at normal and large text sizes. At 80% UI scale, check that the
bottom dashes of Map Bounds and the bottom bar of Height Clearance are
visible above the Terrain description field. The mixed ring should show **20 × 20**
and **0**, with counts of 5, 5, 3 and 3. Check that the name appears
when hovering a designation icon. The pyramid and pit should each show
**24 × 24** and **3** with different ranges on hover. With BDT, check
that switching blueprints updates a single **Dimensions:** section after
the construction and operational costs. Check that the Shift hint
in the paste toolbar only describes rectangular grid dragging.
