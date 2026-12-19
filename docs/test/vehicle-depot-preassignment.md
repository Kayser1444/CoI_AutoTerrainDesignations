# Vehicle depot pre-assignment

[CoI report #21685](https://coigame.com/Topic/21685/Incorrect-information) shows the
cancel button on the first truck. The game keeps that button when a slot is
reused, including while it is detached between hovers.

## Tooltip regression

After Debug builds of ATD and AFD, run from the ATD root in PowerShell.
Adjust the game and Mono paths for the installation. The test uses standalone
Mono and does not start the Unity Editor or load a save.

```powershell
$managed='C:\Program Files (x86)\Steam\steamapps\common\Captain of Industry\Captain of Industry_Data\Managed'
$mono='C:\Program Files\Unity\Hub\Editor\6000.0.73f1\Editor\Data\MonoBleedingEdge\bin\mono.exe'
$env:MONO_PATH = $managed
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /out:bin\DepotTooltipContracts.exe tools\DepotTooltipContracts.cs
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
& $mono bin/DepotTooltipContracts.exe "$managed\Mafi.Unity.dll" .\AutoTerrainDesignations.dll ..\AutoForestryDesignations\AutoForestryDesignations.dll
```

The test seeds the game's queue slot and detached button with real tooltip
promises, then invokes each compiled mod's decoration and cleanup methods.
It checks both ownership transitions with identical display names. It skips
native rendering and does not simulate the input scheduler.

For a rendered check, order a truck from a mine tower, open the depot and
hover over the red cancel button. Confirm the tower name. Add a truck directly
at the depot and let the first finish. Hover over the same button again.
The depot truck should have no pre-assignment text or gold border. Repeat with
cancellation, an intervening empty queue, and a forestry tower. Also check a
replacement moving into the slot. If a free truck leaves the front and a free
truck joins the back between updates, the tooltip should move with the tower
order even when the queue length stays constant.

## Command ownership and saves

Run `pwsh -NoProfile -File tools/test-vehicle-orders.ps1` from the ATD root
after building both mods. The script runs the compiled registries and command
hooks with the installed game's scheduler and serialization code. It builds
a minimal scheduler without a world and supplies depot success callbacks.
Each read runs in a fresh process. The script deserializes the scheduler and
both vanilla config objects before loading the selected mods. It checks both
together, each alone and neither. It never writes to the player's saves.

Tower requests use ordinary `AddVehicleToBuildQueueCmd` objects. Each mod
records the object reference before scheduling, then scopes the depot hook
to the command being processed by vanilla. An unowned addition occupies a
free slot. A command that fails after one successful addition keeps that
slot and releases the rest of the batch. The finalizer also runs if the
processor rejects a command before calling the depot. Matching no longer
depends on the order of identical requests or a wall-clock timeout.

Only the existing vanilla config strings carry mod state. Schema 2 retains
the depot queue positions and records an unprocessed order's scheduler
list, slot, depot, prototype, requested count, remaining assignments and
target ID. List IDs 0, 1 and 2 mean `m_mainCommands`, `m_simCommands` and
`m_commandsToProcess`. These private vanilla fields and their ordering are
compatibility dependencies. Keep the mapping stable. If the slot is missing
or its command details differ, the request stays free. Schema 1 retains
queued assignments but drops pending tickets because they contain no
command identity.

## Live regression on 0.8.9

A temporary test command in a paused copy of **ATD test 2** scheduled
three two-truck batches of the same model at depot 4 before the next
processing pass. The first pair was a direct depot request, the next pair
belonged to mine tower 35, and the final pair belonged to forestry tower
1291. The test read assignment targets before completion.

| Load | ATD targets | AFD targets |
| --- | --- | --- |
| Before saving | 0, 0, 35, 35, 0, 0 | 0, 0, 0, 0, 1291, 1291 |
| Both mods enabled | 0, 0, 35, 35, 0, 0 | 0, 0, 0, 0, 1291, 1291 |
| AFD removed | 0, 0, 35, 35, 0, 0 | Removed |
| Both removed | Removed | Removed |

Zero means the mod has no claim on the vehicle. The same save reached
full game initialization without either mod. The AFD-only combination
was tested offline. The live test covers the
depot queue after processing. The offline test covers the earlier save
boundary when a command is still waiting in the input scheduler.
