# Corner Designations

## What it does

Corner Designations add four manual 4×4 shapes to the terrain designation tools. You can place outer corners, inner corners, diagonal Planar corners, and Saddles.

This is useful for manual construction work such as:

- hand-built ramps and transitions
- quay walls and embankments
- custom excavation shapes
- terrain grading that is not tied to ATD's automatic mining scan

Corner mode works with the normal terrain designation tools, so it can be used for mining, dumping, or leveling work.

## Supported tools

Corner mode works inside these vanilla designation tools:

- `M` mining
- `Z` dumping
- `N` leveling

ATD uses the currently active tool's normal designation type, so a corner placed in mining mode becomes a mining designation, a corner placed in dumping mode becomes a dumping designation, and so on.

## Controls

### Entering and leaving corner mode

- `K` enters corner mode while a terrain designation tool is active.
- Press `K` again to cycle through Outer, Inner, Planar, and Saddle. The toolbar buttons follow the same order and select each shape directly.
- `F` exits corner mode.

Corner mode also exits automatically if you switch back to one of the vanilla flat/ramp modes or deactivate the terrain designation tool.

### Shape controls

- `R` rotates the active shape. Saddle has two orientations.
- The normal designation height offset controls still apply.
- Corner mode snaps to neighboring designations when possible.

## Corner shapes

- **Outer** corners raise one corner above the other three.
- **Inner** corners lower one corner below the other three.
- **Planar** corners keep two diagonal corners at the baseline, raise one of the other diagonal corners by one level, and lower the opposite corner by one level.
- **Saddle** corners raise two opposite corners by one level and keep the other two at the baseline.

With [Show uphill arrows](mining-designations.md#read-a-slope) enabled, the chevrons point diagonally uphill. On a saddle they point away from the center, one toward each raised corner.

### Planar shape

The default Planar orientation has corner heights like this, relative to its baseline:

```text
[+1][ 0]
[ 0][-1]
```

Rotate with `R` to move the high/low diagonal pair. Planar designations are supported by the same mining, dumping, and leveling tools as the other corner shapes, and preview and drag placement work the same way.

### Saddle shape

The default Saddle has the following corner heights relative to its baseline.

```text
[ 0][+1]
[+1][ 0]
```

Press `R` to swap the high and low diagonals. Next to existing terrain designations, the Saddle adjusts its height and turns if needed to fit. The preview appears only when all shared corners can match, including corners touched by diagonal neighbors.

## Drag placement

Corner mode supports drag placement across multiple 4×4 cells.

Start the drag on a cell where the Saddle can fit. ATD extends that cell's height and orientation as a checkerboard, so the new cells line up with one another. The drag can continue past a mismatch with an existing designation farther along its boundary.

## Practical uses

### Manual ramps

Use mining or leveling mode together with corner placement to sketch custom approach ramps where ATD's automatic access-ramp planner is not the right tool.

### Shorelines and retaining edges

Use dumping or leveling mode to build shaped edges, small terraces, or transitions that are more controlled than a large flat fill.

### Finishing work around automation

Corner mode is useful after ATD has already created automatic mining designations. You can manually adjust nearby terrain without rerunning the full scan.

## Things to know

- Corner Designations shape individual terrain cells. Use Farmland designations to prepare plots for farms.
- Vanilla designations can snap to existing corner designations, and corner designations snap to neighboring terrain/designations when possible.
- Because corner mode lives inside the normal terrain designation tools, it follows the behavior of the active tool type.

## Related guides

- [Mining Designations](mining-designations.md)
- [Farmland preparation](farming-designations.md)
