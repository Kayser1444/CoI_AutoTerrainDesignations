# Memory checks for terrain refresh

[Issue #42](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/42)
includes a [save and six Linux OOM records](https://github.com/Kayser1444/CoI_AutoTerrainDesignations/issues/42#issuecomment-7840311353).
The second player used Proton Experimental, game 0.8.8d build 633, ATD 0.14.0
and AFD 0.5.3. Each termination happened in a single loaded world after
50 minutes to almost three hours. The log for the supplied save included
1,657 terrain disturbance updates in about 105 minutes.

## Live comparison on Windows, 2026-12-18

Use a disposable copy of the attached save. The local game was 0.8.9
build 638 with both DLCs and the archived 0.14.0 and 0.5.3 mod binaries.
ATD warned that its Mine Tower dumping hooks were unavailable on this build.
The world loaded paused at tick 1,335,988 with speed 3 selected. The fence
was visible, both stripe layers were hidden and the post preview was off.
The first projection covered 8,476 Mining, 407 Dumping and 36 Leveling cells.

1. Unpause at the saved speed. Keep the camera and settings unchanged.
   Sample the process working set and private bytes every four seconds.
   Count completed `Terrain disturbance revision=` lines in the game log.
2. Pause, enter `atd_terrain_refresh off` in the console, and resume.
   The last fence stays visible. Its markings can become stale as mining
   continues. Avoid designation edits and tower policy changes because
   they can still request new projections.
3. Pause, enter `atd_terrain_refresh on` and resume. Check the switch
   with `atd_terrain_refresh status`. Close the test without saving.

| Phase | Seconds | Updates | Private MiB | Resident MiB |
| --- | ---: | ---: | ---: | ---: |
| Initial display and simulation | 133.5 | 32 | 8,718 → 8,989 | 4,406 → 4,674 |
| Refresh off | 92.7 | 0 | 8,989 → 8,992 | 4,674 → 4,676 |
| Refresh on again | 93.0 | 22 | 8,992 → 9,057 | 4,676 → 4,741 |

These are consecutive intervals in one process. The first includes startup
allocations. The second and third advanced 2,778 and 2,787 simulation ticks.
Growth resumed during refresh, but a short working set or private byte
increase cannot establish a leak or predict the time to an OOM kill.

## Paused stress test

A temporary probe in a separate ATD 0.14.2 development build used the
same save, AFD 0.5.3 and the same game build. The overlay, projection
cache and fence sources matched the 0.14.0 tag. The simulation stayed
at the loading tick. This isolates replacement of the displayed data
and graphics. It skips mining progress, changing inputs, elapsed play
time and the Proton graphics stack.

- Rebuild the fence from the published perimeter with `BuildFence`,
  show its replacement and dispose the old view. Repeat 80 times.
- Advance the terrain revision and run `RebuildRoutine` through publication
  with the captured layout. Reuse the unchanged traces and regenerate the
  fence. Check the log for `traced=0/8919` and the same 69,800 cut and
  3,687 fill tiles. Run 150 replacements with collections every 25, then
  1,507 more with no forced collection between the two endpoints.
- Track old fence views in the first test and old coverage objects in the
  second using weak references. After Unity has processed the queued
  destroys, count live meshes and check references after collection.
  Compare `GC.GetTotalMemory(false)` with whole-process private bytes.

All 1,657 paused replacements had the same cut and fill counts. The
542 meshes matching the hazard and fence names stayed constant across
the samples. No tracked object survived the final collection, including
80 old views and 1,657 old coverage objects.

| Terrain replacements | Private MiB | Resident MiB | Managed heap KiB after collection |
| --- | ---: | ---: | ---: |
| 0, after the fence test | 8,737 | 4,474 | 2,384,912 |
| 150 | 8,914 | 4,643 | 2,384,868 |
| 1,657 | 9,283 | 4,957 | 2,387,920 |

At all samples from replacement 1,050 through 1,657, private bytes
rounded to 9,283 MiB. The managed heap grew by about 3 MiB between the
first and last collected samples. Those counters cover different parts
of the process. The managed heap measurement alone cannot account for
the change in private bytes.

After this run, the same world resumed at speed 3 for 122.6 seconds.
The 29 updates during sampling included actual terrain changes. Private
bytes rose from 9,291 to 9,296 MiB and resident memory from 4,964 to
4,979 MiB. One more update completed after pausing. The final count was
still 542 matching meshes.

## What remains open

The Windows runs did not reproduce the Linux OOM kill. They show that
the game could reclaim the old fence views and coverage objects in this
test. Neither the paused replay nor the brief live runs cover an hour of
active mining under Proton.

On the affected machine, compare separate launches of the same save at
the same speed with refresh enabled and disabled. Record game process
resident memory and swap separately at regular intervals. Stop before
the system runs low on memory. If growth persists with refresh disabled,
compare another launch with ATD omitted and AFD unchanged. Avoid saving
over the original world during these tests.
