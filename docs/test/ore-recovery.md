# Live ore recovery after contour tightening

Captain of Industry 0.8.9 build 638, ATD 0.15.3 development build, 2026-12-21.
You Shall Not Pass, `YSNP Run 1`, `Save 2026-12-15, 19-29-51`.
The measurement build has timestamp `2026-12-21 22:28:45`.
Local game log `26-12-21_22-29-00_5934.log`.

**The omitted squares contained less than 0.553 cubic tiles of copper after
mining at Off.** Changes in the surrounding banks had a much larger effect
on total yield. In the 96 × 96 Off test, more than 99.8% of the difference
between plans came from outside the scan. Restoring all 20 squares after
the tightened cut recovered at most 0.375 more copper, at a cost of about
9,000 more rock and dirt.

## Copper excavation results

All volumes are cubic tiles. Forward and reverse indicate the order of
visiting excavation points in each sweep. Each row compares two fresh
loads of the same paused save. Waste includes rock and dirt.

| Scan | Order | Squares | Original copper | Tightened copper | Change | Waste saved | Waste reduction |
|---|---|---:|---:|---:|---:|---:|---:|
| 96 × 96 Off | Forward | 190 → 170 | 93,282.10 | 92,807.85 | −0.51% | 8,950.29 | 12.78% |
| 96 × 96 Off | Reverse | 190 → 170 | 92,793.70 | 92,466.13 | −0.35% | 9,434.75 | 13.48% |
| 96 × 96 Med | Forward | 159 → 150 | 71,895.89 | 71,070.58 | −1.15% | 3,875.74 | 9.68% |
| 96 × 96 Med | Reverse | 159 → 150 | 72,675.84 | 70,801.25 | −2.58% | 3,565.14 | 8.88% |
| 40 × 40 Off | Forward | 45 → 44 | 18,588.42 | 18,508.78 | −0.43% | 563.57 | 2.51% |
| 40 × 40 Off | Reverse | 45 → 44 | 18,554.72 | 18,632.17 | +0.42% | 801.76 | 3.54% |

## Where the copper remained

The two middle columns compare final underground inventories, tightened
minus original. A positive value means the tightened plan left more copper
in that area. The other columns describe the tightened run itself. Locations
are measured after settlement. Material can move across boundaries, so
these are net changes in stock and cannot identify the origin of each load.

| Scan | Order | Left in omitted squares | Extra inside scan | Extra outside scan | Copper from cleanup | Waste from cleanup |
|---|---|---:|---:|---:|---:|---:|
| 96 × 96 Off | Forward | 0 | 0.399 | 473.854 | 0.033 | 8,994.52 |
| 96 × 96 Off | Reverse | 0.235 | 0.491 | 327.081 | 0.375 | 9,002.23 |
| 96 × 96 Med | Forward | 13.321 | 8.325 | 816.988 | 26.746 | 3,826.74 |
| 96 × 96 Med | Reverse | 8.130 | 18.217 | 1,856.372 | 12.221 | 2,304.82 |
| 40 × 40 Off | Forward | 0 | 0 | 79.646 | 9.953 | 736.58 |
| 40 × 40 Off | Reverse | 0.553 | 0.553 | −78.003 | 1.944 | 605.06 |

The 20 omitted Off squares originally held 1,229.801 copper. In reverse
order two points retained traces of 0.083 and 0.152. The single omitted
square at (792, 1112) in the smaller test held 6.372 and retained 0.553
in reverse order. A trace can be a large fraction of a thin seam. Even
the largest Off trace fell below the game's minimum resource bar thickness
of one tile at a sampled point (`TerrainResourcesProvider.SelectResourceBars`).
This comparison uses the game's display rule. It does not measure rendered
residue.

The nine omitted Med squares originally held 1,473.361 copper. The largest
residual fraction of an individual square was 3.06% forward and 1.70%
reverse, both at (784, 1116), within the local 5% allowance. The difference
in total yield exceeded the 0.25% mine-wide forecast limit in both runs.
The largest net difference inside the scan was only 18.217 cubic tiles.
The additional material pulled in from outside the scan is sensitive to
excavation order. Even the original Med plan varied by 780 copper between
orders.

