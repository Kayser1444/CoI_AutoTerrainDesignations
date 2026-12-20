# Mining Designations — Architecture Reference
Current as of release: 0.4.0k

## Feature summary

ATD's original core feature set centers on automatic mine-tower excavation planning:

- scan a tower area for candidate products
- decide which 4×4 designation cells are worth digging
- connect reachable regions
- generate an access ramp when possible
- place mining designations
- expose ore composition and excavator priority controls in the inspector

This document covers the pre-farming mining systems that existed through the 0.3.0 line.

## Source files

| File | Role |
|---|---|
| `ATD.Scan.cs` | Main scan and designation-placement pipeline |
| `ATD.RampGeneration.cs` | Ramp candidate collection, validation, and placement |
| `ATD.Cleanup.cs` | Clear, fulfilled cleanup, and leftover cleanup helpers |
| `ATD.DesignationPanel.cs` | Main mine-tower ATD panel |
| `ATD.OreCompositionPanel.cs` | Ore-composition analysis and inspector UI |
| `ATD.PrioritySync.cs` | Sticky per-tower excavator priority propagation |
| `ATD.Settings.cs` | Global settings load/save/migration and purity arrays |
| `ATD.IdleVehicleRelease.cs` | Idle vehicle release and restore logic |
| `ATD.Api.cs` | Supported public API surface |

## Scan pipeline

The main entry point is `CreateDesignationsCoroutine(IAreaManagingTower tower, bool generateRamps, object? inspectorInstance = null)` in `ATD.Scan.cs`.

High-level flow:

1. Resolve the tower area and snap the scan bounds to 4×4 designation origins.
2. Collect debris origins already present in the area.
3. Resolve candidate scan products from the tower ore filter or Auto mode.
4. Sample every 1×1 terrain tile inside each 4×4 designation cell.
5. Build `resourceDetailsByTile` and `productCounts` for the sampled cells.
6. Apply the tower settings:
   - `MaxHeightDiff`
   - `MaxLayersToExcavate`
   - `MaxDepthToDigTo`
   - `OrePurityLevel`
   - `CorridorClearance`
7. Reject poor tiles using three purity-related criteria:
   - minimum ore purity ratio
   - minimum ore height
   - minimum bottom density
8. Filter isolated regions.
9. Fill the rectilinear hull and add corridors according to the clearance setting.
10. When `BottomFlatteningEnabled` is on, strengths 1–9 run that many local smoothing passes (default 5). Each interior cell gives its own elevation half the weight and each edge neighbor one eighth. If only one neighbor exists along an axis, smooth just the part of the height difference above `MaxHeightDiff`. This preserves a steady, traversable slope and avoids sampling across gaps. Each pass reads the previous pass in full. Round the elevation change only after the last pass. With Ore quality Off, discard upward changes so every original target remains covered. Strength 10 instead uses the lowest target in each edge-connected component.
11. Build and smooth corner heights.
12. Place mining designations with `TerrainDesignationsManager.AddOrReplaceDesignation`.
13. Try to generate an access ramp if enabled.
14. Refresh any linked ore-composition panel.

## Product targeting

ATD supports two targeting modes:

- explicit per-tower product selection through the scan filter picker
- Auto mode, which scans useful mineable products first and falls back to cleanup-oriented behavior when needed

The Auto mode is intentionally pragmatic rather than purely ore-only. Through the 0.2.x line it also grew support for debris cleanup and dirt-like cleanup fallback behavior.

## Per-tower settings

ATD stores tower overrides separately from the global defaults. The inspector edits tower-local values; `ATDsettings.json` controls the global defaults used when a tower has not been customized.

Per-tower settings in practice:

| Setting | Effect |
|---|---|
| `MaxHeightDiff` | Limits corner-to-corner roughness between neighboring designation cells |
| `RampWidth` | Controls ramp width; `0` disables ramp generation |
| `MaxLayersToExcavate` | Caps excavation depth relative to the current surface |
| `MaxDepthToDigTo` | Caps excavation at an absolute elevation |
| `OrePurityLevel` | Selects a preset of ore-quality thresholds |
| `CorridorClearance` | Controls corridor widening and connectivity constraints |

