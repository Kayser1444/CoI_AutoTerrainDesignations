# ATD gameplay regression checks

## Removability review for new additions

Before checking the candidate, compare it with the last public ATD tag.
Include uncommitted additions and changes to embedded AutoHelpers code.
If nothing new was added, skip this review. No extra game session is required.

1. For each new feature or registration, trace what vanilla can serialize,
   including indirect references in unlock lists, managers, queues and events.
   Check what remains when ATD is absent. Fix any dependency before packaging.
2. Cover every new unsafe identifier in `src/ATD.DebugSaveScanner.cs`.
   Notification IDs in `AtdNotifications.s_protoIds` and types under
   `AutoTerrainDesignations.` are already covered. Register other distinctive
   world-data signatures in `WorldSignatures()`. Keep legitimate mod metadata
   and configuration out of scope. For a new encoding, extend the matcher.
3. If coverage changes, check the new signature against a sample containing it
   and a clean control. Summarize findings and coverage in the release handoff.
   For additions with no saved footprint, explain why no signature is needed.

## Standard ATD release checks

Before the release-preparation commit, check the candidate once. Reuse a
full pass when `pwsh -NoProfile -File ./tools/test-release.ps1 -Verify`
succeeds. Otherwise run the following from the installed ATD checkout
in PowerShell 7.

```powershell
pwsh -NoProfile -File ./tools/test-release.ps1
```

The VS Code test task **Check AutoTerrainDesignations release (offline and
in game)** runs the same command.

