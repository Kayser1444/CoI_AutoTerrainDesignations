# Ore composition refresh measurements

The [Ore composition panel](../player/mining-designations.md#ore-composition-panel)
shares a forecast between a tower and its assigned excavators. The timings
below cover that forecast. They exclude deposit generation, access planning
and drawing the inspector.

## Measuring a change

Use the same paused saves and hardware for both builds. Instrument the
inspector cache at the sync update boundary in a local Release build. Use a
fresh cache per tower and landslide setting. Advance it once per update as
an open inspector would, allowing the normal scheduler to choose the number
of slices. Record the first update that can display new data and the first
update with the complete result. Check that reopening at this point reuses
the result. Force three more scans by making the cache due immediately.
Measure time spent inside each advance separately from elapsed time.

Also switch towers mid-scan, toggle landslides during refinement and signal
a change on a managed designation. Check that only its owners need an
immediate refresh. A periodic refresh should keep the last complete estimate
visible. Compare the direct and projected volumes per material, product
quantities and the tower and excavator rates on the same paused world.

## 2026-12-21 results

Captain of Industry 0.8.9 build 638, baseline ATD `551d4bc`. Strategic Marina
was paused at tick 47768 and New Haven at 224779. The hidden game advanced
the inspector about ten times per second. The wall times below depend on
that cadence. Each refresh figure is the median of three forced scans. The
baseline computed both modes even with landslides disabled.

| Tower | Designations | Landslides | First open, full, before → after | Refresh before | Refresh direct | Refresh full | Active time before → after |
|---|---:|---|---:|---:|---:|---:|---:|
| New Haven 1621 | 9 | On | 0.41 → 0.10 s | 0.40 s | 0.10 s | 0.10 s | 8.4 → 3.3 ms |
| New Haven 1621 | 9 | Off | 0.30 → 0.10 s | 0.40 s | 0.10 s | 0.10 s | 3.5 → 0.1 ms |
| Strategic Marina 56 | 1,387 | On | 5.31 → 2.20 s | 10.91 s | 0.40 s | 1.60 s | 227 → 61 ms |
| Strategic Marina 56 | 1,387 | Off | 5.00 → 0.30 s | 11.60 s | 0.30 s | 0.30 s | 237 → 11 ms |
| New Haven 42 | 2,993 | On | 8.70 → 2.10 s | 11.40 s | 1.80 s | 2.70 s | 237 → 104 ms |
| New Haven 42 | 2,993 | Off | 7.30 → 1.50 s | 18.11 s | 2.00 s | 2.00 s | 376 → 79 ms |

With landslides enabled, repeat scans took 109 → 16 updates on tower 56
and 114 → 27 on tower 42. Direct results were available after 4 and 18
updates respectively. The longest single cache advance across all repeat
scans was 10.2 → 9.8 ms. The cold peak was 20.8 → 21.1 ms. The slice
budget is cooperative and these peaks exclude other frame work.

Both builds reused the cache on all 24 immediate reopen checks. On the new
build, invoking the designation change handler with a managed designation
produced a fresh direct and full result in 0.17 and 1.07 seconds on tower
56, and 1.29 and 3.29 seconds on tower 42. This exercised the notification
path without editing either save.

Direct and projected volumes and product quantities matched exactly on
Strategic Marina 56 and New Haven 1621, 1467, 40, 48, 35 and 42. Tower 1621
was an empty control. Tower 42 and its excavator both retained 35.15332/min
direct and 35.14323/min with landslides. The [throughput measurements](../dev/done/ore-throughput.md)
cover the rate model separately.

The mining extraction fixtures check that the direct and additional depths
partition overlapping layers. The capture fixtures compare connected corner
traversal to the full projection grid in all four directions and check that
an empty corner stops after one terrain sample.

## Center sample follow-up

A second run on the same paused saves compared the center tile supplied by
the game (offset 2, 2), the central four tiles and all 16 tiles. For each
sample, use the target height at that tile and scale material volumes to the
whole designation. The percentages below compare estimated ore quantities
with the exact **direct** cut. They exclude landslides.

| Designations | Main ore | One tile | Four tiles | First estimate | Direct count | With landslides |
|---:|---|---:|---:|---:|---:|---:|
| 724 | Iron | +0.55% | +0.31% | 0.10 s | 0.20 s | 0.70 s |
| 1,387 | Iron | +0.36% | +0.28% | 0.10 s | 0.30 s | 1.19 s |
| 1,917 | Bauxite | +0.03% | +0.09% | 0.09 s | 0.49 s | 1.39 s |
| 2,993 | Coal | −0.02% | −0.01% | 0.19 s | 1.10 s | 1.80 s |

Times are cumulative for the one-tile preview with landslides enabled.
The 1,387 and 2,993 rows are medians of three repeat scans. The other rows
are single cold scans. These are cache timings at roughly ten updates per
second. Compare the stages within this run, since CPU time varied across runs.

On the coal mine, reading one, four and 16 columns took 2.3, 7.9 and 31.8 ms
of active time respectively. A 96-designation copper mine took only 0.64 ms
to count in full and its one-tile estimate overshot copper by 11.71%.
The panel therefore skips sampling below 512 managed designations. That
cutoff is a heuristic. A narrow seam can also miss the centers in a large mine.

Across 13 towers, final volumes, product quantities and reported rates
matched the previous calculation with landslides both on and off. The test
also checked periodic refreshes, switching off landslides mid-scan and
invalidating a scan in progress. The sampled volumes are discarded before
the full count to preserve the original order of addition.
