# AutoTerrainDesignations

AutoTerrainDesignations plans and evaluates terrain work needed to keep
Captain of Industry structures accessible.

## Terrain designation patterns

**Unified clipboard history**:
One chronological sequence of up to 50 distinct building selections and
terrain designation patterns combined. Each entry contains exactly one
kind of selection.
_Avoid_: Hybrid clipboard entry, separate terrain history

**Terrain designation pattern**:
A reusable arrangement of terrain designations. Each cell has a relative
position, target heights and an original designation type. A Farmland cell
represents farmland intent at a single target elevation.
_Avoid_: Terrain snapshot, heightmap

**Designation selection filter**:
A choice of which original designation types to capture during Copy, Cut
or terrain blueprint creation. Farmland counts as its intent throughout
preparation.
_Avoid_: Paste override, work phase filter

**Blueprint placement filter**:
A choice of which original designation types to include when placing a
terrain blueprint, applied before any designation type override. Excluded
cells are transparent while the full pattern retains its bounds, center,
reference elevation and drag spacing.
_Avoid_: Selection filter, type override

**Filtered blueprint snapshot**:
The terrain clipboard entry captured when a blueprint opens for placement.
It retains the included cells and their alignment within the complete
blueprint, independently of later changes to the filters or blueprint.
_Avoid_: Live blueprint link, placement result

**Designation type override**:
Mining, Dumping or Leveling applied to all included cells in the paste
preview. Farmland can appear only as a cell's original type.
_Avoid_: Pattern conversion

**Pattern footprint**:
The set of cells that carry a designation in a terrain pattern. Gaps and
enclosed holes lie outside the footprint even when the pattern surrounds them.
_Avoid_: Bounding rectangle, selection area

**Terrain drag placement**:
A single drag that repeats a terrain designation pattern in a line or
rectangular grid. A free-angle line follows the drag direction while each
copy keeps its orientation and stays on the designation grid.
_Avoid_: Drag selection, stretching a pattern

**Drag placement limit**:
The maximum number of complete pattern copies previewed in one drag,
based on the included designation cells per copy. At least one complete
copy is allowed, even if it exceeds the budget.
_Avoid_: Selection size, limit on successful placements

**Drag spacing**:
The extra gap between the bounding rectangles of repeated patterns,
measured in whole designation cells. At zero spacing the rectangles touch.
_Avoid_: Center-to-center distance, pattern overlap

**Terrain designation cut**:
An immediate transfer of the selected designation pattern from the world
to the clipboard. Cancelling the paste preview leaves the source cleared.
_Avoid_: Deferred move

**Identical designation**:
An existing designation at the destination with the same effective type
and all four target corner heights as the preview. For Farmland, identity
requires farmland intent at the same final elevation regardless of work phase.
_Avoid_: Compatible corner, fulfilled work

**Blocked pattern cell**:
A cell in the pattern footprint whose designation cannot be placed at its
destination. A height conflict with a neighbor alone does not block a cell.
_Avoid_: Occupied cell, incompatible corner

**Pattern center**:
The midpoint of the bounds captured before placement filters, including
any gaps between designation cells. On each axis it lies at a cell
center for an odd cell count or on a grid line for an even cell count.
_Avoid_: Selection center, first selected cell

**Pattern perimeter**:
The outer edges of each disconnected island of designation cells in a
pattern. Enclosed holes contribute no edges.
_Avoid_: Selection rectangle, bounding box

**Pattern reference elevation**:
The most frequent target height across both endpoints of every pattern
perimeter edge, including repeated endpoints. The lowest tied height is
the reference for the whole pattern.
_Avoid_: Source terrain height, lowest corner

**Terrain-relative placement**:
Placement that aligns the pattern reference elevation with the rounded
terrain elevation under the cursor or, for a later disconnected copy in
a drag, under that copy's center.
_Avoid_: Terrain following, per-cell height adjustment

**Shared corner compatibility**:
Two terrain designations are incompatible at a shared corner if and only
if the designation with the higher target can dump and the one with the
lower target can mine. Leveling and Farmland count as capable of both
operations, with Farmland evaluated at its intended final elevation.
_Avoid_: Simultaneous fulfillment, guaranteed stability

**Neighbor snapping**:
A single vertical shift of a pattern copy to align its placeable cells
with surviving world designations at shared corners, including diagonal
contacts. During a drag, placeable cells of earlier copies also count as
neighbors.
_Avoid_: Per-cell snapping, reshaping

**Continuous elevation**:
The alignment of successive copies in a drag through their shared target
heights. Connections between copies take priority over connections to
existing world designations.
_Avoid_: Fixed elevation

**Disconnected copy**:
A later copy in a drag whose placeable cells share no corner with any
placeable cell of an earlier copy. It can still touch world designations.
_Avoid_: Disconnected island

**Manual height offset**:
The player's vertical adjustment to the whole preview after neighbor
snapping. The same offset applies to terrain-relative placement while
snapping is suppressed or no neighbors touch the pattern.
_Avoid_: Absolute paste elevation, snap distance

**Blueprint book**:
The window that brings together the Library, Hub and, when available,
Terrain tabs. Each tab has its own entries and actions.
_Avoid_: Using Library to mean the whole book

**Building blueprint**:
A blueprint in the game's Library format. It can contain buildings,
transports, surfaces and decals, including layouts with no buildings.
_Avoid_: Building-only selection

**Terrain blueprint**:
A terrain designation pattern saved for reuse across worlds and saves.
The blueprint book's Terrain tab organizes these patterns separately
from building blueprints.
_Avoid_: Hybrid blueprint, terrain save

**Terrain share string**:
A portable text representation of one complete terrain blueprint or a
terrain folder and all its descendants. Placement filters leave it unchanged.
_Avoid_: Clipboard history entry, library backup

## Mining planning

**Predicted mining-hazard area**:
Derived tile coverage where ATD estimates mining-related ground disturbance
from live Mining designations. It is advisory visualization, not a terrain
designation or gameplay restriction.
_Avoid_: Hazard designation, protected area, authoritative hazard zone

**Combined designation projection**:
An ordered projection pass whose designations accumulate a shared projected
work surface; later rays can read work projected by earlier rays. Its output
can depend on designation processing order.
_Avoid_: Independent per-designation projections unioned after the fact

**Captured planning world**:
A recorded set of world facts in a common format usable by mining and access
planning, distinct from either planner's request, policy, or proposed work.
_Avoid_: Combined mine-and-ramp plan, access search workspace

**Captured mining column**:
A recorded terrain column retaining its coordinates, surface elevation,
bedrock boundary, and every material layer, including ore, rock, and dirt.
_Avoid_: Selected-ore interval list, designation-cell aggregate

**Finite bedrock seam**:
A stored terrain layer of bedrock that may cover more material. Only
the appended bedrock at the end of the column represents the unbounded
floor. An ore scan can cross stored bedrock within its depth limits.
When a buried target qualifies for consideration, intervening bedrock
contributes its excavated thickness to the quality calculation. Forecasts
use the material’s own yield when converting that volume into Rock.
_Avoid_: Treating every bedrock occurrence as the end of a deposit

