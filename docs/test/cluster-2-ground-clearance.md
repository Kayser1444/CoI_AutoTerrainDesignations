# Cluster 2 ramp and upper plateau

## Reproduce

Load the local **ATD test 2** save **Save 2026-12-16, 09-30-01** in
Captain of Industry 0.8.8d. Keep the simulation paused at tick 224779.
Run **Create Designations** on mine tower 35 at (745, 1525) with its saved
iron ore settings, T3 vehicles and hybrid access search. Allow the search
to finish. Reload the save before repeating.

Check the two `ATD Access Plan` and `ATD V2 Placement Validation` rows
and the final `AccessProvided` rows. A successful search alone is
insufficient. The first ramp must be placed before the second search can
consider the 661 mine profiles as destinations alongside the tower.

## Regression on 2026-12-16

The original run in `26-12-16_09-10-46_4025.log` rejected both plans
with `InvalidAccessPlan:PlanGroundDisturbed`. The two independent
requests reproduced the failures offline.

- The ramp joined a mine floor at height −4. The search used that floor,
  but the final check traced collapse through the original hill. At
  (816, 1570) the captured hill was about 29.65 high. The predicted cut
  stopped above the planned floor, so it could not disturb that floor.
- The upper plateau exit followed the outer edge at x=880. The five-tile
  vehicle overlapped a real fill bank. Choosing the interior crossing at
  x=884 moved the exit clear of the bank. Both the ground path and the
  ramp transition still undergo full clearance checks.

The V2 geometry fixtures exercise the wide crossing, an unavailable
center and a required reverse entry. The core terrain fixtures compare
the same ramp cut against a planned floor and unworked ground, and
check that fill reaching the planned floor still blocks passage.

## Paused game verification

Release test run `26-12-16_09-38-15_0350.log` used a temporary console
trigger for the regular tower action. Both plans passed and ATD reported
`AccessProvided` for both clusters.

| Origin | First valid offer | Terrain designations placed | Placement result |
|---|---:|---:|---|
| Mine, 661 origins | 2.52 s | 17 | `AcceptedPendingPropRemoval` |
| Upper plateau (884, 1560) | 36.26 s | 45 | `ValidatedProfilesAndMegaSeam` |

Offer times are measured from each search start. The full sequence with
refinement took about 109 seconds. The test covered planning and placement.
Terrain completion, prop removal and vehicle travel require running the simulation.

The older `access-01-cluster2-a0e7cf9164a1f694` ReplayLab case produced
a valid plan in `compatible-replay`. Its recorded 341-step route and cost
differ from the new 336-step route starting at the first ground transition.
The original reference data remains unchanged.

## Cluster 1 search time

The two tower 35 runs in `26-12-16_19-02-33_3992.log` took 7.39 s
and 7.45 s from worker submission to the hybrid result. The first run
offered a ramp after 2.62 s. The separate snapshot capture took 1.49 s.

The first request had 661 fixed designations and 5,768 possible launch
states across 105 starting tiers. Padding every launch site let the first
pass test construction across most of the mine. The wider pass then
accepted every candidate that reached its corridor check, so the final
unrestricted search repeated the same 2,762 visits at the same cost limit.

For a paired tower search starting entirely on the projected mine floor,
the narrow pass now keeps the first tier and proposed crossings open for
construction. All tiers can still suggest crossings. Vehicle travel on
the mine floor remains available throughout. Until the route adds a
profile or a ray, the captured ground graph already has the clearance
answer. The wider pass keeps all launch sites. A successful wider pass
can replace the final search only when its corridor excluded nothing
and the previous best cost was unchanged. Global searches and single-lane
searches retain their existing staging.

Three alternating pairs of offline Release replays used the same
pre-placement snapshot at tick 224779. Median first offer fell from
1.57 s to 0.79 s and median total from 4.06 s to 1.99 s. The guided pass
still expanded 1,158 ground states. Ramp states fell from 1,589 to 397.
All six freshly validated plans matched, including all 66 route steps,
17 terrain designations, 11 cleanup origins and total cost 1020.72205.

The worker fixtures cover both an unrestricted wider pass and one that
still needs a full search. The V2 geometry fixtures check that a ray
alone forces a new clearance check.

The in-game Release run in `26-12-16_19-17-26_3155.log` used the same
pre-placement save and a temporary console trigger. The route, plan
tiles and placement result matched the original first run exactly.

| Cluster 1 measurement | Before | After |
|---|---:|---:|
| First valid ramp | 2.62 s | 0.61 s |
| Worker submission to hybrid result | 7.39 s | 2.68 s |
| Ground expansion time in the selected pass | 1,221 ms | 112 ms |
| Ground-to-ramp candidates in that pass | 3,048 | 378 |
| Separate snapshot capture | 1.49 s | 1.12 s |

The capture is outside the measured worker interval. Its timing varies
between runs. The patch changes search work after capture.

The same run placed all 45 upper plateau designations. Both clusters'
logged paths, plan tiles and placement checks matched the earlier
`26-12-16_09-38-15_0350.log` run on this save.
