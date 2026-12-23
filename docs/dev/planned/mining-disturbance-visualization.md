# Mining disturbance visualization and hazard fence

The overlay, public hazard fence and developer fence-point preview are implemented. Mining-only
refreshes and reuse of completed coverage are implemented in
[#29](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/29).
[#30](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/30)
adds cooperative cancellation and atomic publication.
[#33](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/33)
reduces full projection work and uses 15 ms slices. Designation and dumping permission edits reuse
unaffected predictions. The background worker is deferred. The developer
preview and public fence use the perimeter tuned in #37.
Core concept decisions were confirmed on
2026-09-27.

## Summary

Show where live terrain work may cause collapse or spread dumped material.
The design covers three visualizations.

1. **Hazard overlay** — independently selectable collapse and spread layers
   that follow the terrain. They are shown only while the
   game's existing terrain-designation overlay is visible.
2. **Fence-point preview** — a developer-only view of proposed post positions
   as orange dots. This exists only to tune and debug the fence placement.
3. **Hazard fence** — upright wooden posts and striped tape following the dry parts of the smoothed
   perimeter of the same hazard area.

The fence and the developer post preview have independent toggles.

The visualization describes ATD's **predicted collapse envelope**. It is a
geometric prediction based on the terrain/material slope model and configured
safety assumptions, not a probability estimate or physics simulation. The
visuals themselves are read-only; the shared mining-cut projection also feeds
accessway planning and disrupted-tree selection, so changing that model can
change those predictions.

## Dumping and Leveling

[#39](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/39)
adds a Debug inspection command. Run `atd_terrain_disturbance on`, then
`atd_terrain_disturbance status` to see cut, fill, overlap and conflict
counts. Open the vanilla designation overlay to see the combined preview.
It draws black-and-yellow stripes on cuts and perpendicular brown-and-yellow
stripes on fills. The two stripe directions form a diagonal checkerboard
on shared tiles. Incompatible heights get red and yellow. Compatible
overlaps keep black, brown and yellow. Each tile has one surface, so
transparent layers cannot obscure one another.

Inspection can compute coverage while the vanilla overlay is hidden.
`atd_terrain_disturbance off` restores the world's selected layers.
Use `atd_terrain_disturbance baseline` to time the original Mining-only
renderer and its posts. In the normal and inspection modes, the developer
preview uses the union of the completed cut and fill tiles. Stripe settings
control the drawn layers independently. Opening the preview first, enabling
stripes later or hiding and reopening either view retains the same result
until an input revision changes. The inspector reports the published
revision, material policy and overlap counts.

The overlay copies live designations in manager order and runs one
combined projection. It uses the same edge samples and outside corners as
the accessway simulator. Each ray compares the planned height with the
local surface at its origin once. A lower target cuts, a higher target
fills, and an equal target emits no ray. Mining permits only cuts and
Dumping only fills. Ordinary Leveling may do both on different rays.
Each ray keeps its original operation. A tile counts in both totals if it
has both projected surfaces. The overlap count reports that intersection.
Access safety tails and unplaced route candidates contribute no coverage.

An **opposing-work conflict** requires projected fill above the cut ceiling
on the same tile. Mark it in red and yellow so the player can find work
that may repeatedly undo itself. Do not warn for two cuts, two fills,
compatible heights, a shared edge alone or a clearance margin. Keep the
live designations in place. The accessway planner separately rejects
candidate routes that oppose existing work and also blocks some safety
spans. Its rejection rules are stricter than the warning.

### Shared edges and outside corners

The overlay and accessway projector both treat two adjacent 4×4 footprints
as one boundary for ray origins. An eligible neighbor four tiles away closes
the facing edge for both cells, regardless of type, target height or selected
layer. A corner projects outward only when both incident edges are exposed.
Diagonal contact alone leaves those edges exposed. Filtering farm work
precedes this test in the overlay.

The combined overlay reads the same `IsFulfilled` flag that the game uses
for the completed tint. A fulfilled designation still closes shared edges,
but contributes no cut or fill rays. Completion changes and reopened work
follow the terrain refresh interval and its experiment toggle.

Stripes and fence geometry use the union of cut and fill tiles. An area
needs at least 16 distinct, edge-connected terrain tiles to appear. A long
narrow area can qualify, and diagonal contact leaves two patches separate.
Raw projected heights remain available for cache replay; joining or splitting
an area updates the visibility of the entire affected patch.

Each exposed edge samples four lanes at 0, ¼, ½ and ¾ of its length. The
far vertex belongs to the corner calculation. A Leveling edge can therefore
emit cut, neutral and fill samples along one side. Hiding a layer changes
only the final markings. It cannot reopen an internal edge.

For [#41](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/41),
the [boundary comparisons](../../test/mining-hazard-refresh.md#mixed-boundaries-and-conflicts-41)
check the two projectors on the same flat ground. A seam alone has no
warning. Where exposed rays reach the same tile, compare the highest fill
and lowest cut before choosing the pattern. With both layers shown, a
strictly higher fill takes priority over all ordinary patterns.

### Retaining walls

The combined overlay reads the same active terrain-physics flags as the
game. A retained vertex stops a cut or fill at its source or along its
path. It also stops any corner steps that depend on that path. Other
lanes can still pass a wall end or run through a gap. The fence follows
the resulting hazard area. A wall change invalidates the affected terrain
blocks even when no height or material has changed.

The tower's landslide estimate uses the same cut limits. Mine contour
planning captures the flag with each column, so it cannot count ore held
behind a wall as recoverable by a slide. Direct excavation and vehicle
access safety checks keep their existing rules.

This models the supports currently active in the simulation. If a wall
fails, its released vertices become available on the next terrain refresh.
The predictor does not forecast when a wall will fail.

### Corner reach

The combined overlay keeps projected work through the last valid map
sample, including the final east and south coordinates. An unresolved
ray at the border still rejects an access route. See the
[#32 coverage checks](../../test/terrain-disturbance-coverage.md).

The combined view uses the physical map. A fill ray keeps the slope of
the material at its source until it meets ground or an equal or higher
projected fill. Outside corners follow the grid's cardinal and diagonal
steps. Once a step is blocked, the prediction cannot resume behind a
ridge along that path. The inspector does no map-wide scan for fill alone.

Mining cuts and the cut side of Leveling sample the bank at each projected
height. When a step rises out of rock into dirt, the remaining horizontal
distance uses the dirt slope. Each marker ray ends where the projected cut
first meets or rises above the actual terrain. A corner path crossing an
excavated ramp therefore contributes no markings on the far bank. Adjacent
paths that still run through solid ground continue independently.
On the first active cut corner, the inspector reads terrain heights in
slices and records one peak per 32-by-32 block. A block can extend a
corner's reach only if even the shallowest cut can reach it below its
peak. This bounds both Mining and Leveling cut corners.
The summary lasts for one projection. The Mining-only comparison view
and access search retain their original bounds and corner algorithms.

For Dumping and the fill side of Leveling, the marker gradient is
`material.GetApproxSlopeSteepness().ToFloat() * 0.9f`. The game selects
the disrupted variant and estimates its slope. The [10% margin](../../test/high-fill.md)
reduces that gradient to extend the warning. Access route calculations
keep their existing slope setting and formula.

Fill rays use the shallowest marker gradient allowed by any
Mine Tower managing the source designation, including a placed construction
ghost or a paused tower. Without an owning mine
tower, global permissions apply. If the applicable set yields no usable
terrain material, the inspector uses the shallowest known loose slope
(0.5 if the material database is unavailable). This conservative estimate
can show spread even where dumping is currently blocked. The inspector
watches tower membership and checks only the captured rule sets for slope
changes at synchronization. It also recaptures after a
change to slope conservatism because the same snapshot contains cuts.
Nearby height and material changes also refresh the visible prediction.
Use `atd_terrain_refresh off` before excavation to keep the comparison in place.

Exclude Farmland intent, matching preparation and filling work, shoulders,
rims and agricultural access ramps. A mismatched player replacement remains
eligible. No future agricultural phase is predicted.

[#40](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/40)
adds independent player settings for cut and fill. With just one enabled,
its stripes cover the entire selected layer, including overlap. The renderer
partitions coverage into four disjoint groups and changes the material on
shared tiles when switching views. It stages missing geometry before
publishing the requested layers together.
See the
[in-game checks](../../test/mining-hazard-refresh.md#dumping-and-leveling-inspection)
for the distant-edit regression and comparison with a wider reference.

## Motivation

Mining designations can put nearby ground at risk of collapse. ATD already
uses material collapse slopes and safety buffers when predicting this risk,
but the affected area is not as easy to see as the mining work itself. A
terrain overlay can make the predicted envelope legible; a physical fence can
later present the same boundary as part of the world.

ATD has mining safety calculations in
[`MiningSafety.cs`](../../../src/Mining/MiningSafety.cs) and uses projected
terrain effects when selecting trees that may be disrupted in
[`ATD.Scan.cs`](../../../src/ATD.Scan.cs). The overlay and fence should be
based on the existing collapse-safety model, not the tree-harvesting tile set.
Expose that result as a stable, read-only runtime value so renderers do not
depend on mining execution or access-search presentation code.

## Goals

- Make ATD's predicted collapse envelope visible on demand.
- Let developers inspect the exact proposed fence-post locations before
  rendering the fence.
- Render the finished fence as a diegetic world object: terrain and buildings
  occlude it, and normal game UI renders above it.
- Keep visuals derived from the live world and safe when ATD is removed from a
  save.
- Keep all three visualizations independent so their geometry and appearance
  can be compared.

## Non-goals

- Simulating landslides, soil stability, or probabilistic damage.
- Changing mining-designation planning, safety checks, or execution.
- Making posts or fence spans interact with trucks, workers, or terrain work.
- Adding saveable ATD-owned props, entities, or prototypes.
- Replacing vanilla mining-designation coloring.

## Terminology and area definition

Use **predicted collapse envelope** for the tiles the current ATD mining
safety model identifies as potentially affected by collapse from live Mining
designations. Avoid presenting the envelope as a probability or guarantee of
collapse.

Derive the envelope from **all live Mining designations**, whether they were
placed by ATD or by the player. The predicted area is a function of current
terrain, materials, designations, and applicable ATD safety settings; it must
not require ATD ownership records. Merge overlapping envelopes before
rendering so the overlay and fence show one coherent area.

The stripes show the predicted tiles. The fence uses the same prediction,
with straight runs across shallow irregularities in its outside boundary.

## Toggles and presentation

| Toggle | Audience | Visualization | 0.12.0 default |
| --- | --- | --- | --- |
| Show predicted collapse | Player | Black-and-yellow stripes for cuts | On |
| Show predicted dumping spread | Player | Perpendicular brown-and-yellow stripes for fills | On |
| Show fence-point preview | Developer/tester | Orange dots at proposed post positions | Off |
| Show hazard fence | Player | World-space fence along the smoothed disturbance perimeter | On |

Both layers require the game's terrain-designation overlay. The per-world
keys are `miningHazardOverlayEnabled` and `dumpingHazardOverlayEnabled`.
Existing worlds keep saved choices. Missing keys inherit configured defaults.
Both choices can be copied to the defaults for new worlds.

The public fence has its own per-world key, `hazardFenceEnabled`. Toggle it
under World Settings → Terrain disturbance. It stays visible with either or
both stripe layers disabled and with the vanilla designation overlay closed.

The fence-point preview has its own persisted developer-only toggle, is off by
default, and does not appear in player settings or player-facing documentation.
Use `atd_mining_hazard_fence_preview` to toggle it in the current world, or pass
`on` / `off`; its value is saved with that world.

The overlay uses a subdued, semi-transparent diagonal hazard stripe pattern
that remains readable over varied terrain colors. It follows the terrain
surface and uses normal scene depth so terrain and buildings hide it. It must
not use screen-space GUI projection for the public visualization.

The overlay derives from projected cut tiles produced by the shared
material-aware mining projection. Each mining cut step uses the material
at the incoming projected height in that terrain column. It advances by the
local slope times the step distance, one tile along an edge or √2 on a
diagonal. Later layers can steepen or flatten the remaining path. A thin
surface layer therefore affects the cut only where the cut reaches it.
Missing layers use the minimum material slope. The highest terrain in the
projection area, including the clearance halo, bounds how far even that
shallowest cut can reach. Accessway disturbance planning, the overlay and
mining tree-harvest selection share this rule. The public overlay includes
Mining, Dumping and ordinary Leveling and excludes access-planning safety tails.

Performance work must preserve the shared combined-projector behavior: rays
may read work projected by earlier rays in the same calculation. Do not replace
it with independent per-designation projections that are merely unioned unless
that modeling change is reviewed separately.

The fence uses upright wooden posts at sampled points
with a narrow warning tape or similarly light span between them. It has no
colliders and does not block movement. Render it in the world scene with
depth-tested materials and the game's normal world/UI ordering. Do not use
always-on-top gizmo materials for the public fence.

The developer preview draws an orange dot for every post anchor produced by
the placement algorithm. An x-ray or screen-space style is acceptable for this
diagnostic view if it helps inspect points hidden by terrain or buildings; it
must remain clearly distinct from the public fence.

## Fence placement model

1. Read the completed cut and fill tiles from the same world revision as the
   stripes. This includes Mining, Dumping and ordinary Leveling. Farming,
   access-planning safety tails and unplaced routes do not contribute.
2. Walk the outside rim of the projected hazards and their captured
   designation footprints together. Emit tape only along exposed hazard
   edges. A strip beside a work area therefore has a fence on its far
   side, and designation-only edges end the run. Enclosed holes get no posts or spans. A
   separate marked island has its own exterior. This walk supplies the
   original banks and bays used to evaluate each shortcut.
   At a corner-only contact separate regions share one post.
3. Keep the exposed side's cut, fill, shared or conflict identity. Adjacent
   covered tiles contribute no internal fence, even where their layers differ.
   The posts follow the combined area for every stripe visibility setting.
4. Straighten the outside rim by replacing inward bends with chords,
   trying the smallest added triangle first. Limit the horizontal deviation
   from the original rim to five tiles throughout a run. Bridge shallow bays,
   including narrow wedges. Keep diagonal contacts and the ends of exposed
   runs fixed. Reject shortcuts that engulf another boundary. Place tape
   color changes along the straightened span.
   Space posts evenly along the accepted straight runs, at most four tiles
   apart. Intermediate anchors can fall between tile corners.
5. Test the footprint of each span against the terrain cells it crosses.
   Omit spans touching ocean or map-boundary samples and retain only anchors
   attached to a surviving span. A stake with just one surviving span is a
   terminal, 40% wider and 0.20 world units taller than an ordinary stake.
   Seat the independent orange preview markers at those same positions.

## Runtime and save lifecycle

All masks, perimeters, anchors, and render objects are runtime-only derived
state. Rebuild them from live terrain and designation state after world load;
do not serialize visual instances or require a saved ATD payload to restore
them. Destroy renderer objects and release generated meshes/materials when the
world ends or the renderer is disabled.

Persist visualization toggles, but never persist the derived hazard coverage or
worker cache. Recompute after load only when at least one hazard visualization
is enabled. When all three visualization toggles are off, do not capture or
project hazard inputs; enabling a visualization requests a result if there is
no usable in-memory result.

### Agreed freshness and scheduling contract

The overlay listens for successful Mining, Dumping and Leveling additions, removals and
updates, including either side of a type replacement. These events advance a
world-local revision even while hidden. The next visible synchronized update
captures eligible designations in manager order, coalescing all changes in a
native command. Several edits before that update can share a capture.
The renderer retains completed cut and fill tiles and prepares each view on demand.
Reopening an unchanged view reuses its geometry. A hidden edit defers capture
and projection until a view is requested. World teardown discards all of it.

### Local designation updates

After an edit the combined overlay still captures all eligible designations
in manager order. It retains each origin's operation, target profile, exposed
sides, effective slope and projected work. A different neighbor can hide or
expose an edge and its corners. Recheck those sides even for unchanged cells.

Replay cached heights into the ordered cut and fill surfaces. Compare the
earlier work at every edge and fill-corner sample, including the first
blocked contact. Retrace an origin when any of those readings changes.
This handles insertion into a recycled slot and removal of a distant blocker
without choosing a fixed radius. Cut corners read terrain directly.

Non-saveable height and material batch listeners mark 32×32 terrain blocks.
Visible markers or fences check for edits near exposed rays and corners at
three-second intervals. A running terrain refresh finishes before another is
scheduled. The projection refreshes changed
block peaks and checks affected origin vertices, sampled rays and cut corner
regions. Recheck corner reach too, since a higher bank beyond the old reach
can become relevant. If the game lacks either batch event, layout changes
fall back to fresh projection. Cut conservatism changes invalidate all traces.

Only old and new work from changed or removed origins can alter marker
groups. Compare patterns on those tiles, including shared and conflicting
work. Leave the published history untouched until the replacement is ready.
See the [edit measurements](../../test/mining-hazard-refresh.md#designation-edits).

### Changes to dumping permissions

The game assigns a designation to a Mine Tower when the tower polygon
contains the designation's center tile. Setting a new area drops the
tower's old memberships and registers the new ones. Construction creates
the initial area and destruction releases the memberships. ATD collects
the affected Dumping and ordinary Leveling origins and checks their final
owners at the next visible synchronized update. A geometry edit can issue
several notifications for an origin. Only a change to the effective slope
starts a new projection.

The game uses enabled towers to decide which materials may be dumped.
A placement preview has no ownership. A placed construction site can own
a designation before its rules take effect. Completing construction
enables the tower if it is operational. A tower pending demolition can
still apply its rules until active dismantling disables it. The overlay
previews the shallowest permitted material across all surviving mine
tower owners. When the last owner goes away, the origin uses the global
dumping list. Access planning also considers global permissions while
every owner is inactive.
New towers initially copy the global list and then have their own permissions.
ATD checks global changes wherever at least one origin uses global rules.

For a permission-only update, reuse the published cut heights and walk
the saved Dumping and Leveling origins in manager order. Each origin
remembers its slope, sampled heights including first contact, and successful
fill contributions. Replay an unchanged origin's contributions when the
earlier fill heights still match its samples. Both removed and added
contributions can change later rays, including rays outside the tower.
An interrupted update never replaces the published history.

Compare fill membership and conflicts against the old display, copying
only changed sets of tiles per pattern and 64×64 chunk. Shared meshes
retain their owners until publication or cancellation. Small replacement
meshes share a cooperative 3 ms budget per slice. The
[tower test](../../test/mining-hazard-refresh.md#tower-material-edits)
compares each result with a fresh projection.

### Publication

One render coroutine processes a captured revision at a time. A newer
revision invalidates that work at the next slice boundary. The last published
tiles and views remain in place while inactive Unity roots collect replacement
meshes. The renderer checks revision ownership again at publication and swaps
both requested views within one render callback. Only the revision check and
reference transfer share a lock with simulation events. Unity calls stay
outside that lock.

Closing both views discards unfinished work. A failure releases the staged
geometry and leaves the previous complete display available. The next eligible
edit or visibility change allows another attempt. The renderer can add a
missing view to an unchanged result without projecting again. See the
[cancellation checks](../../test/mining-hazard-refresh.md#cancellation-and-publication).

- Designation edits, relevant dumping or slope rule changes, and nearby terrain
  edits invalidate coverage. Moving terrain also invalidates the affected
  stripe meshes when tile membership stays the same.
- `atd_terrain_refresh off` suspends terrain-triggered work for the current
  world session. Designation and rule edits still refresh their predictions.
  Use `on` to catch up with accumulated edits and `status` to query the mode.
- A single-tile player action produces one update. A multi-tile drag pattern is
  one logical action and produces one update, not one job per tile event.
- Addition feedback should normally appear within 1–2 seconds. Removal and
  correction of stale coverage may take several seconds.
- A newer designation action supersedes an obsolete projection job.
  The last successfully completed visualization stays visible while the newest
  result is being prepared; a cancelled or failed job never replaces it.
- The projection remains one combined, order-dependent pass over all live
  eligible designations in the current designation collection order. Later rays
  may read work projected by earlier rays. Do not sort the inputs or compute
  independent per-designation envelopes and union them as a performance
  shortcut.

### Agreed performance direction and optional worker/cache follow-up

The [#31 benchmark](../../test/terrain-disturbance-benchmark.md) measures
the initial combined renderer and the original Mining control. On ATD test
2, repeated Mining corner scans dominated active projection work. Waiting
between mesh slices accounted for much of the cold display delay. Reopening
the finished view reused the existing result.

The current implementation advances the projection coroutine from render
updates. Earlier builds also refreshed during terrain disruption.
In the 2026-09-27 game log, a case with 6,276 live Mining
designations and 111,258 hazard tiles took 38.6 seconds for the initial
rebuild, then about 40 seconds for each repeated terrain-disruption rebuild.
The repeated terrain-triggered work is not wanted under the freshness contract
above.

The [full projection benchmark](../../test/terrain-disturbance-benchmark.md#full-projection-optimization-33)
compares the old and new implementations and the 8, 15 and 30 ms trials.
The combined view uses 15 ms for projection and 3 ms for grouping and mesh
work. Both limits are cooperative. A costly material lookup, a single mesh,
classification or a garbage collection can still exceed the target.

The combined view writes only projected work heights. The route planner
continues to collect source origins, clearance and safety tails. Edge lanes
can commit work as they advance because a marker ray may terminate at the
border. The same ground-contact test applies to cuts below sea level.
Fill corners stop on contact with earlier piles before fetching terrain.

The overlay samples heights once into temporary 32×32 pages. For a cut
corner, each potentially reachable terrain block supplies the farthest
column and row that could contribute at the minimum gradient. Propagate
the maximum width backwards across rows. The resulting widths retain
every predecessor needed for a material-aware path to a candidate while
skipping empty parts of the old square. Keep the larger square for cache
invalidation so changes to a skipped block can extend the projection.

The background worker in #34 was deferred after the #33 benchmark. If
measurements warrant revisiting it, the proposed redesign will:

1. Capture the ordered Mining designation inputs and the terrain facts needed
   by the projector on the game thread, using bounded work per frame where
   capture itself is large.
2. Pass only an immutable, data-only snapshot and immutable projection policy
   to a background worker. Projection code on that worker must not access live
   Mafi or Unity objects, invoke callbacks, log, mutate terrain, or touch UI.
3. Keep a latest-job-wins lifecycle with cooperative cancellation checkpoints.
   A stale job loses authority to publish; the controller never creates an
   unbounded `Task.Run` for each edit.
4. Keep an in-memory combined-result cache for the current world. On a
   designation-triggered capture, reuse only work whose ordered inputs and
   required terrain dependencies still match; replay from a safe
   combined-projector checkpoint through the affected suffix. Checkpoint
   spacing and retained memory must be chosen from measured cost; a cache hit
   must never change projector ordering or semantics.
5. Return immutable tile coverage and fence-point data to the game thread.
   Create and swap Unity meshes only on the game thread, in bounded batches.
   Replace the visible result only after the newest job completes successfully.

The existing `AccessSearchWorker` and its accepted one-worker/data-only
boundary are the first integration point to evaluate. Hazard projection is
advisory, so it must not block the game thread or displace an authoritative
mining/access request without an explicit scheduling policy. Before choosing
the final job arbitration, verify how a hazard request behaves while that
worker is occupied and measure whether it can meet the 1–2 second addition
target without causing CPU contention.

### Implementation plan

1. **Stop unnecessary invalidations (implemented).** Native add and remove
   commands process each drag as a batch. The renderer consumes its Mining
   events at the next visible synchronized update. See the
   [refresh checks](../../test/mining-hazard-refresh.md).
2. **Validate cooperative slices (implemented).** Compare active work, latency
   and peak work per frame. Keep the Mining-only comparison view at 30 ms.
3. **Extract a pure projection request if needed.** Define immutable ordered designation
   and terrain/material snapshot records, captured on the game thread. Refactor
   the combined projector to consume those records without live manager calls,
   while preserving the existing result for identical captured inputs.
4. **Add worker ownership and cancellation if needed.** Submit one current hazard request
   through the shared worker infrastructure (or a measured, compatible worker
   lane if arbitration requires it). Carry world generation and job identity;
   poll completion without waiting; cooperatively abandon superseded jobs.
5. **Reuse ordered work (implemented on the game thread).** Validate
   dependencies for each origin before replaying its recorded work.
   Preserve these dependencies if moving the projection to a worker.
6. **Publish and render worker results.** Accept only the newest successful terminal
   result. Keep the last completed visualization visible and perform mesh
   creation/swap on the game thread with bounded slices.
7. **Validate in game.** Compare the same large-map case and a small map before
   and after each change. Confirm that map loading and designation
   actions stay responsive, drag gestures submit one update, removals converge
   within the accepted several-second window, and nearby terrain edits
   converge after excavation. If the worker path is needed, also verify
   cancellation, cache correctness, memory use, and result handoff.

Do not relax the removable-save contract: the cache, snapshots, job handles,
and visuals are runtime-only and must be discarded on world teardown. If the
envelope cannot be recomputed, retain the last completed visualization and
report the failure through ATD diagnostics; never publish partial or
order-inconsistent output.

## Delivery stages

### Stage 1: public disturbance overlay

Implementation status: code is in place; in-game presentation and terrain
occlusion still need validation.

- Derive projected cut tiles for all live Mining designations.
- Add the persisted public overlay toggle and gate visibility on the existing
  terrain-designation overlay.
- Render striped tiles as runtime-only, chunked world meshes with normal scene
  depth testing.
- Check overlap, material slopes, cliffs, map edges, paused simulation, and
  large mines.

### Stage 2: developer fence-point preview

The [perimeter checks](../../test/mining-hazard-refresh.md#fence-post-placement-37)
record the shape checks and in-game comparison.

- Trace the exposed outer rim, bridge shallow indentations within the setback
  limit, and sample orange post anchors along the surviving runs.
- Add the independent, persisted developer-only preview toggle through the
  `atd_mining_hazard_fence_preview` console command.
- Draw orange markers in one batched world mesh at the exact anchors intended
  for the finished fence.
- Check corners, narrow corridors, overlapping envelopes, access routes, and
  terrain-height changes before authoring the final visual.

### Stage 3: public world fence

The public fence draws square timber stakes vertically on sloping terrain. The
opaque tape carries the outgoing span's hazard pattern. Stakes share a matte
material using a 128 × 128 copy of KPIE's rough timber. Each fence run ends at
the last dry anchor before the ocean or map boundary. A span crossing a wet
inlet is omitted even when both ends are on land. The independent developer
preview uses the same remaining anchors.

The board carries the stripe or check pattern continuously across both broad
faces and both narrow edges. The painted boards and pictograms have a light
film of mine dust, with small abrasions concentrated near their edges. The
board texture repeats over four stripe periods. Each upright post turns its flat face toward the
outside of the rim, halfway between the outward normals of its adjoining boards.
An end post follows its one board. A post shared by several runs uses the first
complete pair of boards at the junction.

Wordless stop-hand and falling-rock signs alternate on taller posts. The stop
sign has matte oxide-red paint and a dusty ivory stencil with worn edges. The
printed face looks away from the hazard. The plain metal back sits flush
against the wood. Each plate clears the adjacent boards, including on slopes.
Placement selects the nearest suitable dry post to each nominal 16-tile
interval and balances the gaps at open ends. Runs shorter than two tiles
have no sign.

The public fence uses three render levels per map chunk. Up close, the boards
have four faces and the signs have metal rims. A board can skip intermediate
terrain samples when the straight section stays within one centimetre of the
original profile. At middle distance the boards can bridge up to 14 cm of sag;
terrain crests, post attachments, both sign faces and the board tops are retained.
At far distance the boards, signposts, signs and terminal posts mark the rim.
The game's camera selects the level from screen size.

## Validation criteria

- The overlay covers the intended predicted collapse envelope and no longer
  shows stale geometry after designations change or are removed.
- Overlapping designation envelopes produce one clean region and one fence
  perimeter, without duplicate posts.
- Orange preview dots match the finished fence post anchors exactly.
- The overlay follows the existing terrain-designation overlay and its own
  persisted option; the fence has an independent persisted option and remains
  visible when the designation overlay is hidden.
- The developer preview has its own persisted toggle and is disabled by
  default.
- Public visuals are depth-tested against terrain and buildings and render
  underneath game UI windows.
- Visuals do not create saved entities, alter pathfinding, or affect terrain
  work. A save/load cycle and loading without ATD leave no missing-prototype or
  stale-visual state.
- Additional Mining designations remain allowed inside the predicted envelope;
  this feature only visualizes risk.
- Dense and distant regions remain readable without an excessive render cost.

The [fence verification notes](../../test/mining-hazard-refresh.md#public-hazard-fence-38)
record the in-game visibility, performance and save checks.