**Explicit Rock scan**:
A scan targeting ordinary Rock above the bedrock boundary. Bedrock yields
the same product in the game but cannot qualify a square or be included
in the planned floor. Every interpolated point of the mine must stay at
or above the captured bedrock surface. An explicit Dirt or Rock selection
counts that product as the target when estimating recovery. Mixed excludes
both as targets.
_Avoid_: Bedrock mining, access-only scan

**Mining replay case**:
A recorded mining scenario containing individual terrain-column facts before
aggregation and separately stored expected mine-designation geometry, used to
compare planning results for the same inputs.
_Avoid_: Access replay case, saved game, aggregated ore-depth map

**Mine excavation plan**:
The proposed mining-designation geometry after depth selection, filtering,
connectivity, bottom flattening, corner smoothing, mining safety checks and
contour tightening, before access-ramp planning or live placement.
_Avoid_: Combined mine-and-access plan, placed mining designations

**Mining corridor**:
A connection between ore patches. Starting with the richest patch, ATD
compares each remaining patch's volume of selected material within the
depth limits to the gap in 4 × 4 squares along both legs times the vehicle
clearance. Each additional square requires one cubic tile. A detached
patch with at most one row's worth of material keeps its selected footprint
without widening. All remaining patches participate in access planning.
_Avoid_: Ore quality threshold, access ramp

**Shared mine access**:
A flat branch from a mine floor to at least two nearby one- or two-square
mining patches at the same height. It is planned after ore selection and
before individual ramps. Each link crosses at most two empty rows. The
budget counts new squares for separate approaches at vehicle width,
allowing up to two rows of rise and a missing launch companion. A patch
can pay once. Shared access never changes the mining corridor budget.

**Blocked designation cluster**:
Pending mining, dumping or leveling work without an entrance the tower's
excavator can reach. Cardinal neighbors belong to the same cluster when
both corners of their shared target edge agree. A single square is enough.
An unfinished approach counts when the excavator's footprint can follow
the projected surface to reachable work that can begin. The projected
floor accounts for boulders covered by unfinished mining points. A tree
stops blocking the projection only when the cut at its trunk reaches the
game's collapse threshold below the planting height. Other obstacles on
the same tiles still block passage. Matching edge heights
alone do not prove clearance. Passable ground can connect two approaches. Towers that
share a blocked square report the cluster once. A failed search alone
cannot establish that work is blocked.

Review each assigned excavator's clearance and digging range together.
One machine must be able to cover a square. Different squares may be
served by different machines. Use the planner's vehicle selection only
when the tower has no assigned excavators. Ramp generation continues
to use the configured tier.

An excavator can finish a cut from the side when every unfinished mining
point is within its digging reach from an accessible standing position.
The positions can differ between points. A ready face can use reachable
ground at a vanilla mining goal for the remaining points. Check the
initial and retry radii, full vehicle clearance and the vehicle surface.
On dry ground the surface must be strictly above the lowest target minus
two levels and strictly below the highest target plus two. Ocean orders
skip the elevation check. Once the neighboring orders are complete,
use the actual approach even if the projected floor looked continuous.

A future face can use a vehicle position on the projected floor
across a matching edge. A matching diagonal corner with an accessible
cut can also unlock mining from a bank outside the new cut. Trace the
last approach from reachable ground beyond bucket range. The excavator
must fit along that route after nearby cuts and the resulting landslides,
including the support provided by retaining walls. A surviving patch of
flat ground can become isolated. Each successive cut needs its own
evidence of reach. A fully submerged cut cannot advance
this chain. Bucket reach never creates a driving route or satisfies
work that still requires dumping.
_Avoid_: Failed ramp, number of failed searches

**Tower ground start**:
The single vehicle position from which the mine access search follows
connected ground. Keep the nearest position if it connects to the edge of
the local search area. Otherwise prefer the nearest approach that does,
breaking ties by the number of connected positions in that area. Keep
the original start if the whole mine is enclosed. Separate pockets never
combine to supply access.

**Contour tightening**:
Removing individual ore-bearing squares from the original outside edge
when predicted landslides recover enough of each selected product to meet
the Ore quality limits and reduce excavation of rock or dirt. Compare
source layers against the safe plan before tightening. Retained corners
keep their elevations. Off requires zero predicted shortfall.
_Avoid_: Raising the mine floor, removing a corridor, changing the ore scan

**Avoided waste-rock excavation**:
Mineable rock included in the final unfiltered mine excavation plan but absent
from the otherwise equivalent final spike-filtered plan, measured against raw
captured material layers.
_Avoid_: Detected spike depth, removed bedrock, saved designation count

**Foregone target product**:
Raw selected target-product material included in the final unfiltered mine
excavation plan but omitted by the otherwise equivalent final spike-filtered
plan. The material remains in the world and may be designated later.
_Avoid_: Destroyed ore, filtered-layer count, permanent ore loss

**Spike-filter tradeoff frontier**:
The nondominated candidate configurations when final mine plans are compared
by avoided waste-rock excavation and foregone target product. It preserves the
two outcomes separately instead of assuming one fixed rock-to-product value.
_Avoid_: Spike detection accuracy, blended spike-filter score

## Excavator operations

**Default Mine**:
The internal mining scope for excavators with no entity assignment. These
excavators remain player-facing unassigned; a Logistics Zone assignment does
not change that status.
_Avoid_: Default Mine Tower, free-miner pool

**Unassigned excavator**:
An excavator with no entity assignment, whether idle or performing Default Mine
work. “Free excavator” is informal shorthand here and does not mean idle or
available for a truck job.
_Avoid_: Idle excavator

## Farmland preparation

**Farmland intent**:
A standing player-authored desired state for flat, farmable ground at a target
height. It remains after fulfillment until the player removes it or successful
farm placement consumes it. Materialized terrain work may temporarily suppress
its visualization without removing the intent.
_Avoid_: One-shot preparation job, leveling proxy

**Farmland intent cancellation**:
Explicit removal of farmland intent and all structurally owned materialized
work justified only by it. Shared support work remains while another intent
still justifies it.
_Avoid_: Hide intent, clear overlay only