Allow about 15–20 minutes. Close Captain of Industry first. Sign in to Steam.
The launcher opens the pinned Dragontail save before the suite loads each
scenario from scratch. Use the desktop session with the local game,
.NET 8, the sibling `CoI_KaysersWorkspace` and the [private inputs](#private-inputs).
For another game installation, set `CAPTAIN_INDUSTRY_MANAGED_PATH` to its
`Captain of Industry_Data/Managed` folder for both testing and packaging.

The command builds the Debug Replay Lab, runs every terrain case and the
embedded fixture groups, then uses that same assembly in a new managed game.
It loads nine scenarios from six pinned saves. These cover four live mine
routes, both dumping priority tests, sorter routes, the overlapping towers,
the saved plot, new ramp placement and **both** deep completion sequences.
The final [access test](access-warning-geonik.md) starts a separate process
on the pinned ATD-Access-Lab/Baseline copy. It checks active excavators,
the stall delay, progress, OFF and reactivation, then clicks the inspector
controls. It writes a uniquely named Muted-cluster save in that lab world,
checks the scanner result and restarts to verify suppression and unmute.
The report records both logs and the output path and hash. The controller
discards the final unmute, restores the prior DLLs and rechecks all six save hashes. It refuses to use
an existing game. Keep other builds and game sessions closed during the run.

Review `artifacts/regression/release/latest.json`. Its `run` directory holds
the per-run report, terrain measurements, embedded fixture output and managed
session record. The report also identifies the game log. Keep these private.
Report the offline and live outcomes separately in the release handoff.

- **FAIL** or an incomplete run blocks packaging and publication. Check the
  reported stage and log. Correct the regression or restore the pinned inputs.
- **REVIEW** also blocks release, even when the path still works. Inspect the
  offline `detail` and live `reviews` fields. Follow [Reviewing changes](#reviewing-changes),
  document the reason for an intentional change in the preparation commit,
  and rerun the full command. The command never rewrites expectations.
- **PASS** lets the ordinary release workflow continue. Keep the existing
  preparation commit, push, package and ZIP verification order. The Replay
  Lab is for testing only. The package uses the ordinary Release build.

Release packaging checks the latest complete pass before building and again
before archiving any ZIP. The check covers ATD and linked helper code, build
and test inputs, game assemblies, configuration, translations and manifest.
A new attempt supersedes the last pass immediately. A candidate change
requires another full run. Commits and the private changelog status change
do not invalidate the run. After packaging and before handoff or upload,
verify the actual ZIP with the read-only command below. It checks the
candidate and compares the filename and SHA-256 with the private record in
`artifacts/regression/package.json`. It never launches the game. If only the
ZIP changed, locate the verified file or repackage the same passing candidate.

```powershell
pwsh -NoProfile -File ./tools/test-release.ps1 -Verify -ZipPath "<actual ZIP path>"
```

The individual commands below are for diagnosis. Running a subset does
not qualify a release.

## Reduced offline run

```powershell
pwsh -NoProfile -File ./tools/test-release.ps1 -OfflineOnly
```

This runs all terrain cases and embedded fixtures, checks the Release ZIP
in memory and runs the fixtures available in the staged Release DLL.
It skips the game and saves. Results go to
`artifacts/regression/release/offline/latest.json`. The full release report
and existing ZIPs stay untouched. Normally only a full pass qualifies for
`-Verify`.

The maintainer waived the eight live scenarios for the 0.15.1 dependency
hotfix only. For that version, `-Verify` can read the specifically approved
copy at `artifacts/regression/release/offline/0.15.1-approved.json`.
It still checks the candidate fingerprint, every terrain result, the embedded
fixtures and the Release package checks. A subsequent offline run leaves
this copy alone. Other versions still require the full report.

For just the packaging check, run
`pwsh -NoProfile -File ./build.ps1 -Configuration Release -CheckPackage`.
This builds without deploying, stages files under `artifacts/package-check`
and checks the same archive layout used for release. The checks require
Harmony, Json.NET and ATD in manifest load order. They compare the Json.NET
DLL and MIT notice to the restored NuGet files and every ZIP entry to its
build input. A game-provided DLL can have the same assembly version.

## Offline terrain

From the ATD root in PowerShell 7, with the local game assemblies and .NET 8
runtime installed, run

```powershell
.\tools\AccessV2FixtureRunner\test-terrain.ps1
```

This builds the Debug Replay Lab and runner without deploying the mod. Use
`-SkipBuild` to repeat with existing binaries, `-Case nh-edge,dt-gold` for a
subset, or `-Inputs <directory>` for another copy of the private snapshots.
Each process gets one case, a 24-second search budget and a 45-second outer
limit. Build time is separate. Reports in `artifacts/regression/results`
include the DLL and Mafi.Core hashes, inputs, observations and timings.

| Result | Meaning |
| --- | --- |
| FAIL | Input missing or changed, timeout, no mine for the original recipe, unreachable destination, invalid plan, no sloped work, missing yield measurements, incomplete projection or a case minimum missed. The script fails after reporting all cases. |
| REVIEW | Mine size, maximum cut, work count, ramp count, cost, yield or target inventory changed. Inspect the delta before release. |
| PASS | All invariants hold and the recorded measurements match. A path can turn in different places and still pass. |

[Terrain recipes](../../tools/AccessV2FixtureRunner/terrain.csv) use a square
mining zone centered at x,y. Side is in tiles. Depth limits layers before
smoothing. Quality selects ATD's built-in ore thresholds, from 0 through 4.
Width 1 uses the T1 pathability sample and width 2 uses T3. The destination
is a fixed surface tile. The 20 cases use nine New Haven samples, seven
Dragontail Isle samples and four You Shall Not Pass samples. Some zones sample
different parts of one deposit. They include thin copper in rock, rich coal,
a shallow broad sand cut and a deep gold pit.

Run `./tools/AccessV2FixtureRunner/test-terrain.ps1 -Case nh-iron,ys-coal`
from PowerShell for the two mine floor checks. Each replays the same scan
at all 11 bottom flattening settings and checks the corners after
slope and safety adjustments. The footprint must stay fixed before the
collapse check. The final plan may drop outer squares as the floor changes,
but every retained corner must keep its original elevation. Strengths
0–9 must retain three ordered elevations from the deep end through the
slope to the rim. New Haven iron must rise at least four levels and You
Shall Not Pass coal at least eleven. At 10 every corner must be at −4 for
iron or +35 for coal. A collapsed or inverted slope fails even if the
maximum cut and access route still pass. Only the default strength goes
through the access search.

Run `./tools/AccessV2FixtureRunner/test-terrain.ps1 -Case ys-copper` for the
collapse check. Staged tower capture must match planning from the full
terrain sample. Compare the final cut with the same plan before trimming,
including landslides in both. Off must save at least 400 cubic tiles of
rock and dirt at 40 × 40 and 9,000 at 96 × 96 with zero predicted copper
loss. At 96 × 96, Med must save at least 2,900 with at most 9 cubic tiles
of copper lost. All checks run at normal and 25% steeper slopes. The
40 × 40 Off case now needs 44 mine squares instead of 45, with the same
maximum cut, ramp count and route cost.
The embedded fixtures also check a thin seam in one outer column, missing
terrain, separate product limits, cumulative losses, the 5:1 minimum
waste saving, a newly exposed slope near a building and one- and two-lane
corridors.

The same paired projection check runs on three 96 × 96 New Haven scans.
Both slope models must meet these limits in cubic tiles. Run the named
case with `-Case` to repeat one check.

| Terrain | Layers | Ore quality | Minimum waste saved | Maximum target loss |
|---|---:|---|---:|---:|
| `nh-sand` | 15 | Off | 700 | 0 |
| `nh-sand` | 15 | Med | 200 | 1 |
| `nh-iron` | 20 | Off | 3,900 | 0 |
| `nh-uranium` | 14 | Off | 750 | 0 |

The `nh-uranium` and `dt-quartz` cases check the ore scan before
smoothing. At (2160, 2380) a 14-layer limit reaches the shallow uranium
at +23 and no coal. A 40-layer limit must reach −16 for both products.
At (644, 1184) in Dragontail Isle, increasing the limit from 40 to 60
must move the quartz target from +28 to −15. Embedded tests cover
multiple bedrock seams, Mixed, both depth limits, the quality denominator,
spike filtering and the contour recovery budget. The [live buried
uranium test](ore-recovery.md#resources-below-finite-bedrock) also checks
the inspector's estimate at (2159, 2380).

The iron capture also exercises separate 64 × 64 Dirt and Rock scans.
At Off and Med they should cover 256 and 104 squares for Dirt, 252 and
78 for Rock. Check all 25 target points per Rock square against the
captured bedrock. Embedded fixtures check explicit selection, exclusion
from Mixed, soil over ordinary rock, bedrock-only columns, both depth
limits, fractional bedrock under shared and outer edges, staged capture
without ocean protection, floor slopes, full flattening and waste accounting.

For the separate [live recovery experiments](ore-recovery.md), compare
the ore left in omitted squares with changes in the surrounding banks after
the game settles each cut. The offline checks above measure predictions.

The offline New Haven iron case also runs a 64 × 64 scan at Max quality,
30 layers and absolute elevation 0. AUTO must give a five-tile-wide excavator
a two-lane mine corridor and a validated route to (1388, 1768). Each recipe
checks the corridor width against the route width. The embedded mining
fixtures cover iron entirely below the limit, partially cut seams, exactly
75% purity, competing depth limits and the unrestricted control. The manual
ramp checks require a reachable entrance for every remaining island and
matching heights at both ends of each shared edge.

With the 0.14.1 geometry code and strength 5, these checks failed with
three identical elevations on each deposit (−3 for iron and +45 for coal).
The local smoothing algorithm produced −4, −1, +2 on iron and +36, +41,
+49 on coal at those same corners.

The harness loads 193 × 193 terrain columns per case with layer thicknesses,
ocean, building footprints and both native navigation masks. It runs
`MiningPlanner` including safety checks, feeds the resulting corner profiles
to the hybrid search and stops at its first feasible offer. It materializes
that route again in a fresh workspace, checks the destination and requires
sloped designations. Starting at the lowest planned centers, it follows
shared mine edges until it finds an adjoining access designation with matching
corner heights. A route serving only a separate higher patch fails. The
second materialization must match the first one **within that run**.
There is no stored reference path.

The fixture supplies the zone, synthetic tower approach, clearance and policy.
It bypasses tower UI, arbitrary polygon capture, the live worker queue, prop
cleanup and native mining batch placement. Both the offline and paused-world
mine tests ask for one route from the scanned work. They do not prove access
to every disconnected cluster or vehicle travel from the deepest point.
Use the separate [mining lab](mining-worker-laboratory.md) for exact geometry,
cancellation and placement checks.

### Offline yield checks

Each terrain replay also compares [yield baselines](../../tools/AccessV2FixtureRunner/terrain-yields.csv)
for **Off, Low, Med, High and Max**. There are 155 rows across 31 scans.
Each scan uses the capture's vehicle width, flattening strength 5 and the
normal material slopes. The measurements include direct excavation and
predicted landslides. Each source column counts once at its deepest cut.
Access construction is excluded.

| Percentage | Calculation |
|---|---|
| Ore recovery | Target volume recovered inside the scan and depth limit divided by the raw target volume there, before quality and safety filters. The depth limit starts at the lowest surface in each 4 × 4 square. |
| Excavation efficiency | Target volume divided by all excavated volume, including material drawn in from surrounding banks. |
| Waste reduction | Waste avoided by contour tightening divided by waste in the same scan at the same quality immediately before tightening. Both projections include landslides. |

Waste includes unselected rock, dirt and finite bedrock seams. Other ores
count toward excavation volume. Rock scans stop at the first bedrock layer.
All scans exclude the synthetic bottom. A quality setting can exclude the
entire deposit. In that case recovery is zero. A zero denominator gives
`NA` in the CSV and `null` in the JSON report. Retaining a mine with
unchanged nonzero waste gives 0% waste reduction.

The 20 standard scans use the original recipes. Five 96 × 96 scans cover
`nh-iron` (20 layers), `nh-sand` (15), `nh-uranium` (14), `ys-copper` (22)
and `dt-bauxite` (30). The bauxite scan exercises waste reduction at
every quality. New Haven iron also supplies 64 × 64 Dirt and Rock scans
at 20 layers. Four further scans must contain target ore below bedrock.

| Capture | Target | Center | Side in tiles | Layers | Available volume | Below bedrock |
|---|---|---|---:|---:|---:|---:|
| `nh-uranium` | Uranium | 2160, 2380 | 8 | 40 | 779.5791 | 213.9854 |
| `nh-uranium` | Coal | 2162, 2382 | 4 | 40 | 25.7578 | 25.7578 |
| `dt-quartz` | Quartz | 646, 1186 | 4 | 60 | 41.9658 | 35.5732 |
| `dt-iron` | Iron | 3236, 1188 | 64 | 14 | 20952.4229 | 101.2217 |

Use `./tools/AccessV2FixtureRunner/test-terrain.ps1 -Case nh-uranium,dt-quartz,dt-iron`
to repeat all four buried scans. Inspect each case's `yields` in the JSON
report for the component volumes in cubic tiles. The runner compares
inventory and percentages to four decimal places. Changes in either
direction require review. Missing or duplicate quality rows fail the check.
Only update the affected yield rows after checking the cause. See the
[live recovery tests](ore-recovery.md) for settlement and sweep order effects.

## Reviewing changes

[Expected measurements](../../tools/AccessV2FixtureRunner/terrain-expected.csv)
are separate from the input recipes. `mine` counts ore designations, `cut`
measures the largest rounded surface-to-target drop, `work` counts generated
access designations and `ramps` counts the sloped subset. The lower bounds are
initial, deliberately loose regression limits. For a review, reproduce the
same case with the previous and candidate DLLs, examine the report and use
the live fixture for surprising changes. Update only the affected reference
values after confirming the change was intentional. Review limits separately.
Never refresh a checksum to make a failed test green without validating the
new capture.

The corridor change affects one yield reference, `ys-copper` wide at Off.
The two outlying patches contain 2.326 and 0.696 cubic tiles of copper,
with gaps of four squares and one square respectively. Leaving them
separate keeps predicted recovery within the scan at 100%. The old and
new replays predict 157,370 and 142,476 cubic tiles excavated, including
64,905 and 60,250 of waste. Less copper is drawn in from beyond the scan
limits, so efficiency falls from 58.7563% to 57.7120%. Contour tightening
saves 13.3492% of waste compared with 12.3995% previously. No input,
recovery expectation or acceptance limit changed.

For 0.15.2, an independent count of ore and waste within the allowed cut
explained the three mine counts below the old minimums. In New Haven copper,
37 of the previous 97 cells had no reachable copper and 31 more missed the
threshold, leaving 29. Dragontail gold had 35 cells with no reachable gold
and 18 below threshold, leaving 34 of 87. In Dragontail coal, 105 of 196
passed the raw thresholds and the final plan retained 88. The new minimums
are 20, 25 and 70 respectively. All 20 input hashes, destinations, minimum
cuts and minimum ramp counts are unchanged.

The Dragontail gold route initially reported 6315.66 on Unity Mono and
6315.65 on .NET with the same captured input. The report now rounds the
float cost once at double precision before formatting. Both runtimes
reported 6315.65 on replay. The search and comparison thresholds are unchanged.

For a live warning check, use a paused, disposable New Haven save, tower
42 and T1 clearance. Enroll the tower in access monitoring and record the
baseline count. No failed ramp attempt is needed.

1. Add Mining at (1112, 1484), two levels below the lower of the ground
   heights there and at (1112, 1488). The count should increase by one.
2. Add flat Leveling one level higher at (1112, 1488). The mismatched
   edge must leave the count unchanged. Replace it with a slope starting
   at the mine's height and rising one level toward positive Y. The count
   should return to baseline. Removing and replacing the slope should
   raise and lower it again, including while paused.
3. Wait for the affected tower reviews to finish after each edit. Check
   that there is exactly one blocked-work alert for a nonzero count and
   none at zero. In a world with several blocked clusters, click through
   the full count and verify a distinct focus and outline each time.
4. Purge notifications through the save hook and verify that no ATD
   notification remains. Restoring should recreate the current count
   once. Remove the test work and close the test session without saving.

The offline mining fixtures cover isolated single squares, both corners
of a shared edge, approaches separated by ordinary ground, overlapping
tower areas and the loss of the only reachable entrance. The New Haven
fixture also covers a ramp where the only reachable point on the live
bank is one tile diagonally from the first valid finished center.

The projected mining fixtures check boulders that cross a designation
edge, unrelated props, overlapping structures, unfinished corners at
different bucket ranges and a narrow tip on a wide T3 floor. The tip can
be mined from the side without opening a driving route to the next square.
The tree checks compare cuts of 0.25 and 0.5 levels below planting height
at the trunk, including an overlapping permanent obstacle. The ground
checks cover an enclosed ten-tile pocket beside a tower, two equally near
open approaches, diagonal contact and a mine with no alternative start.

The warning fixtures replay the two-square spur at tower 31793 with
assigned T2 and T3 excavators, a mixed fleet and no assignments. T2
can drive onto the spur. T3 needs an extra square at (1100, 736) to
reach the end. The tower 14419 fixture checks three consecutive diagonal
cuts in reverse input order. Each needs a matching corner and a bank
within digging range. Missing access, a short bucket, a wall, a fully
submerged square or unfinished dumping must interrupt the chain. Check
that a slide at the target or a neighboring cut can close the approach
even if the standing position stays level. A finished neighbor cannot
start a new slide. A retaining wall can protect the bank, and a route to
the opposite bank can let the excavator finish the last cut.

For a live comparison, load the December 21 mine save from 21-07-24
(SHA-256 prefix `B50B36B4B315172B`) and keep it paused at tick 2354251.
Wait for all five watched towers to finish their first review. The count
starts at zero while reviews are pending. The initial 0.15.5 fixes
reduced the original 72 groups to five. After checking assigned vehicles
and the predicted bank, expect four. Tower 31793 retains one warning at
(1096, 732). Its neighbor at (1096, 736) is reachable from the side.
Towers 51, 6129 and 31612 report none. Tower 14419 keeps its T3 planning
setting, but the review uses its two assigned T2s. It reaches 1,057 of
1,060 pending squares, including (1408, 1756).

On a disposable paused copy, add the two connectors below in sequence.
Wait for the tower to finish reviewing each change. These counts were
verified with all the original orders still present.

| Tower 14419 | (1436, 1800) | (1440, 1804) | (1444, 1808) | Map warnings |
|---|---|---|---|---:|
| Loaded | Blocked | Blocked | Blocked | 4 |
| Add (1436, 1796) | Open | Blocked | Blocked | 3 |
| Also add (1440, 1800) | Open | Open | Open | 1 |

The last cut depends on the second cut exposing its corner. It needs no
connector of its own. Tower 31793 must stay blocked throughout.

#### Live diagonal excavation at tower 14419

An earlier check that used standing positions on the original bank
predicted all three cuts would finish. The following controlled test
on 0.8.9 build 639 exposed two stalls. Use a disposable copy
of the December 21 save. Keep the two assigned T2s (7559 and 14428),
four trucks, nearby dumping orders, the cut at (1432, 1796) and the three
diagonal mining squares below. Cancel the tower's other pending mining
orders (914 in this run). Provide three ordinary mining ramps at x=1432,
y=1784, 1788 and 1792, descending one level each from +1 to −2 as y
increases. Let vanilla select jobs, excavate the approach and haul the
material. Leave the terrain under the three targets untouched.

All three targets began with four red edges and zero fulfilled points.
Record the mining bitmap, job assignments, unreachable vehicle count and
actual material removal. Allow time for retries and slumping. Only after
the first target stalls, add its connector. Do the same for the second.

| Target origin | Before intervention | Mining connector | First 25/25 tick |
|---|---|---|---:|
| (1436, 1800) | 22/25, both T2s reported unreachable | (1436, 1796), flat −2 | 2370449 |
| (1440, 1804) | 22/25, both T2s reported unreachable | (1440, 1800), −2 to −1 as x increases | 2376434 |
| (1444, 1808) | Job assigned with only the shared corner fulfilled | None | 2380159 |

The first two connectors went in at ticks 2369407 and 2375875. The
first two cuts reopened three and two times respectively before settling.
At tick 2376512 the last cut had one assigned job, one fulfilled point
at (1444, 1808) and two red edges. Excavator 14428 dug from (1442, 1805)
and then drove around to (1451, 1811) to finish. All three remained
fulfilled through tick 2389783, just over 16 simulated minutes together.
The test demonstrates that diagonal readiness can lead to real work,
but a reachable bank before digging does not establish access to every
remaining point as the cut develops. The original full mine was not
simulated to completion.

#### Second warning-count comparison

Repeat with the December 23 save from 14-12-57 (SHA-256 prefix
`99BEF4D5BA23AE38`) at tick 2582665. The earlier review reproduced all
67 groups. Wait for six watched towers and check the counts below.
Expect two groups. Tower 31793 again reports (1096, 732), with
(1096, 736) accessible. Tower 14419 now has a T3 and a deeper turn.
It reaches 902 of 909 pending squares. The seven remaining squares
form one group starting at (1448, 1800). The closest attempted diagonal
from (1440, 1800) to (1444, 1804) leaves three points out of reach
after the bank settles, at (1448, 1807), (1447, 1808) and (1448, 1808).

On the paused test copy, adding one flat Mining square at (1444, 1796)
at level −4 opened the turn. All 910 squares then passed the review
and only the warning on tower 31793 remained. The offline fixture
repeats this check with the same target elevations on a uniform bank.
This tests projected access. The T3 was not run to completion.

| Tower | Before the 0.15.5 access fixes | After |
|---|---:|---:|
| 51 | 55 | 0 |
| 6129 | 5 | 0 |
| 14419 | 1 | 1 |
| 31612 | 1 | 0 |
| 31793 | 1 | 1 |
| 33624 | 4 | 0 |

#### Live T3 excavation at tower 14419

Use a disposable copy of the December 23 save on 0.8.9 build 639. Keep
both assigned T3s (38663 and 38823), the four assigned trucks and the
original mining squares listed here. Coordinates are designation origins.

| Y | X coordinates to keep |
|---:|---|
| 1792 | 1436, 1440 |
| 1796 | 1436, 1440 |
| 1800 | 1436, 1440, 1444, 1448 |
| 1804 | 1440, 1444, 1448 |
| 1808 | 1444, 1448 |
| 1812 | 1448, 1452 |

Remove the tower's other pending Mining orders (729 in this save).
Leave dumping orders alone. Feed the original turn with ordinary Mining
ramps at x=1436 and 1440, y=1772 to 1788 in steps of four, descending
one level per square from +1 to −4 as y increases. Keep the terrain,
job selection, excavation, slumping and truck pickup under game control.

Three of four trucks loaded with mixed material had no delivery job
at the start. In an unassisted run, repeated waits for trucks kept the
T3s on the approach through tick 2640105. In both comparison runs, from
tick 2586365, clear cargo only from a loaded truck assigned to this tower
after more than 140 consecutive ticks without a job. Never clear an
excavator's bucket. This isolates excavation access from delivery capacity.

- **Widen after a stall.** Six targets finished on the original turn.
  The last square at (1452, 1812) settled at 24/25. Material slid back
  onto (1455, 1816) after the bucket had cut it to −2. Both T3s reported
  the square unreachable. At tick 2600765 add the flat −4 square at
  (1444, 1796). It finished at 2601231. The last point was still 0.40
  levels above target at tick 2613725.
- **Widen from the start.** Restore the original save and include the
  same extra square before resuming the simulation. All seven targets
  started at 0/25. The square at (1452, 1812) reopened once.
  Excavator 38663 dug (1455, 1816) back down to −2 from (1448, 1809)
  at tick 2595040. All seven stayed complete together from 2595092
  through 2613445.

| Target origin | First 25/25 | Reopened | Last transition to 25/25 |
|---|---:|---:|---:|
| (1448, 1800) | 2593229 | 1 | 2594284 |
| (1444, 1804) | 2593430 | 0 | 2593430 |
| (1448, 1804) | 2594044 | 4 | 2594419 |
| (1444, 1808) | 2593890 | 7 | 2594208 |
| (1448, 1808) | 2594546 | 0 | 2594546 |
| (1448, 1812) | 2595084 | 1 | 2595092 |
| (1452, 1812) | 2595011 | 1 | 2595041 |

Use the completion flags and all 25 samples per designation. Allow for
retries and settling after the last scoop. The ticks record these runs
and can vary with job order. Early widening allowed completion in the
controlled run. A cleared warning alone cannot guarantee recovery of a
partially excavated mine.

#### Last-point access after a late widening

The late-widening replay on build 639 exposed a missed warning. Use the
same isolated tower and truck rule as above. Track the last unfinished
sample (1455, 1816) on the square at (1452, 1812). Wait for the tower's
reviewed revision to match its current revision before checking whether
the published alert includes this square. A map-wide count can include
unrelated work on other towers.

The T3 at (1448, 1809) targeted (1453, 1816). Its shovel also cut
(1455, 1816) down to −2. After material slid back onto that point,
the neighboring points were already finished. The nearest connected
stand in the pit was (1449, 1809), with a squared distance of 85.
The T3's direct reach is nine tiles, or 81 squared.

| Paused tick | Observations before the last-point fix |
|---:|---|
| 2596625 | Both T3s reported the last square unreachable at 24/25. ATD marked it accessible and omitted it from the alert. |
| 2602805 | The flat −4 square at (1444, 1796) was complete. Fresh navigation attempts failed for both T3s. ATD still omitted the square. |
| 2605785 | Adding (1452, 1808) opened a patch of valid T3 positions touching the approach only at a corner. The last sample was still unfinished. |
| 2609025 | Also adding (1452, 1804) connected that patch. T3 38663 targeted the point directly from (1453, 1813). |

Both original ATD reviews of the stall accepted (1460, 1809) on live
ground at +1. After the first widening, all 38 connected T3 positions
within nine tiles were at +1 or higher. For this dry −3 to −2 order,
vanilla filters navigation goals to vehicle surface heights strictly
between −5 and 0. None of the nine initial and four retry goals logged
for the remaining point passed T3 clearance. The ready-face check in
`RampAccessReview.CheckDigReach` accepted the upper bank using horizontal
reach and an unobstructed line. Checking goal heights alone also missed
the stall after the first lower addition. The projected floor crossed
from (1449, 1809) to (1450, 1810) while both cardinal neighbors were
impassable to a T3.

For the two extra Mining squares, use corner order NW, NE, SE, SW.
The profiles were (−4, −3, −2, −3) at (1452, 1808) and (−4, −3, −3, −4)
at (1452, 1804). All seven original squares stayed complete from tick
2606280 through 2618585. This run tested the two additions in sequence.

The offline mining fixtures exercise the initial and retry goals,
the exclusive height bounds, ocean exemption, full clearance, and the
disconnected patch. The [turn fixture](../../src/ATD.MiningFixtures.cs)
compares widening before excavation with widening after the stall at
24/25. A pending approach can still open the turn. Once it finishes,
the last point needs a reachable position on the live surface. The fixture
checks the combined alert after each repair, after completion and when a
slide reopens the point with the lower route cut off. The independent
warning at (1096, 732) on tower 31793 must remain throughout.

The 0.15.5 check found four groups on December 21 and two on December 23.
The December 21 connectors reduced the count to three and then one.
In the isolated December 23 replay, check the tower's blocked list and the combined
alert after each review finishes. An in-progress review can still show
the result for an earlier approach. The ticks below identify this run.

| Paused tick | Work completed near the turn | Last square | Combined alert |
|---:|---|---|---|
| 2597085 | Original turn | 24/25 | Includes (1452, 1812) |
| 2603165 | Also (1444, 1796) | 24/25 | Includes (1452, 1812) |
| 2606805 | Also (1452, 1808) | 24/25 | Includes (1452, 1812) |
| 2618785 | Also (1452, 1804) | 25/25 | Only tower 31793 remains |

Both T3s failed fresh navigation attempts after the late widening.
The game's unreachable count can briefly drop to one during a retry.
After adding (1452, 1804), T3 38823 dug (1455, 1816) directly from
(1453, 1813) and reached −2 at tick 2607270. All seven targets then
stayed complete for 11,515 consecutive ticks.

#### Tower 31612 and shared approaches

In the December 21 save the original start for tower 31612 at (878, 1341)
was in a ten-tile pocket.
The new start (870, 1349) reached 203,156 ground positions and both T3
excavators. With only the starting position changed, ten single-square
warnings remained. Each had at least one tree over an unfinished cut
deep enough to topple it. With both fixes the review reached all 3,759
pending squares. This checks projected access before excavation.

The shared access fixture uses the relative positions of six sand patches
by a two-lane floor. Check that the selected squares survive, T3 can
reach all six across the resulting bends, the combined square budget
holds and reversing input order leaves the cuts unchanged. An unrelated
trace must stay separate. A forbidden crossing, a spent budget or a gap
of more than two empty rows must prevent the link. A narrow crossing
passes for T1 and fails for T3 until widened. Removing a companion square
or blocking the middle of the finished corridor must break T3 access.

For the paused sand replay at tower 14419, use T3, Sand, minimum
elevation −4, 30 layers, and Ore quality Off. Compare the original
patches by origin because merging changes the cluster numbers. Follow
the projected vehicle centers from the main floor to (1312, 1612),
(1320, 1612), (1320, 1624), (1328, 1624), (1316, 1628), (1324, 1632)
and (1320, 1636). Temporarily remove the second lane at the entrance,
keeping the target edges connected. Check that blocked work reappears
and clears again on restoring the lane. Check membership as well as the
count. A narrow connection can join several blocked patches into a single
warning target.

On the paused replay, two branches used 18 and 10 new squares against
estimates of 20 and 11. The second branch reached the four patches at
(1324, 1648), (1320, 1652), (1316, 1660) and (1328, 1660) through the
approach at (1304, 1644). Removing (1324, 1608) cut off the seven patches
on the first branch and left all four on the second connected. The tower
reported 10, 12 and 10 blocked groups before, during and after that edit.
All 52,657 traversable centers matched on restoration. These are replay
observations, not required counts for future layouts. No vehicles moved.

Before the turn repair, a paused sand check at T3 clearance, minimum elevation −4 and
Ore quality Off submitted all 29 groups for access planning, including
all 22 single-square mining groups. One single square failed its own
route check and gained access through its neighbor's accepted route.
The final review found 21 blocked groups at the sand tower, including 19
single squares, plus one group at another tower. All 22 click targets
were distinct. Removing a blocked square reduced the count to 21.
These observations describe that save and are not release thresholds.

To check the two-wide route planner on the same paused sand save, run
Create Designations at tower 14419 with those settings. Look for the
single square at (1312, 1612). In the original scan it was C7, eighth
of 29 in nearest-first order. The toast should show the map label and
ordinal during capture and search. Its pin should target (1314, 1614).
Check for successful placement validation and an access provider for C7.

The original path ran diagonally from (1305, 1610) to (1304, 1609).
The ramp's projected fill reached (1302, 1612), inside the T3 footprint
at the swept center (1304, 1610). The turn through (1305, 1609) clears
the fill. In a replay with that second center also blocked, the planner
should try another starting direction. The offline fixtures check the
extra travel cost, clearance, separate ground runs and shared visit limit.
Run the same fixtures under Unity Mono to check the cost limit. A second
pass with the first repaired route's stored cost as its ceiling must accept
the identical repair. Comparing the intermediate sum with the stored
cost made Mono restart the search for C7 even after finding a valid route.

On the paused sand save the revised planner placed routes for nine of
29 clusters, up from six. C7 and C16 passed placement validation and C9
was accepted pending prop removal. The separate access review confirmed
that C7 was reachable and found 18 blocked groups at this tower, down
from 21. The aggregate request still reported failure at C27, which
had no feasible launch. These counts are observations for this save.

The switch to local bottom smoothing changed the maximum cut or access
measurements in 13 of the 20 terrain cases. The mine counts, input hashes
and minimum requirements stayed the same. A sloping floor changes which
edges a ramp can reach. In particular, New Haven bauxite now needs a longer
two-wide approach. The bottom fixtures also check that a steep corner there
can soften without pulling the opposite plateau down.

## Managed game

Use a disposable session. Run these commands from ATD with the game closed
and an ATD-enabled startup save. The workspace controller targets the newest
save initially. Wait for the final `Game was initialized` marker. The live
script requires a Debug Replay Lab build. A lab build without
`SkipModDeployment` replaces the installed development DLL.

```powershell
dotnet build AutoTerrainDesignations.csproj -c Debug -p:EnableReplayLab=true
$controller = '../CoI_KaysersWorkspace/tools/coi-game.ps1'
& $controller -Action Start
```

**Loading discards unsaved test changes.** Run each fixture sequentially.
Omitting `-Load` requires the exact world, checkpoint, and paused tick to be
active. The scripts verify the source save hash, game ID, session, loading
markers and ATD timestamp. They read fresh results from the log after each
request. The API acknowledgement alone cannot tell whether a command passed.

```powershell
$live = './tools/AccessV2FixtureRunner/test-live.ps1'
& $live -Fixture nh -Load
& $live -Fixture dt -Load
& $live -Fixture ys -Load
& $live -Fixture plot -Load
& $live -Fixture plot -Load -Ramp
& $live -Fixture farm -Load
```

| Fixture | What must happen |
| --- | --- |
| nh | Fresh New Haven iron and two-lane copper plans. A tower registers demand at displayed priorities 1 and 15 and drops it on Passive. Check [settings reset controls](playerprefs-migration.md#steam-cloud-and-resets-on-2026-12-17), [terrain clipboard, blueprint book and toolbar](terrain-designation-patterns.md#phase-2f-clipboard-verification) and [farmland replacement, separate farms, a 2×2 grid and a large cache reload](farmland-intent-single-tower.md#large-plots-and-replacement). |
| dt | A 30-layer gold scenario finds an exit to the specified surface tile. |
| ys | Low-grade copper generates access. Test active demand again. Check a product-only sorter route, duplicate rejection, product exclusion, a generic route to the same tower, and removal. |
| plot | Adopt a saved ramp. Set tower 2001 to Help Dumping. Within 2,500 ticks, an idle truck must take at least one dumping job for that tower, four cells must finish, rim work must clear and the original dump rules must return. |
| plot -Ramp | Clear the old intent and paint a deeper 16-cell plot at height −3. Require a new valid access plan. At the early check, the ramp must be under excavation with the 16 plot cells still waiting and ordinary dump rules active. |
| access | Reproduce 207 blocked squares on tower 1034 with the legacy start. Verify excavator starts, OFF, stall detection, mute, a clean save scan, reload and unmute. |
| farm | Two overlapping towers finish 88 covered cells within the 11,000-tick window. All 39 uncovered cells stay outside coverage. Require rim placement, no remaining rim or shoulder work, and both towers' ordinary dump rules. |

The windows use elapsed simulation ticks, with some overshoot between API
polls. The script restores the speed and pauses the same session. It requests
Debug diagnostics for the farm transitions. No quick fulfillment, console
cheats or writes to the source saves are needed. Ordinary game autosaves
remain enabled. The sorter checks read the adapters exposed to the game.
They do not measure throughput or prove physical delivery to a selected
destination. For the historical truck job assertion see
[active dumping truck idle](active-dumping-truck-idle.md).

Once saving has finished, stop the managed game. Restore the normal build
that belongs on this installation, for example a normal developer Debug build.

```powershell
& $controller -Action Stop
dotnet build AutoTerrainDesignations.sln -c Debug
```

## Private inputs

The six input save names, playthrough IDs and hashes are in
[worlds.csv](../../tools/AccessV2FixtureRunner/worlds.csv). The local archive
`artifacts/regression/ATD-fixtures-20261216.zip` contains the first five saves,
`terrain/` with the 20 accepted snapshots and the three CSV files. Keep this
archive and the game log local. Game data and user saves stay out of Git and
the mod package. Use the extracted `terrain/` directory with `-Inputs` or
put its files directly under `artifacts/regression`. Restore missing saves
under their recorded world names without overwriting newer saves.
For the sixth input, copy the private `Geonik/annoying warning.save` to
`ATD-Access-Lab/Baseline.save` under Saves. Keep the original unchanged.
The access scenario verifies the baseline hash and never overwrites it.

To expand the corpus, use `atd_regression survey <map-id>` on a paused
disposable world. The CSV in `artifacts/regression` samples non-ocean
columns every 16 tiles. Choose a zone centered on multiples of four, with
at least 96 tiles of margin on each side. Capture one area with
`atd_regression capture <case-id> <x> <y>`. For a whole map on a machine
missing the original files, use `-Capture -Load` with its fixture. A capture
refuses to overwrite a snapshot. Recaptures can differ across game builds,
mod selections and settings. Prefer the pinned data when comparing two
candidate assemblies.

## Initial observations on 2026-12-16

The local game was 0.8.8d build 633. The first Debug Lab build of the 0.13.1
working tree logged an ATD build timestamp of 20:24:50. Six live planner
runs matched the offline measurements, including the two extra probes
`nh-coal` and `dt-copper`. New Haven tower 1305 and YSNP tower 455 passed
the priority checks. YSNP sorter 448 supplied the dirt and rock routing
fixture. The New Haven sorter lacked a suitable pair of accepted products.

The final Debug Lab build (20:57:16) passed all 20 cases with the additional
mine-floor connection check in 97.7 seconds excluding compilation. The
offline report is `artifacts/regression/results/20261216-195725-091.json`.
The four standard live cases matched these measurements. Both priority
checks and the sorter test passed again. See the private log at
`artifacts/regression/live-final-20261216.log`. All three older map saves
emitted terrain fingerprint warnings for flags during loading. Their
height, surface and material fingerprints matched. The reference measurements
describe the loaded terrain on this installation.

The shared plot reached 88 ready cells twice. Tower rules returned at
tick 16,729,126 both times. On the four-cell plot, Soft Release left both
trucks doing other work. After 3,683 ticks four cells and 12 rim designations
still needed fill. With Help Dumping the same save finished all four cells,
cleared the rim and restored the original products. This difference is
sensitive to the available fleet and other jobs.

### Deep farmland completion

```powershell
& $live -Fixture plot -Load -FinishRamp
& $live -Fixture plot -Load -ExpandDuringFill
```

Both checks start from the same paused save and require a new access ramp.
`-FinishRamp` lowers the cleared plot directly. `-ExpandDuringFill` first
repaints the four original cells at height 2 and verifies active filling
before expanding to the deep plot. Each allows another 45,000 simulation
ticks after the short ramp check. Both are part of every release check.
Allow about four minutes per run at 20×.

For manual review, launch the controller with `-Action Start -Visible`.
After initialization use `& $live -Fixture plot -Load -PrepareRamp`. It
clears the original intent and leaves the game paused with the new plot
queued. Resume to watch tower 2001 work from the first excavation. This
mode does not report a test pass.

All 16 origins must be Ready at −3. The test rechecks each origin against
live terrain for a farmable surface, fulfilled dumping on the shared edges
and no pending shoulders. It checks rim placement after the deep paint,
completion of all tower work and restoration of the original dump rules.
The early four-cell fill cannot satisfy the deep plot's rim check.

#### Before the fix

In the first exploration, the original plot was cleared, repainted at height
2 and allowed to enter filling before expanding it to (388,1336) through
(400,1348) at −3. ATD placed a six-designation accessway. The vehicles
eventually reached preparation and rim work. At ticks 16,729,926 and
16,739,486 only one cell was Ready. Fourteen waited for preparation, and
(388,1336) stayed at Leveling. The surface range was −3.000 to −2.876,
minimum farmable thickness 1.000 and dumping fulfilled. Both trucks were
waiting for excavation at the same origin. The excavator had no true job.
The observed difference of 0.124 exceeds ATD's 0.05 height tolerance. The
initial run did not establish why excavation stopped.

On a clean reload, the scripted check skipped the intermediate repaint and
went directly from cleared intent to −3. The game created six access
designations again. At tick 16,739,696 (45,844 ticks after load) seven
origins still needed preparation and the other nine waited. No cell was
Ready. Excavator 1998 and trucks 1999 and 2000 reported no active job.
ATD reported four reachable approaches, with no inaccessible cluster.
The seven pending origins were (400,1336), (400,1340), (400,1344),
(400,1348), (396,1344), (396,1348) and (392,1348). They were substantially
above the preparation floor. This run does not support a simple height
tolerance explanation. Both runs failed completion at different stages.
No older build was tested against the same fixture.

#### Diagnosis

The private logs are under `artifacts/regression/`. In `deep-stall-2209.log`
the excavator stayed at (387,1341) for 4,300 ticks. All sampled heights and
pathability flags were unchanged. Native jobs retried unreachable targets
while ATD counted three reachable approaches. Clearing rock had exposed
farmable material, so ATD withdrew unfinished cuts. Ridges in the remaining
soil blocked travel off the ramp. For a plot connected to an owned
preparation ramp, ATD now waits for the game's mining fulfillment on an
owned preparation cut before switching it to filling. The plot follows
edge-adjacent farmland at one target height.

With that change alone, excavation finished. In `deep-level-2215.log`,
dumping raised (388,1336) to −2.676 at its highest point. ATD withdrew
other fill jobs for a leveling pass. The game marked this cell unreachable
from the excavator at (394,1349). Clearing just this intent let the trucks
finish the other 15. Repainting it then let the excavator drive across the
filled surface and cut the high spot to −3.000. ATD now defers final
leveling of fully supplied topsoil while other deliveries finish. It
rechecks the surface before marking the cell Ready.

There was a separate race when switching from excavation to filling. In
`deep-rim-2223.log` the preparation ramp still occupied the entrance when
ATD selected rim cells. At tick 16,726,196 a truck took an interior job.
The rim appeared at 16,726,203. Both trucks eventually reported the stocked
dirt source as unreachable from inside the partly filled pit. ATD now
retires the cohort's owned preparation ramps before selecting rim cells.
This keeps the entrance eligible for the first load without overriding
the game's choice of truck or destination.

For a stalled run, compare `atd_regression fleet 2001` in the paused Debug
Lab with `atd_idle_dumping_status 2001` and
`atd_farmland_shoulder_measure x y -3`. The fleet report includes the
game's per-excavator reachability cache for up to 20 unfinished cuts.
A job can be present without any change in terrain.

#### Ramp entrance on 0.8.9 build 638

The direct paint could stall during preparation with 12 or 13 cuts left.
In the 12-cut stall, excavator 1998 waited at (392,1341) with 20 units of
mixed material. Both trucks were idle. A paused probe asked the game for
the pickup tiles and checked the current truck pathability mask. Five
open positions were inside the pit, all disconnected from both trucks.
The retry had no open positions. This held over 4,120 ticks, including
for a truck with no cached refusal. The slope at (384,1343) was at −2.34
instead of the ramp grade of −3. In the 13-cut stall a ridge at (391,1341)
stood 0.77 above the preparation floor just inside the plot.

While a tower can excavate its owned preparation ramp, ATD defers the
connected plot's preparation work. Once the approach opens, ATD checks
the exposed floor for high spots even where the soil is already farmable.
It retains owned cuts during excavation so the game can clear material
that falls back. No vehicle reachability entries are cleared by this logic.

The early ramp check covers this ordering in all three deep scenarios.
Both completion runs still require every cell to pass the terrain checks
within the original window. A pending ramp alone previously passed the
short check even when all 16 cuts were available to the excavator.

#### Verification on 2026-12-16

The Debug Lab build stamped 22:53:29 ran both checks from a fresh load of
the original save. In the clean replay the rim appeared at tick 16,726,193,
and at 16,726,196 the first truck selected (384,1340). The expansion replay
confirmed four active fill cells at tick 16,694,320 before painting the
deeper plot. Its first deep delivery also targeted the rim. The vehicle
sequences differed. Both reached 16 Ready cells, cleared the rim and
shoulders, and restored the tower's four original products.

| Test | Final tick | Surface at all 16 origins | Minimum farmable thickness |
| --- | ---: | --- | ---: |
| Direct deep paint | 16,739,684 | −3.000 | 0.957 |
| Expand during filling | 16,740,084 | −3.000 | 1.000 |

These are observations. The checks use the same height and soil tolerances
as ordinary farmland and require native dumping fulfillment.

The same build held every preparation cut open, including on shallow
ground. In the overlapping-tower fixture both trucks ended up full of
mixed mined material with no delivery. Only 34 of 88 covered cells passed.
This result and the two deep passes are in the private log
`artifacts/regression/deep-fixed-2253.log`.

The 23:11:23 build limited the extra excavation to ramp-connected plots.
In the overlapping-tower run all 88 covered cells were ready at tick
16,733,203, both towers restored their rules and all 39 uncovered cells
still waited for coverage. The direct paint passed at tick 16,739,812
and expansion during filling passed at tick 16,740,196. Both runs measured
−3.000 across all 16 origins, with minimum farmable thickness 1.000.
The four-cell plot, new ramp, four live mining routes, two demand checks
and sorter routes also passed. All five source save hashes matched after
the runs. See `artifacts/regression/deep-fixed-2311.log`. All 20 offline
cases passed in 102.7 seconds with the same assembly in
`artifacts/regression/results/20261216-221223-810.json`.
