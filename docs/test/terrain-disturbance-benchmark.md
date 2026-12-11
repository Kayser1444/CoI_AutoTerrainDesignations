# Terrain disturbance benchmark

## Full projection optimization (#33)

ATD 0.11.1 Debug, 2026-12-09. On paused ATD test 2 at tick 224,779 the
median full rebuild dropped from **5.78 s to 1.47 s**. Active work fell
from 1,365 ms to 480 ms. The first display after launch took 5.49 s before
and 1.59 s after. Both layers were visible. These figures measure the time
from synchronized capture through publication, excluding GPU presentation.

Each entry shows before → after in milliseconds. Use the median of three
full rebuilds per case, excluding the initial warm-up. Peak is the median
of each run's busiest measured frame.

| Input | Projection | Active | Elapsed | Peak |
| --- | ---: | ---: | ---: | ---: |
| 6,583 live cells | 1,290 → 421 | 1,365 → 480 | 5,777 → 1,474 | 89.7 → 18.3 |
| Live plus one dump | 1,078 → 457 | 1,159 → 534 | 5,724 → 1,723 | 48.4 → 17.3 |
| 24×24 landfill | 12.2 → 5.4 | 27.5 → 18.5 | 460 → 95 | 13.9 → 10.8 |
| Mixed Leveling | 5.9 → 2.2 | 7.7 → 3.5 | 160 → 4 | 6.5 → 3.5 |
| Opposing cut and fill | 15.9 → 4.1 | 18.6 → 6.6 | 198 → 7 | 16.5 → 6.6 |

Mining corners still dominate. On the live input they fell from 830 to
255 ms. Tighter row bounds reduced visits from 2,559,176 to 1,979,643.
Marker rays omit access-only attribution and clearance. Fill paths retain
first contact and can stop on earlier fill before sampling terrain. On the
landfill, fill corner time fell from 4.24 to 1.69 ms for the same 5,118
positions. Mesh work fell from 67 to 55 ms. Sharing 3 ms across grouping
and mesh operations reduced 132 mesh slices to 18.

**Budget choice.** With the optimized projector at the original 30 ms
budget, the live median was 801 ms. In a separate interleaved trial of
8, 15 and 30 ms, elapsed medians were 1,156, 813 and 695 ms. Maximum
observed frame work was 21.3, 20.4 and 35.5 ms respectively. The final
build uses 15 ms. Its three live runs took 1,464–1,535 ms with a maximum
of 19.9 ms per frame, compared with 116.2 ms before. Frame cadence varies
between sessions. A local edit can now yield during cached replay. One
add/remove cycle for Dumping and Mining took 64, 43, 41 and 40 ms.

**Memory.** The previous height dictionary held 754,456 keys and values
(at least 8.63 MiB before buckets and entry metadata). The new temporary
cache sampled 618,731 positions in 807 pages. Its estimated array payload
is 6.36 MiB using 1,024 nullable floats per page and 7,040 references on
64-bit Unity, excluding headers. All eight planner-only tile and source
collections stay empty. The whole game process peaked at 4,401 and
4,304 MiB working set respectively through the timed sequence. These two
process samples include other mods and startup. Unity's thread allocation
counter reported zero throughout the baseline, so no ATD allocation delta
can be inferred from it.