**Active soil import**:
A transient logistics behavior that treats pending farmland filling as a
material demand: a free global truck may collect an eligible soil material
from any registered output and deliver it to a specific materialized farmland
filling designation owned by the active farmland workflow. Normal output
priority and protected import quantity still apply; neutral storage contents are
therefore a low-priority fallback. It does not preempt ordinary dumping; it
intervenes only for still-pending farmland filling. Final filling may initially
allow all farmable materials, but the tower's live dumpable-material list is
consulted for each new import, so the player can remove a material during
filling. It does not create persistent farmland intent, claim tower ownership,
or change a storage's player-configured import/export settings.
The source's import reserve remains a hard quantity limit, and disabling
logistics output removes the source entirely. The export-from slider retains
vanilla meaning as a priority preference: material below its threshold may
still be used as the lowest-priority fallback rather than becoming absolutely
unavailable.
Active soil import only reads the live storage-to-tower route graph; it never
creates temporary routes, changes assignments, or broadens a player-authored
route.
Route edits affect only future active-import dispatches. An already reserved
vanilla pickup/dump chain is allowed to finish or cancel under its normal job
rules.
Removing a material from the live tower list does not cancel an already
reserved import chain; it only prevents new chains for that material.
Truck load sizing follows the world's vanilla partial-load policy rather than
an ATD-specific full-or-partial threshold.
At most one active-import truck may be dispatched for a target origin at a
time; distinct farmland origins may import soil in parallel.
Within one filling pass, the dispatcher may greedily issue one eligible import
per origin until no source/truck match remains. There is no additional ATD-wide
truck cap: 100 eligible origins may involve 100 trucks when vanilla source
quantity and truck eligibility permit it.
Each greedy iteration is globally priority-driven by the eligible source and
product, then selects the closest reachable farmland target and closest
eligible truck; origin enumeration order does not override vanilla priority.
Equal-priority candidates resolve by proximity, with a stable origin/entity-ID
tie-break only for final deterministic ties.
Source ranking uses vanilla `RegisteredOutputBuffer.CombinedPriorityCached`,
including queued-job pressure, rather than raw output priority alone.
Candidate discovery follows vanilla's product-indexed output registry rather
than scanning every world entity each tick. ATD uses a small, read-only,
version-guarded compatibility adapter over that registry; if the expected
internal shape is unavailable, active import degrades without dispatching
rather than changing the player's logistics state.
When several free trucks could serve an import, the closest eligible truck to
the selected soil source is preferred, matching vanilla logistics. Eligibility
is checked against both source and target first, so a blocked nearest truck is
skipped in favor of a farther truck that can reach both.
For multiple eligible farmland origins, the closest valid target to the selected
source is preferred, also matching vanilla dumping. Target ranking first
discards origins for which no eligible truck can reach both endpoints, so a
nearer universally unreachable origin cannot block a farther reachable one.
When several allowed farmable materials are available, their normal logistics
priority and source proximity decide which material is imported; active soil
import adds no material preference.
After the initially targeted farmland origin is fulfilled, any remaining cargo
is ordinary truck cargo and follows vanilla continuation and disposal rules,
including priority and proximity to the next valid dumping designation.
The active-import `DumpingJob` receives only its selected farmland origin as
the primary target; ATD supplies no precomputed nearby extra designations.
Active-import slot bookkeeping is runtime-only and is rebuilt from live vanilla
truck jobs and designation reservations after loading a save.
If no eligible source or truck can complete an import, filling remains pending
indefinitely with no new player-facing notification, matching vanilla's silent
no-soil behavior; diagnostics may still expose the waiting reason. The existing
farming status/debug surface distinguishes a route-blocked source, a genuinely
unavailable soil source, no eligible truck, and an otherwise eligible truck set
blocked by source/target reachability.
Active soil import is automatic during final filling and has no separate user
toggle; existing farming automation and live tower material controls remain the
control surfaces. Dispatch attempts run from the existing farming-session
filling pass once per farming automation tick; no separate global logistics or
simulation loop is introduced.
Any live vanilla dumping job or designation reservation claims an origin, so
active import does not preempt, duplicate, or second-guess ordinary work even
when that job is delayed or unreachable.
An origin must remain without an ordinary vanilla job or reservation for one
complete farming tick before active import dispatches, so fallback behavior does
not depend on simulation-event ordering.
If an ordinary claim appears during that grace period and then cancels, the
grace period resets and another complete no-claim tick is required.
Dispatch also requires vanilla `TerrainDesignation.CanBeAssigned(false)`;
the normal `DumpingJob` creates the actual designation reservation and remains
the authority for assignment races. ATD's one-origin slot is an additional
anti-flocking guard only.
If source reservation fails while a candidate is being dispatched, that
candidate is discarded and the same pass continues matching remaining eligible
sources, trucks, and origins.
Dispatch eligibility follows the current filling analysis rather than the
stabilization phase label: each pass rechecks origins first, and a landslide or
other change that makes an origin unfulfilled can re-enable active import even
during stabilization. A pass with no pending origins creates no new chains.
Target eligibility uses vanilla's per-truck reachability result: an origin may
be eligible for one candidate truck and unreachable for another, and an origin
that the selected truck cannot reach does not consume a slot. Normal zone,
amphibious, and path restrictions remain part of that check. Active import
reuses vanilla's current per-truck unreachable cache and leaves retry timing
and invalidation to vanilla; ATD does not force fresh pathfinding attempts.
It preserves ordinary truck and source eligibility, including allowed truck
groups, job filters, logistics zones, reachability, amphibious requirements, and
assigned-building restrictions. Route assignments are authoritative for the
target tower: when one or more storages are assigned as outputs to that tower,
only those storages may supply the tower's farmland filling products. Vanilla
has no corresponding "allow non-assigned input" escape for a tower, so an
unassigned storage is excluded in that case. When no explicit tower route
constrains the target, the source still follows vanilla output-side assignment
rules, including its own non-assigned-output setting. If an origin is managed by
multiple servicing towers, a source is route-eligible when at least one of
those towers is an allowed match; it is rejected only when no servicing tower
permits that source.
The route endpoint set is the designation's current live `ManagedByTowers`
collection at dispatch time, not a stale farming-session tower assumption.
If that collection is empty, active import waits; the designation is then
governed only by ordinary global dumping rules, which may or may not allow the
soil materials.
Route eligibility is evaluated before normal material, source, and proximity
priority, so an unrouted source cannot compete merely because it has a better
logistics priority.
Dispatch composes a vanilla `BalancingJobSpec` and uses
`DefaultTruckJobProvider.AssignBalancingJob`; it does not construct pickup or
dumping jobs through a parallel ATD path. A default-provider truck with only
non-true parking/navigation work remains vanilla-available; the provider may
clear those jobs when assigning the import. Trucks with true jobs remain
ineligible.
Each active-import load contains only its selected farmable product; no
secondary output buffers are added.
_Avoid_: Farmland fill demand, tower truck import, temporary storage export

**Pending farm placement**:
A committed farm placement blocked only by terrain preparation and retained
while its generated farmland intent is fulfilled. It replays when that intent
is satisfied. Explicitly cancelling any required farmland intent cancels the
pending placement. If pending placements overlap, the first successful
placement consumes its footprint intent and cancels every competing placement
that requires any consumed origin. If replay becomes impossible for a new
non-terrain reason, the placement is cancelled but its farmland intent remains.
Repainting any required origin to a different target height also cancels the
placement while retaining the new intent.
_Avoid_: Placement preview, failed build command

**Unmanaged farmland intent**:
Farmland intent whose center tile is not covered by a suitable servicing tower.
It remains valid and visible but produces no materialized work.
_Avoid_: Invalid farmland designation, orphaned work

**Servicing tower**:
A capable area-managing tower whose area contains a farmland intent origin's
center tile. Its job system can service excavation and filling work, and ATD
can control its dumpable-product rules. A temporary lack of assigned vehicles
blocks progress but does not make the tower unsuitable. Several towers may
service the same origin.
_Avoid_: Intent owner, coordinating tower, primary tower

