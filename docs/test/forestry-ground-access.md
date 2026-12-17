# Forestry ground access

## Reproduction

Load the local **YSNP Run 1** fixture **ATD Forestry 54821 Dec13**.
Keep the game paused at tick 763319. Run **Create Designations** on
Mine Tower 54821 with its saved AUTO settings. The planned tower's
access tile is (1503, 2181). Reload before repeating the test because
ATD can skip an unchanged mining plan.

With Debug diagnostics or higher, check the access navigation counts
and the final planned tower result separately. Forestry should allow
ordinary travel where the T2 excavator passes the game pathability
check. New terrain work and cleanup must leave the planting cells alone.

## Before search optimization on 2026-12-13

| Measure | Original | Forestry patch |
|---|---:|---:|
| Fixed profiles including approach endpoints | 597 | 2 |
| Ground tiles in the snapshot | 62,679 | 79,139 |
| Visited search nodes | 1,693 | 274,297 |
| Result | NoPath | SearchTimeLimit after 600 seconds |

A temporary check followed cardinal ground neighbors from the perimeter
of each approach at (1264, 2004) and (1272, 2008). Both connected to the
same counts of 15,135 ground tiles, including 11,240 on forestry markings
and 9,924 inside the tower area. Excluding all marked forestry tiles in
that check left no adjacent ground seed. The check used the patched
snapshot and omitted cleanup, construction and vehicle handoff rules.

The planned tower was outside that ground component. The full hybrid
search produced no route offer before timeout. No accessway was placed.

## Profiling the same tower

The Release benchmark used the paused 12:52 autosave of **YSNP Run 1**,
also at tick 763319. Its snapshot contained 79,139 ground tiles and two
fixed approach profiles. Before optimization, worker job 1 went from
10,472 visits at 11.91 seconds to 19,857 at 72.06 seconds, or 156 nodes/s.
The earlier 4,077 nodes/s result measured a short failed search that never
evaluated a generated profile.

A temporary offline runner replayed the captured request with corridor
guidance disabled. Of 13.135 seconds for the first 13,000 visits, 11.648
seconds went into 153,298 profile feasibility checks. Caching snapshot
decisions and corner durability reduced the same run to 1.337 seconds.
Filtering impossible handoff locations and skipping irrelevant path history
reduced it to 0.617 seconds. All three runs had the same rolling checksum
of node visits and 1,820 queued nodes at the checkpoint. These are offline
search timings, excluding snapshot capture and replay decoding.

The guided replay exposed a separate failure. The first ground step was
rejected by plan validation because the starting profile was also used as
its own predecessor. The planner and validator now test the same four
orientations for that first step. Later steps still use their actual
predecessors. The core fixtures cover this case, cached feasibility,
handoff lanes and the footprint of both lateral rays.

## Live Release verification on 2026-12-13

The full comparison run offered a route at 52.51 seconds. The wider
pass reduced the cost from 8,736.43 to 6,496.21. When the 600-second
budget expired, ATD placed 108 designations to tower 54822.

After optimizing ray buffers, a fresh run on the same paused save
offered the same initial cost at 43.28 seconds of worker time, plus
2.40 seconds of snapshot preparation. The first pass visited 225,074
nodes, including 208,258 construction nodes. This is 5,200 visits/s
including corridor preparation, or 5,396 visits/s over the logged
41.71 seconds of search. Accepting the displayed offer through the
review handler placed 100 designations and reached (1503, 2181).
The worker dropped 15,489 visual overlay samples. Search completion
and placement were logged independently of the overlay.

The test sessions were closed without saving the placed routes. These
checks cover planning and placement only. They do not establish that
the excavation finished or that an excavator drove the completed route.

## Opposing work regression

The earlier placement test missed a conflict. The 100-cell plan produced
467 overlapping work tiles. Repeating the test with rock as the only
allowed product on tower 54821 changed the access snapshot from five
products at gradient 0.34 to one at 0.61. The resulting 96 designations
produced 841 opposing work tiles. These are different routes.

