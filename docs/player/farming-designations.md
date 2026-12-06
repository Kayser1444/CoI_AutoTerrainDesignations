# Farmland preparation

## Paint farmland

1. Research **Terrain Leveling** and open **Farmland designations** from the main toolbar or Mine Tower inspector. The default shortcut is **J**, except during track and lift placement.
2. Drag to paint a flat plot. Use **+1** or **−1** to change the target height. The plot uses the first cell as the height reference while dragging.
3. Make sure a Mine Tower covers the plot and has vehicles and access to farmable material. ATD coordinates excavation, vehicle access, edge work, and filling. By default, pending cells are clay-colored and ready cells are brown.
4. Right-click or right-drag to clear farmland and terrain designations. **Shift-click Clear designations** in a tower clears farmland across its area.

Farmland supports up to 256 painted designation cells (4×4 terrain tiles per cell). A plot can wait for tower coverage after painting.

Farm Placement Assist can paint a farm's footprint when you confirm placement on ground that needs work. It holds the farm until the site is ready. This also applies to batches containing only farms.

When upgrading an older save, previous flat Leveling designations remain ordinary leveling work. Paint a Farmland designation wherever you want that terrain prepared for farming. Previously queued farm placements can still complete once their ground is ready.

During filling, the covering tower temporarily uses farmable materials and restores its usual dump rules when the work finishes. A tower set to **Passive** shows temporary dumping priority **15** during filling. Explicit storage routes, truck filters, and reachability still affect which sources can supply soil.

## Settings

### Idle vehicle behavior

The **Mining designations** panel has separate **Idle excavator behavior** and **Idle truck behavior** dropdowns.
Excavators can park at the tower, stay put, or use **Soft release**. Soft release works best when **Free excavation** is enabled under **World settings > Additional features**.

When enabled, the selected vehicle class is automatically unassigned while none of the tower's managed mining or leveling designations have pending excavation work, while the tower is paused, or while the tower has no unpaused assigned excavator. The last condition also covers towers where every assigned excavator is paused.

- Released vehicles are tracked. When pending excavation work returns, ATD re-assigns those vehicles back to the tower.
- Useful when trucks can assist with general hauling and construction while this tower is idle. They can also be assigned to another tower, but may not be available when this tower's work resumes, especially if that tower is not using Soft release.
- Excavators default to **Stay put**. Set a different default in ATD's **Tower defaults** tab.
- **Park at tower** sends idle trucks back to their tower. **Stay put** keeps them assigned where they are.
- **Help dumping** is the default. When excavation work is clear, trucks stay assigned and take eligible dumping jobs within their tower's area. If none can take their remaining cargo, they look for another eligible destination, unload there, and wait for work. If excavation work returns, they finish their current trip before taking another excavation job.
- **Soft release** temporarily unassigns idle trucks so they can work anywhere and recalls them when excavation work returns.
- The global default is controlled by **truckIdlePolicy** in `ATDsettings.json`. Values are `0` for Park at tower, `1` for Stay put, `2` for Soft release, and `3` for Help dumping.

### `farmingPanelCollapsed` (ATDsettings.json)

Controls the default collapsed state of the **Farmland preparation** panel in the mine tower inspector.

Default: `true` (collapsed)

Set this to `false` if you prefer the panel to start expanded whenever you open a mine tower inspector.

Can also be changed at runtime — see console commands below.

## Console commands

Open the in-game developer console (default: **F8** or **~**) to run these.

| Command | What it does |
|---|---|
| `atd_set_farming_panel_collapsed true\|false` | Sets whether the **Farmland preparation** panel starts collapsed by default. Change is saved to `ATDsettings.json`. |
| `atd_farming_analyze_origin x y` | Prints the read-only farming analysis for the designation at tile (x, y). Coordinates snap to the 4×4 designation origin. Useful for checking why a tile is `Blocked` or `NeedsPreparation`. |
| `atd_farming_dump_all` | Prints full session state and terrain analysis for every mine tower. Useful for a broad overview of what all towers are doing. |

The following commands are debug tools for single-origin testing, not intended for normal play:

| Command | What it does |
|---|---|
| `atd_farming_prepare_origin x y` | Manually places the temporary preparation designation for one `NeedsPreparation` origin. |
| `atd_farming_restore_origin x y` | Restores the original level designation stored by the prepare command above. |

