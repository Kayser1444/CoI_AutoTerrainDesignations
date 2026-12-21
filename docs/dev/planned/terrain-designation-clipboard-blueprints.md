# Terrain Designation Clipboard and Blueprint Design

Players can reuse terrain designation patterns such as mine cuts, pyramids,
farm pads and access ramps. ATD 0.15.0 includes the in-memory clipboard
and the Terrain tab for reuse across worlds. See the
[player guide](../../player/terrain-blueprints.md) for the controls.

## Design guide

| Scope | Player behavior | Implementation and verification |
| --- | --- | --- |
| Clipboard, milestones 1–2 | [Selection](#copy-and-cut-modes), [history](#unified-clipboard-history), [paste](#paste-preview), [snapping](#neighbor-snapping), [dragging](#terrain-drag-placement) and [cancellation](#cancelling-placement) | [Pattern data](#coordinate-and-height-model), [transforms](#transforming-terrain-designations) and [clipboard checks](#proposed-implementation-milestones) |
| Blueprint book, milestones 3–4 | [Terrain tab](#terrain-tab-in-the-blueprint-book), [creation](#creating-a-terrain-blueprint), [placement filters](#terrain-blueprint-placement-filters), [sharing](#sharing-terrain-blueprints-and-folders) and [Steam Cloud](#terrain-library-and-steam-cloud) | [Book integration](#blueprint-book-feasibility), [library checks](#milestone-3--stored-pattern-library) and [in-game checks](#milestone-4--terrain-tab-integration) |

Both stages use the same [terrain designation pattern](../../../CONTEXT.md#terrain-designation-patterns).
The clipboard keeps patterns in memory. The book persists them independently
of world saves. Verify [save removability](#save-removability-constraints)
at both stages. The drag budget still needs in-game benchmarks and the
library needs a cross-PC sync test.

The [implementation plan for phases 1 and 2](terrain-designation-clipboard-implementation.md)
breaks the clipboard work into ordered changes and verification steps.
The agreed behavior below is the player-facing specification.

## Agreed behavior

### Copy and Cut modes

Copy and Cut default to automatic selection. With the designation button
off, the vanilla filters and eligibility rules apply first. If the area
contains any eligible buildings, ghosts, transport sections, surfaces or
decals, capture those and leave all terrain designations alone. Otherwise
capture eligible terrain designations using that tool's saved terrain
filters. An empty selection leaves the clipboard and world unchanged.

Press the designation button to **force terrain designations only**. The
icon turns green and the four terrain filters replace the vanilla filters.
This also works in a mixed area. The Copy or Cut action icon stays visible
in both modes. Each gesture produces at most one clipboard entry.

Each save remembers the last explicit toggle choice separately for
Copy and Cut. Both start in automatic mode on a fresh save. Opening either
tool from a designation tool preselects Terrain for that activation
without changing the saved preference.

Terrain mode includes four independent selection filters from the first
milestone. **Mining**, **Dumping**, **Leveling** and **Farmland** are all
enabled by default. Highlight and capture only enabled types. Cut leaves
excluded designations in place. Excluded cells contribute nothing to the
pattern bounds or reference elevation and act as transparent gaps on paste.

Each save remembers separate selection filters for **Copy**, **Cut**
and **New from selection**. Reopening a tool restores its own choices,
including after a reload. Each filter defaults to enabled when the save
has no preference for that tool and type. Disabling Mining in Copy leaves
the Mining filters for Cut and blueprint creation unchanged.

Classify Farmland by intent before filtering. With only Dumping enabled,
copy ordinary Dumping cells and exclude soil filling that ATD is performing
for a farm. With only Farmland enabled, capture the intended plot even
while its preparation work is visible.

### Selection size

Terrain Copy, Cut and **New from selection** use vanilla's area selection
budget. The current budget is 512 × 512 in terrain tile units. A drag
of 1,024 tiles along one axis and 256 along the other fits just as a
512 × 512 drag does. Longer, narrower rectangles are allowed.

Apply the budget to the cursor displacement before snapping the endpoints
to the 4×4 designation grid or filtering cells. If the drag exceeds the
budget, keep the longer displacement and shorten the other as vanilla
does. Highlight, capture and cut the same eligible cells in the resulting
rectangle. The budget imposes no separate 128-cell limit on either axis.

### Instant copy and cut

Use the player's existing remappable actions. With a terrain designation
tool active, the default bindings work as follows.

| Action | Default | Terrain behavior |
| --- | --- | --- |
| Instant Copy | C | Copy the eligible cell under the cursor and preview it for paste. |
| Instant Cut | X | Capture and remove the eligible cell under the cursor, then preview it for paste. |
| Copy | Ctrl+C | Enter Terrain selection mode without capturing anything yet. |
| Cut | Ctrl+X | Enter Terrain selection mode without removing anything yet. |

Use the corresponding tool's saved filters. If the hovered cell is empty
or excluded, enter that tool's Terrain selection mode without changing
the world or clipboard. A single Farmland cell follows the same intent
rules as an area selection. Outside designation tools, opening the tool
restores its saved mode. In automatic mode an instant shortcut gives
the vanilla picker first choice. Only fall back to the tile under the
cursor if the designation overlay was visible before activation. The
overlay shown by Copy or Cut itself only enables deliberate selections.
A remembered Terrain preference opens the selector without instantly
removing work under the cursor.

### Unified clipboard history

Building selections and terrain designation patterns share one chronological
history. Each entry holds either a vanilla building selection (including
its supported surfaces and decals) or a terrain designation pattern.
Copy and Cut add one entry of the selected kind.

Keep the **50 most recent distinct entries** across both kinds combined.
Adding a duplicate moves it to the newest position without evicting
anything else. Adding a 51st distinct entry evicts the oldest entry
regardless of kind. Browsing history leaves the order unchanged.

Compare entries only within the same kind. Keep vanilla's duplicate
check for buildings. Two terrain entries match when their full bounds
and included cells match, regardless of enumeration order. Compare each
cell's position relative to those bounds, original type and four corner
heights relative to the pattern reference elevation. Source location,
absolute elevation and whether the entry came from Copy, Cut or a
blueprint do not affect identity.

For example, copying the same ramp on two plateaus at different elevations
produces one entry. A filtered blueprint with that ramp offset from the
center of a larger pattern stays separate because it aligns differently.

Opening a terrain blueprint for placement adds a **filtered blueprint
snapshot** as soon as the preview starts, even if the player cancels.
Capture the cells included by the placement filters with their original
types, including any locked or blocked cells. Keep their positions and
corner heights relative to the complete blueprint's bounds and reference
elevation. An empty filter result never opens a preview or adds an entry.

Recalling the snapshot restores the same subset and alignment. Later
filter changes, edits to the saved blueprint and deletion of the blueprint
leave the snapshot intact. Recheck placement at the current destination.
Rotating, overriding types or adjusting height in the preview leaves the
history entry unchanged.

The remappable vanilla Paste action (Ctrl+V by default) opens the newest
entry. Previous and Next navigate the same sequence across both kinds,
including vanilla's history scrolling (Ctrl+Shift+scroll by default).
Switch the placement preview to match the entry. For example, after copying
a factory, cutting a pyramid and copying a conveyor, Paste opens the
conveyor. Going back once shows the pyramid and twice shows the factory.
Browsing history never repeats the cut. History is transient. To keep a
pattern across world loads, capture it in the world with **New from
selection** on the Terrain tab.

### Paste preview

The three designation buttons use the same compact padding as Copy.
The shortcut bar starts with **No Snap** (J), then keeps the six vanilla
paste controls in their usual positions. Rotate, flip, lower and raise
work by click or shortcut. The repeat icon shows the **Drag fill grid**
binding and lights up while held. The building settings control (Ctrl)
stays visible and disabled. Ctrl+scroll
still adjusts spacing during a drag. There are no offset or count labels.

Paste starts with all three designation buttons off. This is **Original** mode, which
preserves each cell's copied designation type. Click **Mining**, **Dumping**
or **Leveling** to force that type across the preview. Only one button can
be active at a time. Click the active button again to restore the copied mix.
Its tooltip changes from “Force Mining designations” to “Mining designations
forced. Click to unset.” for Mining, with equivalent text for the other types.

The existing remappable designation shortcuts (M, Z and N by default)
toggle the same buttons. Either input can clear an override set with the
other. Changing the selection keeps the preview active and recalculates
shared corner compatibility and neighbor snapping. The geometry and the
source pattern in the clipboard or blueprint book stay unchanged.

Use vanilla's remappable **Flip** action (F by default). Choose the
reflection axis from the camera orientation and the pattern's current
rotation when the player flips. Hold Left Shift with Flip (Shift+F by
default) to use the opposite axis. Turning the camera afterward leaves
the pattern as flipped. Reflect both cell positions and corner targets
around the full pattern center, including for filtered blueprints.

**Farmland** is available only through **Original**, even for an entirely
flat pattern. An override gives copied Farmland cells the chosen terrain
designation at their flat target elevation. Switching back to **Original**
restores their farmland intent in the preview.

For **Farmland**, copy the farmland intent and its target elevation, even
when preparation work temporarily hides the intent. Omit the work ATD owns
for that preparation, including support outside the plot. A paste in
**Original** mode recreates the intent at the translated target elevation.
ATD determines what preparation the new site needs. Farm buildings and
queued building placements stay out of the pattern.

At capture, use the smallest rectangle enclosing all selected cells.
Discard empty margins around the selection and preserve internal gaps.
Center the paste preview on the cursor using these captured bounds,
including when recalling a filtered blueprint snapshot. The center can
lie in an empty cell.

Snap the pattern center independently on each axis using the width and
height in designation cells after rotation. For an odd span, snap to the
nearest cell center on that axis. For an even span, snap to the nearest
grid line. Two even spans put the center at a grid intersection. A 3×4
pattern centers on a column and a row boundary. A quarter turn swaps those
roles. Sample elevation directly under the cursor for single placements
and the first copy of a drag.

The first version uses **terrain-relative placement** only. As the cursor
moves, round the terrain elevation directly under it to the nearest whole
height using vanilla placement rounding. This gives the starting elevation
for neighbor snapping. All vertical adjustments preserve the height
differences between cells, including those between farmland plots. An
absolute elevation mode can be reconsidered later.

Determine the **pattern reference elevation** once at copy time.

1. Trace the outer perimeter of each disconnected island of copied cells.
   Ignore edges around enclosed holes.
2. Count both endpoint heights of each outer edge using the target heights
   of the cell that owns the edge. Count a shared corner once per incident
   perimeter edge, even if the heights agree.
3. Pool the counts across all islands. Choose the most frequent height
   and break ties in favor of the lowest tied height. If 10 and 16 tie
   for first and 8 occurs less often, the reference is 10.

This typically places a pyramid's base or a pit's rim at ground level.
Changes to the actual ground at the source leave the reference unchanged
as long as the copied designations stay the same.

### Neighbor snapping

Neighbor snapping starts **enabled** for every new paste or history recall.
Click the vanilla **No Snap** button or press **Toggle snapping (lifts)**
(`Shortcuts.LiftSnapping`, J by default) to switch it off or back on.
The button shows the current binding and stays pressed while snapping is
disabled. Releasing the key, cancelling a drag and placing another copy
in the same session preserve the choice.

The active paste tool consumes this shortcut before the global Farmland
action. Outside terrain paste, leave the existing shortcuts unchanged.
The toggle state belongs to this paste only. Lift placement keeps its
own state. A single placement or the first copy in a drag uses the
terrain-relative elevation when there are no neighbors.

Consider every shared corner, including contacts where cells meet only
diagonally. Use one vertical shift for the entire pattern, including
disconnected islands. Preserve every slope and corner shape.

Score contacts in the layout that would remain after placement. Ignore
filtered and blocked preview cells and the old designations that the
paste would replace. Include surviving world designations in gaps,
enclosed holes, filtered cells and blocked destinations when they touch
a placeable cell. Count an identical designation once as part of the
pattern. It cannot snap to itself. Skipping cells leaves the copied
bounds, center and reference elevation unchanged.

For example, if a ramp touches a plateau only through a blocked end
cell, the plateau cannot pull the ramp up. An existing designation that
survives under that blocked cell can still align the rest of the ramp
if it shares a corner with a placeable cell.

Apply the **shared corner compatibility** invariant to the designation
types shown in the preview after any override. Compare target heights at
the shared corner. Equal heights match exactly. Unequal heights conflict
only when the higher designation can dump **and** the lower designation
can mine. The higher side can replace material that the lower side removes,
causing repeated work. Leveling includes both operations.

For compatibility scoring, treat Farmland as Leveling at the intended
final elevation on either side of the join. Ignore the current preparation
phase and temporary work heights. A plot targeting 12 still matches a
Leveling corner at 12 while ATD prepares the soil at 11.

| Higher target | Lower Mining | Lower Dumping | Lower Leveling | Lower Farmland |
| --- | --- | --- | --- | --- |
| Mining | Compatible | Compatible | Compatible | Compatible |
| Dumping | Conflict | Compatible | Conflict | Conflict |
| Leveling | Conflict | Compatible | Conflict | Conflict |
| Farmland | Conflict | Compatible | Conflict | Conflict |

For example, Mining at 12 and Mining at 10 can both accept a shared
height of 10. Dumping at 12 and Mining at 10 cannot both be satisfied.
The rule identifies opposing work even when no vehicle is currently
assigned. It does not predict when terrain will slide or jobs will run.

Compare candidate vertical shifts in priority order. Use the next criterion
only when the previous criteria tie.

1. Minimize the number of incompatible shared corners.
2. Maximize the number of exact height matches.
3. Minimize the sum of absolute height differences at incompatible corners.
4. Minimize the absolute shift from the terrain-relative elevation.

For example, six exact matches and four compatible differences beat eight
exact matches and two conflicts.

Apply the **manual height offset** after choosing the best alignment.
Exclude it from the ranking so snapping cannot undo a manual adjustment.
Use vanilla's remappable terrain height actions. **Lower down** (Q by
default) subtracts one level and **Raise up** (E by default) adds one
level per press. Holding Shift leaves the step at one level, including
during grid drags and repeated placement.

Keep the offset when the cursor moves and when the player toggles snapping.
For example, with terrain at 10, a snapped elevation of 15 and a manual
offset of +1, the preview starts at 16, moves to 11 when snapping is
disabled and returns to 16 when snapping is enabled again.

Allow the player to place the pattern with remaining height differences
and edit them afterward. Shared corner compatibility guides snapping.
An incompatible corner alone never blocks placement or adds a special
warning to the paste preview. Keep the normal target elevations visible
and reserve red cell highlights for blocked cells.

Leave hazard feedback to ATD's existing predicted collapse and dumping
spread layers. With both visible, checks mark overlap and red-and-yellow
checks mark projected opposing work. These projections describe terrain
effects and can differ from the shared corner test.

Keep the existing hazard projections unchanged for the first milestone.
Moving, transforming, dragging or cancelling a paste preview has no effect
on the projections, even if the cursor pauses. After placement the layers
refresh normally from the designations actually in the world, retaining
the existing exclusion for agricultural work. At skipped destinations the
projection still uses any eligible work already there. Cut removes source
work immediately, so the source projection can update before the player
pastes.

### Overlapping designations

Paste replaces differing designations at the cells in the transformed
**pattern footprint**. Replacement is the default for both clipboard
copies and terrain blueprints. No overwrite modifier is required.

Preserve identical designations and their ongoing work. Compare the final
preview at each destination after all transforms, type overrides, snapping
and manual height adjustments. For Mining, Dumping and Leveling, the type
and all four target corner heights must match. A match needs no placement
or removal command, so assigned jobs and reservations stay intact.

For Farmland, compare the intent and its final elevation. Preserve a matching
plot and its ongoing preparation even if the temporary work currently targets
a different height. Ordinary Leveling and Farmland remain distinct types
for replacement even though they use the same compatibility rule.

Replacing Farmland with Mining, Dumping or Leveling cancels the intent
at that cell, even if the new designation matches a temporary preparation
step. Repainting Farmland at a different target elevation keeps the new
intent. In either case, cancel every pending farm placement that required
the old intent. Only an applied change triggers cancellation. Previewing,
skipping a blocked cell or preserving an identical cell has no such effect.

For example, if a pending farm needs twelve cells and a paste replaces
one with Mining, cancel the pending farm and keep the other eleven
Farmland cells. Preserve unrelated pending placements and support still
needed by the remaining plots.

Follow vanilla behavior for pending surface orders. Placing or changing
a terrain designation, including Farmland intent, cancels pending surface
placement and clearing orders anywhere in that 4×4 cell. Even a single
tile of planned paving is cancelled. A pending surface order alone never
blocks a paste. Preserve surface orders in gaps, at blocked destinations
and wherever an identical designation is left in place.

Empty cells are transparent. Leave existing designations in gaps, enclosed
holes and spaces between islands untouched. For example, a 5×5 ring one
cell thick places or replaces its 16 perimeter cells and leaves the nine
interior cells alone. Apply the same rule after rotating or reflecting the
pattern and on every repeated placement.

### Cut

Undo is deferred to a separate future feature. Clipboard history recalls
patterns for another placement. It never restores prior world state,
reverses a cut or reinstates work displaced by a paste.

Follow vanilla cut timing. Capture the selected pattern in the clipboard,
then immediately remove the captured source designations before opening
the paste preview. If capture fails, leave the source untouched. Removal
requests cancellation of assigned jobs at cut time. Cancelling the paste
preview does not restore the source.

For Farmland, cut the intent at its intended final height. Apply normal
farmland intent cancellation at the source, preserving support still needed
by other plots. The clipboard contains the intent alone, regardless of the
current phase of preparation.

### Partial placement

Copy, cut and terrain blueprints use the same partial placement rules.
Highlight blocked pattern cells in **red** before placement. On a click
or drag release, place every valid cell immediately. Partial placement
requires no confirmation or modifier. Keep identical work intact and
leave blocked destinations untouched. An existing designation that can
be replaced or a height mismatch at a shared corner does not by itself
make a cell blocked.

Apply the current override first, then check whether the destination
world has unlocked each cell's resulting type. In **Original**, use each
cell's copied type. Mark locked cells red and skip them while placing the rest.
Disable locked overrides for both buttons and shortcuts. Show the missing
unlock in the button tooltip. Recheck all cells when the override changes.

For example, with Mining unlocked and Terrain Leveling still locked, a
pattern containing Mining, Leveling and Farmland places only the Mining
cells in **Original**. Selecting **Mining** makes all three types eligible
for placement as Mining, subject to the usual site checks. Returning to
**Original** restores the mix and the red highlights.

Cutting a 100-cell pyramid clears its 100 source cells. If a
building blocks five destination cells, paste the other 95. The five
skipped cells stay removed at the source. The clipboard retains all 100
cells so the player can paste the complete pattern again. A partial paste
also leaves a saved terrain blueprint unchanged.

### Placement outcome

Count a paste as successful if it adds or changes at least one terrain
designation or Farmland intent. Evaluate a whole click or drag as one
paste. If nothing changes, play the vanilla invalid-operation sound
(`UiSound.InvalidOp`) once and keep the preview active with its current
settings. This covers all blocked cells, all identical cells and any
mix of the two.

### Repeated placement

After a click, line or grid placement, keep the designation overlay
visible and return to one preview copy. This lets the player inspect
the placed work by moving the cursor away. The next copy needs a fresh
click. Partial placement keeps the full pattern in hand.

Retain rotation, reflection, designation type override, manual height
offset, snapping choice, spacing and free-angle preference. Recalculate
elevation and neighbor snapping at the new location. This applies to
copied and cut patterns as well as terrain blueprints. Vanilla's
**Place multiple** action continues to govern building placement only.

### Terrain drag placement

Dragging the paste preview repeats the pattern in a line. Hold the
remappable **Drag fill grid** action (`Shortcuts.DragFillGrid`, Shift by
default) to fill a rectangular grid. Pressing or releasing the action
during a drag switches the preview between grid and line. Releasing
the key has no effect on whether the next copy stays in hand.

During a drag, Flip applies to every previewed copy. Left Shift selects
the opposite reflection axis independently of the remappable grid
action. Releasing Shift can return a grid to a line while the
reflection stays applied.

Lines follow a single grid axis by default. During a drag, the remappable
**Drag free angle** action (`Shortcuts.DragFreeAngle`, Y by default)
toggles between axis-aligned and free-angle lines. Only the direction of
repetition changes. Each copy retains its orientation and snaps to the
4×4 designation grid. Rectangular fill takes precedence while held.

Honor vanilla's **Require key for drag placement** accessibility setting.
When enabled, start a drag only if **Drag fill grid** is held when the
player presses the primary action. The drag starts in grid mode and the
player can then release the key to draw a line. A press without the key
still allows single placement.

### Cancelling a drag

Right-click during a line or grid drag to discard the drag and return
to the single-copy preview. Keep the same pattern, rotation, reflection,
designation type override and manual height offset. Leave any copies
placed by earlier actions intact. Right-click again from the single-copy
preview to exit placement.

Follow vanilla's cancellation handling. Ignore the releases of both
mouse buttons after cancelling the drag, regardless of release order.
The next placement or exit requires a fresh input.

### Cancelling placement

When placement started from the Terrain tab, cancelling the single-copy
preview reopens that tab in the previous folder with the same blueprint
selected. Restore the exact entry even when two blueprints have the same
name. Cancelling a drag alone keeps the book closed.

The book stays closed while placing copies. Cancelling the remaining
preview returns to the book and keeps all previously placed copies. A paste
started from the clipboard returns directly to gameplay on cancellation,
even when the history entry is a filtered blueprint snapshot.

### Drag spacing

Start each new placement from the clipboard or Terrain tab with zero
**drag spacing**. Terrain blueprints and history snapshots store no
spacing preference. The Terrain detail panel has no overlap controls.

While dragging, use vanilla's remappable **Drag adjust spacing** action
(`Shortcuts.DragAdjustSpacing`, Ctrl+scroll by default). Each step adds
or removes one designation cell (four terrain tiles) of extra space,
with a minimum of zero. Measure from the transformed
bounding rectangle, preserving internal gaps. Apply the same gap on both
axes of a grid. Drag spacing cannot make copies overlap.

Follow vanilla's input order for overlapping scroll bindings. During an
active grid drag, Ctrl+Shift+scroll adjusts spacing while Shift keeps the
grid active. Outside a drag the same default combination browses history.
Use the mapped actions for both behaviors.

For example, a 3×2 pattern with one cell of spacing repeats every four
cells horizontally and every three vertically. A quarter turn swaps those
distances. The extra space leaves existing work untouched.

For free-angle lines, vanilla's
`PlacementStepCalculator.ComputeFreeAnglePositions` accepts integer
dimensions and offsets. Express the drag, transformed bounds and spacing
in designation cells, then convert the resulting offsets to tile units.

### Drag placement limit

Start with a provisional budget of **16,384 designation cells per drag**
for axis-aligned lines, free-angle lines and grids. Count the starting
copy. Each copy costs the number of cells included after placement
filters. Transparent gaps and spacing cost nothing. Count blocked and
identical cells because they still need preview checks. Moving over an
obstruction must not change the number of copies the budget allows.

For a nonempty pattern, the copy limit is
`max(1, floor(16384 / includedCellCount))`. The budget never splits a
copy. A 100-cell pattern allows 163 copies. A pattern larger than the
budget still gets one complete preview. Normal partial placement rules
apply to blocked cells within each previewed copy.

For grids, follow vanilla's column order from the drag start. Step along
the map's Y axis toward the cursor, then move one copy along X toward the
cursor and start the next column at the initial Y position. Stop as soon
as the copy limit is reached, even midway through the final column. Use
the same ordered positions for the preview, neighbor snapping and placement.

For example, a 40×40 pattern with 1,600 included cells allows ten copies.
A requested 4×4 grid previews two full columns of four and the first two
copies in the third column. Reversing the drag mirrors that arrangement
relative to the starting position.

Benchmark the provisional limit in game before tuning it. The drag limit
is independent of the area selection budget for capturing a pattern.

### Elevation during drag placement

Use **continuous elevation** for both lines and grids. Position the first
copy with normal neighbor snapping. For each additional copy, include
previously previewed copies that touch it as neighbors. Align the copies
using their target heights before applying the manual height offset.
Apply that offset once to the whole arrangement so it never accumulates.

Prioritize continuity within the drag. Compare candidate elevations first
against all touching earlier copies, then use existing world designations
to break ties. For each group, minimize incompatible corners, maximize
exact matches and minimize the total incompatible height difference, in
that order. Use distance from the terrain-relative elevation as the final
tie-breaker.

For example, if the previous ramp ends at 18 and an existing plateau
would require the next ramp to start at 20, start the next ramp at 18.
Keep the target elevations visible and allow placement.

For a **disconnected copy**, sample the rounded terrain elevation beneath
that copy's snapped center, even if its center lies in an empty cell.
Apply normal neighbor snapping against existing world designations.
Later copies can connect to this copy and continue from its elevation.
Check for shared corners between placeable cells of both copies. Sparse
patterns can have touching bounding rectangles while their designations
stay apart. If a blocked cell breaks the only connection to earlier
copies, treat the later copy as disconnected. Surviving world designations
still participate as world neighbors.

Disabling neighbor snapping gives every copy the same reference
elevation, based on the rounded terrain height at the drag start plus
the manual offset. This includes disconnected copies. Each copy keeps
its internal slopes. Enabling snapping again restores continuous elevation
for touching copies and local terrain sampling for disconnected copies.

For example, start at 10 on flat ground with no existing designations.
Drag three copies of a ramp that rises four levels, with a manual offset
of +1. The ramps run 11–15, 15–19 and 19–23. While snapping is suppressed,
each runs 11–15.

For three separated pyramids with no neighboring designations, a drag
starting at 10 and later centers at 14 and 18 gives bases of 11, 15 and
19 with a +1 offset. Suppressing snapping puts all three bases at 11.

### Terrain tab in the blueprint book

The blueprint book gains a dedicated **Terrain** tab alongside **Library**
and **Hub**. Players can organize, search and manage terrain blueprints
in their own folder tree across worlds and saves. Terrain searches and
folder operations apply only to terrain records. Leave the existing
Library folders, building blueprints and Hub behavior unchanged.

Each terrain blueprint contains one terrain designation pattern. Opening
it for placement uses the same preview and placement rules as a clipboard
pattern. Hybrid building and terrain blueprints are out of scope.

The Terrain tab offers no blueprint removal mode. Players can use the
existing terrain removal tools to clear designations in the world.
Deleting a saved terrain blueprint leaves placed designations intact.
Vanilla building blueprints retain their Deconstruction Mode.

### Sharing terrain blueprints and folders

Follow the vanilla **Export to string** and **Import from string**
workflow in the Terrain tab. A single compact, versioned string carries
either one saved terrain blueprint or the selected folder with all its
blueprints and nested subfolders. Import into the current Terrain folder.
For a folder import, keep the selected folder as the root of the imported
tree. Preserve names, descriptions, ordering and empty subfolders.

Every successful import creates a separate entry with its original name,
even when the destination already contains an entry with that name or
the player imports the same string twice. Leave existing items untouched.
For example, importing a folder called **Ramps** twice creates two
independent **Ramps** folders, each with its own complete subtree.

Export the complete saved patterns, including their original designation
types, corner heights and alignment. Placement filters and preview
overrides have no effect on the shared contents. Sharing uses the system
clipboard and leaves the in-game placement history unchanged.

### Terrain share string format

Use the terrain library's JSON format for the selected blueprint or
folder subtree. Identify the root item as a blueprint or folder in the
JSON. Encode the JSON as UTF-8, compress it with GZip, then Base64-encode
the compressed bytes on one line. Prefix the result with `ATD1:` for
version 1 of the sharing format. Both item kinds use the same prefix.

On import, check the prefix and version before decoding. Reverse the
encoding steps and use the terrain library's validation rules. The
on-disk `.data` library remains versioned JSON. Only the share string
uses the prefix and compressed Base64 representation.

### Import validation

Validate the entire decoded item, including every nested folder and
blueprint, before changing the library. If any item fails, reject the
whole import. Leave the current folder, library file and backups intact.
Research locks and site restrictions apply at placement and do not
invalidate a saved pattern.

Report the failing item's path and the reason in the import dialog.
Use sibling positions to distinguish duplicate names. For example,
**Ramps → Switchback (second of two)** could report that two cells
occupy the same position. If the string fails before an item can be
identified, report the cause, such as an unsupported sharing version
or incomplete compressed data.

### Importing from the wrong tab

When a player pastes a terrain string in **Library**, offer to switch
to **Terrain**. For a vanilla blueprint, folder or supported Hub link
pasted in **Terrain**, offer to switch to **Library**, where vanilla
handles the import. Keep normal imports on the correct tab unchanged.

Choosing **Switch** carries the pasted text to the destination tab.
Let the player check or change the destination folder before choosing
**Import**. Switching alone creates no entries. Declining keeps the
current tab and folder open and leaves both libraries unchanged.
Unrecognized text shows an import error on the current tab.

### Terrain library and Steam Cloud

Store all terrain blueprints, folders and metadata in a single versioned
JSON file, `Blueprints/TerrainDesignationBlueprints.data`, alongside
vanilla's `blueprints.data`. Create the file when the player first saves
a terrain blueprint or folder. Opening the Terrain tab alone creates
no files.

Use the game's Steam Auto-Cloud rule for the live library. The game's
Steam Cloud setting governs synchronization independently of ATD's
preferences switch. The library remains usable locally when Steam Cloud
is disabled or unavailable. Clipboard history remains transient and each
world retains its own selection and placement filters.

Keep up to five rotating backups on each PC. Use the suffixes `.bak0`
through `.bak4`, with `.bak0` the newest. Write pending updates to a
file ending in `.tmp`. Only the live library ends in `.data`, so backups
and temporary files consume no additional Steam Auto-Cloud slots.

### Newer terrain library format

Check the library's format version before interpreting its contents.
If the format is newer than this ATD installation supports, display
**Update ATD to open this terrain blueprint library** in the Terrain tab.
Keep the library and all backups untouched. Disable library edits and
imports, skip backup rotation and offer no restoration or downgrade.
Terrain clipboard tools, the vanilla Library and Hub remain available.

The format version governs compatibility. A newer game or ATD version
recorded in a blueprint's metadata alone does not prevent loading a
supported format.

### Recovering a damaged terrain library

If the library is corrupt, show a warning in the Terrain tab and suspend
library writes and backup rotation. Never save an empty library over
the damaged file. Keep the terrain clipboard and vanilla Library and Hub
available.

Check local backups from newest to oldest. Offer to restore the first
one that loads and passes validation. Show its date and explain that
restoring replaces the active library and may sync that version to other
PCs. Wait for the player to choose **Restore** before changing any files.
If the player declines or no backup passes validation, keep the library
protected and explain why it cannot be edited.

On confirmation, validate the backup again and stage the restored copy
in a temporary file. Replace the active file only after validation
succeeds. Preserve the good backup and keep the corrupt data out of
the backup rotation. If restoration fails, keep writes suspended.

### Terrain blueprint thumbnails

Show the saved pattern from 30° above the horizontal on each Terrain
library tile. Use the in-game designation colors and leave the background,
gaps and holes transparent. Shade each surface using its slope and relative
elevation. All four target corners contribute to the shape so a raised
corner, a ramp and a flat cell remain distinguishable even when their
center heights agree.

Show **Leveling** with both Mining yellow and Dumping green within each
cell. Keep the two colors visible on flat ground as well as slopes. Apply
the same elevation shading across both colors so the pattern reads as
one continuous surface. A Leveling cell should be distinguishable from
two adjacent cells designated separately for Mining and Dumping.

Derive the relief from the saved targets, including the intended final
elevation of Farmland. A pyramid and a pit with the same footprint and
designation types should be recognizable in the grid before placement.

### Terrain blueprint details

Selecting a blueprint opens a larger angled preview using the
same colors and corner shading as its thumbnail. Show the name,
description, game version at creation and a row of designation icons
with counts. Hovering an icon identifies its type. Tint locked icons
red and explain missing unlocks in their tooltips.

The detail panel always describes the complete saved pattern. Toggling
placement filters leaves the shaded preview, type counts, total,
dimensions and elevation range unchanged. Keep all saved cells visible
at full intensity.

Use Map Bounds for the X × Y footprint in terrain tiles and Height
Clearance for the vertical span in levels. The vanilla Library uses the
same icons for building blueprints. Show designation cell dimensions
and total count in the Terrain footprint tooltip. Count each saved designation
once toward the total. Gaps contribute to the dimensions but add nothing
to the count. For example, a 5×5 ring one cell thick spans 20×20 terrain
tiles and contains 16 designations.

Show the lowest and highest target corners relative to the pattern
reference elevation in the Height Clearance tooltip. Include Farmland at
its intended final height. A blueprint with a reference of 12 and target
corners from 10 through 16 displays a span of **6** and a tooltip range
of **−2 to +4** in every world.

### Creating a terrain blueprint

Follow vanilla's **New from selection** workflow. Open the desired folder
on the Terrain tab and select an area in the world. Capture the terrain
designations there and offer to name the new blueprint in that folder.
The paste toolbox and clipboard history have no direct save action.

**New from selection** has its own **Mining**, **Dumping**, **Leveling**
and **Farmland** filters, all enabled by default in each save. Use the
same capture rules as Copy. Only enabled cells contribute to the
selection highlight, saved pattern, bounds and reference elevation.
The blueprint stores the captured cells. The filter choices stay in the
source save, so changing them later leaves existing blueprints unchanged.

If the pattern exists only in the clipboard, place it first and then
select it in the world. After a partial paste, capture only eligible
designations present in the selected area. Skipped clipboard cells are
never restored from history during capture.

### Terrain blueprint placement filters

The Terrain tab offers four **blueprint placement filters**. **Mining**,
**Dumping**, **Leveling** and **Farmland** all start enabled in each save.
Remember these choices across terrain blueprints in that save, independently
of Copy, Cut and New from selection. They leave the stored blueprint and
ordinary clipboard pastes unchanged.

While the book is open, disable **Place** only if the filters exclude
every cell. If all included types are locked, still allow the player to
open the preview. Show locked cells in red and recheck them when the
player selects an override. For example,
a Leveling-only blueprint can be previewed before Terrain Leveling is
researched and placed as Mining if Mining is available.

Apply the filters when the player clicks **Place**. Build the clipboard
snapshot and placement preview from the same included cells, filtering
by original type before applying any paste override.
Excluded cells leave the destination untouched and receive no blocked
highlight. For example, with only Mining enabled, choosing the Leveling
override places the blueprint's Mining cells as Leveling. Returning to
Original restores Mining for those cells. The other types stay excluded.

Placement filters make excluded cells transparent. Preserve the full
blueprint's bounds, center, reference elevation and drag spacing. Rotate
and flip around the same center regardless of which types are enabled.
Repeat copies at the same intervals as the complete pattern. Terrain
sampling, neighbor snapping and manual height adjustments still apply.

For example, a 10×10 blueprint has Mining in the left five columns and
Dumping in the right five. At the same cursor position and orientation,
each pass places its own half of the same square. With zero drag spacing,
both passes repeat every ten cells. The first pass can provide surviving
neighbors for the second.

## Current ATD and vanilla-facing primitives

Vanilla's `EntityMassPlacerHistoryController` uses checksums to move
duplicate building selections to the newest position. Its
`EntityPlacementHistoryEntry` represents vanilla content. Apply the
50-entry limit and navigation to the combined sequence. For terrain
entries, verify the bounds and cell data before merging any candidates
with matching checksums.

ATD already has the low-level pieces needed to serialize and recreate terrain designations without inventing a new terrain format.

- A terrain designation is addressed by its 4×4-grid origin tile. ATD consistently snaps arbitrary tiles with `TerrainDesignation.GetOrigin(...)` before selecting or placing designations.
- `DesignationData` can represent both flat and shaped designations. Flat cells can be created from an origin plus one target height, while sloped/corner/custom cells can be created from the origin plus four absolute corner heights in NW, NE, SE, SW order.
- `TerrainDesignationsManager.AddOrReplaceDesignation(proto, data)` is the placement primitive used by ATD's scanner, corner mode, and farming/access helpers.
- `TerrainDesignationsManager.RemoveDesignation(origin)` removes native work. Cut also needs to recheck the captured source and apply ATD's farmland intent cancellation rules.
- Preview support exists through `TerrainDesignationsRenderer` in corner mode; clipboard paste should reuse that renderer path for ghost designations before committing.

Mining, Dumping and Leveling cells map to vanilla `DesignationData` and
`TerrainDesignationProto`. Farmland uses ATD's intent editor and has a
single target height, which can be represented by four equal corners.

## Coordinate and height model

A clipboard item should separate horizontal shape from vertical placement.

Recommended clipboard representation:

```text
TerrainDesignationClipboard
  width, height: int            // full captured bounds in tiles, before placement filters
  cells: TerrainDesignationClipboardCell[]

TerrainDesignationClipboardCell
  relativeOrigin: Tile2i        // cell origin relative to the minimum corner of the captured bounds
  originalType: string          // Mining, Dumping, Leveling or Farmland
  nwDelta: int                  // source NW height - anchorHeight
  neDelta: int                  // source NE height - anchorHeight
  seDelta: int                  // source SE height - anchorHeight
  swDelta: int                  // source SW height - anchorHeight
```

`anchorHeight` is the pattern reference elevation at capture. Store every
corner relative to it, even when the cells have different designation types.
A filtered snapshot can reuse the full dimensions and included cells'
offsets and deltas directly. Never recompute them from the subset.

For a single placement or the first copy in a drag, use a zero snap
adjustment when snapping is suppressed or there are no neighbors.

```text
worldOrigin = placedBoundsMin + transformed(relativeOrigin)
terrainBaseHeight = round(terrainHeightAtCursor)
pasteBaseHeight = terrainBaseHeight + snapAdjustment + manualHeightOffset
worldCornerHeight = pasteBaseHeight + transformedCornerDelta
```

`placedBoundsMin` is the snapped pattern center minus half the transformed
size in tiles. With four tiles per cell, the center of an odd span lies
two tiles from a grid line. The minimum corner stays grid-aligned on both
axes.

Apply the same offset to every transformed corner. Keep the captured
pattern and horizontal footprint unchanged.

## Rectangular terrain selection

Vanilla's `BaseEntityCursorInputController` and
`BlueprintCreationController` both set the area tool's edge parameter
to 512 tiles. `AreaSelectionTool` compares `abs(dx) × abs(dy)` with the
square of that parameter. Follow the tool's result, including both
endpoints. `TerrainDesignationsManager.GetCanonicalDesignationRange`
clamps displacement to 192 tiles per axis and would truncate long
selections if applied to the full rectangle.

1. start a terrain selection from Copy, Cut or New from selection;
2. snap the area tool's start and constrained end to 4×4 designation origins;
3. iterate origins inside the rectangle;
4. identify farmland intent at its target elevation and exclude ATD-owned
   preparation work, including support outside the plot;
5. identify ordinary Mining, Dumping and Leveling cells at other origins
   with `GetDesignationAt(origin)`;
6. apply the same enabled types to the selection highlight, captured cells
   and cut removal. Compute the pattern from the included cells only.

Cut uses the same capture rules. Removing a temporary designation alone
would leave farmland intent in place.

## Transforming terrain designations

Transforms must affect both the cell origin and the corner-height order.

Corner index convention used by ATD:

```text
0 = NW / origin
1 = NE / plus X
2 = SE / plus X+Y
3 = SW / plus Y
```

The existing `TileTransform` used for farm placement shows that the game already models rotation plus reflection for entity footprints. For terrain designations, ATD can implement a smaller transform helper over `Tile2i` offsets and four-corner arrays.

Required transforms:

| Transform | Relative origin transform | Corner permutation |
| --- | --- | --- |
| Rotate 90° clockwise | `(x, y) -> (height - y - 4, x)` after normalizing to occupied bounds | NW←SW, NE←NW, SE←NE, SW←SE |
| Rotate 180° | `(x, y) -> (width - x - 4, height - y - 4)` | NW←SE, NE←SW, SE←NW, SW←NE |
| Rotate 270° clockwise | `(x, y) -> (y, width - x - 4)` | NW←NE, NE←SE, SE←SW, SW←NW |
| Flip horizontal | `(x, y) -> (width - x - 4, y)` | NW←NE, NE←NW, SE←SW, SW←SE |
| Flip vertical | `(x, y) -> (x, height - y - 4)` | NW←SW, NE←SE, SE←NE, SW←NW |

The formulas use tile units and 4×4 designation cells. Normalize against
the complete captured pattern before applying placement filters. Add
`placedBoundsMin` to each included cell's transformed origin, preserving
any gap left by filtered edge cells. A quarter turn swaps the full width
and height.

## Paste controls, behavior, and conflict policy

Visit only the transformed pattern cells for placement. Clearing the
bounding rectangle first would erase work in the gaps.

Recommended first-pass controls and policy:

- Preview all transformed cells at the target location.
- Rotate clockwise with the vanilla rotate action (`R` by default).
- Follow `StaticEntityMassPlacer.flip` for the camera-relative axis
  and Left Shift modifier. Use the player's binding for `Shortcuts.Flip`.
- Follow `TerrainDesignationController` for one-level height changes.
  The building placer's five-level Shift adjustment does not apply.
- Prefer `ShortcutsManager` or the same native input action sources used by the vanilla terrain designation controller, so remapped rotate/flip/up/down keys work instead of hard-coding `R`, `F`, `Q`, and `E`.
- Show blocked cells in red and distinguish replacements from new work.
- Use the secondary action (right-click by default) to cancel an active
  drag or exit a single-copy preview. Follow the vanilla drag helper's
  `ShouldSuppressMouseUp` behavior through the last release frame.

Vanilla `AddOrReplaceDesignation` and ATD's `PaintFarmlandCell` both
remove existing terrain and surface designations at the edited origin.
`SurfaceDesignationsManager.RemoveDesignation` cancels pending surface
placement and clearing across that 4×4 cell, even if the surface order
covers only one tile. Removing a terrain designation requests cancellation
of its assigned vehicle jobs, even when the replacement has the same type
and target heights.

## Blueprint book ownership

[ADR 0009](../../adr/0009-share-blueprint-book-controls-through-autohelpers.md)
records the choice of opt-in shared source. BDT now supplies the
building controls, and ATD supplies Terrain and import routing. The
[migration checklist](blueprint-book-migration.md) tracks verification
of this split.

| Area | AutoHelpers | BDT | ATD |
| --- | --- | --- | --- |
| Book integration | No startup hooks | Extend the existing Library details for buildings and folders | Add Terrain and handle switching tabs for terrain imports |
| Dimensions | Render a heading, Map Bounds, Height Clearance, values and tooltips | Measure the saved building layout, transports, surfaces and decals. Report unavailable geometry. Insert after the cost sections. | Use the saved pattern bounds and corner range. Supply cell counts and relative elevations. Insert after Designations. |
| Move and reorder | Render three centered icons and disable unavailable directions. Offer a destination and report the player's choice. | Resolve the real parent, keep folders first, translate insertion positions, use native library operations and follow the selection | Use terrain IDs, mixed ordering and final child indices. Commit through the terrain library and follow the selection. |
| Other controls | Render a horizontal icon and value with a tooltip and optional tint | Keep vertical operational cost controls, Markdown, folder persistence and recycling in BDT | Keep designation counts, research hints, previews, filters, capture, placement and unified clipboard history in ATD |
| Text | Accept localized labels and tooltips from the caller | Own Library strings in BDT | Own Terrain strings in ATD |

### Agreed folder picker

AutoHelpers opens the picker in the item's actual containing folder,
including when the player starts from search results. The calling mod
supplies the source folder, the folder being moved if applicable, and
access to folder identity, display names, parents and children.

The picker handles navigation, hides the moving folder and its subtree,
and disables **Move here** in the source folder. Confirmation returns
the destination by identity so duplicate names remain distinct. Going
back to the source disables confirmation again. Cancelling or closing
the picker leaves the library and selection unchanged.

The caller validates the destination, performs the move, reports any
failure and follows the selected item on success. BDT uses the game's
native move operations. ATD commits the change to the terrain library.
Left and right reordering bypasses the picker.

### Agreed move and reorder row

AutoHelpers renders the three centered, equally sized buttons, applies
the caller's localized tooltips and handles their enabled states. Move
opens the shared picker. The arrows request a final position one place
earlier or later in the selected item's ordering group.

The caller supplies the zero-based position and group size from the
item's actual folder, even when it was selected in search results.
The first item cannot move left, the last cannot move right, and a
single item can still move to a different folder.

- BDT counts folders and building blueprints separately. It translates
  the requested position into the game's insertion slot, accounting for
  preceding folders and the item's removal. The Up tile has no move row.
- ATD counts folders and terrain blueprints together. It uses the
  requested position directly as the final child index.

Each mod commits its own reorder and keeps the same item selected.
Check both ends of each group, a lone item and a nested search result.
At 80% UI scale, check the size and centering of the icons inside the
buttons as well as the button outlines.

### Agreed Dimensions section

AutoHelpers renders the heading, Map Bounds and Height Clearance icons,
formats the tile footprint as X × Y and the vertical span in levels,
and handles alignment, spacing, scaling and tooltip presentation.
Each mod supplies the measurements, localized heading and complete
localized tooltips. The section needs no access to blueprint records.

- BDT inserts the section after the cost sections. It measures the full
  saved layout, including transports, surfaces and decals. If geometry
  is missing, BDT reports the size as unavailable and supplies the
  explanation. The shared view shows dashes for unavailable values.
- ATD inserts the section after Designations. It supplies the saved
  pattern bounds in tiles and the difference between the highest and
  lowest target corners. Its tooltips include the dimensions in cells,
  designation count and relative elevation range. A flat pattern shows
  a vertical span of zero.

Both views describe the complete saved blueprint before placement
filters or offsets. At 80% UI scale, check that the lower strokes of
both icons remain visible above the description field.

### Agreed horizontal icon-and-value control

AutoHelpers renders an icon beside a value and handles their alignment,
spacing and tooltip display. The caller supplies the icon, display value,
localized tooltip and optional tint. Dimensions uses this control for
both measurements. ATD also uses it for each designation count. ATD
decides which types are locked, chooses the tint and supplies any
missing research details.

BDT keeps its current vertical operational cost controls, with the icon
above the value. Leave their layout and behavior unchanged during the
migration.

### Integration

- Each mod explicitly includes the AutoHelpers `BlueprintUI` source
  folder. Keep it outside shared build targets. Neither mod looks for
  the other at runtime.
- ATD owns [wrong-tab imports](#importing-from-the-wrong-tab), including
  the switch prompt in Library when a player pastes a terrain share
  string. This works with ATD alone. Normal building strings, folders
  and Hub links still go through the game. Neither BDT nor AutoHelpers
  needs to recognize the terrain format. Keep terrain storage, backups,
  export, decoding and validation in ATD. No data migration is planned.

### Migration and verification

Follow the [migration checklist](blueprint-book-migration.md) for the
order of changes, the transfer of the two Library hooks and tests,
the installation matrix and rollback. BDT's batch placement keeps its
existing footprint calculation.

## Blueprint book feasibility

In vanilla 0.8.9 build 638, `BlueprintsLibrary.AddBlueprint` accepts
entities, surfaces and decals. `TryCreateBlueprint` rejects a blueprint
when all three collections are empty. A terrain-only entry therefore
needs its own record inside the ATD library.

`BlueprintsWindow` hosts Library and Hub in a `TabContainer`. Append
Terrain after the existing tabs to preserve the indices used by vanilla
navigation. Verify in game that opening a Hub link and using **Show in
library** still select the expected tabs.

Vanilla's `TerrainDesignationsData` supplies preview colors for Mining
and Dumping. Leveling has no fixed preview color. The terrain renderer
computes its colors using the live ground surface. The two-color thumbnail
identifies the saved Leveling intent independently of the current terrain.

## Blueprint Designers Toolkit clues

Kayser's Blueprint Designers Toolkit (`https://github.com/Kayser1444/CoI_DesignerToolkit`) is public and does contain useful blueprint-book clues. One important difference from BDT is that terrain-designation blueprints cannot be consumer-free: they require ATD (or equivalent code) to interpret terrain-designation payloads and place them into the world. BDT is still useful for learning how to patch the blueprint UI, preserve metadata, duplicate records, and keep mod-owned state outside vanilla save-critical objects.

Concrete BDT clues found so far:

- **Blueprint update flow:** `BDT.BlueprintUpdate.cs` patches `Mafi.Unity.Ui.Blueprints.BlueprintsWindow`, injects an Update button into `m_placementPanel`, reads the selected `IBlueprint`, preserves `Name`, `Desc`, `OverlapDeltaX`, `OverlapDeltaY`, and folder index, then calls `BlueprintCreationController.ActivateForSelection(...)`. The selection callback receives `ImmutableArray items`, `ImmutableArray surfaces`, and `ImmutableArray decals`, deletes the old item with `BlueprintsLibrary.DeleteItem`, creates a replacement with `BlueprintsLibrary.AddBlueprint(folder, items, surfaces, decals)`, restores metadata with `RenameItem`, `SetDescription`, `SetOverlapDeltas`, and reorders with `TryReorderItem`.
- **Recycle-bin flow:** `BDT.BlueprintRecycleBin.cs` patches `BlueprintsLibrary.DeleteItem(...)` and `BlueprintsWindow.deleteConfirm`. Copies are made through `BlueprintsLibrary.AddBlueprint(targetFolder, bp.Items, bp.Surfaces, bp.Decals)` plus metadata restoration. This shows a safe way to duplicate vanilla blueprint records without custom serialized payloads.
- **Folder persistence:** `BDT.FolderPersistence.cs` stores only the last-open blueprint folder path in `config.json`, patches private `BlueprintsWindow.setFolder(...)`, and gracefully resolves the deepest still-existing folder. This is a useful sidecar-persistence pattern for ATD metadata that should not make saves depend on ATD.
- **Blueprint export and batch placement:** `BDT.BlueprintExport.cs` patches `BlueprintDetail` and `BlueprintFolderDetail`, reads `IBlueprint.Items`, `IBlueprint.Surfaces`, `IBlueprint.Decals`, computes blueprint extents from entity transforms/trajectories/pillars and surface/decal rectangles, offsets copies, and activates the vanilla entity placer with `SetEntitiesToClone(copiedConfigs, copiedSurfaces, copiedDecals, ..., overlapDeltaX, overlapDeltaY)`. This suggests surfaces and decals are first-class blueprint payloads, but terrain designations are not represented in the vanilla `AddBlueprint` signature BDT uses.
- **Shortcut and settings pattern:** BDT has dedicated hotkey registry/settings code and a `ShortcutsManager` patch file. ATD should inspect those implementations when available locally for the exact way BDT exposes remappable mod hotkeys and integrates with vanilla shortcut UI.

Implications for ATD:

1. The installed game's `AddBlueprint` signature matches BDT's use of entities, surfaces and decals. Keep terrain patterns in ATD records.
2. Keep the player-global terrain library in the game's Blueprints directory so it can follow vanilla Steam Cloud behavior across PCs.
3. The library must support string copy/export and import-from-string so players can share terrain-designation blueprints outside the save and outside the vanilla blueprint book.
4. Bind the Terrain tab directly to ATD records. Keep vanilla blueprint payloads unchanged.
5. BDT's folder persistence and recycle-bin behavior offer examples for managing terrain folders and entries independently.
6. For placement preview UX, BDT's batch placement code is a useful reference for aggregating payloads, computing bounds, applying offsets, respecting filters, and delegating to vanilla placement controllers.

## Save-removability constraints

In vanilla 0.8.9 build 638, `EntityMassPlacerHistoryController` owns a
runtime queue of `EntityPlacementHistoryEntry` values. Neither type has
a save serializer. `GameSaver.StartSave` serializes the dependency resolver,
which filters out types that fail `BlobWriter.CanSerialize`. The blueprint
serialization used to calculate entry checksums writes to a memory stream.
The clipboard queue is absent from the world save.

Keep the unified order and ATD terrain entries in memory. The vanilla
entry type only carries entity configurations, surfaces and decals. Route
Paste and history navigation to the appropriate preview without putting
ATD types in saved game objects. Placed vanilla designations remain world
data. Farmland follows ATD's existing intent lifecycle.

Filter preferences persist separately from clipboard contents. Vanilla's
`HudStateManager` serializes filter choices as string keys and boolean
values. Use distinct ATD keys per tool and designation type, leaving
vanilla building filters untouched. These preferences require no ATD
types to deserialize.

Verification after implementation should include a save with interleaved
building and terrain entries, including a cut and a partial paste. Set
different filters for Copy, Cut, New from selection and terrain blueprint
placement. Save and reload with ATD to confirm all four sets return
independently. Check that a fresh world starts with all four types
enabled in each tool. Exit the game, disable ATD and load the original
save. Check that the world opens, placed vanilla designations remain
and building copy-paste still works.
Repeat with autosave and an active terrain preview. The clipboard itself
need not survive loading.

Recommended persistence boundaries:

- In-memory clipboard: no save data required.
- Keep terrain blueprint records independent of both the vanilla library and world saves.
- Support sharing individual terrain blueprints and complete folders by
  string independently of the player-global library file.
- Removing ATD leaves the vanilla Library and Hub usable. The Terrain tab and access to its records require ATD.
- Notifications are unnecessary for the clipboard workflow; if later added, they must follow ATD's transient notification pattern.

## Proposed implementation milestones

### Milestone 1 — terrain selection, filters and transforms

Add automatic and terrain-only modes to Copy and Cut, preselecting Terrain
when invoked from a terrain designation tool. Include all four terrain
filters, enabled by default. Remember separate Copy and Cut preferences
in each save. Test that the selection highlight, captured footprint and
cut selection agree for mixed types and active farm plots.

Compare square and elongated selections against vanilla, including a
1,024 × 256 tile drag, an over-budget 1,024 × 257 drag and a single row.
Reverse the drag and swap axes. Verify the last highlighted designation
is captured and that Cut leaves the next cell untouched.

Read live designations and farmland intent during synchronized capture.
Pass plain cell values to the pattern module for normalization, rotation,
reflection, corner permutation and height translation. Test these operations
offline. Convert the result to vanilla `DesignationData` or Farmland intent
only where it meets the game.

### Milestone 2 — clipboard copy/cut/paste UI

Connect terrain selection and placement to the unified clipboard history.

- support both single-cell instant actions and rectangular Copy and Cut;
- test remapped shortcuts and the fallback to selection on empty or
  filtered cells, including Farmland during preparation;
- use vanilla Paste and history controls to switch between building and terrain entries;
- cut a pattern, cancel its paste preview and browse history. Verify
  that the source stays clear, the pattern remains available and ATD
  leaves existing Undo shortcuts alone;
- fill history with 50 distinct building and terrain entries. Repeat an
  older terrain pattern at a different source elevation and verify it
  moves to the newest position without eviction. Add a distinct entry
  and check that only the oldest drops out. Repeat with the other kind
  of entry oldest;
- paste preview at cursor;
- test switching overrides by button and remapped shortcut on a mixed
  pattern. Verify that pressing the selected shortcut restores Original,
  including Farmland, and updates snapping without leaving paste mode;
- test a mixed pattern with Terrain Leveling locked. Verify partial
  placement, red highlights, disabled Leveling controls and the change
  in eligible cells when selecting and clearing an unlocked override;
- test a partially blocked click and drag without confirmation. Verify
  that the overlay and a single full copy remain active after placement,
  even with **Place multiple** unbound or mapped separately from grid fill;
- test fully blocked, fully identical and mixed blocked/identical pastes
  without **Place multiple**. Expect one invalid-operation sound per
  attempt and an active preview. Repeat with one changed Farmland intent
  and verify that the whole paste succeeds without that sound;
- test a placeable Dumping corner above a neighboring Mining corner
  alongside a blocked cell. Only the blocked cell gets a red highlight.
  Verify that paste adds no corner warning with the hazard layers on or off;
- with both hazard layers visible, move, pause and cancel a drag preview.
  Verify that provisional cells never affect the projections. Check that
  cutting updates the source and a partial paste reflects only actual
  changes at the destination;
- support axis-aligned lines, free-angle lines and rectangular grids with
  remapped controls and test both states of the drag accessibility setting;
- cancel each drag type with right-click. Release the two buttons in
  either order and on the same frame. Verify nothing is placed, the
  transformed single-copy preview stays active and a fresh right-click
  exits placement;
- test the No Snap button and the remappable lift snapping shortcut on
  single and drag previews. Verify J takes priority over Farmland during
  paste, the choice survives repeat and a new paste enables snapping;
- test zero and positive drag spacing with rotated and sparse patterns;
- check that Ctrl+Shift+scroll changes spacing during a grid drag and
  browses history outside a drag. A single scroll must never do both;
- check that a 100-cell pattern allows 163 copies and that patterns of
  16,384 and 16,385 cells each allow one. Test blocked and filtered
  cells separately and verify that no copy is split by the limit;
- drag a 4×4 grid with a ten-copy limit in all four directions. Check
  for columns of four, four and two starting at the drag origin. Verify
  placement follows the preview and the omitted positions contribute
  no neighbors to snapping;
- benchmark preview updates and placement time for dense, sparse and
  mixed-type drags near the limit, including one oversized copy. Record
  the results before changing the provisional budget;
- test snapping across a gap, a blocked destination and a replacement.
  Verify that only surviving world neighbors affect alignment and that
  blocking the only contact between copies breaks drag continuity;
- rotate, flip, and translate up/down while previewing;
- check that Q lowers and E raises by one level per press, with and
  without Shift. Test a grid drag and repeated placement with a
  nonzero offset. Check that the entire layout moves by one level
  and that clicking the height arrows gives the same result.
- compare an asymmetric pattern against vanilla's Flip at different
  camera angles, before and after a quarter turn. Check both reflection
  axes with a raised corner and a gap. Test Shift+F during a grid drag
  and repeat with Flip and Drag fill grid bound to different keys;
- honor the player's remapped vanilla rotate, flip, and terrain-height keybinds when those shortcut bindings are accessible;
- leave identical cells alone, place changed ordinary cells through
  `AddOrReplaceDesignation` and apply changed Farmland through intent edits;
- replace one cell required by a pending farm, first with ordinary terrain
  work and separately with Farmland at a different height. Check that
  dependent placements are cancelled and unaffected intents survive.
  Repeat with a blocked or identical cell and verify the farm stays queued;
- test pending surface placement and clearing on a single tile away from
  the cell origin. Verify cancellation for new or changed terrain and
  Farmland cells, and preservation in gaps, blocked and identical cells;
- handle cut source removal for both ordinary designations and farmland intent.

Use the mapped actions for rotation, reflection and height changes. Respect
deliberately unbound actions. If the native binding lookup itself fails,
fall back to the vanilla defaults (`R`, `F`, `Q`, `E`) and log the
fallback in debug output.

### Milestone 3 — stored pattern library

The [player-global library](../in-progress/terrain-blueprint-library.md)
is implemented in all builds from ATD 0.15.0. See the [verification record](../../test/terrain-designation-patterns.md#phase-3-terrain-blueprint-library)
for offline coverage and remaining live checks.

- round-trip named patterns, nested folders and metadata through
  `TerrainDesignationBlueprints.data` without modifying vanilla's library;
- verify that opening an empty library creates no files. After more than
  five backup rotations, check the five newest backups remain local and
  only the active terrain library matches the game's cloud rule;
- open a test library with a newer format version and a valid older
  backup. Verify the update message appears without a restore prompt
  and that closing the game leaves all files unchanged. Check that a
  supported format with newer creation metadata still opens;
- corrupt a test library and its newest backup. Verify that ATD offers
  the next valid backup. Decline and check that all files stay unchanged,
  then accept and check that the restored library reopens correctly.
  Repeat with no valid backups and a failed restore to check write
  protection;
- support folders, search and management of saved terrain patterns;
- verify that version 1 exports start with `ATD1:` and that decoding
  Base64 and decompressing GZip yields UTF-8 JSON readable by the
  library's item parser. Include non-ASCII names and descriptions;
- round-trip a single blueprint and a folder tree through separate
  versioned strings. Include a mixed pattern, nested and empty folders,
  descriptions and a custom ordering. Verify that placement filters
  exclude nothing from the export and that import preserves the hierarchy
  inside the destination folder;
- import the same blueprint and folder twice into the same destination.
  Verify that both copies retain their names after reloading. Rename
  one blueprint and delete a nested item in one folder. Check that the
  other copies remain unchanged;
- import a folder containing valid siblings and an invalid nested
  blueprint with a duplicate name. Check that the error identifies the
  correct item and reason, no siblings appear and the library and backups
  stay unchanged. Repeat with a truncated string and an unsupported
  version. A valid pattern containing locked types must still import;
- keep records versioned so future proto/height metadata can migrate.

### Milestone 4 — Terrain tab integration

Connect the Terrain tab to the stored pattern library and terrain paste
preview. Verify the following in game.

- Library and Hub navigation still work with Terrain present.
- Start placement from the second of two identically named blueprints
  inside a nested Terrain folder. Cancel a drag and verify the book
  stays closed. Cancel the remaining preview and verify the same folder
  and second blueprint are selected. Repeat after placing one or more
  copies without holding a modifier. The book stays closed until the
  preview is cancelled. Cancelling a Ctrl+V recall leaves the book closed.
- Try both directions of the wrong-tab prompt with blueprint and folder
  strings. Check that declining preserves the current folder and accepting
  retains the original text even if the system clipboard changes. Confirm
  that only the final import adds an entry in the chosen folder. Check a
  Hub link and unrecognized text separately.
- Adjust a terrain blueprint's spacing with Ctrl+scroll during a drag.
  Start a fresh placement from the book and then from clipboard history.
  Both start with zero extra spacing. Verify the same behavior with a
  remapped **Drag adjust spacing** action.
- Compare a pyramid and an inverted pit of the same size and type at
  library tile size. Check that the shading distinguishes them and
  shows corner slopes, and that a sparse ring retains its open center.
- Compare flat and sloped Leveling cells alongside Mining and Dumping.
  At library tile size, verify that Leveling shows both colors and that
  the corner shading remains legible across the color boundary.
- Check the detail panel for a sparse mixed pattern whose highest point
  is a single raised corner. Verify the full dimensions, the relative
  elevation range and that the type counts sum to the designation total.
- Filter out the type containing the highest corner. Verify that the
  detail panel stays unchanged and history gains no entry until **Place**
  is clicked. Confirm that the placement preview and history snapshot
  both omit the excluded cells.
- Check that only building blueprints offer Deconstruction Mode and that
  deleting a saved terrain pattern leaves its placed designations intact.
- Open two filtered snapshots containing the same cells at different
  offsets within their respective bounds. Verify both remain in history
  and retain their distinct alignment when recalled.
- Preview only the right half of a mixed blueprint, then cancel. Change
  the placement filters and delete the test blueprint. Ctrl+V must
  still recall only the right half with its original center, relative
  heights and repeat intervals.
- Open a Leveling-only blueprint in a world with Mining unlocked and
  Leveling locked. With only Mining enabled in the filters, **Place**
  should be disabled. Enable Leveling, open the red preview and verify
  that the Mining override permits placement at an otherwise valid site.
- Place a mixed blueprint in two complementary passes at the same cursor
  position. Verify the same center, reference elevation and repeat
  intervals as the unfiltered pattern, including after rotating a
  rectangular pattern and filtering out an entire edge.
- Enable only Mining for placement, then switch between Original and
  Leveling on a mixed blueprint. Check that only the original Mining
  cells participate. Open a second blueprint in the same save to verify
  the filter persists, then check the first blueprint in a fresh world
  with all four placement filters enabled.
- Disable Mining only in **New from selection** and capture a mixed
  pattern with Mining along one edge. Check that the highlight, bounds
  and reference elevation exclude Mining. Re-enable it and open the
  blueprint in another world. Its captured pattern must stay unchanged.
- Use **New from selection** after a partial paste. Check that the new
  blueprint reflects the world selection, including any edits since the
  paste, and appears in the chosen Terrain folder.
- Searching or editing Terrain folders leaves similarly named vanilla
  blueprints and folders untouched.
- A pattern saved in one world opens in another using the destination
  world's unlocks and terrain.
- Removing ATD leaves vanilla blueprints accessible.

Only proceed if the mod-removal behavior is safe.

## Research Answers to Open Questions

- **Does Steam Cloud sync vanilla blueprints?**
  - Yes. The local Steam Cloud log for app 1594320 confirms a successful
    upload of `Blueprints/blueprints.data`. On Windows, Steam scans the
    game's `Blueprints` directory recursively for `*.data`. The
    [published game configuration](https://steamdb.info/app/1594320/ufs/)
    agrees with the log. [Steam Auto-Cloud](https://partner.steamgames.com/doc/features/cloud)
    uses the configured filename pattern. A file ending in `.json` would
    miss this rule.
  - Vanilla opens `blueprints.data` by name. Resolve its directory through
    `IFileSystemHelper.GetDirPath(FileType.Blueprints, ensureExists: false)`
    and create the directory on the first write.
    Keep the terrain library separate from vanilla's file. The existing
    [preferences sync](../done/playerprefs-migration.md#steam-cloud) uses
    Steam's API and a shared settings file capped at 256 KiB by AutoHelpers.
  - The [terrain library storage policy](#terrain-library-and-steam-cloud)
    uses one additional synced file. At the file limit, an older cloud
    save may become local only.
  - **Verification still needed.** On a test account with spare quota,
    confirm upload on exit, download and placement on a second PC, and
    round-trip edits. Verify that backups stay local, the vanilla library
    stays intact and local use works with Steam Cloud disabled.

- **How does vanilla share a blueprint or folder?**
  - `BlueprintsLibraryTab.exportSelectedItemToString` selects the matching
    `ConvertToString` overload. `BlueprintsFolder.SerializeForBlueprints`
    writes the folder name and description, recursively writes its
    subfolders, then writes its blueprints. `TryAddBlueprintFromString`
    parses the complete item before adding it to the current folder.
    A nested deserialization error causes the whole import to fail.
  - Vanilla strings begin with `B` for a blueprint or `F` for a folder,
    followed by the Base64 character count, a colon and the encoded data.
    `BlueprintsLibraryTab.onStringImportClick` checks `BlueprintHubLink`
    before parsing strings. Preserve that path for supported links.
    Recognizing the format selects the importer. The destination importer
    still validates the contents before saving.
  - The [terrain share string format](#terrain-share-string-format)
    uses a distinct prefix so either tab can recognize ATD content.

- **How can terrain records retain their identity across renames and moves?**
  - Vanilla `IBlueprintItem` exposes Hub identifiers, which are zero for
    local items. Names and folder paths can be identical. Give each
    imported terrain item its own local identity, including descendants
    of imported folders. A stable identifier can survive renames and
    moves without embedding hidden tags in player descriptions.

- **Does vanilla expose a stable copy/paste command layer that can be patched without duplicating large UI flows?**
  - **Commands**: Yes! Vanilla uses input commands for designation mutations:
    - `AddTerrainDesignationsCmd` (takes a single prototype ID and an array of `DesignationData`)
    - `RemoveDesignationsCmd` (takes an array of tile coordinates)
  - Mod actions should schedule these through `IInputScheduler.ScheduleInputCmd` to ensure compatibility with multiplayer sync, command processing, and game replay records.

- **Are terrain designations managed globally only, or does each tower maintain additional ownership indices that need refresh after paste?**
  - **Ownership**: They are managed globally by the `TerrainDesignationsManager`. Individual towers (`MineTower` and `ForestryTower`) observe the manager's global events (`DesignationAdded`, `DesignationRemoved`, and `DesignationFulfilledChanged`) to dynamically link/unlink designations inside their boundaries. No manual tower indexing refresh is required.

- **How can a mixed pattern be placed?**
  - Each `AddTerrainDesignationsCmd` handles one vanilla prototype. Group
    ordinary cells by type and handle Farmland through ATD's intent edits.
    The vanilla command returns every submitted origin even when
    `AddOrReplaceDesignation` rejects a cell. ATD checks site eligibility
    when it applies queued Farmland edits. Determine the outcome from
    actual changes across both paths. If every cell is already identical
    or blocked, skip dispatch and give the no-change feedback immediately.

- **Which vanilla shortcut identifiers expose terrain-designation up/down and flip on every supported game version?**
  - **Shortcuts**: They are defined in `ShortcutsMap` / `ShortcutsManager` as:
    - `RaiseUp` (default keybind: `E`)
    - `LowerDown` (default keybind: `Q`)
    - `Rotate` (default keybind: `R`)
    - `Flip` (default keybind: `F`)
  - Key bindings should be checked via `m_shortcutsManager.IsDown(m_shortcutsManager.<Name>)`.

- **What happens to active jobs when a cut removes a designation?**
  - `TerrainDesignation.SetDestroyed()` requests cancellation of assigned
    vehicle jobs before marking the designation destroyed.