**Materialized farmland work**:
Vanilla terrain designations created or adopted to advance farmland intent.
They remain globally ATD-owned even when no tower currently services them.
_Avoid_: Tower-owned work, ephemeral save work

**Structural work ownership**:
ATD's authority over vanilla work it created or adopted because the live
origin, proto, and complete designation geometry exactly matched a currently
required materialized-work role. The resulting owned-work record must continue
to match before mutation. Fulfillment does not end ownership while associated
farmland intent remains.
_Avoid_: Historical provenance, persistent object identity

**Owned-work record**:
A persisted structural ownership claim for one materialized farmland-work role,
including primary work, shoulders, rims, accessways, and debris cleanup.
_Avoid_: Primary-origin cache, runtime request state

**Farmland preparation cohort**:
Farmland intent and servicing towers connected through shared intent origins.
All preparation in the cohort must complete before any of it enters filling.
_Avoid_: Overlapping tower areas, geographic farmland region

## Accessway pathfinding

**Access Search Laboratory**:
The development capability that records and replays access searches, detects
semantic regressions, benchmarks candidates, presents route changes, and
supports bounded autonomous tuning campaigns.
_Avoid_: Pathfinder test harness, replay runner, worker simulator

**Access search conformance tuning**:
Automated pathfinder improvement that may change performance or implementation
but must preserve the exact canonical access-search outcome.
_Avoid_: Fine tuning, route-quality tuning

**Autonomous access tuning**:
Repeated out-of-game access-search development that defaults to reducing search
duration while preserving every canonical outcome exactly. Route-cost tuning is
a separate, explicitly initiated activity whose changed routes require player
promotion and in-game validation.
_Avoid_: Autonomous route approval, general fine tuning

**Access route-quality tuning**:
Automated pathfinder exploration that may change selected routes, costs, or
plans while remaining within explicit safety constraints and quality criteria.
It may produce and rank candidates, but only player approval may promote a
candidate or replace a canonical outcome.
_Avoid_: Fine tuning, conformance tuning, automatic regression repair

**Access replay case**:
One immutable recorded access request and captured access snapshot paired with
a separately replaceable, player-approved canonical outcome and its provenance.
A changed outcome requires validation and re-baselining, not input re-capture.
_Avoid_: Saved game, pathfinder fixture, disposable recording

**Access obligation**:
A workflow-owned need to connect current terrain work to reachable ground. It
remains the same obligation while world state changes and successive route
attempts are superseded, cancelled, blocked, or completed.
_Avoid_: Access request, pathfinding attempt, work key

**Access request**:
One transient attempt to satisfy an access obligation against a captured view
of the world. Ending a request does not by itself end its access obligation.
_Avoid_: Access obligation, permanent access job

**Access request owner**:
The workflow responsible for an access obligation and for interpreting its
progress, result, and user cancellation.
_Avoid_: Tower owner, pathfinder owner

**Access request logical cancellation**:
The immediate withdrawal of an access request's authority to produce a live
designation commit. Work already executing may still need to reach a safe stop
boundary, but its eventual route or plan cannot be accepted.
_Avoid_: Worker termination, completed cancellation, thread abort

**Search cancellation acknowledgment**:
Confirmation that logically cancelled search work has reached a safe stop
boundary and returned its partial progress and diagnostics without a candidate
plan.
_Avoid_: Logical cancellation, successful search result, silent disposal

**Hard access-request invalidation**:
A change that removes the identity or governing preconditions of an access
request, immediately withdrawing its authority and requesting worker
cancellation. World replacement, owner or obligation removal, and incompatible
access-mode changes are hard invalidations.
_Avoid_: Environmental snapshot dirtiness, ordinary stale validation

**Environmental snapshot dirtiness**:
A relevant live-world change after snapshot capture that may affect the
captured answer without removing the access request itself. Search may finish,
but success requires authoritative live validation and failure cannot establish
an authoritative negative result.
_Avoid_: Hard invalidation, automatically valid stale result

**Captured access snapshot**:
A sealed, data-only view of primitive world facts used by one access request.
It contains no live world references, callbacks, or pure search structures that
can instead be derived by the execution backend, and does not change after
publication.
_Avoid_: Live terrain view, mutable search cache, serialized world state

**Reduced access snapshot**:
A captured access snapshot whose request-local search domain is a
geometry-selected subset used only when full-area capture exceeds its resource
ceiling.
It may prove a candidate plan after ordinary validation, but its failure is
inconclusive because omitted space may contain a route.
_Avoid_: Equivalent snapshot, authoritative no-path snapshot, terrain-guided crop

**Access search workspace**:
The request-local mutable state used to evaluate one captured access snapshot,
including derived indexes and graphs, frontier, history, lazy caches, and
temporary diagnostics. It is owned by exactly one execution context and
discarded after terminal output.
_Avoid_: Captured access snapshot, shared pathfinder cache, persisted request

**Access search policy snapshot**:
The immutable captured values of every configurable rule, cost, limit, and
feature flag that can affect one access search's feasibility or result. It is
part of request identity and is the sole configuration authority during that
attempt.
_Avoid_: Live global settings, diagnostic presentation options, mutable policy

**Access search evaluator**:
A pure request-local service reconstructed inside the access search workspace
from the captured access snapshot and policy. It answers graph, feasibility,
scoring, and handoff questions without callbacks to live game objects.
_Avoid_: Snapshot delegate, live-world callback, precomputed all-candidates table

**Search worker**:
A runtime execution component that consumes one immutable captured access
snapshot and request description, evaluates the pure route search away from
the game thread, and returns route diagnostics and a candidate plan for
game-thread validation and commit. It does not capture live world state,
resolve workflow ownership, or mutate terrain designations.
_Avoid_: Worker-owned access request, background game simulation, parallel
access obligations

**Access plan materialization**:
The pure derivation and captured-snapshot validation of a candidate terrain-
designation plan from an access route. It may run with the route search and
does not read or mutate the live world. Its result remains provisional until
designation commit.
_Avoid_: Designation placement, live validation, search result mutation

**Access designation commit**:
The game-thread operation that revalidates a materialized access plan against
the live world and applies its terrain-designation mutations transactionally.
Search completion alone never authorizes commit.
_Avoid_: Plan materialization, worker placement, search completion

**Modeled-rule preservation**:
The promise that making accessway search faster does not exclude a route that
the active physical accessway model permits. Deliberate player-relevance
pruning is a separate optional policy, not an implicit feasibility rule.
_Avoid_: Absolute search completeness, silent futile-route pruning

**Active ray envelope**:
The combined terrain effect currently imposed by a candidate accessway's side
rays. Overlapping contributions with no distinct physical effect collapse;
their chronological generation is not part of the modeled state.
_Avoid_: Ray event history, ray audit trail

**Path-local projected-terrain overlay**:
The approximate terrain effects planned by one candidate accessway, layered
over the shared captured terrain without changing it. A disrupted overlay tile
is unavailable to physical-ground navigation, while its projected cut or fill
surface constrains later generated work.
_Avoid_: Mutated search snapshot, chronological ray constraints

