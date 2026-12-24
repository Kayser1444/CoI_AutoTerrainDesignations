# Terrain disturbance coverage

## Retaining walls

The [offline wall fixture](../../src/ATD.RetainingWallFixtures.cs) runs in
the embedded mining checks. It uses the sliced projector and reuses the
same designation and projection history as the wall changes. For each
cardinal direction, check a cut and a fill against a continuous wall, a
one-vertex opening, a wall end, removal and a wall flush with the source.
Place a second wall one tile behind the opening. The projection must reach
the opening and stop before the second wall. Removing that wall and then
closing the opening must restore the previous tile sets and heights exactly.
Unrelated tile flags must leave the open terrain result intact.

The [ReplayLab yield fixture](../../src/Access/TerrainYieldRegression.cs)
round-trips an iron bank through the current terrain capture format. The
older pinned captures predate the retaining-wall flag. The core yields
160 cubic tiles of iron directly. The first column outside the scan adds
12, and each open lane adds another 9. The last column below checks a
second scan that includes the bank, with Ore quality set to Off.

| Wall | Total iron from the core cut including collapse | Keep the bank designation in the wider scan |
|---|---:|---|
| Sealed | 172 | Yes |
| One opening | 181 | Yes |
| Removed | 208 | No |

On 2026-12-23 the paused New Haven test used four tiers of ten completed
long walls, each tier four levels high. Lowering a single 4 × 4 square at
(484, 324) from +5 to +4 previously marked 509 tiles across the terraces.
With the wall constraint it predicted 14 tiles at the base, below the
16-tile display threshold. Two adjacent squares produced 18 tiles and a
visible fence at the base. The control at (484, 320) stayed at 20 tiles.

On flat ground at +4, a line of ten walls at Y = 1428 held back fills
targeting +7. Origins at Y = 1420 and 1424 reached at most Y = 1427.
For origins at Y = 1428 and 1432 the lowest projected Y was 1429.
No projected tile occupied a retained vertex.
These checks measured the prediction with temporary designations. They
did not simulate the completion of the earthworks.

## Marker calibration update

After [high-fill calibration](high-fill.md), the combined overlay uses
90% of the game's approximate gradient for Dumping and upward Leveling
rays. The earlier #32 measurements below preserve the pre-calibration
baseline. At the Golden Peak +18 site the displayed count fell from 9,019
to **236**, including nine source vertices. No ocean samples were marked.
The game's fixed-point approximation produces a slope of 0.5396484,
slightly different from the floating-point sweep.

The following Golden Peak cases matched the reference at both distance
settings. The lab also checks the fallback and detached global gradients
against the game method.

| Case | Cuts | Fills | Conflicts | Ocean fills |
| --- | ---: | ---: | ---: | ---: |
| shore | 0 | 236 | 0 | 0 |
| level | 82 | 96 | 0 | 0 |
| high | 0 | 27,407 | 0 | 19,334 |
| mixed | 176 | 236 | 72 | 0 |
| livezero | 16,541 | 0 | 0 | 0 |
| liveshore | 16,541 | 236 | 0 | 0 |

The published cut digest stayed `661648526b4b194b` through the +18 edit.
The new fill digest was `0a5a944e9ef5a1e0`. On ATD test 2, the global,
one-tower and two-tower cases agreed on 2,070 tiles at 0.5396484.
The steep single-product control produced 681 at 0.8384765.
All 20 boundary comparisons and both map-edge checks passed.

## Original coverage baseline

