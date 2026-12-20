# Blueprint book migration acceptance

On 2026-12-20 we checked the [ownership split](../adr/0009-share-blueprint-book-controls-through-autohelpers.md)
on the paused New Haven checkpoint at tick 224779. The live game was
0.8.9 build 638 at 1920 × 1080 and 80% UI scale. The standard DLCs were
enabled throughout. Mod selections applied only to the current session.

## Assemblies and controls

The ATD, BDT and AFD junctions all pointed to the same AutoHelpers working
tree. The base revisions were ATD `9b51165`, BDT `113e3fc`, AFD `860d741`
and AutoHelpers `3c21f9e`. All had local changes. The four helper files
were untracked. Their SHA-256 prefixes capture the versions actually used.

| Shared source | SHA-256 prefix |
| --- | --- |
| `BlueprintMoveControls.cs` | `ef74e944fa6e` |
| `BlueprintSizeSection.cs` | `b59d27a3ef92` |
| `BookStat.cs` | `d0ecef2ee47e` |
| `MovePicker.cs` | `b36606bc541f` |

Debug and Release builds passed for all four projects against build 638.
MSBuild's evaluated compile lists included each file once in AutoHelpers
and BDT Debug and Release, and ATD Debug and Replay Lab. AFD Debug and
Release and ATD Release included none. The 17 AutoHelpers UI checks,
ATD's .NET Framework clipboard suite and 14 embedded groups, BDT's
placement contracts and 22 other contract groups passed.

## Version coverage

The [published API changes](https://coigame.com/Modding/Api-Changes)
cover 0.8.8d to 0.8.9. The cached [0.8.9 export](https://coigame.com/Modding/Api-Changes/0.8.9/Download)
matched its recorded SHA-256. The added surface and decal remapping
methods are already used by the game's placement controller. Keep
delegating placement to that controller. The changes do not replace
the private detail, navigation or import hooks.

All ten checked signatures matched across 0.8.8 build 622, 0.8.8d
build 633 and 0.8.9 build 638. They cover the window constructor,
`SetBlueprint`, `setDetailFor`, `updateItems`, `setFolder`,
`NavigateToItem`, `tryFindParentFolder`, `onStringImportClick`,
`importString` and `setStringToPreview`. The current book code had
no unresolved game references on these sets.

- **638** was the only live runtime. All game references in the Debug
  assemblies resolved.
- **633** used archived game references, including publicized Unity
  and Base assemblies, with supporting libraries from the current game.
  The build identifier of Base was not independently confirmed. ATD
  Debug, BDT Debug and Release, and AutoHelpers Debug compiled. The
  638 Debug builds of these projects also resolved against this set.
- **622** used the archived set plus the installed Newtonsoft.Json,
  missing from that archive. BDT Debug and Release and AutoHelpers
  Debug compiled. The complete ATD Debug build failed in truck dumping
  code. The only unresolved ATD member in a separate reference scan
  was `TerrainDumpingManager.TryFindClosestReadyToDump`. The older
  overloads are outside the book migration. This result cannot establish
  general ATD support for build 622.

The BDT fixture now resolves the terrain manager through the game's
resolver and reads the search field. The controller's terrain field and
the deferred search query field were introduced after 0.8.8. The
placement toolbars use the existing button and toolbox item APIs to
keep disabled states and live key rebinding on both versions.
No manifest versions changed.

## In-game procedure

Use a fresh paused test world with an unlocked farm at each reload.
Run [the terrain and building fixtures](terrain-designation-patterns.md#phase-4-terrain-tab)
before opening a building placement preview, which adds a clipboard entry.
Use a temporary terrain directory and a native Library with serialization
disabled before the first root access. Compare save and library hashes
before and after the sessions. Do not write to the system clipboard.

The temporary test driver changed the mod list for each load of the
same checkpoint. It read the existing Terrain library and imported a
share from it into a separate temporary directory. It counted tabs,
import hooks and building controls across assemblies. In each session
it passed a native building and a nested folder to the game's import
handler. The Hub test checked that the game dispatched blueprint ID 9,
version 3 and the expected destination to its Hub handler. A temporary
interceptor stopped the network request at that boundary. The test did
not download any Hub content.

For BDT, the driver generated Markdown for the selected building and
nested folder without overwriting the clipboard. It opened the native
placement preview, verified one copied entity, then canceled. The
vanilla recipient test separately placed the buildings.

## Results by installation

| Active mods | Result on the paused checkpoint |
| --- | --- |
| ATD, BDT and AFD | Three tabs, one Terrain tab, one building Dimensions section and one building move row. Both live fixtures passed, including canceling the switch in each direction and canceling a pending native import. |
| BDT alone | Two tabs, no terrain routing, one Dimensions section and one move row. Native imports, Hub dispatch, Markdown and placement preview passed. |
| AFD alone | Two tabs, no terrain routing, no added Dimensions section and no move row. Native imports and Hub dispatch passed. |
| ATD alone | Three tabs, one Terrain tab and no added building controls. Five existing terrain entries reappeared. A share imported into a temporary library and survived reopening. The independent terrain workflow also passed in phase 4. |
| ATD and BDT | Three tabs, one Terrain tab and one of each building control, both from BDT. The five terrain entries remained available. Import, research refresh, folder moves, Markdown and placement preview passed. |
| Base game and DLCs | The phase 3 vanilla session imported a building and a nested folder and placed a farm from each. The final paired run produced byte-identical exports, so the same recipient result applies. |

The phase 5 Library detail matched all 128,877 pixels of the phase 3
reference area at 80% scale. The [phase 4 comparison](terrain-designation-patterns.md#phase-4-terrain-tab)
also covers the Terrain detail, icon centering and clearance.

The game logged removal of eight missing ATD notification prototypes
when loading the checkpoint without ATD. They match the identifiers in
[ATD.Notifications.cs](../../src/ATD.Notifications.cs). Both sessions
loaded successfully. No blueprint errors appeared in the log. The save
and both player libraries had unchanged SHA-256 hashes after the tests.
The temporary driver is excluded from normal builds.