The paused 16:47 autosave of YSNP Run 1 preserves the second layout.
On reload the tower listed dirt and rock. Both towers were still under
construction. Tower 54821 managed all 96 cells, including all 94 that
could receive fill. None had an enabled mine tower. Global dumping
permissions therefore applied. Forestry towers do not participate in
the game's dumping decision.

Holding the 96-cell layout fixed, the combined marker projection with
global permissions (gradient 0.5396484) reported 841 conflicts, including
253 on the route's 5×5 vertex grids. Overriding only these cells with the
loose rock marker gradient (0.8384765) still reported 606, including 153
on the grids. These counts describe the prediction at tick 763319.

For the regression test, load the original pre-route save, select tower
54821, create the accessway to 54822 and review any offer. Check the
terrain disturbance revision after placement. The starting map had zero
conflicts. A successful search or an accepted placement alone is
insufficient evidence that the route avoids perpetual work.

The patched validator rejected the 96 original profiles at fill gradients
0.34, 0.61 and 0.8384765. This isolated check used a temporary console
probe on the saved heights and the conservative fallback for cut columns.
The overlay reported `globalWithInactiveOwner=94` in that session.

The V1 fixtures cover disjoint banks with crossing rays, overlapping fills,
mining-only handoffs, clear gaps, opposing outside corners and a cut
removing the first point of fill contact. Reversing the placement order
must preserve the rejection. The search also checks shared corner heights
and spacing across switchbacks. Both lane widths check the completed plan.

### Patched Release search

On the original pre-route fixture, both guided attempts ended without an
offer. The wider search reached (1503, 2181) via (1416, 2100) and placed
105 designations at cost 8,842.27. The live overlay reported zero
conflicts. A fresh projection also gave zero with both global permissions
and the loose rock override. The detached validation of this layout passed
at all three gradients above. These checks cover planning and prediction
at the paused tick. Excavation and vehicle travel were not simulated.

The first successful test took 485.81 seconds of worker time. Combining
the path history checks reduced the repeat to 432.10 seconds plus 2.16
seconds for snapshot preparation. The wider pass visited 1,205,421 nodes
in 272.85 seconds (about 4,418 nodes/s). The two guided passes account
for most of the remaining worker time. Both runs used temporary probe
commands, removed before deploying the clean Release build.

## Hillside guidance

The original first proposal had 93 construction points but only 43
distinct positions. It reversed over the same position 46 times. A
different elevation at the same position was a new node in the relaxed
graph. The exact planner could never build that climb.

The single-lane guide now checks the rise against the available run
along each continuous construction segment. The first proposed crossing
on the captured request had 128 distinct positions with no reversals.
The narrow pass also keeps the range of proposed heights in nearby
cells, with four levels of slack for turns and landings. Wider and
unrestricted searches remain available.

Offline replay of the same captured request gave these results. The
counts exclude proposal generation. The original guided attempt ran
out of routes after 223,571 visits.

| Search | Visits | Designations | Cost |
|---|---:|---:|---:|
| Unrestricted | 1,205,421 | 105 | 8,842.27 |
| Hillside guidance, no height limit | 305,697 | 105 | 8,842.27 |
| Hillside guidance, four levels of slack | 118,034 | 105 | 8,842.27 |
| Hillside guidance, two levels of slack | 91,200 | 107 | 8,919.02 |

With four levels, the ordered origins, center heights and orientation
modes matched the unrestricted route exactly. The worker fixtures check
that a three-cell gap cannot gain eight levels by reversing. They also
check a longer hillside climb with a turn, preservation of ground
travel, and removal of the height limit on the wider pass.

On the original paused save, the first live offer came from the narrow
pass at 18.95 seconds of worker time, plus 2.54 seconds for capture.
The exact search inside this pass visited 118,034 nodes in 17.30 seconds.
Accepting the first offer placed 105 designations at cost 8,842.27. The
overlay again reported zero conflicts after placement. This timing is for
the first offer. Leaving it open lets the wider passes continue looking
for improvements.

