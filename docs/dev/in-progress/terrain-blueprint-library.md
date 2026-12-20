# Terrain blueprint library

Phase 3 supplies the player-wide library. Phase 4 adds the **Terrain**
tab beside Library and Hub in all builds from ATD 0.15.0. Entering
Terrain opens the library. The first successful edit creates its file.

[ATD owns Terrain and import routing](../../adr/0009-share-blueprint-book-controls-through-autohelpers.md).
BDT adds dimensions and move controls to the ordinary Library. Each mod
compiles the same AutoHelpers controls and supplies its own measurements,
translations and operations. Either mod can be used on its own.

## Using the book

1. Open **Blueprints → Terrain**. Choose a folder or create one with the
   folder button next to **New**. Search includes subfolders.
2. Click **New** and drag over existing designations. The four filters
   apply only to this capture. Name the result and click **Save**.
3. To replace a saved pattern, select the blueprint and click **Update**
   beside **Place**. Select a new area using the capture filters. The
   book reopens with the same blueprint selected. Its name, description,
   folder and position stay the same. Right-click or press Escape to
   cancel without saving. Updating leaves clipboard history alone.
4. Select a blueprint or folder and click **Export to string** in the
   detail panel, then **Copy string**. Open the destination folder,
   click **Import from string** beside the new-folder button, then
   **Paste string**. The system clipboard carries the entire item.
5. **Place** uses the four filters below the selected blueprint. It
   creates a snapshot in placement history. Right-click outside a drag
   to return to the same selection. A clipboard recall has no return
   action.

The [tab](../../../src/ATD.TerrainBook.cs) keeps Library and Hub at
their native indices. The designation icon returns to the terrain root.
The folder tiles use the game's library tint. Select a folder or blueprint
to edit its name or description with the native inline controls. Place,
Update and the placement filters share a row above Export and Delete.
The bottom bar shows **Synchronized** when the local library has loaded
or saved successfully. Hover for the file path and local backup count.
**Failed to save** indicates a write error. Steam Cloud uploads run
separately and the game does not confirm them through this label.

The [Terrain controls](../../../src/ATD.TerrainBookDialogs.cs) appear
below the description of a selected blueprint or folder. Click the
four-way arrow, browse to a different folder and choose **Move here**.
The picker excludes the selected folder and its descendants. Left and
right move the selection one position in its containing folder. Terrain
allows folders and patterns in any order. Moving a search result opens
its destination and keeps the item selected. With BDT installed, Library
has the same buttons with separate ordering for folders and buildings.

Drag a blueprint or folder to reorder it. The gold line shows the
insertion point. Use either half of a blueprint or the narrow left and
right edges of a folder. Drop on the center of a folder to move inside
it, or on the Up tile to move to the parent. The current folder stays
open so you can move more items. Press Escape or release outside a
target to cancel. Search results span multiple folders, so use the
move buttons there. The folder picker also works across pages.

The [preview renderer](../../../src/Blueprints/TerrainThumbnail.cs)
projects the four saved corners and their mean center height onto a
transparent background. It looks down at 30° with a 35° rotation around
the vertical axis. This gives every world the same view, including when
the target elevations lie below the ground. It uses the game's Mining and
Dumping colors, the configured Farmland color and the slope chevron setting.
Leveling splits each cell between Mining and Dumping. The tab generates
both views locally and stores no image data in the library or share string.
A page holds at most 48 thumbnails. Changing folders,
switching tabs or closing the book releases the old textures.
The [sharing controls](../../../src/ATD.TerrainBookSharing.cs) use the
game's string dialog. For a wrong-tab import, **Switch** retains the
text until **Import**, cancellation or closing the book.

## Blueprint dimensions

In Terrain, **Designations:** lists the counts by type below the preview.
**Dimensions:** follows those counts. Map Bounds shows X × Y in terrain
tiles. Height Clearance shows the vertical span in levels. Both describe
the complete saved blueprint before filtering or manual offsets.

On Terrain, hover Map Bounds for the dimensions in designation cells and
the total count. Hover Height Clearance for the lowest and highest target
corners relative to the reference elevation. A flat pattern spans zero
levels. Each designation icon shows its own count. Hover the icon for
the type and any missing unlock.

With BDT installed, Library shows the same icons after the cost sections.
BDT measures saved building geometry independently of terrain patterns.

## Library operations

Open [TerrainLibrary](../../../src/Blueprints/TerrainLibrary.cs) with the
game's `IFileSystemHelper` when entering the Terrain tab. Keep the instance
with the book. Never attach it to the world or its save. ATD ships its own
Newtonsoft.Json DLL and MIT notice because older game installations can
lack this dependency. The manifest loads it after Harmony and before ATD.
The loader can reuse a matching assembly already loaded by the game.