**Interpretation.** These cases support the sub-bar tolerance at Off for
the omitted squares. They give no guarantee of identical total ore yield.
The planner checks forecasts against a reference plan, including predicted
bank movement. Live slides drew different amounts from outside the scan
even when all original squares were eventually mined. Treat the results
as evidence for this deposit and these excavation sequences. The New
Haven checks below cover shallower and steeper banks.

All 12 excavations and six cleanup passes finished with zero discrepancy
between mined volume and inventory change for copper and for waste. A
separate sum of the changed-column files matched each copper total. The
furthest observed height change was 122 tiles from the center along either
axis. The original 96-tile measurement radius was insufficient. The final
test used a 256-tile radius. The save hash matched after every run.

## New Haven

The [New Haven save](../../tools/AccessV2FixtureRunner/worlds.csv) is
`ATD test 2`, `26-12-16_19-08-autosave-paused`. The two angles below
are the arctangents of the slopes ATD used for intact and disrupted
material. They describe the forecast inputs. A real bank contains several
materials and can settle at a different slope.

| Target | Center | Side | Layers | Intact | Loose |
|---|---|---:|---:|---:|---:|
| Sand | (1784, 2328) | 96 | 15 | 28.7° | 25.3° |
| Iron | (1464, 1768) | 96 | 20 | 56.9° | 31.5° |
| Uranium | (2200, 2360) | 96 | 14 | 62.2° | 31.5° |
| Dirt | (1464, 1768) | 64 | 20 | 23.8° | 23.8° |
| Rock | (1464, 1768) | 64 | 20 | 56.9° | 31.5° |

Dirt angles refer to bare dirt. Grass and forest cover also yield Dirt and
can have different slopes. Each pair starts from two fresh loads. All
volumes use cubic tiles. **Extra inside** is the additional target stock
left in the scan rectangle after tightening. **Extra rim** measures that
difference in just the omitted 4 × 4 squares. A positive value means the
original plan recovered more there. **Cleanup** is the extra target mined
by restoring the omitted squares. It can include fresh bank movement.

| Target | Order | Squares | Original yield | Tightened yield | Waste saved | Extra inside | Extra rim | Cleanup |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Sand Off | Forward | 576 → 572 | 208,318.28 | 207,249.79 | 8.99% | 0.000 | 0.000 | 0.000 |
| Sand Off | Reverse | 576 → 572 | 208,345.11 | 207,890.84 | 3.32% | 0.000 | 0.000 | 20.398 |
| Sand Med | Forward | 571 → 568 | 205,887.63 | 205,602.90 | -1.39% | -0.127 | 0.000 | 0.121 |
| Sand Med | Reverse | 571 → 568 | 205,236.22 | 205,783.01 | 3.18% | -0.283 | 0.000 | 0.000 |
| Iron Off | Forward | 391 → 370 | 125,370.69 | 125,826.27 | 7.23% | 1.241 | 1.234 | 1.234 |
| Iron Off | Reverse | 391 → 370 | 126,482.38 | 125,958.44 | 8.28% | 3.438 | 3.429 | 6.166 |
| Uranium Off | Forward | 392 → 387 | 73,357.63 | 73,098.06 | 2.09% | -0.028 | 0.000 | 0.000 |
| Uranium Off | Reverse | 392 → 387 | 73,195.23 | 73,418.43 | 2.02% | -0.119 | 0.000 | 0.000 |
| Rock Off | Forward | 254 → 252 | 17,532.31 | 17,485.85 | 1.07% | 0.000 | 0.000 | 0.000 |
| Rock Off | Reverse | 254 → 252 | 17,464.87 | 17,520.49 | -0.60% | 0.000 | 0.000 | 0.000 |

**Sand** had no target left above bedrock in the omitted squares in
either order at Off or Med. At Off the entire difference in total yield
came from outside the scan. At Med both plans recovered essentially the
same amount within the scan, but the sign of the waste saving changed
with the sweep order.

