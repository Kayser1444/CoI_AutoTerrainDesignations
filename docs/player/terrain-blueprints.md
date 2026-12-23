# Copy, cut and save terrain designations

## Repeat a ramp

1. Press **Ctrl+C** and drag over the ramp’s designations. Include the
   [corner cells](corner-designations.md) if the ramp turns.
2. Check the highlighted cells. If a road or building gets selected,
   switch on the terrain button beside the Copy icon and select the ramp
   again. Press a filter to ignore Mining, Dumping, Leveling or Farmland
   designations. Press it again to include that type.
3. Move the preview to the next slope. The ramp keeps its shape and
   adjusts to the terrain under the cursor. Touch an existing designation
   to align the heights at the join.
4. Click to place the ramp. Move the next preview aside to inspect your
   work. Right-click to leave placement.

**Cut removes the originals as soon as you finish the selection.**
Cancelling the paste leaves them removed. Press **Ctrl+V** to pick the
pattern up again.

Switching from a terrain tool keeps Copy and Cut in automatic mode by
default. Buildings take priority in a mixed selection. If there's only
terrain work, you can copy or cut it without pressing the terrain button.
Each save remembers that button separately for Copy and Cut.

**C** and **X** can instantly copy or cut a single designation only if
it was visible when you pressed the key. If designations were hidden
and there’s no building under the cursor, the tool reveals them and
waits for you to select an area.

## Adjust the preview

These are the default shortcuts. The toolbar follows your key bindings.

| Action | Control |
| --- | --- |
| Rotate or mirror | **R** rotates. **F** flips relative to the camera. **Shift+F** flips on the other axis. |
| Change elevation | **Q** lowers and **E** raises by one level. The adjustment applies after snapping. |
| Toggle snapping | **J** or **No Snap**. Each new paste session starts with snapping on. |
| Change the designation type | Choose Mining, Dumping or Leveling. Click the selected button again to restore the original mix. |
| Repeat | Drag for a line or **Shift-drag** for a rectangular grid. Use **Ctrl + scroll** while dragging to adjust spacing. |
| Cancel a drag | Right-click to return to a single preview. Right-click again to exit. |
| Browse history | **Ctrl + Shift + scroll** cycles through the last 50 distinct terrain and building entries. |

For a staircase, let consecutive copies snap to each other. For identical
pads at one elevation, turn snapping off before dragging. Every copy then
uses the starting height plus your manual adjustment.

Red cells are blocked or still locked by research. Placing the pattern
applies the valid cells and skips the red ones. Gaps leave existing work
alone. Changed cells replace existing terrain work and cancel pending
surface orders there. Identical designations keep their progress.

[Farmland](farming-designations.md) copies the intended plot and its
target height. The tower works out how to prepare the new site. Copy the
farm building separately.

## Keep a pattern for another world

Clipboard history is temporary. Open **Blueprints → Terrain → New**,
select designations in the world, give the pattern a name and click
**Save**. If the pattern is only on the clipboard, place it first.

- **Place** uses the enabled types. Filtering leaves gaps and keeps the
  original center, height reference and repeat spacing.
- **Update** captures a new area for the selected blueprint. Its name,
  description, folder and position stay the same.
- Drag an item between tiles to reorder it. Drop it on a folder’s center
  to move it inside, or use the four-way arrow to pick another folder.
- **Export to string → Copy string** shares a blueprint or a folder with
  all its subfolders. In the destination folder, choose **Import from
  string → Paste string**. Reimporting creates a separate copy.

**Synchronized** means the local library is up to date. Hover over the
status to see the file path and backup count. Steam Cloud handles
transfers separately from ATD’s personal settings.

ATD keeps up to five local backups. If it cannot read the library, it
protects the file and offers the latest valid backup when available.
Restoring replaces the current library and may sync to other computers.
If the library came from a newer ATD version, update ATD to open it.
