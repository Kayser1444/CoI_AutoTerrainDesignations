# Terrain designation clipboard implementation plan

Phases 1 and 2 deliver a transient clipboard. The [agreed behavior](terrain-designation-clipboard-blueprints.md#agreed-behavior)
and [domain terms](../../../CONTEXT.md#terrain-designation-patterns) govern
the feature. The module names, integration points and work order below are
proposals based on ATD and the local CoI 0.8.9 build 638 sources.

## Delivery order

| Step | Working result | Depends on |
| --- | --- | --- |
| [1A](#1a-capture-a-pattern) | A mixed, sparse selection becomes a reusable pattern in offline fixtures. | Existing design |
| [1B](#1b-transform-without-changing-the-source) | The same pattern rotates, reflects and translates without losing alignment. | 1A |
| [1C](#1c-connect-copy-and-cut-selection) | Automatic and terrain-only modes, persistent filters and a read-only selection preview work in game. | 1A |
| [2A](#2a-prove-the-controller-handoff) | One cell goes from Copy to preview. Browsing can switch between that preview and a building. | 1B, 1C |
| [2B](#2b-plan-one-copy) | A complete mixed pattern previews with overrides, snapping and red blocked cells. | 2A |
| [2C](#2c-apply-one-paste) | One click changes exactly the valid differing cells, including Farmland. | 2B |
| [2D](#2d-enable-cut-and-finish-history) | Cut, instant actions, recall and repeated placement work across both kinds of entry. | 2C |
| [2E](#2e-repeat-the-same-plan-in-a-drag) | A line or grid produces one ordered preview and one paste result. | 2D |
| [2F](#2f-verify-the-clipboard) | Performance, control interactions and save removability are verified. | 2E |

Keep unfinished Terrain actions internal during development. In particular,
enable destructive Cut only once the player can recover the full pattern
through Paste. Preserve the native Buildings path throughout.

## Phase 1. Selection, filters and transforms

### 1A. Capture a pattern

**Implemented and verified offline.** [TerrainDesignationPattern.Capture](../../../src/Clipboard/TerrainDesignationPattern.cs)
accepts eligible cells as values. It returns no pattern for an empty
selection and reports the reference elevation and endpoint count separately.
[PatternPerimeter](../../../src/Clipboard/PatternPerimeter.cs) traces the
outer edges without allocating the empty space between islands.
See the [offline fixtures and run instructions](../../test/terrain-designation-patterns.md).
The [game selection adapter](#1c-connect-copy-and-cut-selection) supplies these values.

| Value | Contents and lifetime |
| --- | --- |
| Capture input | Eligible 4×4 world origins, original types and absolute target heights in NW, NE, SE, SW order. Keep the original world coordinates only for selection and the pending Cut. |
| Terrain designation pattern | Full width and height in tiles and immutable cells sorted by relative origin. Each cell has a relative tile origin, original type and four signed integer deltas. The reference elevation is zero in this coordinate system. |
| Placement session | Pattern, rotation and reflection, override, manual height offset, spacing, gesture and caller. Dispose when placement ends. |
| Placement plan | Ordered copies, final world targets and a blocked, identical, new or replacement result per included cell. Rebuild when relevant inputs change. |

Capture a nonempty selection into the tight bounds of the included cells.
Reject duplicates, misaligned origins, unknown types and non-flat Farmland.
Use checked coordinate and height arithmetic. Keep live entities, terrain
objects, proto references, work state and source elevation out of the pattern.

Trace exterior edges for each island separately so enclosed holes contribute
nothing and an island inside a hole still contributes its own perimeter.
Count both endpoint heights of every exterior edge, including repeated
endpoints. Pool all islands, take the most frequent height and choose the
lowest tie. Subtract that one height from every corner. Compare full bounds
and canonical cells for equality, verifying any hash match.

**First fixture.** Capture a 5×5 ring with a high interior-facing edge and
a detached Farmland cell. Assert the ring supplies 40 endpoint samples and
the isolated cell supplies eight. Change the hole-facing targets without
changing the reference. Translate all origins and heights, shuffle the
input and expect an equal pattern. Add a tied perimeter and an empty filter
result. Empty capture leaves history and the world untouched.

### 1B. Transform without changing the source

**Implemented and verified offline.** [TerrainPatternLayout](../../../src/Clipboard/TerrainPatternLayout.cs)
composes clockwise turns and flips on the immutable source. Its cell
indices stay in capture order. `FilterForPlacement` retains full bounds
and deltas for a subset. Each cursor placement translates the oriented
cells on demand, so moving the cursor requires no new cell array.

The [game adapter](../../../src/Clipboard/TerrainPatternGameAdapter.cs)
samples terrain at the fractional cursor position and uses vanilla height
rounding. Horizontal placement uses the hovered tile. On a tie between
two centers or grid lines, choose the higher coordinate on that axis.
The [offline fixtures](../../test/terrain-designation-patterns.md) check
the native `DesignationData` corner order against the convention in
[Corner mode](../../../src/ATD.CornerDesignation.cs). Camera-relative axis
selection, key handling and neighbor snapping remain in phase 2.

**Exit check.** Use an asymmetric 3×4 pattern with a gap and a raised
corner. Assert the result of one turn explicitly, then four turns, each
reflection twice and a turn followed by a flip. Verify the odd and even
axes swap, the origin remains grid-aligned and the original stays unchanged.
Repeat with negative deltas and a subset missing its outermost column.

### 1C. Connect Copy and Cut selection

**Implemented in all builds.** [The controller integration](../../../src/ATD.TerrainSelection.cs)
adds a terrain-only icon toggle to each vanilla filter toolbox. A separate
area tool shares the vanilla cursor, outline and selection budget. Its
callbacks use [one filtered selection](../../../src/Clipboard/TerrainSelection.cs)
for the count, highlights and captured pattern. A nonempty Copy opens
Paste. A nonempty Cut stores its pattern, removes matching work and
then opens Paste. The vanilla HUD saves the eight terrain filters and
the two independent mode preferences. Clipboard entries remain transient.
See the [selection checks](../../test/terrain-designation-patterns.md#phase-1c-selection-and-highlighting).

1. Capture visibility and the hovered tile before `UnityInputManager.ActivateNewController`
   deactivates the previous tool. Limit routing to vanilla Copy and Cut.
   Respect their unlocks. Restore the saved mode, defaulting to automatic,
   even from Mining, Dumping, Leveling, Corner mode and Farmland.
2. With the toggle off, give vanilla eligible entities, partial transports,
   surfaces and decals priority. If the native result is empty or the last
   movement has yet to reach the picker, recheck the final unsnapped area
   in synchronized update. Only fall back to terrain when the result is
   empty. With the toggle on, bypass the native picker and action entirely.
3. Use a distinct `HudStateManager` filter key for every tool and original
   type, for example `ATD.Terrain.Copy.Mining`. Read missing booleans as
   enabled. Store only explicit toggle changes at `ATD.Terrain.Copy.TerrainOnly`
   and `ATD.Terrain.Cut.TerrainOnly`. Missing mode keys default to false.
   Keep the later creation and placement preferences independent.
4. Take the constrained endpoints from `AreaSelectionTool` with its 512-tile
   parameter, then snap both to 4×4 origins and iterate inclusively. Avoid
   the 192-tile per-axis clamp in `GetCanonicalDesignationRange`.
5. Cache terrain samples at the first synchronized update in either mode.
   Farmland intent at its final height takes precedence over preparation.
   Exclude owned support using [IsAgriculturalWork](../../../src/ATD.TerrainDisturbance.cs).
   Update changed origins from the designation journal. Rebuild the cache
   if that journal overflows or the Farmland snapshot changes.
6. At `InputUpdateEnd`, use the cached samples for hover and drag feedback.
   Keep the hovered cell on mouse-down. Update only the strips entering
   or leaving the aligned rectangle unless the source or filters change.
   On release, recheck the complete final area against the synchronized
   world before capturing the pattern or queuing any removals.
7. Acquire the paste overlay before the selector closes. Copy draws the
   first ghost in the capture callback. Cut holds the overlay while waiting
   for removal and draws as soon as the simulation confirms completion.

**Phase 1 exit.** Compare one row, 1,024×256 and 1,024×257 tile drags in
both directions and on both axes with vanilla. Check the last highlighted
origin and its neighbor. Test each filter alone during farm preparation.
Reload with different Copy and Cut settings and check a fresh world. Confirm
that switching modes never selects both kinds or changes the world.

## Phase 2. Clipboard and placement

### 2A. Prove the controller handoff

**Implemented in all builds.** [The shared history](../../../src/Clipboard/ClipboardHistory.cs)
owns the cursor and the 50-entry limit. [The controller integration](../../../src/ATD.TerrainClipboard.cs)
observes native additions, drops displaced buildings from vanilla's queue
and handles a terrain-first Paste. Crossings between preview types wait
until synchronized update. Returning to an older building substitutes the
selected snapshot once during native activation.

[Terrain preview](../../../src/ATD.TerrainPastePreview.cs) follows the
cursor and uses the native preview slots for ordinary targets, Farmland
and red blocked cells. Phase 2B supplies its target heights and site checks.
See the [offline and in-game results](../../test/terrain-designation-patterns.md#phase-2a-paste-preview-and-unified-history).

Prove the two most fragile UI integrations with a single copied cell
before building the complete toolbox.

- Observe `EntityMassPlacerHistoryController.AddToHistory` for native
  entries, including building blueprints and vehicle ramps. Keep the
  combined order in a world-scoped ATD module. Store a vanilla
  `EntityPlacementHistoryEntry` or a pattern per entry. Give Paste and
  Previous/Next one cursor over that sequence.
- Route native Paste before its empty building queue check. At
  `TryGoBack` and `TryGoNext`, let a building result use
  `StaticEntityMassPlacer.SetEntitiesFromHistory`. For a terrain result,
  consume that navigation step and defer the controller switch until the
  current input callback returns. Carry the cursor across activations.
  Keep the ramp tool's `ActivateWithHeightAnchor` path intact.
- Render a valid native ghost through `TerrainDesignationsRenderer`.
  Its preview method takes a prototype and geometry and chooses its own
  color. Prove a separate red blocked overlay and the Farmland intent
  preview can coexist with it. Clear owned ghosts on switch or exit.

**Exit check.** Try terrain as the first entry in a fresh world, then
building → terrain → building in both directions. Check for duplicate
history insertion, lost selection, residual ghosts, stale callbacks and
one input advancing twice. Test the ramp height anchor separately.

### 2B. Plan one copy

**Implemented in all builds.** [The placement planner](../../../src/Clipboard/TerrainPlacementPlanner.cs)
reads synchronized site facts and returns immutable, ordered copies.
The [alignment sweep](../../../src/Clipboard/CornerAlignmentSweep.cs)
groups incident corner pairs by the elevation that makes them equal.
Complete ties choose the lower elevation. The [paste controls](../../../src/ATD.TerrainPasteControls.cs)
keep orientation, override, manual offset and snapping state outside the
history entry. [Phase 2C](#2c-apply-one-paste) consumes this plan on release.

If applying the offset changes which cells fit, rescore with those
survivors. If that changes eligibility again, keep the set that fits at
terrain height plus the offset. Search only the interval of elevations
that preserves this set. This bounds the search to three sweeps. A cell
whose corners cannot all be represented gets a flat red marker at ground
height and no writable target. See the [placement checks](../../test/terrain-designation-patterns.md#phase-2b-placement-planning).

Make the planner accept an ordered list of positions from the outset.
Start with one. Provide synchronized site facts and surviving neighbors
as values. Return the plan consumed by both drawing and submission.

1. Transform included cells and resolve Original or the current override.
   Check the effective unlocks, bounds, alignment and site occupancy.
   Use `IsDesignationAllowed` for native site checks and ATD's Farmland
   availability and height rules. Pending surfaces do not block placement.
2. Index all eligible destinations before collecting neighbors. Exclude the
   old work at those origins, including an identical cell's own old copy.
   Keep survivors in gaps and blocked positions. Collect edge and diagonal
   contacts by grid corner, retaining the target of each incident cell.
3. Start with rounded terrain under the cursor. Follow the
   [compatibility matrix and score order](terrain-designation-clipboard-blueprints.md#neighbor-snapping).
   Only a higher target capable of dumping above a lower target capable
   of mining conflicts. Farmland uses both capabilities at its final height.
   One shift applies to all islands. Conflicts alone remain placeable.
4. Apply the manual offset once after snapping. Validate all four final
   heights before converting to game values. Never clip a slope. If height
   limits exclude a cell, check the surviving contacts again. Test this
   explicitly at both height limits, including Farmland's extra preparation
   depth. A change in eligible cells must neither cause an endless resnap
   nor leave a blocked cell influencing the final alignment.
5. Compare final type and corners, or Farmland intent and final height.
   Keep identical cells in the preview and omit them from writes. Use the
   existing hazard layers only for actual world work.

For efficient scoring, each contact has one equality point at
`neighborHeight - localCornerDelta`. Below it the neighbor is higher,
above it the incoming cell is higher. Group equal points and sweep them
in order, maintaining conflict counts, exact matches and total conflicting
height differences. Include the terrain base and valid range endpoints.
Check the result against exhaustive search on small fixtures, including
ties and mixed capabilities. Avoid rescanning every contact for every
candidate height on a large drag.

In the toolbox, use the existing mapped rotation, flip, one-level height
and designation actions. Resolve the flip axis at keypress as in
`StaticEntityMassPlacer.flip`, including Left Shift. Show three mutually
exclusive force buttons. Clicking the active button or pressing its
shortcut again clears the override and restores the copied types.
Disable locked overrides.
Use vanilla's No Snap button and remappable `Shortcuts.LiftSnapping`
action (J by default). Consume the action before Farmland. The button
shows the binding and stays pressed while snapping is disabled. Start
each new paste with snapping enabled and retain the choice during repeat.

**Exit check.** Test every compatibility pair in both height orders, equal
heights, diagonal-only contact, an occupied hole and a blocked end cell.
With ground 10, snap 15 and offset +1, pressing J twice gives
16 → 11 → 16. Override mixed locked work to Mining and back. Verify the
original types, eligibility and snapping all return together.

### 2C. Apply one paste

**Implemented in all builds.** The [clipboard controller](../../../src/ATD.TerrainClipboard.cs)
accepts a primary press and release over the world. The release captures the
displayed plan. Each [paste request](../../../src/ATD.TerrainPaste.cs)
belongs to one world. Only the placement session that submitted it can
consume the result. Recalling a pattern or leaving the tool detaches the
previous result. A submitted click still completes in its original world.

[TerrainCopyPlan.Apply](../../../src/Clipboard/TerrainPlacementPlanner.cs)
visits only new and replacement cells. It compares each live site again
using the same type and height rules as the preview. After a successful
ordinary write, the [shared removal helper](../../../src/ATD.FarmlandRemoval.cs)
retires ownership without removing the new order. The simulation publishes
the updated Farmland snapshot before the result becomes visible.
See the [placement checks](../../test/terrain-designation-patterns.md#phase-2c-single-paste).

Submit an immutable batch of the previewed targets on click. Use the
existing `UpdateAfterCmdProc` path in [ATD.Mod.cs](../../../src/ATD.Mod.cs)
for simulation work, including while paused. Order requests with queued
[Farmland edits](../../../src/ATD.FarmlandIntent.cs), suspend processing
during save and return one result per gesture at the next synchronized
update. Associate requests with their world and placement session so late
results cannot close a different tool or affect a new world.

Recheck site validity, unlocks, identity and ownership immediately before
writing. Never expand into red cells or silently move a displayed target.
If the world changed, skip newly blocked or identical destinations.
Count actual changes. Vanilla's `AddTerrainDesignationsCmd` reports
submitted origins even when `AddOrReplaceDesignation` rejects a cell.

| Destination change | Simulation work |
| --- | --- |
| Gap, blocked or identical | No removal, placement, job cancellation or surface cleanup. |
| New or changed ordinary work | Call `AddOrReplaceDesignation` and count its successful writes. Let vanilla handle displaced work and pending surface orders. |
| Farmland to ordinary work | On success, retire the old intent and owned work records and cancel dependent pending placements. Avoid calling `RemoveOwnedFarmlandWork` on the replacement. It can match the old preparation step exactly. |
| New or changed Farmland | Reuse `PaintFarmlandCell` for each changed origin at its intended height. A rectangular paint would fill gaps. Keep the existing preparation and support planner responsible for the new site. |

Share cancellation logic with [Farmland removal](../../../src/ATD.FarmlandRemoval.cs).
Preserve unaffected plots and support still needed by them. Run
`FinishFarmlandIntentEdits` once after a batch that changed intent or
support. Verify native change events and ownership agree when replacing
preparation work so hazard projections refresh from the final world.

Any actual change succeeds, including a partial paste. Otherwise play
`UiSound.InvalidOp` once. In both cases keep the overlay and a single
preview active until cancellation or a tool switch. Preserve transforms,
override, offset and snapping preference. Recompute the next alignment
against the updated world. Never trim history to the result.

**Exit check.** Paste onto a reserved identical job, a changed cell with
one pending paving tile, a blocked cell and a gap in one click. Verify
only the changed cell displaces work. Replace one of twelve required farm
cells with the exact native shape used for preparation. The new order and
eleven other intents survive, the dependent farm is cancelled and an
unrelated farm stays queued. Repeat with a rejected write and an all-no-op
batch. Check both paused and running simulation.

### 2D. Enable Cut and finish history

**Implemented in all builds.** [The selection controller](../../../src/ATD.TerrainSelection.cs)
checks the registered instant and area actions and the designation renderer
before switching tools. Only an already visible overlay permits instant
terrain capture. From a designation tool the controller retains the hovered
tile. In automatic mode the native building picker gets the first chance.
An empty result leaves the same tool ready for a drag.

[TerrainCut](../../../src/Clipboard/TerrainCut.cs) freezes the absolute
sources and relative pattern together. Only the pattern enters history.
[The queued cut](../../../src/ATD.TerrainCut.cs) checks the current type
and targets just before removing each source. A matching Farmland intent
can have different owned work by then. Remove only that current owned
work and retire the intent. [The controller](../../../src/ATD.TerrainClipboard.cs)
accepts cancellation while waiting and defers the first ghost until the
simulation has processed the cut. History navigation cannot resubmit it.
See the [Cut and history checks](../../test/terrain-designation-patterns.md#phase-2d-cut-and-history).

1. Connect the instant and area actions to 1C. Instant Copy or Cut on
   an empty or excluded origin opens the corresponding area selector.
   Explicit area actions never perform instant work.
2. Freeze the complete pattern and the matching source records before
   removing anything. Store the pattern first. Submit immediate removal
   through the same simulation path as paste. Recheck each source against
   the captured type and targets. Compare Farmland by intent across work
   phases. Protect unrelated work that appeared at the same origin.
3. Use the execute-time guard pattern in
   [designation removal filters](../../../src/ATD.DesignationRemovalFilters.cs).
   Factor the shared intent cancellation out of the native removal path
   for reuse. Never issue an unguarded rectangle clear. Once processed,
   open the preview from the captured pattern. Cancelling leaves the cut
   in effect. Recalling a pattern has no access to the removal request.
4. Enforce the combined 50-entry limit on every insertion. Promote duplicates
   using vanilla checksums for buildings and pattern equality for terrain.
   Keep the native building queue consistent with evictions so an old entry
   cannot reappear through vanilla Paste. Browsing changes only the cursor.
   Handle mapped Previous/Next and history scroll in either preview.

**Exit check.** Cut 100 cells, place 95 and recall all 100. Cancel a cut
preview and navigate away and back. Change a source between capture and
execution and verify the replacement survives. Test capture failure and
rapid Cut then Paste while paused. Interleave both kinds through entry 51,
promote a translated duplicate at capacity and evict each kind in turn.
Include a building with surfaces and decals. Leave Undo untouched.

### 2E. Repeat the same plan in a drag

**Implemented in all builds.** The [gesture](../../../src/Clipboard/TerrainDragGesture.cs)
keeps spacing and free-angle mode through repeated placements. Recalling a
pattern resets both. The [position generator](../../../src/Clipboard/TerrainDragPositions.cs)
steps from the displayed anchor and samples each included center. The
[planner](../../../src/Clipboard/TerrainPlacementPlanner.cs) builds one
immutable cell array in copy order for both the renderer and simulation.
If a later copy exposes an existing neighbor through a height rejection,
a second pass keeps the eligibility decisions fixed while rescoring the
joins. The [paste toolbar](../../../src/ATD.TerrainPasteControls.cs)
keeps the same icon layout throughout the drag. See the [drag checks](../../test/terrain-designation-patterns.md#phase-2e-drag-placement).

- Generate ordered positions in designation cells from the transformed
  full bounds. Start spacing at zero. Use `PlacementStepCalculator.ComputeFreeAnglePositions`
  for free-angle lines. For grids walk Y then X toward the cursor. Convert
  offsets to tiles once. Cap positions before any world or neighbor lookup
  at `max(1, floor(16384 / includedCellCount))`. The last column may be
  short. Every copy is complete before site checks.
- Build the eligible destination index for the entire drag first. This
  excludes world work replaced by later copies from earlier snap decisions.
  Then process copies in order. Index earlier eligible corners at their
  **pre-offset** heights. Rank contacts with earlier copies first, then
  surviving world contacts, then distance from the local terrain base.
  Disconnected copies sample under their own snapped centers. No Snap uses
  the first terrain base for all copies. Apply the manual offset once.
- Match vanilla drag activation and **Require key for drag placement**.
  Use the remappable grid action for the Shift toolbar slot. While
  dragging, give spacing priority over history scroll, clamp the gap at
  zero and consume each step once. Cancel back to the single preview and
  suppress both button releases through the last release frame.
- Reuse work buffers and update changed ghosts only. Invalidate the plan
  when geometry, controls, terrain, eligibility or neighboring work change,
  even under a stationary cursor. Submit exactly the displayed order to 2C.

**Exit check.** A +4 ramp at 10 with offset +1 gives 11–15, 15–19 and
19–23. No Snap gives three copies of 11–15. Block the only join and check local
sampling resumes. Test a rotated sparse pattern with a gap, separate grid
and repeat bindings, both mouse release orders and simultaneous release.
A 40×40-cell pattern in a 4×4 grid gives columns of 4, 4 and 2 in every
drag direction. Omitted copies contribute no contacts.

### 2F. Verify the clipboard

The [verification results](../../test/terrain-designation-patterns.md#phase-2f-clipboard-verification)
cover the offline suite, paused New Haven checks, large drags, both save
paths and loading without ATD. Keep the 16,384-cell limit provisional.
Manual checks remain for translated controls, research locks in game,
physical input at different camera angles and direct inspection of work
and building tools after removal.

| Check | Evidence to collect during implementation |
| --- | --- |
| Offline | Add pattern, planner, history and gesture fixtures to the embedded run in [AccessV2FixtureRunner](../../../tools/AccessV2FixtureRunner/Program.cs). Exercise the same interfaces as gameplay. Include all eight orientations, ties, holes, negative heights, filtered bounds and the drag budget edges. |
| Build | Run `dotnet build AutoTerrainDesignations.sln -c Debug` after source changes. Check the loaded DLL timestamp before live tests. |
| Live simulation | Extend the [Farmland fixture coverage](../../../src/ATD.FarmlandPlacementFixtures.cs) for intent replacement, jobs, support and pending surfaces. Exercise save suspension and paused ordering. Verify hazard layers change only after applied work. |
| Live controls | Walk the [milestone checks](terrain-designation-clipboard-blueprints.md#proposed-implementation-milestones) for phases 1 and 2 with default and remapped actions. Check camera-relative flipping, tool switches, cancellation, research locks, localized controls and vanilla building placement. |
| Performance | Measure preview frame time, allocations and simulation apply time separately for dense, sparse and mixed drags near 16,384 cells, plus one oversized copy. Record the test save, machine and timings before tuning the provisional limit. |
| Save removal | Save and autosave with mixed history, distinct filters, a cut, a partial paste and an active preview. Reload with ATD, then load a copy without ATD. Verify world load, native work and building tools. Check that no history, pending requests, callbacks or ghosts cross world loads. |

Record offline and live outcomes separately in `docs/test/`. Integrate
repeatable checks into the [gameplay regression suite](../../test/gameplay-regression.md).
The only new world preferences are primitive HUD filter values. Use the
existing Farmland persistence path for placed intent. Keep clipboard data,
UI state and requests out of save serialization.

## What the blueprint book reuses

**New from selection** calls the same capture operation with its own
filters. **Place** selects stored cells by original type before any
override, keeping locked and blocked cells in the snapshot. An empty subset
opens no tool and adds no history entry. The snapshot keeps the full
dimensions, relative origins and deltas without running capture again.

**Regression fixture for both phases.** Use a 10×10 square with the left
five columns Mining at 10 and the right five Dumping at 16. The perimeter
ties, so the full pattern reference is 10. Compare the same 50 Dumping
cells in two contexts, with no neighbors and zero spacing.

| How the cells entered history | Width in tiles | First relative X | Height delta | Horizontal repeat |
| --- | ---: | ---: | ---: | ---: |
| Copy with only Dumping enabled | 20 | 0 | 0 | 20 tiles |
| Full pattern filtered to Dumping at Place | 40 | 20 | +6 | 40 tiles |

The 1B fixture constructs both values. In 2D and 2E, verify the entries
stay distinct on recall and repeat at the listed intervals. After a
quarter turn, check the same intervals along Y and unchanged height deltas.

The Terrain tab passes that snapshot to the same placement session
and adds it to history when Place opens the preview. The return action
belongs to the session. The tab tracks the folder and blueprint by ID
so cancellation restores the exact selection even with duplicate names.
A recalled entry always returns to gameplay.

## Phase 3. Stored pattern library

The [implementation](../in-progress/terrain-blueprint-library.md) and
[test results](../../test/terrain-designation-patterns.md#phase-3-terrain-blueprint-library)
cover the following steps in all builds from ATD 0.15.0.

| Step | Working result |
| --- | --- |
| 3A | Versioned JSON, stable identity, creation metadata and complete patterns with all four corner targets. |
| 3B | Lazy file creation, five rotating backups, recovery by confirmation and read-only protection. The cloud filename rule is covered offline. Cross-PC sync still needs verification. |
| 3C | Nested folders, scoped search, rename, description, move, reorder and deletion. |
| 3D | Versioned blueprint and folder share strings with atomic import and independent identities. |

## Phase 4. Terrain tab integration

The [Terrain tab](../in-progress/terrain-blueprint-library.md#using-the-book)
is available in all builds from ATD 0.15.0. The [book checks](../../test/terrain-designation-patterns.md#phase-4-terrain-tab)
cover capture, saving, sharing and placement. The remaining
[in-game checks](terrain-designation-clipboard-blueprints.md#milestone-4--terrain-tab-integration)
include visual inspection, physical clipboard shortcuts and Steam Cloud
on two PCs.

The [blueprint book migration](blueprint-book-migration.md) covers the
shared controls, transfer of the ordinary Library features to BDT and
verification of ATD with and without BDT.

Hybrid entries, removal mode and undo remain out of scope.