**Immediate-successor clearance waiver**:
The one-step permission for an immediately connected continuation to pass through the
predecessor fringe's projected terrain effect. The effect remains persistent,
new work is still costed, and no later continuation inherits the waiver.
_Avoid_: Deleted predecessor rays, replaceable fringe terrain

**Height-aware same-sort contact**:
A cut ray resolves when its incoming slope reaches or rises above an earlier
projected cut surface; a deeper cut pays only the remaining gap and continues.
A fill ray mirrors this rule, resolving at or below an earlier fill surface and
continuing above it. Static blockers remain authoritative until resolution.
_Avoid_: Presence-only ray termination, same-sort blocking

**Projected-contact safety boundary**:
The ordinary post-termination safety margin applied after a ray resolves
against projected terrain. It adds no landscaping work but must remain clear
of hazards, including non-exempt designation footprints that emitted earlier
rays.
_Avoid_: Immediate projected-ray stop, duplicate work charge

**Projected-work span**:
The active portion of a ray where positive cut or fill work remains. Its
projected heights participate in later ray resolution and projected-work
credit.
_Avoid_: Complete disturbed span, safety buffer

**Ray safety-only span**:
The precautionary area after ray termination. It is disrupted and unavailable
to G but supplies neither projected height nor landscaping credit. A later
same-sort ray may cross it, while opposing ray work and any non-exempt V
footprint are fatal.
_Avoid_: Projected ground, free work span

**Connected-predecessor disturbance guarantee**:
The game-mechanical protection enjoyed by the immediately connected
predecessor across the guaranteed single lateral-band gap. Ray clearance and
safety-buffer checks exempt that predecessor, but not older nearby origins.
_Avoid_: General history exemption, predecessor safety scan

**Connected-convex disturbance safety**:
The physical principle that a connected convex terrain-work area is safe from
its own projected disruption because no terrain material runs farther than the
artificial slope joining it. It justifies simple local exemptions but does not
require the search to prove arbitrary convex regions.
_Avoid_: Convex-region search rule, universal connected-work exemption

**Two-direction self-disruption safety**:
A connected V path whose longitudinal travel uses no more than two cardinal
directions is safe from its own projected disruption. Lateral strafes preserve
the current travel direction and do not introduce another direction; exterior
rays in such a path cannot reach an earlier origin footprint.
_Avoid_: Two-axis rule, turn-count limit

**Uninterrupted V segment**:
One connected run of generated V work. Entering physical or projected fixed
ground ends the segment and a later V launch starts a new direction-safety
scope, while all projected terrain effects remain part of the complete route.
_Avoid_: Complete accessway route, global V direction set

**Incremental self-disruption validation**:
An extension validates its new profiles against the established projected
terrain and its new rays against established non-exempt origins. Previously
accepted profiles and rays remain established and require no retroactive audit.
_Avoid_: Whole-history revalidation, final-shape safety proof

**Direction-introducing turn safety**:
A turn that introduces a third travel direction emits its outer ray in the old
direction, so that ray retains the established prefix's self-disruption safety.
Stricter origin checks begin with later rays emitted in the new direction.
_Avoid_: Third-direction turn audit, retroactive turn rejection

**Opposing-work conflict**:
A later generated cut or fill that would fight the persistent projected effect
of the opposite operation. The conflict is fatal even when it occurs far from
the segment that created the earlier effect.
_Avoid_: Ray crossing, same-sort overlap

**Generated-profile ray-envelope contact**:
The comparison of a later generated profile corner with an earlier projected
ray surface. A corner that continues the same terrain operation or reaches
captured terrain without opposing work is compatible even when its target does
not extend the earlier projected height. A corner that actually performs the
opposite operation is fatal, and an accepted corner may emit a new ray of its
own.
_Avoid_: Leveling ray, automatic ray continuation

**Projected-work credit**:
The landscaping work already represented by a compatible projected terrain
effect. Later work pays only the additional cut or fill beyond that projected
surface rather than paying again from captured physical terrain, regardless of
whether existing designations or the current candidate projected the effect.
_Avoid_: Free additional work, duplicate landscaping charge

**Projected-envelope work charge**:
The marginal landscaping charge for the complete clearance-dilated terrain
effect contributed by a generated ray. It uses the same projected cut ceiling
or fill floor that later profiles can credit, collapses overlap with captured
designation work, earlier path-local rays, and other rays in the same
transition, and retains the configured per-ray cap and unresolved penalty.
_Avoid_: Centerline-only ray charge, duplicate envelope charge

**Ambiguous opposing projection**:
A tile onto which existing terrain work projects both cut and fill effects.
Because its eventual surface is execution-order dependent, it is disrupted for
G and a hard blocker for newly generated accessway work.
_Avoid_: Blended projected height, selectable projection order

**T3 accessway model**:
The current two-lane accessway model for T3/Mega vehicle clearance. It is the
immediate refinement target and may later supply rules shared with the
single-lane T1/T2 models without requiring premature unification.
_Avoid_: Universal accessway model, permanently T3-only model

**V2 source launch**:
A feasible two-slice, 2×2-origin prefix whose initial slice contains a source
obligation and whose successor slice proves the first longitudinal Mega move.
Each origin may reuse compatible fixed work or use newly planned route-profile
work, including one bounded V2 transition adapter; the initial slice adds no
traversal, while its successor does.
_Avoid_: Synthetic companion, flat 2×2 seed, exposed source frontage

**V2 source center**:
The set of source origins sharing the minimum distance from the source
cluster's arithmetic center. Every tied origin is equally central; none is
selected by a coordinate tie-break.
_Avoid_: Tie-broken start origin, single center tile

**V2 source-center distance tier**:
A set of source origins sharing the same distance from the source cluster's
arithmetic center. V2 tries tiers from the center outward and advances to a
less-central tier only when every route from the current tier fails. A backup
tier is skipped unless it contributes a launch search state that no earlier
tier explored; coordinate reuse with a distinct axis, profile, or navigation
identity remains a novel fallback.
_Avoid_: Perimeter seed scan, synthetic source-distance penalty

**V2 fixed-navigation profile**:
An existing terrain-work shape through which a width-two search may navigate
using its exact finished geometry and physical clearance. Ordinary flat, ramp,
and V-prime corner profiles are current examples; eligibility is not a shape
whitelist and does not imply that an accessway may generate the shape.
Navigation eligibility is independent of origin-cluster ownership and does not
by itself establish a grounded terminal.
_Avoid_: Endpoint-only profile, generatable profile

**V2 route profile**:
A terrain-work shape that a V2 accessway may generate and propagate. The
current set contains ordinary flat and axis-aligned ramp profiles, excluding
corner and saddle profiles. Existing traversable profiles are instead projected
into ground navigation at their finished target surface.
_Avoid_: Fixed-navigation profile, any traversable profile

