# Access warning regression on Geonik

Use a Debug build and the paused local fixture `Geonik/annoying warning`.
The original session and both test launches were at tick 2573579, game ID
429497999650557288. Do not overwrite the fixture. The test needs tower
1034, no other active cluster warnings and no existing mutes.

1. Run `atd_access_review 1034 status`. Expect Off, reviewed=0 and alerts=0.
2. Run `atd_access_review 1034 on`. Allow a UI poll and run status again.
   Expect Auto, reviewed greater than zero, blocked=0 and uncertain=0.
3. Run `atd_access_review 1034 trace` for the old tower-only search.
   Run `atd_access_review 1034 wide` to extend its bounds by 256 tiles on
   each side. Run `atd_access_review 1034 seed` for the corrected search.
4. Run `atd_access_review 1034 exercise`. The Debug command isolates the
   tower-only result, supplies a later simulation step and an earlier
   terrain sample, exercises mute and unmute, and round-trips the actual
   settings JSON in memory. All six checks should be True. It restores
   the original watch and removes its temporary mute in a finally block.
5. Run `atd_access_review 1034 off` and check status after a poll.
   The review counter should stop advancing and alerts should remain zero.

## Observations on 2026-12-26

| Search | Ground visited | Reachable designation squares | Pending squares flagged before stall filtering |
| --- | ---: | ---: | ---: |
| Tower only | 6,043 | 0 | 207 |
| Tower only, wider bounds | 38,086 | 0 | 207 |
| Tower and matching excavators | 25,102 | 609 | 0 |

The start was (876, 742) for clearance width 3 and reach 7. Excavators
6722, 8648 and 16702 stood on pathable tiles (940, 671), (949, 685) and
(917, 651). Neither tower-only search reached any of them. Of 207 pending
mining orders, 46 were ready and three had jobs. The assigned orders
were (920, 648), (940, 668) and (952, 684). Adding vehicle starts alone
made every projected square reachable before the side-dig check.

All six control checks passed. The normal watch went from Off with zero
reviews to Auto with reviewed revision 3 and zero alerts, then back to Off.
The initial test kept the simulation paused. The follow-up below covers
the inspector controls and a full game save and restart.

## Inspector and disk persistence regression

Use a Debug build with `-p:EnableReplayLab=true`. Copy the original file
to a new world named `ATD-Access-Lab` as `Baseline.save`. Launch the copy
paused. The commands below are arguments to `atd_access_review 1034`.
Send each command separately and allow the UI to lay out between clicks.

1. Run `on`, wait for the review, then run `ui-replay`. This replaces the
   watch result with the original tower-only proof and focuses the alert.
   Expect 207 blocked orders, one alert and zero mutes.
2. Run `ui-inspect`, `ui-gear` and `ui-state`. If the panel is collapsed,
   use `ui-expand` before opening the gear menu. Check that only the mute
   action is visible. Run `ui-mute` and `status`. Expect zero alerts and
   207 muted orders. Reopen the gear menu and check only restore is visible.
3. Close the menu with `ui-gear`. Run `ui-save` and wait for the game log
   to confirm the completed save. The command refuses to overwrite an
   existing `Muted-cluster.save`. Use a fresh lab world for repeat runs.
4. Restart the game with the new file. Run `status` before `ui-replay`.
   Confirm all 207 mutes loaded. Replay the same failure and check that
   there are 207 blocked orders and no alert.
5. Run `ui-inspect`, `ui-gear`, `ui-state`, `ui-unmute` and `status`.
   Expect one alert and zero mutes. Discard these in-memory changes.

The fixture checks the hit target at the center of each rendered button
and sends UI Toolkit pointer-down and pointer-up events. It uses the
game's inspector manager to select the tower. It never directly calls
the mute or unmute handlers.

### Results on 2026-12-26

| Check | Blocked orders | Muted orders | Alerts |
| --- | ---: | ---: | ---: |
| Tower-only replay before clicking mute | 207 | 0 | 1 |
| Inspector mute | 207 | 207 | 0 |
| New game process, before replay | 0 | 207 | 0 |
| Same tower-only replay after reload | 207 | 207 | 0 |
| Inspector unmute | 207 | 0 | 1 |

The gear menu showed only the applicable action in each case.
The game wrote a 10,386,095-byte test save. The Debug save scanner
reported no ATD references in world data. The original Geonik save and
the baseline copy had identical SHA-256 hashes before and after the test.