**Iron** saved over 4,400 cubic tiles of waste in both directions. The
largest amount left at a single point in the omitted squares was 0.639
forward and 1.300 reverse. The latter was at (1455, 1788). It exceeds the
one-tile thickness test. The standard bar renderer samples coordinates
(2, 2) modulo 8, so it skips that point. This does not tell us whether
players could see the material on the terrain. Restoring all 21 squares
brought in 1.23 to 6.17 iron at the cost of 4,726 to 5,518 more waste.

**Dirt** had the same footprint before and after tightening. One
excavation per quality recovered 17,620.20 Dirt from 256 squares at Off
and 12,903.63 from 104 at Med. The control did not need a separate run.

**Uranium** had the steepest intact bank. All five omitted squares
together still contained 587.54 cubic tiles in each run, including layers
beneath the mine floor. Inventory matched the control at every point in
those squares. Cleanup recovered no additional uranium in either order.
The difference in total yield switched sign with the sweep direction.

**Rock** stopped at or above the first bedrock surface at all 25 points
per designation. No direct scoop extracted bedrock. The game can still
turn underlying bedrock into loose rock during disruption and settlement.
The Off plans extracted the same net amount of Rock inside the scan.
Restoring both omitted squares recovered no additional Rock. Predicted
Dirt savings were only 3.70 cubic tiles at the normal slope, and the
observed savings changed sign with excavation order. At Med both plans
had 78 squares. The run recovered 15,063.65 Rock.

**Recommendation.** Keep the quality thresholds for now. At Off there
was no additional target left in the omitted sand, uranium or Rock
squares. Iron left a small measurable trace. Most of the variation in
total yield came from outside the scan. The least reliable outcome was
the sign of small waste savings. A future experiment could compare a
minimum predicted waste saving against repeated controls before changing
how much ore loss each quality permits. This sample covers one site per
material and two sweep orders. Only sand has paired Med results here.

### Measurement checks

The retained New Haven results cover 23 excavations and 10 cleanup passes.
All fulfilled their designations. Inventory changes matched excavation
totals for the target and waste. A separate sum over the per-column CSVs
matched the target totals. The greatest height change distance along
either axis was 81 tiles. Save checksums matched after each run.

Sand, iron and Dirt used build `2026-12-21 22:52:18`, local log
`26-12-21_22-53-01_4609.log`. That probe measured inventory down to the
first bedrock layer. Its uranium control failed by 15.363 cubic tiles of
uranium and 39.970 of waste. Finite bedrock seams can sit above other
layers. After a seam changes, those layers can enter the measured stock
without crossing the boundary of the test area.

Uranium and Rock used build `2026-12-21 23:06:31`, local log
`26-12-21_23-06-49_9709.log`. This build counts all stored layers for
inventory. The uranium control reproduced the original excavation totals
and balanced exactly. The new Rock floor stops at the first bedrock
surface even when more material lies below. The table excludes the
failed uranium control and superseded Rock plans.

## Resources below finite bedrock

The 14-layer uranium test above cannot reach the buried seam at
(2159, 2380). For a deeper test, run the same New Haven save with
`-Site buried -Side 8 -Quality 0` and modes 1 and 3. The four squares
centered at (2160, 2380) use a 40-layer limit. The check uses the same
column counter as Ore composition and the actual placed target height.

On 2026-12-21, build `23:27:01`, log `26-12-21_23-27-22_1094.log`, the
target at (2159, 2380) was −16 in both orders. The column held a trace
of uranium at the surface and more than 12 tiles of uranium below a
0.214844-tile bedrock seam. The estimated direct uranium volume was
12.258789 cubic tiles. Both runs left zero uranium in that column.
After settlement, the net uranium removed from the 8 × 8 rectangle
was 778.771 forward and 779.579 reverse. Including the surrounding
banks, the runs recovered 6,479.065 and 6,527.735 respectively. The
game's excavation totals matched the independent inventory changes.

## Method

The [recovery probe](../../tools/DisturbanceBenchmark/Recovery.cs) runs inside
Captain of Industry. It places real mining designations on a fresh load of
one of the [reference saves](../../tools/AccessV2FixtureRunner/worlds.csv).
It resolves the selected product through the normal scan filter and
verifies that Mixed excludes both Dirt and Rock.
The runner checks the source save's SHA-256 before and after each run,
the loaded mod timestamp, the session change, the game ID and the paused
tick. Only the dedicated test build includes the command.