**V2 transition adapter**:
The bounded width-two generated repair at a projected-ground boundary. It uses
one longitudinal slice for a jagged fringe or one complementary two-slice pair
for a slanted fringe; a third slice is forbidden. Its far side may be a
propagating route-profile band or another projected surface, and each lane may
reuse compatible fixed work or use newly planned V or canonical V-prime work.
It is admitted by exact Mega connectivity, has no projected-side orientation,
and never becomes a propagating move type or satisfies a route-profile
predecessor requirement. After acceptance its slices become ordinary fixed
target context and may seed transition work in a later provisioning search.
_Avoid_: V-prime route profile, transition-band chain, lateral-exit special case

**V2 transition crossing**:
An exact Mega vehicle-center path through a resolved V2 transition adapter,
charging unit cardinal or square-root-of-two diagonal travel independently of
the band’s generated work. It has no categorical straight, strafe, turn, or
spoke travel fee.
_Avoid_: Transition surcharge, synthetic strafe

**Accessway-owned origin**:
An origin deliberately included in newly planned accessway terrain work. It
remains an explicit designation when its target already matches current terrain,
so later disturbance is restored while the provider is being established; a
candidate is invalid if that designation cannot be retained.
_Avoid_: Exact-terrain no-op, omitted companion

**V-prime candidate origin**:
A non-fixed origin with one to three cardinal non-conflicting fixed-target
neighbours, marking where lazy transition-adapter resolution may consider
generated V-prime work. Every terrain-designation target seeds the catalog
regardless of current Mega connectivity, while physical ground does not;
diagonal neighbours constrain shared corner heights during resolution but do
not themselves add or pre-remove entries. Only catalogued origins may receive
newly planned V-prime profiles; generated history never seeds more candidates
within the same search. The catalog is refreshed whenever accepted accessway
work changes the fixed-target snapshot.
_Avoid_: V-prime eligible origin, diagonal candidate halo

**FV navigation space**:
The directionless, clearance-exact Mega navigation space over compatible
width-two fixed-navigation bands. Cardinal travel costs four, while diagonal
travel costs four square-root-of-two and is legal only when both corresponding
cardinal sweeps are free.
_Avoid_: Propagating V space, optimistic fixed-origin adjacency

**Projected fixed-ground graph**:
The unified clearance-exact Mega navigation graph joining FV navigation space
to physical ground. It permits travel through fixed work without V-prime
generation transitions or exposed fixed frontages.
_Avoid_: Optimistic provider field, generated V graph

**Projected-ground heuristic relaxation**:
The G-like lower-bound layer over projected fixed terrain and possible V2
transition adapters, with unit cardinal and square-root-of-two diagonal travel.
It omits transition construction cost and may admit edges that fail real
clearance or steepness, including chains of candidate bands forbidden by exact
search, because extra heuristic edges can only shorten the estimate; exact
search still validates and charges every route.
_Avoid_: Exact projected-ground graph, clearance or steepness proof

**Sparse V-type route potential**:
A reverse shortest-path lower bound over reusable FV and actual 4x4 generated
V origins. Generated cardinal propagation charges four traversal units plus one
generated-origin fixed overhead; goal-connected physical G contributes exact
suffix values only at useful contacts, while non-goal G uses a separate
component escape field rather than becoming dense global potential nodes. A
lookup at a generated V origin assumes that origin's fixed overhead is already
paid; a forward edge charges it only when entering another generated V origin.
FV may use relaxed diagonal travel at four square-root-of-two, while generated
V propagation remains cardinal. A live width-two band initially queries the
minimum potential of its currently paid origins; a stronger paired-band bound
requires a separate lane-projection proof.
_Avoid_: Terrain-extrema heuristic, physical-tile F/4 smear, dense all-G P

**Minimum center-spoke cost**:
The shared V2 cost-model lower bound for the vehicle-center movement between a
V-type route and physical G. It is derived from the generated-origin cost model
and prevents a relaxed G-to-V-to-G route from understating the corresponding
ground travel; it is not a player policy setting.
_Avoid_: Handoff tuning knob, zero-cost G/V contact

**Component-local G escape field**:
A lazy reverse lower bound over one non-goal physical-G component. It reaches
only canonical G-to-V launch positions, then inherits the sparse V-type route
potential after the minimum center spoke; a first generated-origin overhead is
added only when that contact actually enters generated V rather than reusable
FV.
It guides G labels only and neither owns V labels nor changes exact search
feasibility. It and the global sparse potential are cached for one immutable
request snapshot; incremental cross-cluster repair is a later refinement.
_Avoid_: Potential-owner state, eager all-component field

**Catalogued potential contact**:
A sparse route-potential edge admitted solely by immutable V-prime catalog or
fixed-navigation membership. It deliberately omits profile resolution, corner
compatibility, handoff geometry, and transition-band budget; exact search is
the sole feasibility authority.
_Avoid_: Resolved transition, heuristic construction work

**Component-conditioned V commitment potential**:
A replacement route potential for a V label launched from one non-goal G
component. It inherits complete global-potential values at that component's
useful V merge fringe and flood-fills backward through its sparse V shadow at
one cardinal-origin traversal plus fixed overhead per step. The source
component is carried as potential ownership; the field replaces rather than
augments the global route potential while that commitment remains active.
Returning to the source component remains legal after the uninterrupted V
segment has reached the useful merge fringe.
_Avoid_: Additive V surcharge, component-independent V potential

**Potential-owner state**:
The identity selecting either the global mixed route potential or the
component-conditioned field belonging to the G component from which the
current uninterrupted V route launched. One physical origin may have values
for several component owners; reaching the owner's useful V merge fringe
returns ownership to the global field.
_Avoid_: Physical-origin partition, generated history

**Useful V merge fringe**:
The first P-owned continuation at which an uninterrupted V segment launched
from a G component has paid for non-G-equivalent progress. Before this fringe,
returning to the source component is dominated by remaining on G and avoiding
the V overhead. After this fringe, returning to that same component is legal
because the V segment may represent a genuine shortcut through it.
_Avoid_: Any origin catalogued by P, permanent same-component-return ban

**Resolved V2 move**:
A generated-band movement whose newly encountered origins are resolved as
newly planned V-profile work or transitions into projected fixed ground.
Generated expansion and projected-ground navigation remain parts of one route
rather than separate search phases.
_Avoid_: Fringe handoff, fixed-body preprocessing

**Goal-connected projected-ground component**:
A clearance-exact Mega navigation component containing tower-reachable physical
ground and any fixed target surfaces connected to it. Reaching any node in the
component supplies an exact downstream route to tower ground.
_Avoid_: Fixed-frontage terminal, optimistic provider component

**Fixed-to-ground transition**:
A clearance-exact edge between a fixed target surface and adjacent physical
ground. It belongs to the projected fixed-ground graph and adds physical travel
but no generated designation or generated-work cost.
_Avoid_: Generated V/G seam, fixed frontage fee

**Projected fixed provider chain**:
A complete clearance-exact route from an origin cluster to tower ground through
existing but possibly unfinished terrain work. It requires no new accessway
designations and remains waiting until its fixed work becomes live-pathable
from the ground side.
_Avoid_: Zero-work failure, already-accessible provider

