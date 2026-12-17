# ATD migration to PlayerPrefs

ATD uses AutoHelpers for settings that follow the player across worlds.
Each save owns its gameplay rules, entity settings and operational state.
The only legacy file to import is
`<game data root>/ModConfigs/AutoTerrainDesignations/ATDsettings.json`.

## What belongs where

| Scope | Owner | Effect of a change |
| --- | --- | --- |
| Player | `AutoTerrainDesignations.Player.*` in PlayerPrefs | Applies locally across worlds. An entity's saved panel choice still takes precedence over its initial presentation. |
| New-world defaults | `AutoTerrainDesignations.NewWorld.*` in PlayerPrefs | Seeds a new world. Editing a preference leaves existing worlds alone. |
| This world | Vanilla mod configuration in the save | Holds the active rules and the defaults used by entities in this world. |
| Entity | Existing records in the save, identified within this world | Holds a particular entity's overrides and relationships. Loading an entity never publishes its values to PlayerPrefs. |

The inheritance order for a configurable gameplay value is factory
default, new-world preference, saved world default, then explicit entity
override. Apply only the levels that exist for that value. A sorter route
already points to a specific destination in one world. It has no meaningful
player or new-world default.

### Save contracts

The four keys in [config.json](../../../config.json) and the notification
purge and restore lifecycle are unchanged. ATD remains removable.

| Save key | State that stays in the save |
| --- | --- |
| [atdTowerSettingsStateJson](../../../src/ATD.TowerSettingsConfigPersistence.cs) | World settings, Default Mine state, tower scan and clearance overrides, ore filters, idle policies, dumping priority, overlay and panel overrides, pending removals and generated work. |
| [atdOreSorterExports](../../../src/ATD.OreSorterExports.cs) | Each Ore Sorting Plant's export priority, assigned-truck enforcement, truck IDs and routes, including destination and optional product ID. |
| [atdPendingVehicleAllocations](../../../src/ATD.PreAllocationRegistry.cs) | Depot queues and allocation tickets that refer to depots, towers and vehicle prototypes. |
| [atdFarmlandIntent](../../../src/ATD.FarmlandIntent.cs) | This world's farmland intent and designated cells. |

Use the same ownership rule for future entity types. Never copy IDs, route
destinations, assignment lists, terrain coordinates or pending work into
player preferences. The entity scope does not require a shared entity table
or a rewrite of the sorter, allocation or farmland formats.

## Legacy field inventory

The revision 7 writer emitted 60 scalar settings and four arrays of five
entries under `purityLevels`. Two scalars are compatibility inputs. The
[preference registry](../../../src/ATD.Preferences.cs) has 54 personal keys
and 23 new-world keys. A valid legacy `farmingPanelCollapsed` flag is ignored.
Comments, `settingsVersion` and
`settingsDefaultsRevision` are metadata.

| Destination | Legacy fields |
| --- | --- |
| Player, diagnostics and appearance | `diagnosticLevel`, `farmlandColor`, `readyFarmlandColor`, `includeLandslides` |
| Player, initial panel state | `terrainDesignationsPanelCollapsed`, `oreCompositionPanelCollapsed` |
| Player, notifications and debug overlays | `excavatorCompletionNotifications`, `rampNotificationsEnabled`, `cursorOverlayEnabled`, `experimentalAccessSearchOverlayEnabled`, `experimentalAccessPotentialOverlayEnabled`, `accessClusterOverlayEnabled` |
| New-world defaults for towers | `maxSlopeHeightDiff`, `vehicleClearance`, `maxLayersToExcavate`, `maxDepthToDigTo`, `orePurityLevel`, `excavatorIdlePolicy`, `truckIdlePolicy` |
| New-world defaults for existing world rules | `dumpingPriority`, `accessAvoidOcean`, `accessAvoidBuildings`, `useWorkerThread`, `experimentalHybridAccess`, `globalPathfinder`, `reduceOversizedAreas`, `filterOreSpikes`, `allowRampsOutsideTowerAreas`, `accessHarvestDisruptedTrees`, `accessAllowDigToRemoveDebris`, `accessQuickRemoveDebrisPolicy` |
| New-world defaults for terrain disturbance | `miningHazardOverlayEnabled`, `dumpingHazardOverlayEnabled`, `hazardFenceEnabled`, `miningHazardFencePreviewEnabled` |
| Player, global planning controls | `bottomFlatteningEnabled`, `bottomFlatteningStrength`, `suppressLegacyAccessRamps` |
| Player, local debris requests per frame | `batchSize` |
| Player, global pathfinder costs and geometry | `accessLandscapingCostDistanceScale`, `accessPropCleanupLandscapingCost`, `accessLandslideRunPerHeight`, `accessGeneratedVFixedCost`, `accessDirectWorkWeight`, `accessSideRayWeight`, `accessRaySlopeConservatism`, `accessRayEndBuffer`, `accessCandidateRayMaxDistance`, `accessRayMaxCost`, `accessRayUnresolvedPenalty` |
| Player, local resource limits | `accessMaxVisitedNodes`, `accessSearchTimeoutSeconds`, `accessSearchFrameBudgetMs`, `accessSnapshotMemoryCeilingMiB`, `accessManagerAutomatedFrameBudgetMs`, `accessManagerInteractiveFrameBudgetMs`, `accessManagerPausedMaxFrameBudgetMs` |
| Compatibility inputs only | `rampWidth` supplies the old mode if `vehicleClearance` is absent. Derive `minCorridorClearance` from the mode. |
| Player, global ore quality tables | `minOreHeightByLevel`, `minBottomOreDensityByLevel`, `minOrePurityRatioByLevel`, `minComponentSizeByLevel` |