## Purity presets

The purity system is backed by four arrays loaded from settings or built-in defaults:

- `minOreHeight`
- `minBottomOreDensity`
- `minOrePurity`
- `minComponentSize`

Each array is indexed by purity level `0..4`.

These arrays are not exposed as first-class API. They are a tunable implementation detail, adjusted through settings and console commands.

## Ramp generation

Ramp generation lives in `ATD.RampGeneration.cs` and is invoked after the main designation region has been decided.

Key points:

- ramps are planned from the current dig layout, not from a separate player-authored path
- the planner builds candidate corridors and scores them
- nearby buildings are treated as occupied tiles and avoided
- the planner can return multiple warning outcomes, not just success/failure

`RampPlacementOutcome` values:

| Outcome | Meaning |
|---|---|
| `Failed` | No valid ramp corridor was found |
| `Truncated` | A ramp was placed but did not reach the surface |
| `Crested` | Ramp placement succeeded cleanly |
| `NotAccessible` | A ramp exists but a valid path from the tower could not be confirmed |

The designation panel exposes these outcomes as a warning icon with a tooltip message.

## Cleanup behavior

`ClearDesignationsForTower` only removes mining designations. It does not blindly clear every terrain designation in the tower area.

Other cleanup helpers exist for ATD's own lifecycle:

- remove fulfilled designations
- remove isolated leftover mining tiles after ramp cleanup

This conservative cleanup behavior is intentional so ATD does not destroy unrelated player or mod-authored terrain work during a normal clear action.

## Ore Composition panel

`ATD.OreCompositionPanel.cs` is independent from the scan-and-place feature.

Important behavior:

- it reads the tower's current `ManagedDesignations` live each time it refreshes
- it excludes dumping designations from the composition scan
- it estimates quantities using the matching `TerrainMaterialProto` and the live mined-quantity multiplier
- it therefore reflects the current Ore Mining Yield difficulty setting
- it works with any current designations, not just ATD-generated ones

The panel also exposes excavator-priority actions for vanilla `MineTower` instances.

## Excavator priority sync

`ATD.PrioritySync.cs` stores a preferred product per tower entity ID and reapplies it to newly assigned excavators.

Behavior:

- if a tower has a stored preferred product, newly assigned excavators that do not already have a product priority inherit it
- on startup/load, ATD can bootstrap a tower preference from the existing assigned excavators if more than half of them already prioritize the same product

This turns excavator priority into a tower-scoped sticky setting instead of a one-off manual action on individual excavators.

## Settings persistence

Global defaults live in `ATDsettings.json`.

`ATD.Settings.cs` handles:

- first-run generation of the settings file
- migration from legacy `settings.json`
- version-stamped file migration when the mod version changes
- preserving user values while adding or updating documented defaults

The file also includes inline documentation comments for end users.

## Public API boundary

The stable public surface for these mining systems is intentionally small and lives in `ATD.Api.cs`.

Supported API categories:

- create and clear mining designations for a tower
- get/set ore filter
- get/set per-tower designation settings
- build and refresh the main ATD inspector panels

Not public API:

- scan heuristics
- purity-array semantics

## Idle vehicle release

`ATD.IdleVehicleRelease.cs` implements automatic vehicle unassignment and re-assignment per mine tower.

### Runtime state

`s_idleReleasedVehiclesByTower` is a `Dictionary<EntityId, List<Vehicle>>` keyed by tower entity ID.

- A key being present means the tower is currently in the released state.
- The value is the list of vehicles that were unassigned; it may be empty if the tower had no vehicles at release time.
- The dictionary is cleared by `ClearIdleVehicleReleaseState()` on world reset.

### Tick behavior

`TickIdleVehicleRelease()` is called in the farming-sync timer block inside `AutoTerrainDesignationsTicker`, once per `FARMING_SYNC_INTERVAL_GAME_SECONDS` (~1 s). For each live `MineTower`:

