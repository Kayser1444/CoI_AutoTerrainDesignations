# Farmland overlay prototype

The Debug build uses the vanilla terrain designation renderer for purple
farmland previews. The preview proto is unregistered and reaches only the
renderer. The probe cells live in memory for the current game session.

## Reproduce the renderer checks

Use the Strategic Marina test save `Save 2026-10-25, 11-25-37.save` with ATD
enabled. The default saved camera faces the sample cells. Run these commands
in the game console or through the local game's `GameConsoleCmd`.

| Commands | Observed in the game and screenshots |
|---|---|
| `atd_farmland_probe_cell 488 1488 7`, `atd_farmland_probe_cell 492 1488 7`, `atd_farmland_probe_show true` | Both 4×4 cells appeared in purple. |
| `atd_farmland_probe_cover 488 1488 true` | The vanilla yellow mining preview replaced one purple cell. The other stayed purple. |
| `atd_farmland_probe_cover 488 1488 false` | The purple cell returned. |
| `atd_farmland_probe_show false`, then `atd_farmland_probe_show true` | The purple cells disappeared when the renderer deactivated and returned when it activated again. |

`atd_farmland_probe_status` logs the renderer state and the number of cells
drawn and covered. `atd_farmland_probe_clear` clears the probe cells.

The cover command exercises the renderer's vanilla preview entry point. The
test covers the preview slot and overlay lifecycle with two cells. Materialized
work, ordinary tool input, cache persistence, and large areas need their own
checks as the feature is built.

## Reproduce the no-ATD load

With the purple previews visible, run `atd_farmland_probe_save Dec05Overlay`.
After the save finishes, run `atd_farmland_probe_load_without_atd Dec05Overlay`.
Use a fresh alphanumeric suffix for a new run. The latter command uses the
normal game loader with the current fixture's active mod list minus ATD.
This tests the removal contract while the renderer prototype is in use.

On 2026-12-05, Captain of Industry 0.8.8 loaded the new
`FarmlandOverlayProbe-Dec05Overlay.save` with ATD omitted and the fixture's
other mods still enabled. The native log reached `Loaded game` and
`Game was initialized` without an ATD startup banner. The API reported the
same playthrough and a new session. Unpausing advanced the simulation from
tick 9341 to 9364 before it was paused again. The test process then closed
normally. The original fixture was used only as the input save.
