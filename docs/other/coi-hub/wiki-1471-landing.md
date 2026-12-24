![Kayser’s Automatic Terrain Designations](/content-images/2ff38acb87357ee9f17722b017442cf9ad45a78a08376aa75ce05357a178aa7b/atd-0.jpg)

**Automatic Terrain Designations (ATD)** can mark an entire deposit from a Mine Control Tower. For a first mine, try a single material such as copper. You’ll see the shape of the deposit, the route your excavators can take and an estimate of what they’ll dig up.

## Plan your first mine

![Mine Tower inspector with the scanning filter, accessway controls and Create Designations button](/content-images/0466a52fa5ed7cf4f18d873da9575ab4ee5b6f90eaf6b59389a361575397cb82/atd-1.jpg)

*This example shows 183k Copper ore and 145k Rock. In the current inspector, open the gears for scanner limits and vehicle behavior. Dumping priority sits above the dumpable products.*

1. Select a Mine Tower and check that its work area covers the deposit. Assign the excavators you intend to use so **AUTO** can plan for their size.
2. In **Scanning filter**, choose the ore you want. Leave **Mixed mined material** selected to find several useful products together. Mixed skips Dirt and Rock as targets.
3. For a first pass, leave **Ore quality** at **Off**. To stop at sea level, open the gears beside **Create Designations** and set **Scanner Limits → Absolute depth limit** to **0**.
4. Click **Create Designations**. If a route preview appears, the cyan line shows the approach and yellow squares show proposed work. Wait for the search to finish or click **Accept route** to use the current route.

![Mining designations tracing the deposit before excavation](/content-images/3dc3d45f835b5c701ddc116da9f3ccfc13a1853f45f15f572c7e7440f60ff1e3/atd-2.jpg)

*Check the outline before your crews start digging. Use the tower’s trash button to clear its generated work and try different limits. Shift-click also clears other terrain and farmland orders in the area.*

See {{link:1483}}, {{link:1475}} and {{link:1478}}.

### Why is there rock in my copper mine?

Suppose the ground is at **+8** and the only copper under one square starts at **−2**. With the absolute limit at **0**, that copper cannot qualify the square. A ramp can still cross it to reach ore next door. Raising {{link:1491}} favors richer ground. Use {{link:1490}} to adjust how closely the floor follows the deposit.

![Completed excavation showing the shape of the pit after mining](/content-images/15ff8abb628838302476fdd09a7b009c4638537173793c4f98531c5f0a29fc3f/atd-3.jpg)

*Compare the finished pit with the plan above. Ore can slide in from the banks, so the final edge can extend beyond the marked squares.*

Check {{link:1480}} for remaining material and output per minute. Wait for **Rough estimate…** to finish before judging a narrow seam. Open the designation overlay to see {{link:1488}}. Black and yellow mark possible collapse, brown and yellow mark dumping spread, and red and yellow highlight overlap.

## Get machines to the work

- **A group has no access.** Click the alert to visit each group. Check the last bend and the height of the approach. A Mega excavator needs two lanes. To retry access without rescanning, choose **None** and click **Create Designations**. See {{link:1476}}.
- **A hill or debris blocks the way.** Try {{link:1482}} for loose obstacles. Use {{link:1492}} to tune route costs or {{link:1487}} to reach a distant plateau. A route can extend beyond the tower’s work area.
- **There’s no tower nearby.** With {{link:1486}} enabled, an unassigned excavator can work outside tower areas if a truck is available.

## Keep material moving

Use {{link:1496}} to queue machines from the tower and {{link:1489}} to decide what they do between jobs. Set {{link:1484}} when a fill needs deliveries. At the sorting plant, move a product to a different port or copy it to both with **Ctrl**. See {{link:1495}}.

## Reuse a ramp or prepare a farm

1. Shape a bend with **K** and **R** in {{link:1481}}. Press **Ctrl+C** and drag over it. In a mixed selection, turn on the terrain button first. See {{link:1479}}.
2. Rotate with **R**, flip with **F** and adjust height with **Q/E**. During paste, **J** toggles snapping. Drag for a line or **Shift-drag** for a grid. See {{link:1493}}.
3. To keep the pattern for another world, open **Blueprints → Terrain → New** and select the finished designations. See {{link:1477}}.

For a farm, research **Terrain Leveling** and press **J** outside paste mode. Painting a plot replaces existing terrain and surface orders on those cells. See {{link:1485}} for soil preparation and farm grids.

## Adjust the defaults

Open **Mod Settings → Auto Terrain Designations**. Use **This World** for the current save and **Defaults** for future games. Use the gears on a Mine Tower to change just that tower. See {{link:1494}}.

Browse {{link:1472}}, {{link:1473}} and {{link:1474}}.
