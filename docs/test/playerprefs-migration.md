# ATD PlayerPrefs migration checks

See the [storage and load order](../dev/done/playerprefs-migration.md) and
[settings guide](../player/mining-designations.md#settings-and-console-commands).

## Steam Cloud and resets on 2026-12-17

- The Debug builds of AutoHelpers, AFD, DesignerToolkit and ATD passed. All
  12 ATD fixture groups passed, including a simulated second device using
  the shared file format. It kept the saved world and tower overrides, used
  the synced defaults and retained local limits. The AutoHelpers preference
  contracts and 32 Steam Cloud checks passed.
- In the Replay Lab build on 0.8.8d build 633, run `atd_settings_reset_test`
  on a loaded world. The test constructs the Player controls and a Defaults
  page with one toggle. It checks the initially disabled reset, enables it
  with an in-memory edit, opens confirmation, then restores the target value.
  The button disabled and the confirmation closed without a preference save.
- With sync enabled, the Steam cache contained four ATD player preferences
  and four new-world defaults. No local-only keys appeared. Both previous
  DesignerToolkit records remained. Steam logged a successful upload of
  the shared file. The next normal Debug launch left its hash and timestamp
  unchanged. The second PC was simulated. Both English and Swedish trials
  returned no translation errors. The English bundle was restored.

## Verified on 2026-12-16

- Debug builds of ATD, AutoHelpers, AFD and DesignerToolkit passed.
- AutoHelpers preference contracts passed, including finite float conversion,
  partial file retry, explicit resets, changed files and interrupted writes.
- All 12 ATD fixture groups passed. The .NET Framework host encountered
  a missing `Array.Fill` in a game dependency. The .NET 8 host ran the
  compiled fixture executable against the Debug DLL. The migration group
  covers old defaults, custom tuning, isolated edits, unlimited depth, an
  explicit Auto tower in a T3 world, and overlapping tower and sorter IDs.
- The compiled importer accepted 78 values from a full revision 7 file.
  A memory-backed store and disposable file reproduced an in-process reload,
  later-launch cleanup and startup without the file.
- Read-only inspection during a concurrent CoI session confirmed the
  78 markers, 15 non-default values and both receipt hashes. The external
  file remained unchanged. This session used an earlier development build.

## In-game verification on 2026-12-16

CoI 0.8.8d build 633, ATD 0.13.1 Debug. The original external file was
already gone and the receipt was `done` before this run. The backup matched
the original SHA-256. Cleanup occurred during an intervening game launch.

The instrumented build (21:53:56) used a temporary local test helper to
invoke live UI callbacks and CoI's save serializer while paused. The shared
window was hosted by a Release build of DesignerToolkit, so its optional
Debug inspection endpoint was unavailable. The helper visited the actual
ATD pages in the shared window. This exercised controls programmatically
and did not assess the visual layout.

- All five tabs built and activated. Changing **Filter ore spikes** on
  **This World** left **Defaults** unchanged. **Use for new worlds** copied
  the value. The open window showed the updated toggle on the next sync.
- Editing **Defaults** left the world unchanged. A row reset restored the
  preferred value. Cancelling a group reset preserved the change and
  confirming it restored the preference.
- All 94 ATD PlayerPrefs entries matched the baseline after the UI test,
  including the 15 overrides, 78 migration markers and completed receipt.

### Save isolation and removability

The two [source fixtures](../../tools/AccessV2FixtureRunner/worlds.csv)
were `nh` at tick 224779 and `ys` at tick 763807. Their SHA-256 hashes
matched the fixture list before and after the tests. Three independent
files were written outside the Saves directory. A and B started from
separate loads of `nh` to guarantee overlapping IDs. C started from
`ys` to verify a different game ID. Each row matched after native reload.
Priorities below are the raw values used by ATD.

| Copy | World clearance / priority | Tower ID, clearance, priority, ore filter | Plant ID, priority, truck enforcement | Destination, product, truck | Depot ID, allocated orders | Cell (128, 128) height |
| --- | --- | --- | --- | --- | --- | --- |
| A | T3 / 4 | 40, Auto, 9, explicit empty | 37, 6, on | 40, all, 1286 | 4, 1 | 6 |
| B | Off / 5 | 40, T1, 10, Dirt | 37, 7, off | 40, Dirt, 1287 | 4, 1 | 7 |
| C | Off / 6 | 455, T1, 11, Dirt | 448, 8, off | 455, Dirt, 7 | 27768, 1 | 8 |

A matched again after C. The depot check covered a ticket consumed by a
queued build and the restored tower allocation. The farmland check covered
intent at a fixed cell. The simulation stayed paused throughout.

A also loaded successfully with ATD omitted from the session mod list.
CoI reached a fully initialized, API-responsive world at tick 224779 with
both DLCs, AFD and DesignerToolkit. No save was made with ATD absent.

### Standard Debug deployment

The standard Debug solution build passed with zero warnings and errors.
All 12 fixture groups passed again. The installed DLL matched the build
output and contained no local test helper. A fresh CoI process reported
the expected DLL timestamp `2026-12-16 22:03:01` and fully initialized
`nh` at tick 224779. The 94 ATD preference entries matched again.
`atd_get_settings` confirmed Trace diagnostics, disabled disturbance
overlays and fence, the saved filter default and the expected ore tables.
Both managed test processes closed normally.

The game still warns about eight existing translation IDs that lack the
ATD prefix. This warning is unrelated to preference storage.
