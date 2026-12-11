# Dumping spread calibration

The [high-fill follow-up](high-fill.md) tests the game's approximate
slope formula, adds disrupted sand and measures piles up to 32 tiles high.

**A single slope fitted to level ground can miss substantial movement below
a ledge.** Keep the current pathfinder settings. For the visual overlay,
the cautious slopes below merit testing on more shorelines. In particular,
test the first contact with the rim separately from the downhill spread.
No production behavior changed in this experiment.

ATD 0.11.1 Debug, Captain of Industry 0.8.8d, 2026-12-09.
Eight fresh loads produced 40 piles and 156 observations.

## Golden Peak

The original 9,019 predicted samples at +18 include nine vertices in the
source. Comparing outside the source gives **9,010 predicted**, including
8,222 ocean samples. No material reached the water at +18 or +20 in either
sequence. The current global prediction uses the shallowest permitted
slope regardless of which material is delivered.

| Material | Raised at +18 | Raised at +20 | Raised at +22 | Ocean at +22 |
| --- | ---: | ---: | ---: | ---: |
| Waste (landfill) | 167 / 168 | 375 / 377 | 1,107 / 3,189 | 376 / 2,244 |
| Dirt | 201 / 204 | 423 / 428 | 5,042 / 4,882 | 3,767 / 3,645 |
| Loose rock | 92 / 96 | 169 / 186 | 318 / 318 | 0 / 0 |
| Slag | 99 / 101 | 197 / 214 | 362 / 359 | 0 / 0 |

Pairs show forward and reverse runs. At +22 the two landfill sequences
accepted 2,834 and 14,771 cumulative units of thickness before the source
stopped accepting material. The target alone does not determine the volume.
The simulator makes local probabilistic transfers. Thin layers over a
different mined product can resist movement, and diagonal neighbors are
sampled intermittently. These runs cannot isolate each mechanism's effect.

## Candidate slopes

Each slope is height lost per cardinal step. Larger values shorten the ray.
The labels apply to the material actually deposited. In ordinary play ATD
knows the set of permitted materials and may have to predict for several.

| Material | Current material slope | Best overlap | Cautious | Cautious +18 outside source |
| --- | ---: | ---: | ---: | ---: |
| Waste | 0.3402 | 0.6124 | 0.5444 | 227 |
| Dirt | 0.4404 | 0.5725 | 0.4844 | 283 |
| Loose rock | 0.6132 | 0.8585 | 0.7972 | 123 |
| Slag | 0.5999 | 0.8398 | 0.7198 | 139 |

Across the eight +18 observations the cautious candidates marked zero
ocean samples and missed 11 of 1,128 raised samples. At higher targets
the risks change. The best-overlap dirt slope missed 2,893 raised samples
across the shore series, including a rise of 11.08. The cautious dirt
slope still missed a rise of 6.94.

| Evaluation | Forecast | Mean overlap | Raised samples covered | Missed / raised |
| --- | --- | ---: | ---: | ---: |
| Flat repeat | Global permissions | 26.92% | 100% | 0 / 15,922 |
| Flat repeat | Actual material, current slope | 48.71% | 100% | 0 / 15,922 |
| Flat repeat | Best overlap | 81.48% | 93.51% | 1,034 / 15,922 |
| Flat repeat | Cautious | 72.78% | 99.67% | 52 / 15,922 |
| Shore | Global permissions | 6.99% | 100% | 0 / 19,203 |
| Shore | Actual material, current slope | 31.38% | 98.93% | 206 / 19,203 |
| Shore | Best overlap | 78.52% | 80.83% | 3,681 / 19,203 |
| Shore | Cautious | 57.70% | 97.26% | 527 / 19,203 |

These are single-material piles on one save, using the game's physics
directly. Treat the results as calibration evidence for this site. Mixed
loads, real truck sequencing, other cliff geometries and different
simulation seeds remain untested.

## How to reproduce

Use the [dedicated calibration build](../../tools/DisturbanceBenchmark/Calibration.targets)
with the game closed. It adds a console command that **changes real terrain**.
Use only disposable test sessions. The ordinary Debug build and the timing
lab both exclude this command.

```powershell
$target = (Resolve-Path tools/DisturbanceBenchmark/Calibration.targets).Path
dotnet build AutoTerrainDesignations.sln -c Debug "-p:CustomAfterMicrosoftCommonTargets=$target"
```

For each batch 0 through 7, load a fresh copy of Golden Peak test,
`Save 2026-12-07, 21-35-31`, paused at tick 2,321. Wait for initialization.
Run `atd_fill_calibration 0 discard` with that batch number and check
for `Calibration done` with five sites. Reload without saving, even between
batches on the same map. Close without saving after the final batch and
restore ordinary Debug with `dotnet build AutoTerrainDesignations.sln -c Debug`.

[Calibration.cs](../../tools/DisturbanceBenchmark/Calibration.cs) runs the
combined overlay projector on a detached 4×4 Dumping cell. It varies only the
captured slope at that origin. The global control uses the save's allowed
products. The material control uses the actual loose material with ATD's
existing 0.9 conservatism and two-thirds conversion. The sweep scales that
material slope from 1.0 to 3.2 in steps of 0.1. All predictions for a pile
use its undisturbed terrain. The pathfinder and its settings are unchanged.

Each pass offers one unit of thickness per vertex on the 5×5 source through
`DumpMaterialUpToHeight`, subtracts unused thickness and lets terrain physics
settle. A stage finishes when no vertex accepts more. Each higher target
builds on the preceding pile. The simulation stays paused so there is no
weathering, truck scheduling or other work. The probe counts any positive
net rise from the original terrain and compares matching coordinates outside
all 25 source vertices. Ocean counts use the original water classification.
The measurement windows extend 44 tiles from flat centers and 190 at the
shore. The probe checks the boundary and rejects incomplete settlement.

The four flat origins were (1344, 384), (1536, 396), (1152, 432) and
(324, 444). Each had a 45×45 level patch. Each material rotated through
all four locations in each half of the experiment. Flat rises were 2, 4,
6 and 8. Batches 0–3 used row order. Batches 4–7 reversed vertex order.
The shore at (348, 244) started at 14. The first sequence went directly
to 18, then 20 and 22. The second started at 16 before those same three
targets. Differences between the two shore sequences can reflect both the
initial stage and deposit order. They are paired observations on one map.

### Rescore the recorded runs

```powershell
python tools/DisturbanceBenchmark/calibration.py docs/test/fill-calibration-runs.txt
```

The [raw observations](fill-calibration-runs.txt) keep only the
`CalRow` records. The script also accepts a complete game log. Columns are
batch, site (0 is shore), origin x and y, ground, material, minimum and
maximum collapse differences, original material slope, rise, productive
passes this stage, cumulative thickness, raised samples, maximum axis
distance from center and raised ocean samples. Each appended group gives
the predictor, raw count, count outside the source, misses, largest missed
height increase and predicted ocean count. For example, x13 multiplies the
material slope by 1.3.

Choose the best mean intersection over union on the first 64 flat
observations, giving every height and site equal weight. The cautious
alternative requires at least 99% pooled recall on those same observations.
This is an experimental comparison threshold. Neither selection uses the
64 reverse-order flat observations or the 28 shoreline observations.
Recall counts every raised sample across stages, including repeat visits
to the same coordinate. A high pooled score can hide a deep local miss.
