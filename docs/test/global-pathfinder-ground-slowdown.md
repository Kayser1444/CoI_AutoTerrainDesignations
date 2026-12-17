# Global Pathfinder ground traversal on tower 54824

## Reaching the destination and continuing to search

The later build with local refinement exposed two separate effects. Both
guided passes could reach (909, 2859), but the cut at (628, 2868) would
undermine the earlier drive at (628, 2865). Each pass rejected all 723
ground goals on that approach. Once the wider route was valid and refined,
the worker would also start a full A* search from the beginning.

On the same tower 54824 input, the single-lane search now tries a ground
detour at the first failed clearance check. It keeps both ramp contacts,
replays costs including cleanup, checks the cost ceiling and validates the
complete plan again. If repair fails, the search continues. Global hybrid
search keeps both guided passes and their local improvements. For either
width it uses the full pass only when neither guide yields a valid plan.

| Offline measurement | Before repair | With repair |
|---|---:|---:|
| First guided offer, visits | 76,618 | 48,705 |
| Wider guided offer, visits | 524,743 | 385,872 |
| Goal tiles popped and rejected across both passes | 1,446 | 0 |
| First offer | 8.10 s | 4.31 s |
| Through wider refinement | 122.93 s | 38.61 s |
| Best cost through wider refinement | 3,207.947 | 2,767.652 |

Each timing is one Release Replay Lab run. The old run continued into
full A* and was stopped at 530,000 visits in that pass. The new run
finished at the end of local refinement. The cost comparison uses the
same stages and does not establish a bound on the global optimum.

The open game on 2026-12-13 still had the previous DLL loaded. Job 3
offered its first route after 14.51 seconds, used the full 600-second
budget and placed 61 designations at cost 3,207.95. A second offline
run of the fix with the tighter limit below finished in 37.60 seconds.
A fresh workspace validated its plan at (909, 2859) with 67 designations
and eight cleanup origins. Placement of the new plan remains untested.

The earlier cache measurements below predate changes to terrain projection
and local refinement. The input is the same, but the routes have changed.

## Earlier projection cache benchmark

The optimized narrow pass found the same route **42 times faster**,
including its corridor proposal. All runs used the saved input below.
The times exclude decoding the input, live snapshot capture, later hybrid
passes and placement. The original implementation and cache-only variant
were each timed once. The combined column gives medians of three fresh
processes, which completed in 7.164 to 7.182 seconds.

| Metric | Original | Projection cache | Cache and early rejection |
|---|---:|---:|---:|
| Detailed search | 300.383 s | 27.237 s | 6.376 s |
| Search including proposal | 301.191 s | 28.066 s | 7.176 s |
| Terrain projections | 11,586 | 12 | 12 |
| Attempts to complete the route over ground | 20,060 | 20,060 | 922 |
| Visits per second from visit 56,589 to 60,000 | 38.8 | 458.3 | 8,152.1 |

The original executable was preserved before editing. The runner let
the narrow pass complete beyond its usual 150-second live allocation.
Each run reached (909, 2859) at visit 82,901, with visit checksum
`fae36b79`, cost 8,293.598, 78 designations and four cleanup origins.
Each plan passed fresh validation and had canonical SHA-256
`6e096ac22fbd911b2671346cbd45b8679cc7b4a2e61b5c0b2d1c599f9c987b8a`.

The projection cache belongs to one workspace and uses the ordered
origins, corner heights and handoff operations. Both vehicle widths
can reuse the disturbed footprint. The V1 search also remembers one
approach that failed a ground clearance check. Before trying another
ground finish it walks the current predecessors back to the same start.
The route must match through the conflict and the last work or handoff,
and any remaining steps must be ordinary ground. This skipped 19,138
attempts to append ground steps and 722 full checks at goal tiles.
The search still expands these nodes so it can find alternate work.
The live search summary reports the combined count as `blockedFinishes`.

Core fixtures cover different snapshots, edits to a height profile,
handoff changes, added work, diagonal clearance and a last ground
segment that forks before the blocked step.

## What changed on reaching the plateau

At visit 56,588 the T2 search reached (769, 2893). For the first time
the ground distance field gave it a way to finish the journey over
existing ground. Earlier ground travel had been fast. From here,
`TryBuildGroundGoalSuffix` could complete a candidate at almost every
step, and `AccessPathMaterializer` checked the entire route each time.

The first 1,252 candidates all proposed the same 55 terrain designations.
The predicted cut from (628, 2868) affected (628, 2866), inside the T2
footprint centered on (628, 2865). All 1,252 failed with
`GoalPlanGroundDisturbed`. Changing the last part of the drive did
nothing to resolve that earlier conflict.

