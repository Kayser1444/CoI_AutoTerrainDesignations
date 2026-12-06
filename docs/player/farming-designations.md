# Farmland preparation

## Paint farmland

1. Research **Terrain Leveling** and open **Farmland designations** from the main toolbar or Mine Tower inspector.
2. Drag to paint a flat plot. Use **+1** or **−1** to change the target height. The plot uses the first cell as the height reference while dragging.
3. Make sure a Mine Tower covers the plot and has vehicles and access to farmable material. ATD coordinates excavation, vehicle access, edge work, and filling. By default, pending cells are clay-colored and ready cells are brown.
4. Right-click or right-drag to clear farmland and terrain designations. **Shift-click Clear designations** in a tower clears farmland across its area.

Farmland supports up to 256 painted designation cells (4×4 terrain tiles per cell). A plot can wait for tower coverage after painting.

Farm Placement Assist can paint a farm's footprint when you confirm placement on ground that needs work. It holds the farm until the site is ready. This also applies to batches containing only farms.

If a tower already uses **Farmland preparation automation**, finish that work or disable it before handing the same area over to painted farmland.

## Existing tower automation sessions

### What it does

Flat level designations normally tell mine towers to move terrain to a target height, but the resulting top layer may contain rock, gravel, or other non-farmable material. Farmland preparation automates the full workflow so the final surface is ready for farming crops.

The mod works in two steps:

1. **Preparation** — Temporarily lowers the dig target one layer below the farm height where needed, so excavators remove non-farmable material from the future topsoil band. The original designation is restored once the band is clear.

2. **Filling** — Once preparation is complete, ATD restricts the tower's dump rules to farmable products such as dirt and compost. Active import can pull those materials from neutral storage. Rim dumping designations repair depressions where the edge of the excavation meets ground at the target height. The tower uses the selected dumping priority from **1** to **15**. With **Passive** selected, the dropdown shows a yellow **15** with an info icon during filling. When filling ends, ATD restores the tower's usual dump rules and any tower set to **Passive** returns to vanilla dumping.

Vehicle access ramps are added automatically when excavators or trucks cannot reach a work area.

While farming access is being prepared, ATD shows a progress toast with the current phase, visited and queued work, and processing time. Use **Stop automatic farming access** to cancel the active request, or **Hide** to suppress the toast for that request without cancelling it.

### Manage an existing session

Open the tower inspector to see the **Farmland preparation automation** toggle for a tower already using it. Turn it off to restore the normal level designations and dumping rules.

### Farm Placement Assist in an existing session

When **Farmland preparation automation** is enabled for a mine tower, farms placed fully inside that tower's area can be placed on uneven or non-farmable ground. ATD intercepts the placement, prepares the covered terrain cells, then places the farm automatically once the site is ready.

If the placement came from a blueprint, ATD holds the whole placement batch until the farm cells are ready, so related blueprint pieces are placed together instead of appearing early and blocking vehicle access.

### Status phases

| Phase | Meaning |
|---|---|
| `NeedsPreparation` | Non-farmable material is in the future topsoil band. Temporary dig being placed. |
| `NeedsLeveling` | Surface is at or above target but farmable. Normal leveling will finish it. |
| `Preparing` | Temporary dig designation is active; waiting for excavators to clear the band. |
| `ReadyForFilling` | Preparation is complete; waiting for tower-level filling to begin. |
| `Filling` | Farmable fill designation is active; waiting for trucks to complete the fill. |
| `Done` | Top layer is already farmable at the target height. No work needed. |
| `Blocked` | Something prevented normal progress (e.g. a designation was externally removed). |

### Things to know

- Only **flat** level designations participate. Designations with different corner heights are ignored.
- The tower's dump rules are modified only during filling, and only for that tower.
- The mod never changes global (cross-tower) dump rules.
- Active dumping uses available trucks, including trucks temporarily soft-released by ATD. Towers set to **Help dumping** can also use their own trucks once excavation work is clear.
- Active dumping follows the tower's live dumping priority for all its dumping and leveling designations that the game marks ready to accept fill. This includes farmland accessways and ordinary leveling work.
- If the tower has explicit storage-to-tower routes, only those storages can supply active dumping. Otherwise normal vanilla storage route and truck-filter rules still apply. A neutral storage with export disabled can therefore supply the farm only through the tower's active request, not ordinary global dumping.
- The initial filling product set is all farmable products. If you do not want a product such as compost dumped into this farm, disable that product on the tower before the relevant import is dispatched.
- If no eligible soil source or reachable truck exists, filling remains pending silently and retries on later farming ticks.
- Automation state is saved per tower. After reloading a save, towers restore their own farmland preparation automation setting.
- Pending Farm Placement Assist batches have limited save/load recovery. Pending farms restore crop schedules, fertility targets, rotation, and reflection; full blueprint configuration persistence is still planned.
- If you manually remove or replace a tracked designation, the mod drops that tile from the session. Place a new flat level designation and the next scan will pick it up.
- When extending a farming area adjacent to a previously completed area, the completed tiles are temporarily hidden to prevent dirt-spill conflicts with the new preparation work. They are restored together with the new tiles during the filling phase.
- When extending a farming area, make sure new designations use the correct target height. If they do not match the adjacent area's height, new tiles may be treated as a separate session at the wrong elevation.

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