- Use the root ID `Guid.Empty` for the top level. Every other folder or
  blueprint has its own persistent ID. Keep the folder and selected IDs
  across placement and resolve them again with `Find`. Names can repeat.
- `Search` returns the folder's children in order for an empty query. A
  nonempty query searches names and descriptions throughout that subtree,
  ignoring case. `ParentOf` locates a result's containing folder.
- `AddFolder`, `AddBlueprint`, `UpdateBlueprint`, `Edit`, `Move` and `Delete` each commit a
  single change. Move takes the final zero-based index. It can reorder,
  move a whole subtree or move an entry up to an ancestor. Cycles and
  edits to the root are rejected. Deleting a folder deletes its contents.
- `UpdateBlueprint` replaces the pattern and version metadata by ID.
  It commits against the library opened before capture so a concurrent
  disk edit is detected. An identical pattern with the same version
  metadata leaves the file and backups untouched.
- Read `Pattern` for the full saved blueprint. At **Place** time use
  `FilterForPlacement` on that immutable pattern. Only the resulting
  snapshot enters the clipboard. The stored pattern remains available
  for the details panel, thumbnail and export.
- `IsTerrainString` recognizes the versioned prefix, including a future
  version. `Export` and `Import` operate on strings. The tab owns the
  system clipboard, wrong-tab prompts and destination choice.

## Format version 1

The [JSON codec](../../../src/Blueprints/TerrainLibraryJson.cs) streams
UTF-8 without a BOM. The document has an integer `version` and one
`root` folder. Each entry has a 32-digit hexadecimal `id`, a `kind`,
a `name` and a `description`. Folders store an ordered `children` array.
Blueprints store `gameVersion`, `atdVersion`, `width`, `height` and `cells`.
Creation versions are descriptive. The document version controls reading.

Each row contains X and Y offsets in terrain tiles, the original type,
then signed NW, NE, SE and SW height deltas. For example,
`[8,4,"Mining",0,1,1,0]` raises the east edge by one level. A Farmland
row carries the intended final height four times. Omitted positions
remain transparent. Dimensions are also in tiles. The minimum origin
is zero on each axis. The full pattern's perimeter vote must return
zero because the stored elevations are already relative.

Validation uses the clipboard's capture rules without consulting a map
or current research. It also checks identity, fields, bounds and row
shape. The initial implementation limits a library or decompressed
share to 32 MiB, JSON nesting to 128 levels, an axis to the vanilla
displacement budget plus two grid cells and a corner delta to ±65,535.
These are defensive input limits, independent of the drag budget.

[Sharing](../../../src/Blueprints/TerrainLibrarySharing.cs) uses a single
item as the JSON root, preserving empty folders and order. The `ATD1:`
prefix identifies the schema. The remainder is Base64 of GZip-compressed
UTF-8. Imports validate before publishing a change and assign fresh IDs
throughout the imported subtree. Errors identify the offending path
with one-based sibling positions. An invalid child rejects the whole tree.

## Storage and recovery

[Storage](../../../src/Blueprints/TerrainLibraryStorage.cs) resolves
`FileType.Blueprints` with directory creation disabled. The first edit
creates the folder if needed and writes `TerrainDesignationBlueprints.data`.
The only live file uses the same `*.data` location as vanilla. No Steam
API or ATD settings sync is involved.

Writes validate the encoded library and flush a temporary file in that
directory. Before replacing an existing file, the library checks for
locks and compares the current bytes to those originally opened. Reopen
the library on a stale edit. Five local copies use suffixes `.bak0`
through `.bak4`, newest first. Staging files end in `.tmp`.

| Open state | Behavior for the Terrain tab |
| --- | --- |
| Ready | Enable edits and imports. If the file is absent, show the empty root. |
| UpdateRequired | Ask the player to update ATD. Keep the file and backups untouched. |
| Unavailable | Show the access or size error. Keep edits disabled and allow reopening. |
| Damaged | Keep edits disabled. When `BackupDateUtc` is available, show the date and explain that restoring can sync to other PCs. Call `Restore` only after confirmation. |

Declining a restore requires no write. Restoration rechecks the offered
bytes and their validity, replaces the damaged file without rotation,
and publishes the recovered tree only on success. A failed restore
leaves the library protected.

See the [offline and live checks](../../test/terrain-designation-patterns.md#phase-3-terrain-blueprint-library)
and [agreed book behavior](../planned/terrain-designation-clipboard-blueprints.md#terrain-tab-in-the-blueprint-book).