Retaining global tuning means that changing a threshold or search weight can
affect future plans in existing worlds. The selected ore quality level belongs
to the tower. The thresholds that define each level remain shared. Keep
resource limits local across devices. Free excavation
(`defaultMineEnabled`) already belongs to the world and has no legacy global
key. Preserve its existing missing-field behavior.

## Load order and compatibility

1. [Initialization](../../../src/ATD.State.cs) clears the previous world's
   runtime state. On the Unity thread, ATD creates a fresh AutoHelpers
   preference store for `Manifest.Id` and captures the factory values.
2. [The legacy reader](../../../src/ATD.LegacySettings.cs) reads only the
   external file resolved from `IFileSystemHelper.GameDataRootDirPath`.
   Update 4.3 can replace the install directory. ATD ignores both
   `ATDsettings.json` and `settings.json` there. Native Controls owns the
   corner shortcut.
3. Stored preferences and explicit resets take precedence over validated
   legacy values. Missing keys remain eligible after a partial import.
   AutoHelpers stores finite floats in invariant culture. Depth uses a
   signed integer string or `unlimited`. All four ore tables must validate
   before any of the twenty values are imported.
4. New worlds start with the preferred values. Schema 1 saves can include
   an optional `towerDefaults` object alongside `worldSettings`. Both are
   applied before restoring individual towers. Omitted values in older
   saves take their first baseline from the available defaults, then the
   next normal save records it. Irrecoverable omissions include an explicit
   Auto clearance that an older writer skipped in a T3 world. The new
   writer compares against this world's clearance.
5. AutoHelpers records a receipt only for a recognized, validated external
   file. A later launch must verify the file hash, imported values and reset
   markers before cleanup. A world switch within the same process does
   not qualify. ATD never generates or rewrites a settings file.

## Editing preferences

The [settings UI](../../../src/ATD.ModSettingsTab.cs) binds **Defaults**
to the stored preferences and **This World** to live values. Only **Use for
new worlds** publishes the visible world controls. Free excavation stays
world-specific. Resetting a tab touches only the settings on that tab.
Farmland color commits and the ore panel's landslide toggle write their own
keys. See the [player guide](../../player/mining-designations.md#settings-and-console-commands)
for the five tabs and console commands. PlayerPrefs access stays on the
Unity thread. Search workers consume the existing planning inputs.

## Steam Cloud

ATD imports AutoHelpers' `CoI.SteamCloud.targets` and attaches the store on
the Unity thread before importing settings. The 45 eligible personal keys
and 23 new-world defaults share `coi-autohelpers-preferences-v1.json` with
AFD and BDT. The nine local exceptions are diagnostics, the debris request
rate and the seven Pathfinder resource limits. The per-device switch is
outside the registry and tab resets. Save records and migration receipts
never participate in sync.

AutoHelpers compares timestamps per key and represents resets explicitly.
Previously unstamped preferences seed missing entries. A valid existing
cloud entry takes precedence on first sync. Local edits made offline or
with sync off can merge on the next enabled world load.

## Verification

[ATD migration fixtures](../../../src/ATD.PreferenceFixtures.cs) run in the
[standalone runner](../../../tools/AccessV2FixtureRunner/Program.cs) against
the compiled mod. AutoHelpers' `tools/PreferenceContracts` exercises
invariant float storage, retry, reset and restart cleanup.

For live verification, load an older save, inspect all five tabs, copy a
world default and verify that changing it on **Defaults** leaves the world
alone. Save and reload two worlds with overlapping entity IDs. Check tower
overrides, Ore Sorting Plant priorities, routes and assigned trucks, depot
tickets and farmland cells. Verify the migration file survives an in-process
reload. Restart CoI to verify cleanup. Load a copy without ATD to confirm
removability. Saving while ATD is absent can discard its vanilla config cache.