The 18:34 paused autosave with two tower products also produced its
first offer in the narrow pass, at 19.25 seconds plus 2.12 seconds of
capture. Placement reached the same goal with 105 designations and the
same cost. The hazard overlay was hidden in this session. The measured
zero conflict count above comes from the original fixture.

## Ground clearance and ghost material rules

The earlier conflict count measured opposing cut and fill heights. It
did not establish that the approach to the ramp would remain open. On
the 105-designation route, the world projection reached 112 of 342 ground
centers and 121 with the T2 excavator's one-tile clearance radius.

To reproduce the material change, load the 19:10 paused autosave of YSNP
Run 1 at tick 763319. Keep the global rules fixed. Tower 54821 is still
under construction and has rock selected. Show the dumping prediction,
add dirt to this tower, then remove it. Each change should refresh the
overlay without advancing the simulation.

| Materials on 54821 | Displayed fill tiles across the map | Origins retraced |
|---|---:|---:|
| Rock | 20,542 | Initial capture |
| Rock and dirt | 24,147 | 103 |
| Rock | 20,542 | 103 |

Before the fix, all 103 fill-capable designations on the route used
global permissions and the display stayed at 20,542. The overlay now
uses the owner lists. The planner also allows for global dumping while
no owning mine tower is active.

For route clearance, load the original pre-route fixture and accept the
first offer for 54821 to 54822. Repeat on the 18:34 pre-route autosave
after removing dirt from 54821. Compare the placed world projection to
the ground steps of the accepted path. Include both cardinal centers of
each diagonal, break the sequence at constructed segments and check
the full 3×3 vehicle footprint at each center.

| Paused Release trial | Map capture | First offer after capture | Exact search visits |
|---|---:|---:|---:|
| Original fixture, five products | 2.11 s | 9.07 s | 64,446 |
| 18:34 save, rock alone | 2.12 s | 9.00 s | 64,446 |

Both placed 108 designations and reached (1503, 2181) via 322 ground
steps. None of the 720 distinct centers including diagonal intermediates
touched projected cut or fill within clearance. Opposing work remained
zero. The extra excavation raised the planner cost from 8,842.27 to
13,092.78. Temporary diagnostic commands measured these projections
and were removed from the installed build. These checks do not simulate
excavation or truck movement to completion.

## Local refinement and ground detours

Use the 18:34 pre-route save at tick 763319. Keep the game paused.
Accept the preview when the toast changes from **Local refinement**
to **Wider guided search** so later passes cannot change the comparison.
For each trial reload the original fixture before editing permissions.

| Rock-only permissions | First offer | Initial cost | Refined cost | Ground steps | Swept centers |
|---|---:|---:|---:|---:|---:|
| Tower 54821 only | 8.86 s | 13,092.78 | 12,893.77 | 322 | 720 |
| Both towers and global dumping | 9.40 s | 13,092.78 | 12,515.54 | 334 | 708 |

These are live worker times before local refinement and exclude terrain
capture. The selected tower alone left the planning gradient at 0.34.
Restricting 54821, 54822 and global dumping to rock raised it to 0.61.
The first pass uses the guide's conservative bank slope to avoid starting
with an obstructed approach. Refinement tests the permitted dumping slope
and replays the cost and clearance checks after every proposed detour.

In the second trial the preview grew from 430 to 439 and then 442 path
steps. Both placements used 108 designations. Travel increased from
841.43 to 848.46 while weighted landscaping fell from 11,779.36 to
11,195.09. Fixed and cleanup costs stayed at 432 and 40. The final overlay
showed 227 more fill tiles than before placement. Neither trial had
opposing work or any projected cut or fill within vehicle clearance at
the swept ground centers. All test-only permission changes were discarded.

The V1 fixtures cover a removable rise in a flat road, preservation of the
previous offer, a drivable detour, an obstructed contact, cancellation and
the transition to full A* search. Two-lane refinement uses the paired
solver within a corridor around the preview. It was not exercised on
this single-lane hillside.
