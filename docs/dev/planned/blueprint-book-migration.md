# Blueprint book migration

This is the implementation plan for [ADR 0009](../../adr/0009-share-blueprint-book-controls-through-autohelpers.md).
The [ownership decisions](terrain-designation-clipboard-blueprints.md#blueprint-book-ownership)
are implemented. BDT owns building enhancements in Library. ATD owns
[Terrain](../in-progress/terrain-blueprint-library.md) and both directions
of import routing.

The migration moves code and tests. Existing building and terrain
libraries, share strings, backup rotation, Cloud rules, clipboard entries
and save data keep their current formats. A player can use either mod
independently. Building blueprint recipients need no BDT installation.

| Repository | Work to deliver | Local plan |
| --- | --- | --- |
| CoI_AutoHelpers | Four reusable controls compiled into the consumers | `docs/dev/planned/blueprint-ui.md` |
| DesignerToolkit | Ordinary Library integration, measurements and native tests | `docs/dev/planned/blueprint-library.md` |
| AutoTerrainDesignations | Terrain integration, both directions of import routing and combined checks | This checklist |

## 0. Establish the baseline

- [ ] Record the source revisions and local changes in all three working
  trees. Several prototype files exist only in the working tree. Include
  them in the comparison. Keep unrelated work separate.
- [ ] Confirm where `external/CoI_AutoHelpers` resolves. ATD, BDT and AFD
  currently use junctions to the same live checkout. Record the helper
  revision used by each build and make its changes available before
  adopting them in either consumer.
- [ ] Preserve the existing [offline and in-game checks](../../test/terrain-designation-patterns.md#phase-4-terrain-tab).
  Use disposable copies of a sparse terrain pattern, a flat pattern,
  a sloped pattern, same-name entries and nested folders. Save pre-change
  examples of a terrain file and share strings. Use only vanilla content
  for the building portability check.

## 1. Extract the UI into AutoHelpers

- [x] Create the opt-in `BlueprintUI` source folder and explicitly include
  it in the AutoHelpers validation project. Keep shared import targets
  and AFD untouched. Validate against ordinary game references before
  adopting the controls in mods that publicize game assemblies.
- [x] Extract in the following order. Each caller passes its localized
  text and owns the lifetime of the controls. No shared registration,
  file access, cross-mod lookups or blueprint data model is needed.

| Prototype in ATD | Shared responsibility | Stays with the caller |
| --- | --- | --- |
| `BookStat` | Horizontal icon, value, tooltip and optional tint | Research checks, choice of tint and text |
| `BlueprintSizeSection` | Complete Dimensions heading, formatting, icons, alignment and unavailable state | Measurement, localized tooltips and insertion point |
| `MovePicker<T>` | Read-only folder navigation, subtree exclusion and destination confirmation | Folder identity and hierarchy, validation, writes, failures and reselection |
| `BlueprintMoveControls` | Three centered icons, hints and arrow availability from position and group size | Sibling group, picker invocation and conversion of the requested final position |

**Checkpoint passed.** The Debug and Release validation assemblies each
contain four internal controls. All 17 headless checks passed in
`tools/BlueprintUIContracts` in AutoHelpers. MSBuild reported zero
`BlueprintUI` sources in ATD, BDT and AFD in Debug and Release and in
ATD Replay Lab at the end of Phase 1.

## 2. Verify the extraction in ATD

- [x] Include `external\CoI_AutoHelpers\src\CoI.AutoHelpers\BlueprintUI\**\*.cs`
  in `AutoTerrainDesignations.csproj` for Debug and Replay Lab, matching
  the existing book feature guards. Preserve normal ATD Release behavior.
- [x] Replace the four local implementations in `src/ATD.TerrainBook.cs`
  and `src/ATD.BlueprintMoves.cs`. Update `src/ATD.TerrainBookDialogs.cs`
  and `src/ATD.TerrainBookFixtures.cs` to use the shared controls. Keep
  both existing adapters in ATD for this intermediate comparison.
- [x] Exercise the two tabs with the pre-migration BDT or ATD alone.
  Verify unchanged moves, placement, previews, imported folders, labels
  with markup and display at 80% UI scale. Compare with the baseline.

**Checkpoint passed.** At phase 2, ATD Debug and Replay Lab each compiled
the four controls from the AutoHelpers working tree. Normal ATD Release,
BDT and AFD had zero `BlueprintUI` compile items. ATD still owned the
building hooks and both directions of import routing. See the
[two-tab check](../../test/terrain-designation-patterns.md#phase-4-terrain-tab)
for the pre-migration measurements and the 80% in-game comparison.

## 3. Prepare BDT independently

- [x] Add the explicit source include to `DesignerToolkit.csproj`.
  Move building geometry from `src/Blueprints/BlueprintBounds.cs` and
  port `BuildingDimensions` from `TerrainLibraryFixtures` to BDT's
  `tools/Update43Contracts`. Preserve the existing batch placement
  calculation and its separate test.
- [x] Port `ShowBuildingDimensions`, `ShowLibraryMoves` and `LibraryMoves`.
  BDT owns the hooks on `BlueprintDetail.SetBlueprint` and
  `BlueprintsLibraryTab.setDetailFor`. Keep the existing vertical cost
  tiles, Markdown controls, recycle bin and placement behavior.
- [x] Give BDT its own localized labels, tooltips and failure messages.
  Port the isolated `CheckNativeBook` scenario to a BDT Debug fixture.
  Disable native library serialization before the first root access.

**Checkpoint passed.** On 2026-12-20 the BDT-only fixture passed at
80% UI scale. A separate session with just the base game and DLCs
imported a building and a nested folder and placed a farm from each.
The test used temporary mod selections on paused New Haven. The source
save and both player libraries stayed unchanged.

## 4. Transfer ownership and combine the mods

- [x] Remove only the two building hooks from `ApplyTerrainBookPatches`.
  Keep `AddTerrainTab` and `RouteBookImport`. Retire the transferred
  building code and tests once the BDT equivalents pass. Remove the
  remaining ATD move source file if it is empty.
- [x] Keep terrain measurements, counts, mixed folder order, placement
  filters, capture, previews, unified history and library operations in
  ATD. Keep `ATD.TerrainBookSharing.cs` responsible for recognizing
  terrain text, prompting, retaining the pasted text and returning
  ordinary imports to the game's handler. Do not remove native dialog
  access as part of the building cleanup.
- [x] Keep ATD's labels used by Terrain. Check `BookMoveFailed` and
  `BookSizeUnavailable` for remaining uses before retiring unused keys.
  Review the English sync diff and check BDT's translation keys separately.
- [x] Split the fixture expectations. ATD's `atd_terrain_book_fixture`
  must pass without BDT and must no longer require added controls in
  Library. Cover the independent ATD case and the combined installation
  with separate expectations. Update the walkthrough and test notes.

**Checkpoint passed on 2026-12-20.** On paused New Haven at tick
224779, the combined run used the ATD Replay Lab build from 16:06:14
and BDT Debug from 16:06:57. A temporary diagnostic checked the actual
postfix registrations and controls in a memory-only building detail.
Both controls came from BDT. Reloading the checkpoint with only ATD
and the DLCs showed zero added building controls and no postfix on
either building detail method. ATD's terrain fixture passed in both
sessions. The [live results](../../test/terrain-designation-patterns.md#phase-4-terrain-tab)
include the screenshot comparison. The regular Debug deployment excludes
the diagnostic.

**Deployment order.** Install the ATD build without building hooks first,
then BDT with those hooks. Restart with the intended pair and verify the
loaded DLL timestamps. An older BDT paired with the new ATD temporarily
lacks the extra Library controls. Installing the new BDT over the old
ATD prototype risks duplicate controls and callbacks. No runtime version
handshake is needed.

## 5. Acceptance checks

**Blueprint book checks passed on 2026-12-20.** See the
[acceptance results](../../test/blueprint-book-migration.md) for the
installation matrix, exact version coverage and the separate ATD
truck API mismatch on build 622. Only build 638 was exercised in game.

Build each affected project in Debug and Release. Use
`-p:SkipModDeployment=true` on consumer builds until the intended test
pair is ready. Inspect the evaluated `Compile` items with
`dotnet msbuild <project> -getItem:Compile -property:Configuration=Debug`.
Repeat for Release and ATD Replay Lab with `-p:EnableReplayLab=true`.
Check each shared file occurs once in each opted-in configuration.

- [x] Check the supported game versions against the existing compatibility
  paths for detail layouts, search, folder navigation and import dialogs.
  Leave verified version metadata unchanged.
- [x] Run the [ATD offline runner](../../test/terrain-designation-patterns.md)
  and the BDT Update43 contracts. Verify both live fixtures separately
  against disposable data. Inspect the game log for UI errors.
- [x] At 80% scale, inspect the four-way arrow, centering, lower icon
  strokes and description clearance. Check switching items repeatedly,
  reselection after moves, empty folders, duplicate names, search,
  cancellation and research refresh. A single click moves one position.
- [x] Run the following installation checks. AFD is a negative control
  and needs no source changes.

| Installation | Required observations |
| --- | --- |
| AFD alone | Ordinary book, no Terrain tab or extra controls. |
| ATD alone | Complete Terrain workflow. No extra building controls. Terrain strings pasted in Library and native strings pasted in Terrain offer a switch. Cancel writes nothing. Switching retains the original text until Import. |
| BDT alone | One Dimensions section for a building and one move row for an eligible item. Folders stay first. Ordinary imports and Hub links use the game. No terrain handling. |
| ATD and BDT | Each tab has one applicable set of controls. Each operation changes only the intended library. Existing terrain files and strings still open. BDT research refresh, placement and Markdown still work. |
| Remove either mod | Reopen a disposable save with the other mod. Its library remains usable. Restoring ATD reveals the existing terrain library. |
| Vanilla recipient | Import a base-game building and a nested folder exported by BDT. Place an entry from each without either mod. |

**Rollback.** If the combined check fails, withdraw the new BDT building
hooks before restoring an earlier ATD prototype. Restore a known compatible
pair of mod builds. Keep player files untouched. If a source rollback
is necessary, restore the consumers before removing shared helper sources.