## Original diagnosis on 2026-12-13

The original live request timed out after 600 seconds with no offer.
It had dropped to 15–17 visits per second on the narrow pass. The
offline comparison used the same Release Replay Lab binary for both
variants on .NET 8. Times below cover visits 56,589 through 57,840,
immediately after the first projection. Projection time is included
in plan validation.

| Measure | Normal checks | Reuse the last identical projection |
|---|---:|---:|
| Elapsed | 36.085 s | 2.628 s |
| Reconstruct and score the ending over ground | 2.226 s | 2.204 s |
| Validate complete plans | 33.670 s | 0.267 s |
| Project terrain work | 33.412 s | 0 s |
| Ground visits | 1,251 | 1,251 |
| Pending at the checkpoint | 2,497 | 2,497 |
| Visit checksum through the checkpoint | `fce2cfeb` | `fce2cfeb` |

Terrain projection accounted for 92.6% of elapsed time. The experiment
reuses one projection within one snapshot only when the ordered origins,
all four corner heights per cell and the effective handoff operations
match. Every drive still undergoes clearance checks. The measured interval
ran 13.7 times faster. The original live log also reported 2,497 pending
at visit 57,840.

A longer `narrow-reuse` replay reached (909, 2859) at visit 82,901
with cost 8,293.598, 78 designations and four cleanup origins. The
proposal took 0.81 seconds and the full measured search took 29.86
seconds, excluding file loading. Of 11,586 projection requests, 11,574
matched the previous input. The first conflict accounted for 11,582
of the 11,584 rejected plans. A fresh workspace without reuse produced
the same validated plan. The test stopped before live placement.
The result measures one isolated pass and does not establish optimality
or a game runtime.

## Reproduce locally

The private input comes from **YSNP Run 1**, **Save 2026-12-13, 21-52-55**,
paused at tick 763319. The capture matched the live start (544, 2748),
destination (909, 2840) through (947, 2859), coarse goal (909, 2856),
1,882 coarse visits, 4,728 work origins, 173,952 captured tiles,
39,517 ground nodes and 723 goal tiles. The designation revision counter
restarts after loading the save.

Only a Replay Lab build exposes `atd_capture_global 54824`. With the game
paused and no active search, this command builds the request from the
tower and stops before submitting it for placement. Wait for
`[ATD Global Capture] Complete`. Keep the compressed diagnostic input
under the ignored `artifacts/global-captures` directory. Its SHA-256 is
`7bdc01e8cc6cd72dafb03fb5241aadfa97a8f07921999bcc8a1f20129d6d31dd`.
It contains no accepted answer. Existing accepted-route captures use
their normal canonical format.

Run the following from the ATD root with the captured file available.
The build commands leave the installed mod alone.

```powershell
dotnet build AutoTerrainDesignations.csproj -c Release -p:EnableReplayLab=true -p:SkipModDeployment=true
dotnet build tools/AccessV2FixtureRunner/AccessV2FixtureRunner.csproj -c Debug
$mod = 'bin/ReplayLab/Release/net48/AutoTerrainDesignations.dll'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed'
$runner = 'tools/AccessV2FixtureRunner/bin/Debug/net48/AccessV2FixtureRunner.exe'
$capture = 'artifacts/global-captures/tower-54824-20261213-205607.atd.gz'
$config = 'bin/global-profile.runtimeconfig.json'
'{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' | Set-Content -LiteralPath $config -Encoding ascii
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture narrow-baseline 57840
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture narrow-reuse 57840
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture narrow 57840
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture narrow-baseline 95000
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture narrow-reuse 95000
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture narrow 95000
```

The invocations above profile one pass in isolation. The runner also
accepts `neural` and `ordinary`. Use `-baseline` to disable projection reuse
and early rejection, or `-reuse` to disable early rejection alone. These
switches leave the current ground repair logic enabled.

For the complete worker sequence, run the following check after the setup
above. The limit applies independently to each search pass. The old wider
pass needed another 138,871 visits after its first complete approach.

```powershell
$trace = dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture hybrid 386000
if ($LASTEXITCODE -ne 0 -or !($trace -match '^freshValidation=passed') -or
    ($trace -match '^stage=Full') -or
    ($trace -match '^offer=(narrow|neural) .*valid=True repairs=1/1').Count -ne 2 -or
    ($trace -match '^visited=.*goalRejected=0 suffixRejected=0 afterFirstGoal=0').Count -ne 2) {
    throw 'Expected both guided passes to finish on their first repaired approach.'
}
```