1. The tower's excavator release flag and truck idle policy are resolved from per-tower settings, falling back to global defaults. Only the `SoftRelease` truck policy enables ATD's truck release flag.
2. If neither the excavator flag nor the truck `SoftRelease` policy is active and the tower is in the released state, vehicles are restored immediately.
3. If either the excavator flag or the truck `SoftRelease` policy is active and there is no active excavation capacity — no pending excavation jobs, a paused tower, no unpaused assigned excavator, or all assigned excavators paused — `ReleaseIdleVehicles` is called for the enabled vehicle classes.
4. If pending excavation work exists on an unpaused tower and an unpaused excavator is assigned or previously released by ATD, `RestoreIdleReleasedVehicles` is called for all tracked vehicles.

### Pending-work check

`HasPendingExcavationJobs(MineTower)` iterates `ManagedDesignations`. A designation counts as pending when its proto matches the mining or leveling designator proto and `IsMiningNotFulfilled` is true. The method returns `true` (safe, do not release) if the proto references are not yet initialized. `HasPendingWork` treats paused towers, towers with no unpaused assigned excavator, and towers whose assigned excavators are all paused as having no active work, so truck Soft release also applies in those cases. A previously ATD-released, unpaused excavator counts as available for restoring the tracked vehicles.

### Release

`ReleaseIdleVehicles` snapshots `AllVehicles`, filters by the enabled release classes (`Excavator` and/or `Truck`), calls `UnassignVehicle(vehicle, cancelJobs: true)` for each non-destroyed matching vehicle, and stores the list under the tower's entity ID. An empty list is stored if the tower had no matching vehicles, which still marks the tower as in the released state.

### Restore

`RestoreIdleReleasedVehicles` iterates the stored list and calls `AssignVehicle` for each vehicle that is not destroyed, not already assigned elsewhere (`vehicle.AssignedTo.HasValue`), and not already in `AllVehicles`. When only one release class is disabled, the restore pass restores that class and keeps the still-enabled class tracked as released. When work returns, all tracked vehicles are restored.

Vehicles cannot be truly soft-assigned to several towers at once because the game-level `Vehicle.AssignedTo` is a single assignment. A released vehicle can appear in more than one ATD tracking list if the player manually reuses it between towers, but restore skips vehicles that are already assigned elsewhere, so the first eligible tower to restore wins and the others leave it alone.

### Truck idle policy

Mine-tower trucks have three idle policies. `ParkAtTower` leaves the vanilla parking job untouched. `StayPut` keeps the truck assigned but suppresses the vanilla mine-tower return-to-tower parking job. `SoftRelease` enables the existing ATD unassign/reassign behavior. The policy is applied through a Harmony prefix on `ParkAndWaitJobFactory.TryEnqueueParkingJobIfNeeded`, guarded to trucks whose target is a `MineTower` so tree planters, tree harvesters, fuel stations, and other vehicle parking behavior are unaffected.

### Per-tower vs global default

`GetIdleVehicleReleaseFlagsForId(EntityId, out bool, out bool)` checks `s_towerSettingsByEntityId` first; if no per-tower entry exists it falls back to `AutoTerrainDesignationsMod.AutoReleaseExcavatorsWhenIdle` and the derived `AutoTerrainDesignationsMod.AutoReleaseTrucksWhenIdle` value. `GetTowerTruckIdlePolicy` resolves the full policy for the parking patch. This means the global defaults apply to towers that have never been customized, and the inspector controls write per-tower overrides that shadow the defaults for that specific tower.

`SetTowerAutoReleaseExcavatorsWhenIdle` and `SetTowerTruckIdlePolicy` in `ATD.State.cs` call `TryRestoreIdleReleasedVehiclesForTower` for the disabled class when the relevant setting is changed, so disabling excavator release or changing away from `SoftRelease` triggers an immediate class-specific restore. The legacy combined `SetTowerAutoReleaseWhenIdle` and boolean truck setter still exist for compatibility.
- ramp scoring internals
- ore composition internals
- priority bootstrap logic