**Greedy outward access provisioning**:
The policy of connecting inaccessible origin clusters from near to far, with
each cluster minimizing its complete grounded route against infrastructure
established by earlier clusters. It deliberately does not jointly optimize the
provider network across all clusters.
_Avoid_: Global access-network optimization, remote-first provisioning

**Accessway route cost**:
An additive comparison of complete grounded driving distance and the work,
cleanup, and origin overhead needed to establish the route. Driving distance
is not a hard priority; the player controls its exchange rate with landscaping
through the landscaping-cost distance scale.
_Avoid_: Shortest driving path, lexicographic travel priority

**Cheapest-label history ownership**:
The bounded-search policy in which the cheapest arrival at a V2 band,
transition continuation, or projected-ground center owns the generated
geometry, ray, and cleanup history used for later expansion. More-expensive
arrivals with different histories are discarded, accepting a small
completeness risk to avoid multi-label state growth; equal-cost ownership uses
a canonical geometry-based tie-break.
_Avoid_: History-complete search, Pareto-label search

**Useful-material rebate**:
The reduction in excavation cost for material that the mining operation values
as useful product rather than waste. It uses the access-planning definition of
useful material, independent of tower scan filters or mining priority.
_Avoid_: Useful-ore rebate, mining-priority discount

**Projected fixed terrain**:
The terrain surface obtained by overlaying reusable fixed designation targets
onto captured physical terrain. Navigation and heuristics use already-scheduled
fixed work at its finished target height, where it contributes no new
landscaping charge.
_Avoid_: Raw terrain under fixed work, zero-height fixed work

**Terrain-extrema landscaping heuristic**:
An admissible V2 A* estimate of unpaid future landscaping work derived from
favorable terrain extrema and a proven charge horizon. Possible V2 transition
bands provisionally count as ground and end any landscaping charge that is not
proven unavoidable before reaching them.
_Avoid_: Recursive-diamond landscaping heuristic

**Charge horizon**:
A lower bound on the number of future charge-owning V2 slices that every legal
continuation must enter before reaching a useful projected-ground endpoint
(physical G or FV). Straight and
strafe transitions each consume one charge. Turns consume a traversal move but
own no generated slice, so they affect charge-bounded spatial reach without
advancing the charge index.
_Avoid_: Kfixed, contact distance, travel horizon

**Charge-indexed contact reach**:
The union of contact supports across the exact charge-bounded relaxed V2
transition envelope. The relaxation preserves transition displacement,
orientation, enabled band profiles, charge ownership, zero-charge turns, and
the mandatory charged ramp straight after a turn, while ignoring obstacles,
history, tower bounds, ocean, and candidate feasibility. It is therefore a
conservative spatial superset of real contact reach.
_Avoid_: Contact horizon, local-fallback radius

**Band floor**:
The minimum physical corner elevation of the current enabled two-lane V2 band.
It is the scalar height used by the baseline terrain-contact relaxation.
_Avoid_: Band center, maximum frontage height

**Terrain-contact equality tolerance**:
`0.0001` physical height. Authoritative V2 crest signs and smooth-leveling
compatibility treat a profile and precise terrain within this tolerance as
level, so a charge-separation proof must remain strictly above the terrain
ceiling plus this value.
_Avoid_: Floating-point guard, arbitrary epsilon

**Integer-flat terrain**:
Terrain whose required handoff samples are level with one another, within the
terrain-contact equality tolerance, at one integer physical height. The term
describes observable geometry, not provenance: qualifying terrain may occur
naturally or result from player flattening. It is the sole terrain class for
the V2 quick leveling handoff.
_Avoid_: Player-flattened terrain, leveling terrain

**Leading edge**:
The boundary edge of a lane or rank furthest in its current travel direction;
informally, its forward edge. Leading-edge crest state controls terminal-lane
extension, freezing, and regression.
_Avoid_: Front edge, G-facing edge

**Lagging edge**:
The boundary edge of a lane or rank opposite its current travel direction and
nearest its predecessor; informally, its rear edge. The initiating straight's
coherent crossing runs from its lagging edge toward its leading edge.
_Avoid_: Back edge, V-facing edge

**Terminal rank**:
One longitudinal step of an independent-lane terminal form. Rank one is the
initiating two-origin straight. Each later rank advances every non-frozen lane
and therefore adds one or two origins; a frozen lane contributes no new origin.
The terminal-span bound counts these steps, including rank one.
_Avoid_: Origin count, band state

**Terminal vertical successor**:
One compatible rising, level, or falling continuation from a live terminal
branch. The selected height direction applies to every lane advanced at that
rank; lanes do not choose independent height directions.
_Avoid_: Lane-height combination, deterministic terminal step

**Terminal rank frontier**:
The bounded set of live vertical branches at one terminal rank. Every eligible
frontage on every branch in the frontier is evaluated before success is decided
or any successor frontier is advanced. It is local rank-synchronous shape
enumeration, not the global V/G search frontier.
_Avoid_: Global queue, depth-first terminal branch

**Half-pre-crested lane**:
A lane whose lagging edge has terrain samples strictly on both sides of ground
for the candidate mining or dumping operation. This geometry describes the
approach and does not by itself prevent terminal extension.
_Avoid_: Invalid lane, mixed lane

**Fully pre-crested lane**:
A lane whose lagging edge has no sample strictly on the pre-crest side and at
least one sample strictly on the crossed side. It remains eligible for terminal
extension even though extending such lanes is not presently required.
_Avoid_: Already invalid lane, completed lane

**Crested lane**:
A lane whose leading edge has at least one sample level with or across natural
ground for its candidate operation. It is partially crested until every required
edge sample has reached that side, then fully crested; `corner-crested` tests
only the extremes while `edge-crested` tests the complete edge. This leading-edge
state controls forward extension, freezing, and regression; it does not by
itself describe crest eligibility on a lateral terminal frontage.
_Avoid_: Grounded lane, finished handoff

**Terminal frontage**:
A catalogued width-two exit shape on the exposed perimeter of a V2 band or
terminal form. The catalog contains one forward candidate formed by the two
lane cursors, whether even or staggered, plus every pair of consecutive,
collinear origin edges on an exposed lateral run, including an inner notch
created by a stagger. A frontage becomes handoff-eligible when either of its
operation-facing constituent edges is fully edge-crested, independently of the
leading-edge crest states that control terminal extension.
_Avoid_: Leading edge, extension lane

**Handoff path proof**:
A proof that a terminal frontage's bounded post-work vehicle-center mask has a
cardinal connection to a particular captured G entry. The internal center
sequence has no domain identity; retained route data consists only of the G
entry, scalar distance/cost, and the deduplicated cleanup obligations of the
minimum-cleanup-cost valid proof. Cleanup elsewhere in the mask is neither
charged nor emitted. Replay must reprove connectivity, not reproduce an
incidental center sequence.
_Avoid_: Escape route, generated corridor

