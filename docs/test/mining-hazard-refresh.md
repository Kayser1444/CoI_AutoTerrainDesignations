# Mining hazard refresh checks

See the [combined benchmark](terrain-disturbance-benchmark.md) for phase
timings, per-view coverage, repeatable inputs and Mining-only comparisons.
The [coverage checks](terrain-disturbance-coverage.md) compare projected
heights and tile identities and test actual shoreline deposition.
The [memory checks for issue #42](terrain-refresh-memory.md) compare
automatic refresh on and off and track objects across fence replacements.

## Excavated ramp and terrain refresh

The ATD test 2 saves from December 11 at 08:26 and 18:55 capture the
terrain before and after sandbox excavation. Replay the 1,715 later
designations with origins at x=110–520 and y=2100–2560 on the earlier
terrain, so both predictions start from the same
undisturbed bank. Along the straight ramp, compare terrain vertices at
x=258–350 and y=2296–2355, excluding every designated footprint and its
boundary vertices. Count a fall of at least 0.25 height tiles as excavation.

| Cut model | Lowered samples outside markings | Marked samples below the 0.25 change threshold |
|---|---:|---:|
| Original leveling slope from the origin | 448 of 1,698 | 45 |
| Sample each terrain column | 70 of 1,698 | 87 |
| Also split each step at layer boundaries | 25 of 1,698 | 137 |

Each of the 25 remaining misses touches a marked sample along an edge or
diagonal in this saved excavation.

For a frozen comparison, run `atd_terrain_refresh off` before excavation.
Check the revision with the Debug command `atd_terrain_disturbance status`,
excavate and let the simulation advance. The revision should stay fixed.
Run `atd_terrain_refresh on` and wait for a new revision. Repeat with refresh
enabled throughout. Check terrain height as well as which tiles are marked:
a moving vertex may require a new mesh even when coverage stays identical.
In the 18:55 save, mining a sample at (354, 2389) with refresh suspended
kept revision 0. Resuming retraced 131 of 8,935 origins. Repeating the dig
with stripes and fence visible rebuilt 15 stripe chunks per publication.
The final 80,987 marked tiles and the fence passed the full-rebuild check.

With completed designations and small patches filtered, loading the same
18:55 save skipped rays from 208 fulfilled designations and hid 159
hazard tiles in patches smaller than 16. The remaining 80,828 distinct
marked tiles and the fence matched a fresh build. The disturbance fixture
also checks completion and reopening on the same ramp layout, overlapping
cut and fill, diagonal contact, the 16-tile threshold, and a bridge that
joins and then splits two small patches.

### Cut rays crossing an excavated ramp

The 20:07 save from the same world is paused at tick 232,888. In the
inspection view, all 136 marked tiles on the opposite bank came from
corner rays of the mining designation at (356, 2412), targeting −15.
Those rays crossed a stretch where the terrain was below the projected
cut, then started marking again on the opposite bank. With continuous
ground required, the opposite bank has zero marked tiles and the
excavation side has 171 in the same view. The displayed fence and
78,577 distinct marked tiles matched a fresh build of the full map.

`atd_disturbance_fixture` exercises both a straight lane and a corner
path across a low strip at targets −15 and +4. It also checks that the
near bank and a neighboring corner path through solid ground stay marked.

## Public hazard fence (#38)

### Fence LOD benchmark

On ATD test 2 at tick 224,779 the large mine contained 1,403 stakes,
1,388 spans and 291 signs across 84 fence chunks. The counts below sum the
mesh triangles for the entire fence at each level, before camera culling.

| Detail | Triangles | Reduction from original |
|---|---:|---:|
| Near | 57,646 | 0% |
| Middle | 24,574 | 57% |
| Far | 14,134 | 75% |

The near stop-sign and board crop matched the approved screenshot pixel for
pixel at the same camera pose. For the one-chunk shoreline fixture, compare
automatic screenshots with screenshots forced by `atd_bench_tower lod-0`,
`lod-1` and `lod-2` at each fixed pose. Restore automatic mode with
`atd_bench_tower lod-auto`. At camera distances of 12 and 65 world units the
fence pixels matched the near reference most closely, at 110 and 160 the middle
reference, and at 260 the far reference. The mixed Leveling fixture passed
the mesh checks, and the offshore and empty fixtures produced zero triangles.

### Fence placement and materials

In ATD World Settings, enable **Terrain disturbance → Show hazard fence**.
The option defaults on in the 0.12.0 release. The fence and the orange developer preview use
the same cached land spans. Each timber post is emitted once. The tape uses
the cut, fill, shared or conflict texture of the span. Runs end before a
span touches water or the map boundary.

The sign and tape mesh check compares texture coordinates at all eight corners
shared by the broad and narrow faces of each board section. The same wrap
applies to cut, fill, shared and conflict textures. Before moving the signs onto posts, on ATD test 2 at tick
224,779 the large mine rendered 146 stop hands and 145 falling-rock triangles.
Mixed Leveling rendered one of each. The adjacent and overlapping shoreline
fixtures each rendered one sign, and removing all inputs removed every plate.
The post-mounted version checks the outward face normal against the adjoining
boards and verifies a single printed face at the correct offset from the stake.
The inward face samples a uniform metal color. The check also covers timber
height, vertical edges and clearance above board height.

The outer-rim revision passed fixed masks for a four-tile designation with a
one-tile hazard strip, shallow rectangular bays and notches five and six tiles
deep. The open strip retained its three exposed sides. The five-tile notch
straightened completely and the six-tile notch retained a bend.

In ATD test 2 at tick 224,779, the large mine retained 1,388 dry spans and
1,403 stakes, including 68 terminals. The independent full projection matched
all 60,392 predicted tiles with the stripes, preview and fence shown. The
shoreline had two terminals and the offshore map-edge case had zero posts.
The mesh check compares the actual timber geometry with the expected width,
height and vertical rise of the stakes at each endpoint. In two cold runs,
spreading the footprint and perimeter work over render updates reduced peak
active rebuild time in one frame from 253 to 43 ms. Elapsed time until
publication increased from 1.01 to 1.57 seconds.

Before excluding designation-facing edges, the wooden fence on the paused
ATD test 2 save at tick 224,779 retained
2,631 of 2,687 spans on the large mine, 16 of 60 on mixed Leveling, and
8 of 67 at the shoreline. The offshore map-edge fixture retained zero of
63 spans. The lab checked rendered post positions, vertical rise on all four
faces, the 128 × 128 timber texture and its eight mip levels, and sampled each
retained span at intervals of at most 1/16 tile for ocean and boundary flags.
Removing the fixture left zero posts and spans.

On ATD test 2, tick 224,779, the lab verified all eight combinations of
stripes, preview and fence, including fence-only with vanilla designation
graphics closed. All combinations retained the same 60,392-tile result.
The fence mesh check covers the 2,658 seated post tops, span subdivision
counts, opaque material queue and absence of physics components. The same
check passed after a mixed Leveling edit, a generated cut beside a dump,
and removal of all test inputs. Before shoreline clipping, the tape followed
the bank and disappeared below the water.
On the final large-mine run, perimeter and fence geometry took 86.21 ms
of active build time distributed over render updates. Cold capture through
publication took 983 ms, including 655 ms of projection. Switching views
on the completed revision reused the published coverage and fence meshes.
The farming control retained 292 cut tiles and excluded 35 farm inputs.

A disposable save with just the fence enabled restored it at the original
tick. The same save initialized with ATD omitted. The loader cleared ATD
notification unlock references during removal. No fence objects are saved.

Reproduce with the [opt-in lab](terrain-disturbance-benchmark.md#reproduction).
Run `atd_farmland_probe_show false`, `atd_bench_case test live fence cold`
and `atd_bench_tower verify`. Use `both-fence`, `preview-fence` or
`both-preview-fence` in `view` mode to add the other visuals. The
`atd_bench_fence_checkbox` command builds the real World Settings tab
and exercises the checkbox's click handler in both directions. The
English control passed and the game reported no translation errors.
Trees and boulders visibly occluded the tape. Trees obscured the tower
in the building fixture, and the hidden test window did not return a UI
screenshot. Building and menu occlusion remain visual spot checks.

## Fence-post placement (#37)

The current preview straightens shallow notches with a five-tile maximum
horizontal setback. The opt-in `atd_bench_perimeters` command compares a
16-tile-wide notch at depths five and six. It requires the five-tile notch
to straighten completely and the deeper one to retain a bend. It also checks
a narrow entrance and a shallow pocket containing a separate hazard island.
For each published loop the live verifier checks distances against the raw
rim, checks the side of each straight run, samples the runs against marked
tiles and measures the spacing of the actual fractional post positions.

On ATD test 2 at tick 224,779 the five-tile version placed 2,658 posts
around the same 60,392 marked tiles, down from 3,878 on the exact edge.
Preview construction took 35.32 ms in one run (exact edge 32.18 ms).
The shoreline pair fell from 113 to 67 posts and mixed Leveling from 97
to 60. Posts only, either stripe layer, both layers, the generated cut
beside a dump and the eastern map border passed the geometry checks.
The mine screenshot at world X 2412, Z 1148 shows a straight run at the
full five-tile setback. The shoreline still has a clear central hole.

### Exact-edge comparison before smoothing

ATD 0.11.1 Debug, 2026-12-10. The previous hull bridged inward bays
and omitted holes. The exact-edge version followed both sides of an open
mine entrance and omits the inner rim of enclosed clear ground. It keeps
separate hazard regions on their own loops, including islands inside holes.
The maximum post gap is four tile edges measured along
the rim. Tight corners and exposed cut/fill/overlap transitions can have
shorter spacing. On a staircase the span follows the intervening edges.

| Same paused input | Hull posts | Boundary posts |
| --- | ---: | ---: |
| ATD test 2, 60,392 distinct tiles | 1,460 | 3,878 |
| Detached dump and cut, 2,070 distinct tiles | 56 | 113 |
| Mixed Leveling, 1,155 distinct tiles | 53 | 97 |

On the large save, preview construction took 32.18 ms in one run.
The recorded hull runs took 48.12 and 49.91 ms. The new batched marker
uses six vertices per post (23,268 total), down from 45 (65,700 total).
These timings include perimeter extraction and mesh construction.

Run `atd_bench_perimeters` in the opt-in lab for fixed bay, hole, narrow
passage, diagonal contact, staircase, empty and mixed-layer cases. For
live coverage use `atd_bench_case A live both-preview cold` followed by
`atd_bench_tower verify`. Repeat in `view` mode with `cut-preview`,
`fill-preview` and `preview`. The check independently flood-fills the
ground reachable from outside each region, matches its exposed sides
exactly once, checks the layer and
closure of every loop, verifies the post gaps and compares the seated mesh
vertices. All four view selections passed on the same live revision.
Mixed Leveling, the generated cut/manual dump pair and the farming control
(35 excluded designations) also passed. On the shoreline overlap fixture,
near and wide views showed orange points on the outer slope and none around
the central unmarked hole. Removing hole loops eliminated 525 posts on the
large save. The `mapedge` case verified 3,032 fill tiles and 21 anchors on
the eastern map border. An underwater camera showed the posts seated along
the border and the enclosed gap clear.

The `access-01-cluster2` save passed the exterior-edge and mesh checks
across 59,690 marked tiles at tick 224,025. It loaded with zero registered
accessway origins, so the live check could not attribute a particular post
to a generated route. The fixed entrance and one-tile passage masks check
the open-mouth behavior directly.

## Shared coverage for stripes and fence-post preview (#35)

ATD 0.11.1 Debug, 2026-12-10. In the opt-in lab, open the designations
overlay with `atd_farmland_probe_show true`. Run
`atd_bench_case A live preview cold`, then
`atd_bench_case B live both view` and `atd_bench_case C live both-preview view`.
After each publication, run `atd_bench_tower verify`. It compares the
published cut, fill and conflict sets and their cut/fill heights against a
fresh full projection. For visible posts it also checks the actual mesh
anchors and terrain heights against the expected perimeter. A view change
must retain the same coverage object. To check the opposite activation
order, start with `both cold` and follow with `both-preview view`.

| Paused input | Cut tiles | Fill tiles | Conflict tiles | Distinct tiles | Posts |
| --- | ---: | ---: | ---: | ---: | ---: |
| ATD test 2, tick 224,779 | 59,837 | 615 | 60 | 60,392 | 1,460 |
| Detached Dumping | 0 | 2,070 | 0 | 2,070 | 56 |
| Detached Dumping and Mining | 3 | 2,070 | 3 | 2,070 | 56 |
| Detached mixed Leveling | 39 | 1,116 | 0 | 1,155 | 53 |

On ATD test 2, the `generated-overlap` shape pairs a live ATD-generated
Mining designation with a detached ordinary Dumping designation eight
tiles away. The verifier matched all 228 cut tiles, 2,832 fill tiles and
216 conflicts (2,844 distinct tiles) with both views and then posts alone.

The farming control used Natural Gas Flow Display at tick 16,722,466. It
excluded 35 farming designations and retained 292 cut tiles and zero fill
tiles through stripes-only, both views and posts-only.

For save lifecycle testing, `atd_bench_preview_save create ATD-35-NAME`
writes a new disposable save. Reload that save, enable both views and run
the verifier. Then use `atd_bench_preview_save without ATD-35-NAME` to
reload it with ATD omitted. On ATD test 2, the new session reproduced the
60,392-tile result. The same save also initialized with ATD removed at the
original tick. The game cleared eight ATD notification unlock references
during that load.

## Designation edits

ATD 0.11.1 Debug, 2026-12-09. Paused ATD test 2 at tick 224,779 with
6,583 eligible designations. Both layers were visible. The benchmark
appended a detached designation at (368, 144) to the live inputs and
removed it again. The save stayed unchanged. Times in ms cover synchronized
capture through publication, excluding verification and GPU presentation.

| Edit | Before, one run | Local 1 | Local 2 | Local 3 | Origins retraced | New meshes |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Add Dumping | 2,336.22 | 40.23 | 26.49 | 23.58 | 1 | 4 |
| Remove Dumping | 2,176.91 | 21.06 | 23.74 | 20.66 | 0 | 0 |
| Add Mining | 2,188.90 | 37.72 | 41.69 | 37.88 | 1 | 1 |
| Remove Mining | 2,125.11 | 34.97 | 30.44 | 24.24 | 0 | 0 |

The dump added 2,070 fill tiles without visiting a mining corner. The cut
added 56 tiles and visited 51,985 mining corner positions, down from
2,559,176. Both removals returned to the original 60,392 marked tiles
with zero terrain samples. The overlay still walks the ordered inputs
and replays valid contributions. Cold runs took 3.28 and 3.59 seconds.

To reproduce with the [lab](terrain-disturbance-benchmark.md#reproduction),
show both layers with `atd_farmland_probe_show true` and
`atd_bench_case control live both cold`. Run
`atd_bench_case adddump live-dump both edit`, then use the same command
with tag/shape pairs `deldump live`, `addcut live-cut` and `delcut live`.
Wait for each publication and run `atd_bench_tower verify` after each.
The verifier now supports detached layouts. It compares exact surface
heights, tile sets, conflicts and renderer groups to a fresh projection.

All 26 comparisons passed, including repeated edits, controls, tower
changes, mixed Leveling, moving from adjacent cells to three conflict
tiles and back, clearing the display and adding a dump to an empty layout.
Growing a four-cell group retraced the new cell and one neighbor. Shrinking
it retraced only the exposed neighbor. The Debug fixture also checks nine
ordered layouts and a simulated terrain height change under a fill lane.

## Tower material edits

On 2026-12-10, the paused ATD test 2 save also exercised Mine Tower area
and global rule changes. With both layers shown, load the `live` lab case.
Run `atd_bench_tower` with each action below in sequence, waiting for the
next sync update and publication. Run `atd_bench_tower verify` after each.
All nine comparisons matched fresh surface heights, conflicts and renderer
groups. The save contained 306 fill-capable origins.

| Action | Origins retraced | Marked tiles |
| --- | ---: | ---: |
| `steep` | 3 | 60,236 |
| `area-same` | 0 | 60,236 |
| `area-away` | 3 | 60,392 |
| `area-back` | 3 | 60,236 |
| `pause` | 3 | 60,392 |
| `global-steep` | 101 | 60,223 |
| `enable` | 0 | 60,223 |
| `global-restore` | 98 | 60,236 |
| `restore` | 3 | 60,392 |

Re-enabling the tower while its slope equaled the global slope recorded
the new ownership policy without starting a projection. Restoring global
permissions then skipped those three origins. The construction and
demolition transitions are covered here by source inspection of
`StaticEntity.IsEnabledNow`, `MineTower.SetNewArea`, `MineTower.OnDestroy`
and `TerrainDumpingManager.canDumpCollectedAt`.

ATD 0.11.1 Debug, 2026-12-09, paused ATD test 2 at tick 224,779.
The original player session showed five complete revisions taking
4.26–4.71 s each with 59,837 unchanged cut tiles. The controlled
comparison below uses the [benchmark lab](terrain-disturbance-benchmark.md#reproduction)
with both layers visible and detailed timing enabled. Times in ms run
from synchronized capture through publication, excluding the separate
verification command and GPU presentation.

| Tower 1525 permissions | Fill / conflict | Before | Local run 1 | Local run 2 | New chunks |
| --- | ---: | ---: | ---: | ---: | ---: |
| Steepest product | 419 / 20 | 6,731 | 6.58 | 2.56 | 7 |
| Shallowest product | 771 / 78 | 6,566 | 3.63 | 3.87 | 8 |
| Restore original | 615 / 60 | 6,492 | 2.73 | 2.69 | 7 |

Each local run traced 3 of 306 Dumping or Leveling origins. The other
origins reused their recorded fill contributions. Mining corner visits
dropped from 2,559,176 to zero. The initial display still needed a full
projection and took 5,568 ms. All six edits matched a full projection
for cut and fill heights, membership, conflict keys and chunk grouping.
The check verifies renderer ownership for each group, not screen pixels.

To repeat, use a disposable copy. The lab changes real tower permissions.
Run `atd_farmland_probe_show true`, then `atd_bench_case control live both cold`.
Wait for publication. Run `atd_bench_tower steep`, `atd_bench_tower shallow`
and `atd_bench_tower restore` in order, waiting for publication and running
`atd_bench_tower verify` after each. Repeat the sequence. The lab picks the
enabled tower with the most Dumping cells. Exit without saving.

One additional shallow edit while hidden waited until reopening, then
retraced three origins. Switching to cut only, fill only and back to both
reused that revision. Restoring the original rules matched all 60,392
union tiles. The Debug `atd_disturbance_fixture` also compares replay to
full projection when a blocking pile shrinks and grows across a cardinal
or diagonal gap, and asserts that a third isolated pile stays cached.

These checks cover [#29](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/29).
Use a paused test world and select `atd_terrain_disturbance baseline`
for the original Mining-only checks. Use `off` to restore world settings. Wait
for each operation to finish before the next one. Use Info diagnostics or
higher and count `Mining hazard overlay rebuild completed` messages in the
game log. Check for failures too. A visibility message alone records a
change of view, not a projection.

## Repeatable checks

| Action | Expected additional projections |
| --- | ---: |
| Show the terrain designation overlay for the first time after loading | 1 |
| Close and reopen it without edits | 0 |
| Toggle the fence preview while stripes are visible, then switch between views | 0 |
| Add one Mining designation or change its target height | 1 per action |
| Replace Mining with Dumping, then replace Dumping with Mining | 1 per action |
| Remove Mining, then try removing the empty cell again | 1 then 0 |
| Place, replace or remove only Dumping and Leveling work | 0 |
| Attempt a rejected Mining placement | 0 |
| Drag a multi-cell Mining area, then clear it in one drag | 1 per drag |
| Hide both views and edit Mining | 0 while hidden |
| Enable the preview first, then show the stripes | 1 then 0 |
| Reload the original save after an unsaved edit and reopen the overlay | 1 using the saved designations |

Use `atd_mining_hazard_fence_preview on` and `off` for the preview.
In a Debug build, `atd_farmland_probe_show true` and `false` activate and
release the vanilla terrain overlay without painting a cell. Close other
designation tools before using this check so they do not hold the overlay open.

## In-game observations on 2026-12-08

ATD 0.11.1 Debug, Trace diagnostics, simulation paused. The normal Debug
build completed one projection across nine view changes on Natural Gas
Flow Display (6 Mining designations, 292 predicted tiles).

On Golden Peak test, a temporary test build drove the native add and remove
commands and direct manager edits, including ATD-managed placement. It
compared the entire retained tile set with a fresh combined projection from
live Mining data after each visible action. The Web API command index did
not expose terrain designation commands directly. The temporary probe is
absent from ordinary builds.

- Loading the save gave 1,645 Mining designations and 15,819 predicted tiles.
  Changing a target height produced two manager events and one rebuild.
  Rejected placement, empty removal, and unrelated Dumping and Leveling
  changes produced no rebuilds.
- A four-cell batch gave 1,649 designations and 15,813 predicted tiles.
  Removing it restored 15,819 tiles. Each command produced one rebuild.
- With both views hidden, the Mining revision advanced from 15 to 19 while
  capture and projection stayed at 15. Opening the preview produced one
  projection and 287 anchors. Opening the overlay reused that result.
- Reloading with the batch unsaved started with no capture or retained
  coverage. Showing the overlay restored the original 15,819 tiles. All
  completed comparisons on Golden Peak matched exactly.

On the final normal Debug build, ATD test 2 loaded the
`FarmlandOverlayProbe-Dec05FarmlandCleared` save with 6,276 Mining
designations. The initial projection and mesh build took 4.513 seconds
for 56,564 tiles. Six further view changes produced zero additional
rebuilds. This is a cold display measurement on the saved state. Earlier
timings after edits on this map involved different coverage.

The comparison tests refresh and reuse against the existing algorithm.
It does not establish physical collapse accuracy or measure frame rate.

## Cancellation and publication

For [#30](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/30),
use a large paused test mine with both views visible. Use a Debug build at
Debug or Trace level to see the superseded revision and phase. A completed
rebuild logs the published revision at Info level.

1. Let the initial display finish. Make an edit, another during projection,
   and a third while chunks are being prepared. Check for supersession in
   both phases and a single completion for the final edit. The old stripes
   and orange dots should remain together until the replacement appears.
2. Hide both views during preparation. Reopen one, then enable the other.
   Verify that only the latest revision completes and reopening a complete
   pair does not trigger a projection.
3. Reload the save during another rebuild. Check for no completion from the
   old world and one fresh result when a view is requested in the new world.

### In-game results on 2026-12-08

ATD 0.11.1 Debug with Trace diagnostics, ATD test 2, paused at tick 224779.
A temporary observer checked the active roots and overlay vertex count at
the end of each render update. It also checked that staged roots stayed
hidden and compared published tile sets against full projections from
live designations. The probe and fault injection were removed after testing.

| Test | Observed result |
| --- | --- |
| Initial display | 6,276 Mining designations, 56,564 tiles, 79 chunks and 1,134 preview posts |
| Rapid removals | Revision 1 stopped during projection. Revision 2 stopped after 23 staged chunks. Only revision 3 replaced the initial display. All 56,595 tiles matched. |
| Failure after four chunks | The probe made the next iterator advance throw. The warning identified revision 4. Both revision 3 roots and all 80 published meshes survived. No automatic retry loop occurred. |
| Retry by toggling the preview | Revision 4 published both views. All 56,605 tiles matched. |
| Hide both during staging | Unfinished meshes were released. Reopening published revision 5 with 56,586 matching tiles. |
| Reload during staging | Revision 6 never published. The new session started with zero hazard meshes, then reproduced the original 56,564 tiles and 80 meshes. |

Across 4,011 observed frames before reload there were no partial overlay
vertex counts, visible staging roots or stale swaps. These checks cover
scene objects and coverage, not pixel appearance or frame rate. Full
rebuilds with both views took about 4.5–4.7 seconds on this fixture.

The restored Debug DLL was also tested on Natural Gas Flow Display with
the preview enabled first. The initial result had 292 tiles and 27 posts.
Seven subsequent visibility changes, including adding the striped view,
produced no further projection or failure messages.

## Dumping and Leveling inspection

Use a paused Debug world with Info diagnostics. Enable
`atd_terrain_disturbance on`. Wait for a completed revision in the log
or poll `atd_terrain_disturbance status`. Compare each edit with the last
completed revision. Leave the public Mining view open to check that unrelated
edits do not rebuild it. Use `atd_terrain_disturbance off` when done.
Reloading also turns inspection off.

### Initial inspector results on 2026-12-08, before the bounds correction

ATD 0.11.1 Debug, Golden Peak test at tick 2,321. A temporary probe used
the game terrain at (348, 244), a flat area at height 14. The first table
projects one designation in isolation. For mixed Leveling the two west
corners were at 10 and the two east corners at 18.

| Designation and target | Cut tiles | Fill tiles | Shared tiles |
| --- | ---: | ---: | ---: |
| Leveling at 14 | 0 | 0 | 0 |
| Leveling from 10 to 18 | 82 | 353 | 0 |
| Leveling at 10 or Mining at 10 | 176 | 0 | 0 |
| Leveling at 18 or Dumping at 18 | 0 | 835 | 0 |
| Mining at 18 or Dumping at 10 | 0 | 0 | 0 |
| Dumping at 18 with unavailable global rules | 0 | 835 | 0 |

The next checks used the live manager and all 1,645 Mining and 28 Leveling
designations. The Mining-only view stayed at 15,819 tiles. The initial
combined prediction had 16,300 cut tiles and no fill.

| Action | Observed result |
| --- | --- |
| Place Dumping at 18 through vanilla and then through ATD's managed mutation scope | Both returned 16,402 cut and 960 fill tiles |
| Change global permissions with the designation in place | The steeper slope reduced fill to 274. The shallower slope restored 960. Empty permissions produced 960 with one fallback. |
| Replace with matching farm fill, farm Leveling, shoulder, rim or ramp work | Each case excluded one designation and restored the original counts |
| Leave a mismatched farm ownership record over ordinary work | The player work remained eligible and produced 960 fill tiles |
| Clear the new placement while projection runs | Revision 24 stopped during projection. Only revision 25 published and restored the initial counts. |
| Reload another world | Inspection started off |

Natural Gas Flow Display at tick 16,722,466 had six Mining designations.
The public view and the inspector both counted 292 cuts. The inspector also
included 18 Dumping and one ordinary Leveling designation, excluded 35
agricultural designations and counted zero fill. On a detached designation
using two real enabled Mine Towers, adding the second tower changed the
slope from 0.6132162 to 0.3402344. Removing it restored 0.6132162. Removing
both selected the global 0.3402344. Changing the first tower's products
also invalidated its snapshot. The probe was removed after testing.

### Distant-edit regression before the correction

On Golden Peak, adding even a zero-delta Leveling designation at (348, 244)
raised the combined cut count from 16,300 to 16,402. Removing it restored
the original count. The cell alone emits no rays. The padded projection
rectangle grows to include the new cell, exposing a dependency on the
location of unrelated work. Retain the case for
[#32](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/32).
Active projection time in this exploratory run rose from about 160 ms
to 678 ms with the level cell and roughly 850–1,080 ms with the distant
fill. Repeat with phase measurements under
[#31](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/31).

### Distant-edit diagnosis and retest on 2026-12-08

The Golden Peak comparison used detached copies of the live designations
in their original order. A temporary probe ran the actual projection to
completion and compared tile keys and projected heights. These times
measure projection work on the paused game, excluding frame waits and
mesh creation.

Increasing the old rectangle from (2834, 394)–(3138, 610) to
(330, 226)–(3138, 610) **without adding a designation** reproduced all
102 extra cuts at identical heights. All were outside the old rectangle.
The sources were Mining cells (2856, 460), (2852, 464), (2852, 468),
(2852, 472) and (2856, 480). None overlapped fill. One distant fill
sampled 638 edge steps and checked 1,068,705 corner positions. Even the
existing Leveling corner checks rose from 40,333 to 942,669.

| Combined projection | Original probe, ms | Corrected probe, ms | Corrected cut tiles |
| --- | --- | --- | ---: |
| Original designations | 128, 119 | 219, 223, 196 | 16,541 |
| Add Dumping at (348, 244), height 18 | 773, 734 | 282, 238, 207 | 16,541 |
| Add Leveling at (348, 244), height 14 | 553 | 242, 261, 239 | 16,541 |

With the correction, the three configurations visited the same 681,503
Mining and 25,969 Leveling cut corner positions. No cut changed height or
location. A separate reference used the map peak of 314.1191, lowest
target of −24 and shallowest slope of 0.3402344 to extend the old bounds
by 1,002 tiles, clipped to the map. All 16,541 cut surfaces matched.
The wider reference took 4,729 ms versus 262 ms with block bounds.
The corrected baseline is slower than the clipped baseline. It reads
the map height array once per projection with active cut corners.

The isolated fill took 4 ms and matched the combined fill at all 9,019
tiles. The old 960-tile estimate was clipped. The corrected estimate
is a prediction, not a measurement of where trucks eventually deposited
material. The automated capture fixture checks ridge contact, fixed
slopes in four directions, compatible heights, distant peaks and reach
beyond the old margin.

### Opposing work before the combined preview

On the same paused save, place Dumping at (348, 244) targeting 18 and
Mining at (356, 244) targeting 10. Run `atd_terrain_disturbance on` and
open the terrain designation overlay. The probe found 136 conflicting
tiles in either placement order. With both live designations present,
one active mesh had 136 quads and the opposing-work stripe texture.
Hiding the overlay made the root inactive. Showing it restored all 136
quads. Removing both designations restored zero conflicts and zero warning
meshes. This verifies geometry and material assignment. Visual contrast
and actual repeated vehicle work still need gameplay review.

### Combined preview on 2026-12-09

The old inspector in the ATD test 2 session reported 59,837 cut tiles,
1,440 fill tiles and 130 conflicts. It drew only the 130 conflicts on
top of the Mining-only view. The new partition yields 59,707 cut-only
tiles, 1,310 fill-only tiles and 130 red-and-yellow checks, each drawn once.

The capture fixture checks isolated fills, cut-only coverage, compatible
overlap and opposing heights across a chunk boundary. It checks every
pixel of the 32-by-32 repeating pattern for perpendicular stripe directions,
equal color coverage and alignment of the warning checks with both stripes.

In ATD test 2, save 2026-12-09 08-06-07, paused at tick 224,779, the
08:05:20 Debug build published the same counts with the combined overlay
visible. Hiding and reopening the overlay reused revision 0. Running
`atd_terrain_disturbance off` restored the enabled Mining view. The test
session closed without saving. The texture checks ran separately from the
game. The player approved the perpendicular stripes and warning checks
on grass at the supplied zoom.

## Independent world settings (#40)

On 2026-12-09, a temporary Debug probe counted active mesh quads by
assigned texture in the same paused ATD test 2 save. Inspection was off.
The probe also checked the two serialized world flags after each change.

| Selection | Black and yellow | Brown and yellow | Red and yellow | Active chunks |
| --- | ---: | ---: | ---: | ---: |
| Collapse | 59,837 | 0 | 0 | 89 |
| Both | 59,707 | 1,310 | 130 | 103 |
| Dumping spread | 0 | 1,440 | 0 | 16 |
| Neither, or vanilla overlay hidden | 0 | 0 | 0 | 0 |

The first collapse view took 4.03 s including 1.43 s in projection.
Enabling spread added 14 chunks in about 0.23 s. Switching back and forth,
hiding the overlay and changing the selection while hidden reused revision
0. Reloading the original save restored collapse on and spread off.
Isolated checks exercised all four new-world defaults and JSON round trips,
including removal of the new key to simulate older worlds.

In a second paused session both layers took 4.08 s to appear. A temporary
Dumping designation at (368, 144) advanced the revision while hidden. No
chunks were visible. Reopening refreshed the combined prediction in 2.42 s,
building only the 22 fill chunks. Fill coverage rose to 10,285 tiles.
Removing the designation restored 1,440 fill tiles in 1.99 s with 14 new
chunks. Cuts stayed at 59,837 and conflicts at 130 throughout. Both
sessions ended without saving. The probe was removed from the deployed build.

Remaining manual checks include contrast across terrain types and zoom
levels and reopening a disposable save with ATD disabled.

## Mixed boundaries and conflicts (#41)

Run `atd_disturbance_fixture` in a loaded Debug world. The command creates
detached designations on a flat height-14 sample with a unit slope. It
selects a block whose live peak supports the cut bounds. It never writes
to the designation manager. Each row runs east–west and north–south in
both insertion orders. Compare every work tile and height against the
accessway projector at zero vehicle radius, with a tolerance of 0.0001.
Safety-only tiles never enter the comparison.

| Pair | Expected result |
| --- | --- |
| Adjacent Mining at 10 | 104 cuts, no fills |
| Adjacent Dumping at 18 | 104 fills, no cuts |
| Mining at 10 beside Dumping at 18 | 52 cuts and 52 fills, no warning |
| Leveling from 10 to 18 beside Dumping at 18 | North edge cuts at the west end, skips the equal-height lane and fills at the east end |
| Mining at 10 and Dumping at 18 with a four-tile gap | 80 cuts and 80 fills, including 16 conflicts |

Flat adjacent cells have three open edges and two outside corners each.
Each edge contributes four lanes of three tiles and each corner adds eight.
The gap opens both facing edges. Its two overlapping lanes extend two
tiles past either end. Adjacent work alone never requests a warning here.

The offline capture fixture also checks the strict height comparison in
both orders, safety tails, mixed material slopes and first contact. In
each quadrant a steep fill projected first blocks a shallower one. Reversing
them preserves the farther reach of the earlier shallow fill. Do not sort
the projection inputs to make those cases agree.

On 2026-12-09 the deployed Debug build passed all 20 comparisons in ATD
test 2 at tick 224,779 using block sample (364, 172). The offline capture
fixture and all 12 general fixture groups passed. The Release replay lab
ran `compatible-replay` on the active `access-01-cluster2-a0e7cf9164a1f694`
case. The normalized expected and actual route outcomes matched exactly
(`diff=none`) under the current attested game fingerprint. The retired
`trivial-ground-handoff` snapshot predates the current field layout and
could not be read. No recorded expectations were changed.

### Public overlay on Golden Peak

On 2026-12-09 the paused Golden Peak test save from 2026-12-07 21-35-31
at tick 2,321 started with 1,645 Mining and 28 Leveling designations.
A temporary probe placed Dumping at (348, 244) targeting 18 and Mining at
(356, 244) targeting 10 in one command. It counted active mesh quads by
assigned texture with inspection off. Both original objects remained in
the manager through all toggle changes.

| Action | Cut stripes | Fill stripes | Warning checks | Projection / publication, ms |
| --- | ---: | ---: | ---: | --- |
| Open both layers | 16,541 | 0 | 0 | 321 / 880 |
| Add Dumping then Mining together | 16,581 | 8,883 | 136 | 672 / 1,558 |
| Show collapse alone | 16,717 | 0 | 0 | Reused |
| Show spread alone | 0 | 9,019 | 0 | Reused |
| Restore both | 16,581 | 8,883 | 136 | Reused |
| Replace Mining with Dumping | 16,541 | 9,968 | 0 | 308 / 1,144 |
| Replace it with Mining again | 16,581 | 8,883 | 136 | 590 / 1,468 |
| Remove both and add Mining then Dumping together | 16,581 | 8,883 | 136 | 594 / 1,471 for addition |
| Remove both again | 16,541 | 0 | 0 | 300 / 845 |

Each two-edit command advanced the revision twice and published once.
Both removals returned to the starting coverage. Timings are individual
observations with the 30 ms slice budget. The session closed without saving.
The [rule and farming tests](#dumping-and-leveling-inspection) cover tower
membership, allowed products, fallback materials and farm ownership.
