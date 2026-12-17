# T3 Global Pathfinder on tower 54824

## Reproducing the slowdown

The live T3 search was cancelled after 138.65 seconds with 57,349 visits
and no preview. The separate T3 capture at tick 763319 had a five-tile
clearance requirement and paired construction lanes. It contained 4,808
work origins, 174,528 tiles, 30,197 ground nodes and 660 goal tiles.
The [single-lane replay](global-pathfinder-ground-slowdown.md) uses a
different ground graph.

In the original narrow pass, the offline runner reached the same visit
count after 43.89 seconds of search plus 0.37 seconds of planning. The
queue still contained 7,167 entries. A separate 42,000-visit timing run
spent 18.32 seconds expanding paired terrain work and 7.03 seconds
expanding ground. It tried no ground suffix to the goal. The search was
still comparing ramp heights and turns near the start of the crossing.

## Changes and tradeoffs

- For the first paired global pass, follow one crossing and its range of
  elevations. Check there is room to climb without repeatedly reversing
  on the same spot. The wider pass can try alternative crossings and heights.
- In the two guided A* passes, prioritize distance remaining more strongly
  and expand a label once per start tier. The weight tapers from 128 to 1
  as landscaping cost decreases. It affects queue order only. The value
  is empirical and provides no bound on route quality.
- Before a ramp entrance displaces a competing one, project its first
  pair of designations. Discard entrances where that projection would
  disturb the vehicle's approach. Later work can change the banks, so this
  shortcut applies only to guided A*. The complete plan still has to pass
  clearance and cost checks.
- Refine the paired route with ordinary priorities, allowing a four-tile
  shift and one level of regrading around each band. If a valid plan is
  already available, limit the wider improvement pass to 5% of the search
  budget or eight seconds, whichever is smaller. If both guides fail, the
  full search still runs with its original rules.
- For all paired routes, skip older ray history once its accumulated
  bounds exclude the tile. The V2 geometry fixture checks both the early
  exit and an older constraint inside the bounds.

## Offline results

Elapsed times include corridor planning and exclude reading the capture.
The first row is a stopped run, so a time-to-solution speedup is unknown.

| .NET 8 replay | Visits in pass | Elapsed | Valid route cost |
|---|---:|---:|---:|
| Original narrow pass, stopped | 57,349 | 44.26 s | None |
| First guided offer | 2,345 | 4.67 s | 29,610.22 |
| Local improvement | 8,730 | 6.90 s | 25,790.88 |
| After wider search | 6,689 | 14.91 s | 25,790.88 |

A fresh workspace validated the route to (909, 2857) with 100 designations
and 20 cleanup origins. The cheapest valid comparison was 24,180.82 from
a slower, unweighted learned crossing experiment. The refined result was
6.7% above that comparison. The global optimum is unknown. A trial with
two levels of local freedom reached 25,729.16 with 19 cleanup origins
but took 3.03 seconds to refine, versus 2.23 seconds with one level.
The shorter run leaves more time for refinement on slower machines.

The .NET Framework 4.8 replay reached the same goal, work counts and
cost at 5.04 seconds for the initial offer, 8.71 seconds for the local
improvement and 16.73 seconds for completion. The single-lane .NET 8
replay retained its previous canonical result with 67 designations,
8 cleanup origins and a cost of 2,767.65.

## Running the replay

Use the ignored diagnostic capture from `atd_capture_global 54824` with
SHA-256 `cafd741af4dfd33a26ef9ded43006f8f785d23f480841c2d3c8388832dda4a4d`.
The capture has no stored solution. These commands do not deploy the mod.

```powershell
dotnet build AutoTerrainDesignations.csproj -c Release -p:EnableReplayLab=true -p:SkipModDeployment=true
dotnet build tools/AccessV2FixtureRunner/AccessV2FixtureRunner.csproj -c Debug
$mod = 'bin/ReplayLab/Release/net48/AutoTerrainDesignations.dll'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed'
$runner = 'tools/AccessV2FixtureRunner/bin/Debug/net48/AccessV2FixtureRunner.exe'
$capture = 'artifacts/global-captures/tower-54824-20261213-222638.atd.gz'
$config = 'bin/global-profile.runtimeconfig.json'
'{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' | Set-Content -LiteralPath $config -Encoding ascii
dotnet exec --runtimeconfig $config $runner global-fixture $mod $managed
dotnet exec --runtimeconfig $config $runner global-profile $mod $managed $capture hybrid 50000
```

Check for a valid offer followed by `success=True` and
`freshValidation=passed`. The improved route must be cheaper than the
initial offer. The exact visit count in the timed wider pass can vary.
The game runs on a different runtime and shares CPU time with rendering
and simulation. Treat these numbers as offline comparisons.