On 2026-12-09, all 20 cases for [#32](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/32)
matched the independent traversal at both access distance settings.
One shoreline experiment also showed that the predicted area can greatly
exceed the area where material settles.

## Physical map boundary

Before the fix, all eight single-cell border cases below failed with
`ProjectedRayUnresolvedAtMapEdge`. One unresolved ray cancelled the whole
overlay. The combined overlay now keeps in-map work, including the last
east and south samples. Rays in those directions start on the boundary
coordinate itself. Route planning still rejects an unresolved ray.
Ordering, slope selection and exclusion of safety-only tiles are unchanged.

Run `atd_disturbance_fixture` in a paused Debug world. All 20 original
comparisons and both new boundary checks passed. On an 8×8 height-14 map
with a central 4×4 cell and unit slope, targets 10 and 18 each marked
exactly the 48 surrounding tiles. The planner rejected both cases.

The capture fixture and all 12 offline fixture groups passed. The Release
ReplayLab compatible replay of `access-01-cluster2-a0e7cf9164a1f694`
returned `exact=True` and `diff=none`. The recorded game assemblies differ
from the installed ones, so this compares the normalized result under
the current game. Its SHA-256 remained
`6bdf5b8861b113a8d152de31f4d2ed492116384f871d6c0ab88a232d3268e29d`.

## Reproduce the reference comparison

Use the [benchmark lab build and paused saves](terrain-disturbance-benchmark.md#reproduction).
Run `atd_coverage_case NAME` once per name in the tables. Wait for
`matched=both` or the first difference. The command copies live inputs
in manager order or builds detached cells. It temporarily sets access
distance and end buffer to 4/0 and 128/16, then restores them. Use a test
session because changing settings can invalidate planning caches.
Exit without saving and rebuild ordinary Debug after testing.

[Coverage.cs](../../tools/DisturbanceBenchmark/Coverage.cs) reads every
map height. Edge rays can reach the last valid coordinate. Cut corners
use row and column peaks with two steps of slack instead of the production
block summary. Fill corners propagate row by row to contact or the map
edge, stopping blocked paths. The two calculations share material data,
slope rules and designation filtering. The comparison checks missing and
extra keys and each surface height within 0.0001. Reach is the largest
axis step recorded for work. Conflict counts use the existing classifier.

| Save and case | Cut | Fill | Cut / fill reach | Conflicts |
| --- | ---: | ---: | ---: | ---: |
| ATD test 2, live | 59,837 | 1,440 | 86 / 25 | 130 |
| Natural Gas Flow Display, live | 292 | 0 | 13 / 0 | 0 |
| Golden Peak, live | 16,541 | 0 | 94 / 0 | 0 |
| Golden Peak, livezero | 16,541 | 0 | 94 / 0 | 0 |
| Golden Peak, liveshore | 16,541 | 9,019 | 94 / 123 | 0 |
| Golden Peak, zero | 0 | 0 | 0 / 0 | 0 |
| Golden Peak, shore | 0 | 9,019 | 0 / 123 | 0 |
| Golden Peak, high | 0 | 98,529 | 0 / 244 | 0 |
| Golden Peak, deep | 2,403 | 0 | 30 / 0 | 0 |
| Golden Peak, pair | 4,352 | 0 | 30 / 0 | 0 |
| Golden Peak, level | 82 | 4,963 | 6 / 122 | 0 |
| Golden Peak, mixed | 176 | 9,019 | 6 / 123 | 136 |

ATD test 2 included 2,773 ATD-owned and 3,504 other Mining cells.
The reference sampled 26 cut materials. The farm save excluded 35 farming
cells and retained 6 Mining, 18 Dumping and 1 Leveling.

On ATD test 2, place one detached cell four tiles from the relevant
boundary, with the other coordinate at 128. Use truncated ground height
plus 24 for Dumping or minus 24 for Mining.

| Dumping case | Fill | Mining case | Cut |
| --- | ---: | --- | ---: |
| west | 9,233 | -west | 618 |
| east | 9,296 | -east | 606 |
| north | 10,302 | -north | 581 |
| south | 7,813 | -south | 625 |

Golden Peak uses (348, 244) on flat ground at 14. The detached deep cut
targets −28 and samples five materials. The pair case adds an overlapping
cut at (364, 244) targeting −22 and a separate one at (412, 276) targeting
−12. The three sample nine materials. Leveling rises from 10 to 18 across
the cell. Zero targets 14. Shore and high target 18 and 48 respectively.
Mixed adds a cut at (356, 244) targeting 10 to the shore case.

## Distant edit regression

The old padded rectangle exposed 102 unrelated cuts when neutral Leveling
was added, changing 16,300 to 16,402. Repeat the Medium benchmark sequence
on Golden Peak with both layers visible. Wait for each publication.

```text
atd_farmland_probe_show true
atd_bench_case c32live live both cold
atd_bench_case c32zero live-gzero both edit
atd_bench_case c32shore live-gdump both edit
atd_bench_case c32remove live both edit
atd_farmland_probe_show false
```

All four publications retained 16,541 cut keys with digest
`661648526b4b194b`. Only the dump added fill, with digest
`48a01912cc96d929`. No conflicts appeared. The separate surface checks
above also verified the heights against the reference.

## Shoreline deposition

The [follow-up calibration](fill-calibration.md) repeats this test with
four materials, different target heights and two placement sequences.

On a fresh paused Golden Peak at tick 2,321, a temporary probe stabilized
terrain and recorded all heights. It selected the shallowest globally
allowed material, `Landfill_Terrain`, with projected slope 0.3402344.
Each pass offered one unit of thickness per vertex on x=348…352 and
y=244…248 through `TerrainManager.DumpMaterialUpToHeight`, capped at 18.
Subtract unused thickness from the amount offered and stabilize physics
after each productive pass. Stop when no vertex accepts material.

After 24 productive passes and 401.05 total accepted thickness, 167 samples
outside the source rose. All lay within the prediction and at most eight
axis steps from (350, 246). None were ocean. Of the 9,019 predicted tiles,
8,222 were ocean. The ray model can follow a descending bank far offshore
even when the source reaches its target before loose material gets there.
This controlled run bypassed truck scheduling and tested one material and
placement order. It gives no general guarantee of containment. The probe
was removed and the game closed without saving.