**Independent-lane terminal extension**:
A V2 alternative transition form that branches from the initiating rank's V
predecessor, owns that rank under one mining or dumping operation shared by both
lanes, freezes fully edge-crested lanes, extends every other lane, and tests the
complete Mega-mask handoff for every newly exposed eligible terminal frontage.
Only a two-origin straight transition can initiate the form. Turns own no rank,
and strafes retain a leveling lane rather than owning two new lanes under the
shared terminal operation; either may be followed by a straight that initiates
a form.
Leading-edge states control which lanes freeze or advance; forward or
lateral frontage-edge states control which handoffs are tested. Leveling is a
forward quick handoff on integer-flat terrain only and never creates a
terminal-extension form or lateral candidate. A genuinely compatible lateral
terrain crossing is left to mining or dumping frontage evaluation.
Mixed-operation terminal forms are excluded; ordinary V search remains
responsible for traversing cut-and-fill terrain toward a later uniform-operation
terminal. Each initiating straight derives at most one coherent shared operation
from its lagging-to-leading crossing; ambiguous or contradictory operation
evidence creates no terminal form rather than forking mining and dumping
alternatives, and that operation never changes within the form. Later forward,
lateral, and notch frontages must be compatible with it. The resulting frontage
may be even or staggered. Lane classifications determine the frozen and advanced
sets mechanically, while every live branch may have compatible rising, level,
and falling vertical successors. It never branches over lane subsets or assigns
height directions independently per lane. Branches are processed as a
rank-synchronous terminal frontier: every eligible frontage on every branch at
the current rank is evaluated before success is decided or the next frontier is
generated. Every newly exposed forward or
lateral frontage with a fully crested constituent edge is tested, including
frontages whose companion edge remains only partially crested; such a frontage
may be the only connected exit. Unchanged frontages are not retested. A terminal
form contains at most four terminal ranks, including its initiating rank, and
ends after its first successful rank. Every newly eligible frontage at that rank
is evaluated and all nondominated successful handoffs are returned; enumeration
order never selects the winner. The bound limits local
handoff work, not ordinary V route reach. First-successful-rank termination
deliberately does not search later terminal frontages for a potentially cheaper
exit. Direct goal contact does not bypass the other eligible frontages at that
rank. The sibling ordinary transition owns the same initiating geometry under
leveling and remains eligible independently; the terminal form never inherits
or refunds its leveling cost.
_Avoid_: Single-lane fallback, companion-lane extension, mixed-operation terminal,
leveling extension, lateral leveling handoff

**Crest regression**:
An extended lane returning to an uncrested leading edge after becoming partially
crested. It ends that terminal-extension branch as a non-coherent terrain
crossing. The abort belongs only to that independent-lane terminal form; it
ends only the affected vertical branch and does not suppress, dominate, or
otherwise affect ordinary V successors from the shared predecessor or sibling
vertical branches. Regression of any actively extended lane ends its vertical
branch; the branch does not continue around that lane. Changes in lateral
frontage classification never trigger regression by themselves.
_Avoid_: Search timeout, terminal failure

**Contact support**:
The full discrete exposed perimeter of the current 4×8 two-lane V2 band or its
bounded terminal form, through which any legal terrain terminal could first
form. Terminal candidates are drawn from the fixed terminal-frontage catalog;
contact support does not authorize arbitrary edge pairing.
_Avoid_: Work stencil, shared support stencil

**Work support**:
The six unique physical corner positions of the two origins owned by one
charge-owning V2 transition. Each origin contributes four scorer samples, with
the two shared seam corners deduplicated only for geometric terrain-extrema
queries. For an ordinary straight, the two exterior-ray roots are among these
six positions. Cost evaluation retains the authoritative per-origin
multiplicity, including counting a shared corner once for each origin.
_Avoid_: Contact stencil, shared support stencil

**Work domain**:
The exact swept union of terrain samples that any of the first `Kcharge`
straight or strafe transitions in the relaxed V2 envelope could inspect:
direct-work corners, ray roots, and complete configured ray traces. Turns can
change this shape but contribute no work samples. The domain is generally
directional and is not a Manhattan diamond.
_Avoid_: Work diamond, synthetic-route footprint

**Work gap**:
A conservative band-floor-to-terrain-ceiling separation using one global
maximum over the complete swept work domain. The resulting single favorable
flat plane is used for every slice and ray in the charged prefix. The table
generator restores the exact per-corner ramp profile from the band floor; the
scalar gap does not replace that geometry. The work gap is independent of any
stronger terrain separation used only to prove a charge horizon.
_Avoid_: Contact gap, terminal gap

**Synthetic straight dominance**:
On the favorable flat-terrain plane, a maximum-grade ramp-down straight is no
more expensive than a strafe for the same charged slice and is unchanged by
rotation. Strafes spend a charge without lowering the band; turns spend no
charge and make no progress toward the plane. A straight maximum-grade descent
therefore minimizes synthetic dumping work for a fixed charge prefix.
_Avoid_: Straight-only assumption

**Disjoint heuristic composition**:
The existing V2 potential and the terrain-extrema landscaping bound may be
added because they lower-bound disjoint portions of every continuation cost.
The potential covers traversal, generated fixed overhead, spokes, terminal
fees, and the ground suffix; the landscaping bound covers only unpaid direct
and exterior-ray work in its proven charged prefix.
_Avoid_: Maximum composition, duplicated landscaping

**Terrain-mask coverage**:
Exact contact and work masks are intersected with the physical map because
exterior positions cannot be exploited by a legal continuation. Tower-area and
ocean samples remain included. If any required in-map precise-terrain sample is
missing from the immutable snapshot, the landscaping heuristic for that state
fails open to zero.
_Avoid_: Missing-sample omission, exterior sentinel terrain

**Authoritative relaxed transition envelope**:
The relaxed mask generator reuses the production V2 transition geometry and
profile advancement. It relaxes eligibility and history availability, but does
not reimplement displacement, turn geometry, post-turn obligations, or work
ownership. A transition consumes one charge exactly when its authoritative
`Delta` is nonempty.
_Avoid_: Heuristic movement model, duplicated transition geometry

**Heuristic artifact ownership**:
Contact masks are process-static geometry artifacts. Work masks are keyed by
ray-trace configuration. Synthetic work tables are keyed by every scorer
setting that changes their values. Any later cache of translated terrain
extrema is owned by the immutable terrain snapshot. A key mismatch rebuilds the
artifact or weakens the heuristic to zero.
_Avoid_: Global terrain cache, partial configuration key

**Heuristic safety gate**:
The first implementation is a non-persistent A* ordering experiment. Coverage
or invariant failure weakens it to zero. It remains disabled unless A* matches
Dijkstra optimal results and improves end-to-end search time and queue pressure
after including its own evaluation overhead.
_Avoid_: Visited-count success criterion, serialized heuristic state

**Heuristic numerical policy**:
V2 profile heights retain their exact integer half-level representation and
terrain retains its captured `float` values. Contact uses the authoritative
`0.0001f` equality tolerance. Runtime-generated shared-scorer table values are
stored one representable `float` step toward zero, with no other
heuristic-specific epsilon or rounding.
_Avoid_: Arbitrary safety epsilon, serialized work table