The control uses the safe plan immediately before contour tightening.
The treatment uses the complete planner. Both use flattening strength 5,
one lane and no access ramp. Copper uses (808, 1112) with a 22-layer limit.
Each square contributes 25 target points. Shared points are excavated once
per sweep. A sweep removes up to one tile of the uppermost material at
each unfinished point using the game's mining and disruption functions.
The game then runs terrain physics until no collapse work remains. Stop
only when a full sweep mines nothing and every designation is fulfilled.

Count material at the point of excavation. Check the totals against the
decrease in underground inventory in a 513 × 513 area around the scan
center. Count every stored layer, including finite bedrock seams and
material below them. The game appends a synthetic bottom layer and
can convert some of it into loose rock. Add the drop in its top elevation
to the Rock balance. Only unselected Rock and Dirt count as waste.
In an explicit Rock run, check every placed target against the first
bedrock layer and reject direct extraction of bedrock.
Exclude above-ground debris. The probe rejects a discrepancy over
0.01 cubic tiles or movement reaching the outer three rows or columns.
After recording the tightened result, add back the omitted squares and work the whole
plan to completion again. The additional yield measures what a cleanup
pass could still recover. It can differ from the difference between
separate runs because landslides depend on excavation order.

The test isolates terrain physics. It supplies unlimited hauling and
uses a regular sweep in place of vehicle dispatch, travel and shovel
scheduling. It measures raw terrain volume before conversion to product
units. The world stays paused at tick 763807 on YSNP or 224779 on New Haven.

## Reproduction

Close the game first. Use a disposable session only. Each test discards
unsaved changes. Never save the excavated world.

```powershell
$target = (Resolve-Path tools/DisturbanceBenchmark/Recovery.targets).Path
dotnet build AutoTerrainDesignations.sln -c Debug -p:EnableReplayLab=true "-p:CustomAfterMicrosoftCommonTargets=$target"
$controller = '../CoI_KaysersWorkspace/tools/coi-game.ps1'
$session = Join-Path (Get-Location) '.scratch/recovery-session'
$game = & $controller -Action Start -SessionDirectory $session | ConvertFrom-Json
# Wait for "Game was initialized in" before the first load.
foreach ($mode in 0,1) {
    ./tools/DisturbanceBenchmark/Test-Recovery.ps1 -SessionDirectory $session -TestProcessId $game.processId -Side 96 -Quality 0 -Mode $mode
}
& $controller -Action Stop -SessionDirectory $session
dotnet build AutoTerrainDesignations.sln -c Debug
dotnet build AutoTerrainDesignations.csproj -c Debug -p:EnableReplayLab=true -p:SkipModDeployment=true -t:Rebuild
```

Each pair uses a separate fresh load for each mode. The game log
records the `RecoveryRow` and `RecoveryFloor` totals. Files in
`artifacts/regression/recovery/` use the filename
`<site>-<side>-<quality>-<mode>-<phase>.csv`. Copper omits the site prefix.
Sum `initial - remaining` over rows with `zone=True` to get net target
volume removed from within the tower rectangle. For Rock, include
`bedrockChange` in that sum. For each pair, subtract the
tightened result from the original to get the in-zone difference. Unchanged
columns contribute zero. Use `rim=True` to group the 4 × 4 source columns
of omitted designations. `RecoveryRow.rim` also counts unchanged columns.

Modes 0 and 1 run the original and tightened plans. Modes 2 and 3
reverse the sweep order for the same pair. Quality 0 is Off and 2 is Med.
Use side 40 at Off for the smaller copper case. The runner defaults to
copper. For New Haven, add `-Site sand`, `-Site iron` or `-Site uranium`
with side 96. Use side 64 with `-Site rock` or `-Site dirt`.
All five sites support Off. Sand, Dirt and Rock also support Med.
When the two footprints match, one mode suffices and there is no cleanup.