**Reproduction.** Use the [lab build](#reproduction), show the overlay
with `atd_farmland_probe_show true` and warm up with
`atd_bench_case control live both cold`. Run three cycles of
`atd_bench_case TAG SHAPE both cold` with shapes `live`, `landfill`,
`level`, `overlap` and `live-dump` in that order. Give every case a
unique tag and wait for its completion. Cold discards display history
while retaining unchanged terrain block peaks. Use modes `ms8`, `ms15`
and `ms30` for the budget comparison. The lab records the selected budget.

All 16 corresponding displays matched cut, fill and conflict digests.
The [reference checks](terrain-disturbance-coverage.md#reproduce-the-reference-comparison)
matched all 20 cases on three saves at both distance settings. Every tile
key agreed and surface heights agreed within 0.0001. The large save used
26 cut materials. Golden Peak retained 2,403 deep-cut tiles, 27,407 high-fill
tiles and 72 mixed conflicts. The farm control excluded 35 cells. The four
local edits and their control matched fresh projections including renderer
groups. The Debug fixture also checks that the marker result leaves the
planner-only collections empty.

## Original benchmark (#31)

These runs predate the [10% visual fill margin](high-fill.md).
Use the [coverage checks](terrain-disturbance-coverage.md) for updated
marker counts and the [local edit comparison](mining-hazard-refresh.md#designation-edits)
for current edit times. Retain the original measurements for timing comparisons.

On the large save, a distant dump added 8,845 fill tiles in **1.986 s**
at the median. No cut changed. ATD still scanned 2,559,176 Mining corner
positions. The fill corners took 7.7 ms and the Mining corners took 678 ms.
This is the main calculation cost to address after the coverage checks.

Cold display took **3.617 s**. Only 954 ms was active work. The renderer
yielded between chunks and during grouping, taking 163 mesh slices for
64 ms of mesh work. Test grouping several small mesh operations into a
bounded frame budget independently of optimizing the projector. A larger
projection budget alone would leave much of this wait in place.

## Elapsed time and frame impact

ATD 0.11.1 Debug, 2026-12-09 15:40:32 DLL, Captain of Industry 0.8.8d,
Trace diagnostics, game paused, 30 ms cooperative projection budget.
The [individual runs](terrain-disturbance-runs.csv) include coverage
digests and phase details. Times are milliseconds. Each row gives the
median of three independent measurements per column and the maximum
observed ATD work in one Unity frame. Rounding and independent medians
mean columns need not sum exactly.

| Combined overlay | Projection | Mesh | Active | Between slices | Elapsed | Range | Peak frame work |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Small mine, cold | 30 | 0.2 | 30 | 2 | 32 | 32–49 | 30 |
| Add fifth cell | 35 | <0.1 | 35 | 2 | 36 | 36–41 | 30 |
| Remove fifth cell | 31 | <0.1 | 31 | 2 | 33 | 32–36 | 30 |
| Golden Peak, cold | 227 | 15 | 245 | 539 | 769 | 766–801 | 31 |
| Add distant neutral Leveling | 213 | 2 | 217 | 126 | 350 | 333–383 | 31 |
| Replace with Dumping | 223 | 11 | 237 | 380 | 616 | 616–618 | 31 |
| Remove Dumping | 255 | 2 | 258 | 127 | 385 | 350–392 | 57 |
| Add distant Mining | 472 | 15 | 488 | 549 | 1,035 | 1,028–1,084 | 31 |
| Remove Mining | 211 | 15 | 227 | 539 | 766 | 766–766 | 31 |
| ATD test 2, cold | 885 | 64 | 954 | 2,664 | 3,617 | 3,592–3,639 | 65 |
| Add distant Dumping | 930 | 26 | 964 | 1,022 | 1,986 | 1,958–2,004 | 39 |
| Remove Dumping | 911 | 15 | 933 | 774 | 1,705 | 1,687–1,886 | 77 |
| One isolated dump | 6 | 8 | 14 | 249 | 262 | 260–263 | 6 |
| 24×24 landfill | 20 | 27 | 49 | 692 | 741 | 741–742 | 23 |
| Mixed Leveling | 25 | 5 | 30 | 164 | 195 | 195–195 | 26 |
| Adjacent cut and fill | 26 | 4 | 30 | 132 | 161 | 161–162 | 27 |
| Opposing work across a gap | 36 | 8 | 45 | 270 | 315 | 315–315 | 30 |

The large addition finished 14 ms inside the 2 s goal at the median.
One of three attempts missed by 4 ms. Golden Peak had 965 ms to spare
even for the more expensive Mining addition. Timing starts at synchronized
capture and ends at mesh publication. Input handling, the wait before
capture and presentation by the GPU are outside this interval. A 30 ms
slice is a cooperative target. The measured peaks include pauses inside
ATD callbacks. They do not establish the cause of each pause.

## Work by phase

| Scenario | Rectangle | Bounds ms | Edge ms | Mining corner ms | Level cut corner ms | Fill corner ms | Mining / Level cut / fill positions |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| Small mine | 2560×2816 | 17 | 0.5 | 12 | 0 | 0 | 51,456 / 0 / 0 |
| Golden Peak | 3840×2560 | 23 | 41 | 158 | 4 | 0 | 681,503 / 25,969 / 0 |
| Distant neutral | 3840×2560 | 23 | 40 | 145 | 4 | 0 | 681,503 / 25,969 / 0 |
| Distant fill | 3840×2560 | 23 | 41 | 147 | 4 | 5.6 | 681,503 / 25,969 / 8,710 |
| Distant cut | 3840×2560 | 23 | 39 | 404 | 4 | 0 | 1,467,006 / 25,969 / 0 |
| ATD test 2 | 2560×2816 | 17 | 180 | 647 | 22 | 1.3 | 2,559,176 / 103,707 / 1,080 |
| With distant fill | 2560×2816 | 17 | 192 | 678 | 21 | 7.7 | 2,559,176 / 103,707 / 9,646 |
| Isolated dump | 2560×2816 | 0 | 0.4 | 0 | 0 | 5.1 | 0 / 0 / 8,566 |
| Landfill | 2560×2816 | 0 | 10 | 0 | 0 | 9.8 | 0 / 0 / 16,021 |

Golden Peak's distant dump added 638 edge steps and 8,710 fill corner
checks. All 16,541 cut tiles retained the same digest, including with the
zero-delta control. The [earlier rectangle regression](mining-hazard-refresh.md#distant-edit-regression-before-the-correction)
did not recur. Calculating the map height summary once costs 17–23 ms
with active cut corners and zero for pure fill. On the small mine it
accounts for over half the projection time.

On the large cold run, terrain sampling accounted for 191 ms and writing
projected results for 59 ms within the phases above. Median capture was
2.2 ms. A fill-only cold view on this same mixed world still ran the full
projection, taking 980 ms to project and 1,787 ms to publish. The cut-only
cold view took 852 and 3,357 ms respectively. These last two observations
were single runs. Hiding and reopening both layers took 0.111 ms of
visibility work on the large save and 0.029 ms on Golden Peak, with no
new projection or mesh job.

## Coverage and material controls

These are tile counts on ATD test 2 unless noted. Each layer alone draws
its full count as stripes. Both layers together draw the three disjoint
groups on the right. Every shared tile here requested a warning. Both
layers off draw zero. The CSV derives those groups from the measured
sets. The [#40 mesh checks](mining-hazard-refresh.md#independent-world-settings-40)
independently counted the assigned textures.

| Input | Collapse alone | Spread alone | Cut only | Fill only | Shared |
| --- | ---: | ---: | ---: | ---: | ---: |
| Live large save | 59,837 | 1,440 | 59,707 | 1,310 | 130 |
| Large with extra dump | 59,837 | 10,285 | 59,707 | 10,155 | 130 |
| Four cells, then five | 118 | 0 | 118 | 0 | 0 |
| Isolated dump | 0 | 8,845 | 0 | 8,845 | 0 |
| Landfill | 0 | 30,548 | 0 | 30,548 | 0 |
| Mixed Leveling | 39 | 5,000 | 39 | 5,000 | 0 |
| Adjacent pair | 8 | 3,985 | 8 | 3,985 | 0 |
| Separated pair | 3 | 8,845 | 0 | 8,842 | 3 |
| Golden Peak, original or neutral | 16,541 | 0 | 16,541 | 0 | 0 |
| Golden Peak with dump | 16,541 | 9,019 | 16,541 | 9,019 | 0 |
| Golden Peak with cut | 16,717 | 0 | 16,717 | 0 | 0 |
| Natural Gas Flow Display | 292 | 0 | 292 | 0 | 0 |

On the large save, global rules, the first enabled Mine Tower and the first
two enabled towers all yielded a slope of 0.3402344 and 8,845 tiles. On
Natural Gas Flow Display these three sources also agreed, with 600 tiles
on its different terrain. The farm control excluded 35 agricultural
designations and retained 6 Mining, 18 Dumping and 1 Leveling. It took
31 ms to display at the median.

To isolate the material effect, the second run applied the steepest loose
product slope (0.6132162) to the detached global and single-tower snapshots.
This models a restricted product choice without editing permissions. Both
fell to 1,518 tiles. Global projection took 1.06 ms versus 5.77 ms at the
shallower slope. Single-tower projection took 1.09 versus 5.93 ms. See
the [live permission checks](mining-hazard-refresh.md#dumping-and-leveling-inspection)
for changes to the underlying rules.

## Original Mining control

`atd_terrain_disturbance baseline` retains the #29–#30 Mining-only renderer.
It uses the original padded rectangle and different inputs. Compare cost
and coverage separately. Its smaller result cannot serve as a correctness
reference for the combined renderer.

| Mining only | Rectangle | Cuts | Mining corner positions | Project ms | Wall ms |
| --- | --- | ---: | ---: | ---: | ---: |
| Golden Peak | 305×217 | 15,819 | 379,380 | 141 | 680 |
| Distant Mining addition | 2809×385 | 16,097 | 1,687,788 | 403 | 951 |
| Removal | 305×217 | 15,819 | 379,380 | 126 | 657 |
| Large save | 1493×1333 | 56,740 | 10,503,627 | 2,664 | 5,084 |
| Large Mining addition with posts | 1701×1605 | 57,333 | 11,430,519 | 2,957 | 5,454 |
| Removal with posts | 1493×1333 | 56,740 | 10,503,627 | 2,821 | 5,309 |

Enabling the preview on the cached large baseline added 1,154 posts
without projection. Building them took 36–41 ms in one frame. The slowest
observed frame during baseline removal with posts spent 164 ms inside ATD.
The benchmark does not isolate garbage collection or other process stalls.

## Slice budget comparison

The second Debug session (DLL 15:47:23) repeated the same large cold
display and distant dump three times per budget in the order 30, 15, 8,
2 ms. Each addition inherited the preceding cold run's budget. All 24
jobs matched the corresponding coverage digests from the first session.

| Budget | Cold median | Addition median | Addition range | Projection slices on addition | Worst ATD frame on addition |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 30 ms | 3.640 s | 2.118 s | 2.013–2.186 s | 33 | 86.0 ms |
| 15 ms | 3.702 s | 2.004 s | 1.979–2.026 s | 59 | 27.6 ms |
| 8 ms | 4.587 s | 2.881 s | 2.877–2.971 s | 112 | 27.8 ms |
| 2 ms | 10.769 s | 9.090 s | 9.003–9.165 s | 485 | 11.4 ms |

Use **15 ms as a comparison point for optimization**. It kept the
addition near two seconds with smaller observed stalls. The two 30 ms
series straddled the target. Three repeats and fixed order cannot establish
a speed advantage for 15 ms. The normal build retains 30 ms. Even at 2 ms,
work outside the projection loop can exceed the nominal budget.

All 13 plain controls matched their three measured counterparts for
cut, fill and conflict tile digests. Both resets and view changes preserved
the expected sets. This checks coverage, while the timings include
instrumentation overhead. The uninstrumented large cold control reported
909 ms projection work and 3.662 s to publish from the first render advance.

## Reproduction

The normal Debug build supports `atd_terrain_benchmark on`, `off`, `status`
and `cold`. Detailed timing starts off each world. Enable it before a job.
Cold discards both in-memory views and requests fresh capture on next use.
Use `atd_terrain_disturbance off` for the public settings, `baseline` for
Mining only and `on` to force both layers. The vanilla designation overlay
must be visible to measure stripe publication.

For the full matrix, use the [lab harness](../../tools/DisturbanceBenchmark/Lab.cs).
It runs only in an explicitly instrumented Debug build. It substitutes
detached inputs during synchronized capture. The actual projection, staging
and publication code runs in the game. The test changes view settings in
memory. Keep the game paused and exit without saving.

```powershell
$target = (Resolve-Path tools/DisturbanceBenchmark/Lab.targets).Path
dotnet build AutoTerrainDesignations.sln -c Debug "-p:CustomAfterMicrosoftCommonTargets=$target"
```

Use the [managed launcher](../../../CoI_KaysersWorkspace/docs/dev/done/game-test-automation.md)
with the local API at port 3073. Verify the DLL timestamp and loaded
world after initialization. For each save, pass the current session log
and the matching scenario to the driver. Run Budget in a fresh session.

```powershell
& ./tools/DisturbanceBenchmark/Run.ps1 -Scenario Large -Log $log
python tools/DisturbanceBenchmark/report.py $log $budgetLog > runs.csv
```

| Scenario | Save and paused tick | Inputs |
| --- | --- | --- |
| Large, Budget | ATD test 2 / Save 2026-12-09, 08-06-07 at 224,779 | 6,277 Mining, 37 Dumping, 269 Leveling. Use the original world layout in manager order. |
| Medium | Golden Peak test / Save 2026-12-07, 21-35-31 at 2,321 | 1,645 Mining and 28 Leveling. Edit the flat height-14 site at (348, 244). |
| Farm | Community Products Test / Natural Gas Flow Display at 16,722,466 | Original world including agricultural work, then detached material controls. |

Large starts with a warm-up. On each save the plain control disables
detailed timers. Cold runs clear retained coverage and geometry, keeping
world data loaded. Edits append or remove a detached cell and preserve
the previous display until the replacement publishes. Each scenario
waits for publication before the next change. The view tests cycle
collapse, spread, neither, both, then hide and reopen the vanilla overlay.
Close the managed session and rebuild normally with
`dotnet build AutoTerrainDesignations.sln -c Debug` to remove the harness.

The large edit and isolated cases use (368, 144), surface 3.459961.
Truncate to 3 and subtract or add 4 for Mining or Dumping. The small
mine is a 2×2 square of 4×4 cells with a fifth cell appended east of
the north row. Its fifth cell did not change coverage. The landfill uses
24×24 cells at target 11. Leveling rises west to east from −1 to 7.
Paired work starts with Dumping, with Mining four or eight tiles east.
Golden Peak uses neutral Leveling at 14, Dumping at 18, removal, Mining
at 10 and removal. The large Mining control also toggles preview posts.

### Reading the results

- `project` sums active iterator work. `edge`, `bounds`, `cutCorner`,
  `levelCorner`, `fillCorner` and `setup` divide that time. The bounds
  phase measures height summary construction. Per-corner limit queries
  stay in corner time. Fill counts include terminating contact checks.
- `sample` times ray height cache misses and material column reads.
  `commit` times recording work and safety spans. Both are nested in
  projection phases. Do not add them again. Timing calls have overhead.
- `active` includes capture, projection, classification, mesh, preview
  and publication. `other` is the residual including classification.
  `wait` is elapsed time outside those callbacks. `peak` is the maximum
  instrumented work grouped by Unity frame. `interval` is the longest
  gap between render advances. Neither measures GPU latency.
- `show` times a cached visibility change in the render callback.
  `cutStripes`, `fillStripes`, `checks` and `redChecks` describe the
  visible partition. Red checks are included in checks. Reuse rows carry
  forward the last published sets. Plain rows omit detailed phase times.
  The three order-independent digests cover cut, fill and conflict keys.
  They exclude heights, materials and actual terrain movement.
