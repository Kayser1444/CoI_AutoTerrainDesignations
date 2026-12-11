# High-fill calibration and disrupted sand

On 2026-12-09, ATD 0.11.1 Debug on Captain of Industry 0.8.8d recorded 80
flat observations and eight shoreline observations. For a single-material
visual warning on level ground, the strongest candidate for matching the
footprint was **90% of the game's approximate gradient**. Use 85% as the
comparison when missed movement matters more. The
[subsequent overlay check](terrain-disturbance-coverage.md#marker-calibration-update)
uses the game's method with a 10% margin. The current-slope control in
this report refers to the original access-based prediction.

## Interior gradients

Height lost per horizontal tile, averaged over both placement orders.
The raw midpoint describes a local 50% chance of collapse. Its two-thirds
conversion fits the settled interior more closely. At a rise of 32 the
measured gradients were 2–8% shallower than that conversion. Sand was the
shallowest of the five at every rise shown.

| Material | Raw midpoint | Converted | Rise 12 | Rise 16 | Rise 24 | Rise 32 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Disrupted sand | 0.750 | 0.500 | 0.502 | 0.500 | 0.498 | 0.490 |
| Dirt | 0.900 | 0.600 | 0.570 | 0.578 | 0.581 | 0.568 |
| Waste | 0.950 | 0.633 | 0.564 | 0.575 | 0.586 | 0.583 |
| Slag | 1.300 | 0.867 | 0.853 | 0.823 | 0.837 | 0.831 |
| Loose rock | 1.400 | 0.933 | 0.879 | 0.907 | 0.872 | 0.873 |

## Footprint at rises 24 and 32

A 10% margin reduces the gradient by 10%, extending each ray. The 20 tall
observations raised 135,819 samples in total. Overlap is mean intersection
over union. The current comparison uses the known material in each test.
Live permissions may allow several materials, widening the footprint.

| Formula | Predicted | Overlap | Missed | Largest missed rise |
| --- | ---: | ---: | ---: | ---: |
| Current ATD material slope | 228,460 | 61.35% | 1,480 | 2.97 |
| Raw midpoint | 53,636 | 39.60% | 82,183 | 14.13 |
| Converted midpoint | 115,988 | 85.07% | 19,930 | 5.34 |
| With 5% margin | 128,108 | 92.18% | 9,249 | 3.87 |
| With 10% margin | 142,148 | 93.72% | 1,543 | 2.65 |
| With 15% margin | 158,684 | 86.03% | 1 | 0.58 |

The 10% margin scored 93.74% overlap in forward order and 93.69% in reverse.
The one miss at 15% came from the reverse-order waste pile at rise 32.
For rises 2–8 the converted midpoint alone scored 81.09% overlap and missed
966 of 11,204 samples. The 10% margin scored 76.81% and missed 182.
For rises 12–16 the 5% margin scored 91.97% and the 10% margin scored
90.81%. A single margin is a compromise across heights.

## Sand at the shoreline

| Target | Raised outside source, forward / reverse | Ocean, forward / reverse | Predicted outside source, 10% margin | Predicted ocean, 10% margin |
| --- | ---: | ---: | ---: | ---: |
| 16 | 46 / 48 | 0 / 0 | 99 | 0 |
| 18 | 229 / 221 | 0 / 0 | 311 | 0 |
| 20 | 486 / 496 | 0 / 2 | 5,376 | 4,401 |
| 22 | 8,000 / 8,017 | 6,454 / 6,458 | 8,690 | 7,112 |

At +20 the converted midpoint without a margin already predicted 2,868
ocean samples. Decreasing the slope widened that false warning. At +22
the 10% margin missed 497 and 494 raised samples despite predicting more
area than the game raised. The largest missed increase was 9.47 height
units. The direction of downhill flow matters as well as total reach.
Treat the rim and downhill spread as a separate validation problem.

These results apply to directly deposited `SandDisrupted_Terrain`. The
test isolates the loose layer even if it is absent from the global dump
list. It does not measure a truckload of intact sand or mixed deliveries.

## Method and reproduction

Use the [opt-in calibration build and fresh-load procedure](fill-calibration.md#how-to-reproduce)
on Golden Peak test at tick 2,321. Run `atd_fill_calibration 10 discard`
through `atd_fill_calibration 19 discard`, reloading the original save
between commands. This changes real terrain in memory. Exit without saving
and restore normal Debug. Ordinary builds omit the command.

Each set of five batches uses disrupted sand, waste, dirt, disrupted rock
and slag in that order. Batches 10–14 traverse the 25 source vertices in
row order and 15–19 in reverse. Each batch builds a single pile on the
same natural plateau at (616, 1324), starting at 4 and targeting 6, 8,
10, 12, 16, 20, 28 and 36 in sequence. The flat test verifies the central
137×137 samples are level before deposition and fails if a raised sample
reaches the boundary. All projected keys count toward predicted area, even
outside the measurement window. The two sand batches also run the original
shore cell at (348, 244) through targets 16, 18, 20 and 22 before the flat
test. The other materials' shore results remain in the earlier report.

The game decides whether to move material from a higher neighbor using
`TerrainPhysicsSimulator.simulateTerrainFall`. Between the two collapse
thresholds the probability rises linearly. A local comparison exactly
halfway between them has a 50% chance of collapse. A successful transfer
changes the height differences for subsequent checks. Neighbor selection,
diagonal sampling and thin layers over other materials affect the outcome.
`TerrainMaterialProto.GetApproxSlopeSteepness()` estimates a disrupted
material's gradient as (minimum + maximum) / 3. This equals two-thirds
of the midpoint. The experiment evaluates the formula in floating point.

For the interior gradient, take four cardinal transects from the center,
average heights at equal distances and fit a line to the portion between
20% and 80% of the target rise. Report the magnitude of the fitted descent.
This trims the source and toe. The footprint score instead compares all
positive net rises outside the 5×5 source to the combined overlay's
predicted keys on the original terrain. Intersection over union weights
each pile stage equally. Recall pools raised samples across stages. Each
pile builds on earlier stages, and the two orders share a starting save.
These are controlled physics tests, with no simulation ticks or truck jobs.

Run `python tools/DisturbanceBenchmark/high_fill.py docs/test/high-fill-runs.txt`
to score the [recorded observations](high-fill-runs.txt). The
[original field definitions](fill-calibration.md#rescore-the-recorded-runs)
apply to `TallRow`. Here `own` uses ATD's existing slope for that specific
material, `raw` uses the unconverted midpoint and `m95` uses 95% of the
converted midpoint. The sweep covers 75–125% in five-point increments.
The flat-only profile field gives the count of distances and fitted gradient.
Fewer than three distances indicate an unavailable fit. The script accepts
the complete game log as well.
