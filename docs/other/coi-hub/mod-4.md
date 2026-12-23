# ![ChatGPT Image Aug 1, 2026, 05_03_23 PM.png](/content-images/bf0410e2c3608fbafe3e7c7b12c73317c1b11227874b5825cf45ed218fe36bbb/ChatGPTImageAug1202605_03_23PM.png)

# ⛏️ Automatic Terrain Designations

***One Mine, One Click; Once You Plop, You Can’t Stop***

## 📋 Overview

***Kayser’s Automatic Terrain Designations (ATD)*** is a quality-of-life mod for Captain of Industry that generates tailored mining designations for Mine Towers. Instead of manually maintaining designations across complex deposits, ATD analyzes the terrain and creates a mining plan that follows the ore body.

Copy a ramp, repeat a row of terraces or save a whole pyramid in **Blueprints → Terrain** to use in another world. ATD preserves the slopes and corners. Your crews still do the digging and bring the fill.

Use **Global Pathfinder** to connect distant plateaus or drag products between **Ore Sorting Plant** output ports. ATD also estimates mine output, manages vehicle assignments and priorities, clears debris, and prepares level farmland.

For forestry automation, see [*Automatic Forestry Designations (AFD)*](https://coigame.com/Mod/5/Kaysers-Automatic-Forestry-Designations). Blueprint authors may also like [*Blueprint Designer's Toolkit (BDT)*](https://coigame.com/Mod/1081/Kaysers-Blueprint-Designers-Toolkit).

ATD requires Captain of Industry **0.8.8** or later and has been tested on **0.8.9**. It works on its own, including the Terrain tab. [Open source on GitHub](https://github.com/Kayser1444/CoI_AutoTerrainDesignations)

**Adding ATD** to an existing save enables the tools in that world. The game saves tower settings with the world. The terrain blueprint library is separate and available across worlds.

**Removing ATD** leaves the save playable. If unassigned excavators are working, let them and their trucks finish first to avoid losing material in transit.

## ⚙️ Feature List

[⛏️ **Create designations**](#create-designations)

[🚜 **Free excavators**](#free-excavators)

[👁️ **Terrain disturbance**](#terrain-disturbance)

[🛠️ **Vanilla fixes**](#vanilla-fixes)

[🛣️ **Routed accessways**](#routed-accessways)

[🗺️ **Global Pathfinder**](#global-pathfinder)

[🧹 **Clear designations**](#clear-designations)

[📊 **Ore composition**](#ore-composition)

[🎯 **Mining and dumping priorities**](#mining-and-dumping-priorities)

[🚛 **Ore Sorting Plant exports**](#ore-sorting-plant-exports)

[🏗️ **Vehicle ordering**](#vehicle-ordering)

[🚚 **Idle vehicle management**](#idle-vehicle-management)

[🪨 **Clear debris**](#clear-debris)

[📐 **Corner designations**](#corner-designations)

[📋 **Copy and paste terrain**](#copy-and-paste-terrain)

[📚 **Terrain blueprints**](#terrain-blueprints)

[🌾 **Farmland preparation**](#farmland-preparation)

[⚙️ **Additional settings**](#additional-settings)

## ⚡ Quick Start Guide

1. Select a Mine Tower whose area covers a resource deposit.
2. Leave **Scanning filter** on **Mixed mined material** or choose a specific product.
3. Click **Create Designations**.
4. If needed, clear the result, adjust the settings, and create it again.
5. Watch your mining crews work through the deposit.

For excavation without a tower, place Mining designations outside all Mine Tower areas and leave **Free excavation** enabled under **This World → Additional features**.

### ⛏️ Create designations

![image.png](/content-images/1ffb4a895d9e968181e1c1290a9282cf228035fad51cd33c8a75770fdb5e2d2c/image.png)

*ATD's integrated Mine Tower controls, with detailed explanations available in tooltips.*

Use the **Scanning filter** to decide what **Create Designations** does:

- **Mixed mined material** is the default. It scans for useful products even when the tower area already has terrain designations. Dirt and Rock are excluded as targets.
- **An individual product** targets just that material. Select **Dirt** to strip soil or **Rock** to mine ordinary rock down to the first bedrock surface.
- **None** plans accessways to existing terrain work or a planned Mine Tower. With **Global Pathfinder** enabled, an empty area away from the tower can also serve as the destination.

Choose the scanning filter, ore quality and accessway mode on the tower. Click the gears beside **Create Designations** to open **Tower settings**. Under **Scanner Limits**, set the maximum number of layers and the absolute depth limit. **Vehicle Behaviors** controls idle excavators and trucks.

**Ore quality** counts only material within both excavation limits. For example, with the absolute limit set to 0, iron entirely below sea level won’t qualify a cell for mining. Corridors and ramps may still pass through rock.

An ore seam can continue below a layer of bedrock. If the deeper ore is within your limits, ATD includes it in the scan and counts the material between the seams when checking **Ore quality**.

ATD can leave a square at the edge of a mine undesignated when it expects the ore to slide into the pit. This saves your crews some rock and dirt hauling. With **Ore quality** set to **Off**, ATD only skips a square if it predicts full recovery. Higher settings allow small losses in exchange for larger waste savings. Actual landslides can leave traces behind even at **Off**.

![image.png](/content-images/3f41494ce10ad35a656b8e2e7dd123a3103a6776d2b321a750669581b003b044/image.png)

*An entire deposit designated through a single click.*

![image.png](/content-images/a0997d7fab775c43c4a570b8315c89e9bd9e0513fcea4fc63c08b3e50ec6a79a/image.png)

*The completed excavation follows the deposit with minimal unnecessary digging.*

### 🚜 Free excavators

With **Free excavation** enabled under **This World → Additional features**, unassigned excavators can work eligible designations outside Mine Tower areas. The option is on by default for new worlds. It is saved per world, and paused towers still exclude their areas.

Each excavator requests an available global truck to collect its scoops and deliver the material. The truck follows the excavator until it becomes full or no eligible Mining designations remain for the excavator. Without an available truck, the excavator holds one scoop and waits.

Truck pickup and delivery respect Logistics Zones.

### 👁️ Terrain disturbance

Open the terrain designation overlay to see **Show predicted collapse** and **Show predicted dumping spread** when enabled. Both are on by default and can be changed under **This World → Terrain disturbance**. Black-and-yellow stripes mark possible collapse and brown-and-yellow stripes mark possible spread. With both layers enabled, red-and-yellow checks highlight conflicting work. Ordinary Leveling contributes to either layer where applicable. The predictions refresh as nearby terrain changes. Farmland work, completed designations, and isolated hazard patches smaller than 16 terrain tiles are excluded.

**Retaining walls** hold back material in both predictions. Look for exposed ground at the ends of a wall or in gaps between sections. Mine plans and ore estimates also account for ore held back by walls.

**Show hazard fence** is on by default. It follows the exposed rim of a predicted pit or pile with timber posts, striped tape, and warning signs. The fence updates as designations or nearby terrain change, bridges small bays, and stops at water and map edges. It is cosmetic and remains visible with terrain designations hidden. Vehicles can drive through it, and you can build over it. Existing worlds keep their saved choices.

Use **Tower settings → Visuals** to override each of these three settings for one tower. **Default** follows the world setting. **Yes** and **No** stay in effect after you close the inspector and are saved with the tower. The choices follow hazards caused by its designations, even beyond the tower boundary. A shared hazard stays visible if any contributing tower shows it.

### 🛠️ Vanilla fixes

The enabled-by-default **Filter ore spikes** world option corrects isolated ultra-thin ore tails produced by vanilla terrain generation before **Ore quality** and bottom flattening are applied. These tails can drag broad mining designations many levels into bedrock, which produces 2.5 times as much Rock as ordinary rock for the same excavated volume.

Across captured spike-affected mines, the filter reduced planned bedrock excavation by up to **99% locally and 36% across entire designation plans**. In the strongest whole-plan test it prevented an estimated 4.8 million units of Rock while changing estimated target ore by about 0.002%. Raw terrain and existing designations remain unchanged.

### 🛣️ Routed accessways

![image.png](/content-images/2abe8a41147dc6cde9ff42a475bc0b237150b61b8d8d7b86e9a587ee3ef474e6/image.png)*A routed accessway connecting isolated terrain work to ground the assigned excavators can reach.*

**AUTO** sizes the mine corridors and ramp for the same excavator. A T3/Mega excavator needs a two-lane approach. Choose **T1**, **T2** or **T3** to set the clearance yourself. Legacy straight ramps remain available in the Legacy modes and as an explicit fallback.

Small patches can stay separate when a long corridor would mean digging through too much rock or dirt. With automatic access enabled, ATD checks even a single square. Nearby patches at the same height can share a short approach. During planning, the cluster number in the progress message matches the label on the map.

The **access warning** counts groups of designations that excavators cannot reach. Click it to visit each blocked group. The warning clears when every remaining group has access. ATD checks the excavators assigned to the tower. If none are assigned, it uses the ramp planning settings.

An excavator can sometimes finish a cut from the side. If the warning returns after a landslide, check whether it can still reach a spot at the right height for the last scoop. To fix a route by hand, match both corners along each shared edge and leave room for the excavator around bends. Two squares that touch only at a corner leave no room to drive between them.

To try automatic access again without rescanning the ore, set **Scanning filter** to **None** and click **Create Designations**.

Large accessway searches run in short slices and can use a dedicated worker thread.

**Hybrid access search (experimental)** is on by default. It requires **Use worker thread**. You can change both options under **This World**. The preview shows which search stage is running. Existing worlds keep their saved choice. **Create Designations** can preview routes in the T1, T2, T3/Mega, and **AUTO** accessway modes while ATD looks for a lower-cost route. The cyan line shows the route, and yellow squares show proposed terrain work and cleanup. Select **Accept route** to use the current route early, or **Cancel search** to stop while keeping designations already placed. If you wait, ATD automatically submits the best route it found for the usual placement and access checks.

### 🗺️ Global Pathfinder

Want a road up to a plateau before you start a mine there? Try **Global Pathfinder (experimental)**. It starts off disabled.

1. Enable **Global Pathfinder** under **Mod Settings → Auto Terrain Designations → This World**.
2. Select a built or planned Mine Tower at the starting point. Use **AUTO** with assigned excavators, or pick **T1**, **T2** or **T3**. T3 needs two lanes.
3. Draw the tower's work area on the destination plateau. Keep the starting tower outside it. Leave the destination free of terrain work and planned towers.
4. Set **Scanning filter** to **None** and click **Create Designations**.

The gold line shows the approximate route. The purple boundary shows where ATD looks for new terrain work. Vehicles can follow existing ground beyond that boundary and cross tree planting areas where they have room. ATD leaves the planting cells clear of digging, filling and cleanup.

**The route can include work outside the tower area.** ATD leaves the area where you drew it. Move the area or use additional towers to cover the work along the way.

### 🧹 Clear designations

*The Clear control removes this tower's ATD-generated work, with Shift available for a wider area cleanup.*

Use **Clear designations** to remove the selected tower's ATD-generated terrain and tree-harvest designations. Shift-click clears terrain and farmland designations in the tower area. Generated tree-harvest cleanup remains limited to that tower.

With a designation tool active, hold **Shift** before you right-drag to clear completed work. Hold **Ctrl** to clear only the active type. Combine both to clear, for example, finished mining designations while leaving nearby dumping work alone. Check the red highlights before releasing the mouse.

### 📊 Ore composition

![image.png](/content-images/006b3e17740b08334a9fcdbcbc0dd0424499217939153f9322497b80bb48c0bd/image.png)*Live ore composition estimates for the terrain designations currently managed by the Mine Tower.*

The **Ore composition** panel estimates the products contained in the tower's current mining and leveling designations. It includes Rock produced by digging into bedrock, applies bedrock's higher vanilla yield, reflects the current Ore Mining Yield difficulty setting, and works with both ATD-generated and manually placed designations.

Open a tower or an assigned excavator to see the estimated output per minute for each material. The tower adds up active excavators. A paused excavator still shows its own potential output. The estimates account for the mix of compatible trucks and assume enough hauling and sorting capacity.

On large mines, **Rough estimate…** samples the center of each designation while the full count runs. Narrow seams can fall between samples. **Direct cut only…** means ATD has counted every tile and is still estimating what will slide in from the banks.

**Include landslides** is on by default. Turn it off to count just the material directly above the designated surfaces. This switch only affects the forecast. **Create Designations** still considers landslides when planning the mine. Towers forecast independently, so overlapping forecasts can count the same material twice.

### 🎯 Mining and dumping priorities

![image.png](/content-images/0de84c857f6e8394b66368e049bbb1640af6cb414c2cc8681013b9aea507e1fe/image.png)*Tower-level product and dumping priorities keep excavation and material delivery focused where you want them.*

Find **Dumping priority** above the product picker in **What can be dumped here**. Set a preferred mining product once at the tower level and ATD applies it to assigned excavators. Dumping can remain **Passive** or actively request material for eligible dumping and leveling work at priorities **1–15**. A tower set to **Passive** temporarily uses priority **15** during farmland filling. The dropdown shows this temporary priority in yellow, and the tower returns to **Passive** afterward.

### 🚛 Ore Sorting Plant exports

![image.png](/content-images/875cd1e0a758d3cea39fd5d1809df0cc56cbba8beb26e2c3baed5ea918dfeb7a/image.png)*Control where Ore Sorting Plants send their output and which trucks may handle it.*

Drag a product icon from one output row to another on the same plant. Drop it to **move** the assignment, or hold **Ctrl** as you drop it to **copy** it to both ports. The preview shows the destination and current action. Drop outside the other rows to cancel.

For truck deliveries, choose compatible storage or Mine Tower destinations, set an export priority and assign trucks directly. Enable **Assigned trucks only** to restrict cargo collection and delivery to trucks assigned to the plant or its participating Mine Towers. Routes and settings are saved with the game.

### 🏗️ Vehicle ordering

![image.png](/content-images/f6de06a7d560d26012c3563b6fce2626a64f903dc024729dabc4ad7a160bd7b6/image.png)*Order and pre-assign excavators or trucks directly from the Mine Tower inspector.*

Order vehicle construction from the tower's vehicle assignment UI. ATD selects the closest eligible Vehicle Depot, records the pre-assignment, and sends the completed vehicle to the tower automatically. Shift and Ctrl modifiers order 5 or 10 vehicles; Shift+Alt-click orders directly even when a free vehicle is available. Use the union/intersection control in vehicle-panel headers to show or hide unlocked types you do not own; owned vehicles and this tower's queued orders remain visible.

### 🚚 Idle vehicle management

![image.png](/content-images/87fc12d48fd91353a274fb811848fd8792670c5af5cc9ed7bd32e52d0f7b59e3/image.png)*Per-tower idle policies keep vehicles nearby, park them normally, or release them for work elsewhere.*

Choose **Idle excavator behavior** and **Idle truck behavior** separately in the Mine Tower inspector.

- **Park at tower** returns idle vehicles to the tower.
- **Stay put** keeps them assigned where they are. This is the default for excavators.
- **Help dumping** is the default for trucks. Once excavation work clears, assigned trucks take eligible dumping and leveling jobs in their tower area. They finish their current trip if excavation resumes.
- **Soft release** temporarily unassigns vehicles and recalls them when excavation returns. Released trucks can take general hauling jobs. With **Free excavation** enabled, released excavators can work outside Mine Tower areas.

### 🪨 Clear debris

![image.png](/content-images/c5b64645afee979bb1282c1e028f9790e9529ba971aa590c744c17eb1c3250db/image.png)*The Clear debris control queues reachable rocks, bushes, and other obstructions for excavator removal.*

Request removal of reachable debris in the tower area without spending Unity on Quick remove. ATD temporarily works around conflicting terrain designations and restores them after cleanup. Ctrl-click also includes debris that is not currently reachable.

**Player → Debris requests per frame** controls how many requests ATD queues before waiting for the next frame. The default is 30. Pausing the game removes this delay.

### 📐 Corner designations

![image.png](/content-images/111cee97faf31168bf46bb5daf4b83e39f5fc49b1a67f55fe935e594840aa306/image.png)*Outer, inner, and planar corner tools integrated into the terrain-designation toolbar.*

![image.png](/content-images/9eeea6d2981ef065349816ec0b9b8acf77dc57f3aef4e6647a91b62a5a9c2c2f/image.png)

*Manual corner designations create smooth, connected surfaces in 3D.*

Place outer, inner, Planar, and Saddle profiles with the Mining, Dumping, and Leveling tools. Press **K** to cycle shapes and **R** to rotate. Saddle raises two opposite corners. Drag from a matching cell to extend the pattern across the terrain.

Small arrows point uphill on sloped designations and placement previews. Hide them under **Player → Show uphill arrows**.

### 📋 Copy and paste terrain

1. Press **Ctrl+C** and drag over a ramp or another group of designations. Buildings, surfaces and decals take priority in a mixed selection. Turn on the terrain button beside the tool icon to select only terrain. Press a filter to exclude a designation type and press it again to include it.
2. Move the preview into position. **R** rotates, **F** flips and **Q/E** adjust the height. Nearby designations guide the height automatically. Press **J** to toggle snapping for this paste session.
3. Click to place a copy. Drag for a line or **Shift-drag** for a grid. Adjust the spacing with **Ctrl + scroll** while dragging. Right-click to cancel a drag or leave the single-copy preview.

Switching from a terrain tool leaves **Copy** and **Cut** in automatic mode unless you turned on the terrain button. Each save remembers that choice separately for the two tools.

To copy or cut a single designation, point at it and press **C** or **X**. These shortcuts only pick up terrain designations that were visible when you pressed the key.

**Cut** removes the selected designations as soon as you finish selecting. Red cells in the paste preview will be skipped. Empty spaces in the pattern leave existing orders alone. Use **Ctrl+V** to recall the pattern from the shared clipboard history.

To turn a mining pattern into a fill, select **Dumping** in the paste toolbar. Click it again to restore the original mix. Farmland copies carry the target height so the tower can plan the work needed at the new site.

### 📚 Terrain blueprints

Open **Blueprints → Terrain → New** and select existing designations in the world. Give the pattern a name and click **Save**. Use **Update** to capture a replacement while keeping the name, description and folder.

Select a blueprint to see its shape, designation counts and dimensions. Press the filters for any types you want to skip, then click **Place**. The filters leave the stored pattern and its spacing intact.

Drag blueprints and folders to reorder them or drop them into another folder. Use **Export to string** to share a blueprint or an entire folder, including its subfolders. In another library, open the destination folder and choose **Import from string → Paste string**.

ATD keeps five rotating local backups. **Synchronized** means the local file is up to date. Steam Cloud transfers it separately when enabled.

### 🌾 Farmland preparation

![image.png](/content-images/74a324e7dbdf5d9d78408170f32e9ccde5dc56ea3b2770fe86d9df1075a4ea08/image.png)

*Farmland preparation automatically excavates, fills, and reconnects a level area with fertile material.*

Research **Terrain Leveling**, then open **Farmland designations** from the main toolbar, Mine Tower inspector, or with **J**. Drag to paint a flat plot and use the **+1** and **−1** controls to adjust its target height. Right-click or right-drag to clear work.

A Mine Tower covering the plot prepares the ground, clears unsuitable material, and brings in farmable soil. For deep plots, the crew can dig an access ramp, fill the rim and finish leveling the soil before the plot is marked ready. Pending tiles appear light clay and turn brown when ready.

Painting farmland replaces existing terrain and surface designations in the selected cells. Each drag reaches as far as the vanilla terrain tools. Use additional drags to extend a plot or start new ones anywhere on the map.

**Farm Placement Assist** marks the footprint when you confirm a farm on ground that needs work. Previewing leaves existing designations alone. **Shift-click** to queue independent farms or **Shift-drag** to fill a grid. For tightly packed farms, use one drag at a common height so ATD can prepare shared cells and place the group together.

> When upgrading from an earlier version, ordinary Leveling designations stay as leveling work. Paint a Farmland designation or use Farm Placement Assist to prepare the ground for farming.

### ⚙️ Additional settings

ATD follows the game language. It includes English, French, German, Italian, Korean, Brazilian Portuguese, Russian, Spanish, Swedish and Simplified Chinese.

Open **Mod Settings → Auto Terrain Designations** to choose which settings follow you between worlds.

- **Player** remembers your panel layout, notifications and landslide estimates. **Sync via Steam Cloud** is on by default for personal settings and new-world defaults. Diagnostics, performance limits and the sync switch stay on this PC.
- **Defaults** sets the rules and tower defaults for future worlds.
- **This World** changes the current save. **Use for new worlds** copies these rules and tower defaults to **Defaults**. Free excavation stays specific to each world.
- **Ore quality** and **Pathfinder** let you tune thresholds, search limits and route costs across worlds.

Use the arrow to reset one setting. The tab reset button becomes available when a setting differs from its default and asks for confirmation. **Restore new-world defaults** applies your saved defaults to this world. ATD imports your previous settings when you upgrade.

**World and tower options**

- **Terrain disturbance** — Control the collapse overlay, dumping spread overlay, and hazard fence independently.
- **Terrain safety** — Choose how cautiously ATD predicts landslides and keeps generated work away from oceans and buildings.
- **Vanilla fixes** — Keep the ore-spike correction enabled, or disable it for exact unfiltered vanilla deposit geometry.
- **Ramps outside tower areas** — Allow a bounded retry just beyond the tower boundary when no valid in-area accessway can be found.
- **Debris and tree handling** — Control disrupted-tree harvesting, terrain changes used to remove debris, and when accessway cleanup may spend Unity on Quick remove.
- **Performance** — Choose whether planning runs on a dedicated worker thread or the game thread. **Reduce oversized areas** lets ATD try a narrower search area when a full terrain snapshot would exceed the memory limit.

---

Mine away!

PS. Leave a 👍 or a ⭐️ if you found this mod useful.
