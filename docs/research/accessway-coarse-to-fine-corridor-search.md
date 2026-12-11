# Coarse-to-fine corridor search for ATD accessways

## Published methods

**Mould and Horsch (PRICAI 2004)** describe a direct match for weighted
terrain. HTAP precomputes a pyramid of progressively sparser graphs. A path
at each level defines a corridor for the search at the next finer level. The
final search uses the original graph and its edge costs. Figure 1 illustrates
a corridor of 1,284 nodes on a terrain graph with 59,049 nodes. This is a
search-space example from the paper. The method is approximate because a
cheaper route can lie beyond the corridor. Its graph is planar, undirected,
and precomputed for repeated queries. [Paper](https://people.scs.carleton.ca/~mould/papers/htap.pdf) · [Publication](https://link.springer.com/chapter/10.1007/978-3-540-28633-2_13)

**Trietsch (1987)** describes the same planning sequence in highway design.
Preliminary alignment chooses a piecewise linear trajectory, and later stages
refine that corridor. [Transportation Science paper](https://pubsonline.informs.org/doi/10.1287/trsc.21.1.17)

**Sturtevant and Buro (AAAI 2005)** use Partial-Refinement A* (PRA*) to run
A* over the finer nodes belonging to the coarse route. These nodes form a
swath with room for local alternatives. `PRA*(∞)` refines the entire route.
The partial variant refines a prefix so an agent can start moving while
planning continues. [Paper and Figure 4](https://cdn.aaai.org/AAAI/2005/AAAI05-221.pdf)

**Tang and Dou (2023)** compute least-cost paths on a pyramid of downsampled
GIS cost rasters, including cost surfaces derived from measured terrain. They
carry selected points from each coarse route into the next level and solve
between those points. Fixing intermediate points is a stronger constraint
than using the whole corridor. For ATD, a flexible corridor would let the
fine search adjust where a ramp starts or turns to maintain a continuous
grade. [Paper, Sections 3–5](https://www.mdpi.com/2220-9964/12/7/287)

**Gochev et al. (SoCS 2011)** tackle the related problem of retaining only
some state dimensions in easy regions. Their planner searches an adaptive
graph, then searches the full state space in a tunnel around that route. It
adds detailed regions and replans if the tunnel search fails or is too
expensive relative to the coarse result. Its guarantees depend on the coarse
graph giving lower bounds on the corresponding full-dimensional costs and
on the refinement procedure. The approach is relevant if ATD uses a reduced
representation of height, heading, or grade in the first pass. [Original paper record](https://publications.ri.cmu.edu/path-planning-with-adaptive-dimensionality) · [Algorithm and bounds in the 2013 follow-up](https://cdn.aaai.org/ojs/13569/13569-40-17087-1-2-20201228.pdf#page=3)

For a **heterogeneous volume**, search for *shortest paths in weighted 3D
domains* or the *3D weighted region problem*. Aleksandrov et al. (2013) study
continuous paths whose cost depends on the distance traveled in each
positively weighted tetrahedron. Their approximation algorithm addresses
spatially varying costs in a volume. ATD's full state also represents
construction choices, which makes the corridor and adaptive-dimensionality
papers closer guides for its search procedure. [Published paper](https://doi.org/10.1007/s00454-013-9486-0) · [Open version](https://arxiv.org/abs/1102.3165)

## Where ATD already does this

The regular access search uses the rule-based execution core. The experimental
**Hybrid access search** option on the worker-backed Create Designations flow,
including AUTO, enables route review at widths 1 and 2. That flow uses the
same execution core for all three attempts, with a narrow corridor, a wider
corridor, and then the unrestricted domain if time remains. All three share
one time budget. A valid candidate's normal search cost caps subsequent
attempts. [Request options](../../src/ATD.Scan.cs#L154) · [Live scope](../../src/ATD.Localization.cs#L231) · [Review selection](../../src/ATD.ExperimentalAccessPathfinding.cs#L2748) · [Worker dispatch](../../src/Access/Worker/AccessSearchWorker.cs#L429) · [Hybrid passes](../../src/Access/AccessHybridSearch.cs#L31)

The corridor proposer builds a relaxed graph of horizontal positions and
elevations. Its ground nodes retain the identity of their ground component.
It enumerates the snapshot's potential generated origins up front and uses
Dijkstra searches to propose construction crossings. In the first V2 pass,
the graph uses geometric and fixed construction costs. The learned score
adds predicted earthwork to the proposal weights in the wider pass, and V1
also uses the model in its first pass. The rule-based search inside the
padded mask checks actual profiles and costs. Ground travel remains available
outside the mask, and the restricted passes also apply height floors.
[Proposal graph and crossings](../../src/Access/AccessNeuralCorridor.cs#L43) · [Proposal edge costs](../../src/Access/AccessNeuralCorridor.cs#L232) · [Mask and height floors](../../src/Access/AccessCorridor.cs#L24) · [Pass selection](../../src/Access/AccessHybridSearch.cs#L43)

## What a sparser first pass would change

A coarse region graph could propose a crossing before enumerating individual
construction origins across the snapshot. It would need to distinguish
disconnected ground components and preserve plausible entry and exit heights:
a region can be reachable from both sides separately while the two crossings
are impossible to connect at a legal grade. A narrow, inexpensive passage
can also disappear when terrain is downsampled. Treat the coarse route as a
proposal and run the existing detailed search over a padded corridor, with
room for the ramp footprint and turns.

A failed restricted search means the current corridor yielded no route.
Widen it, try a different crossing, or use the remaining budget for the
ordinary search. A valid, fully scored route supplies an upper bound for
that search. A cheaper route can still exist outside the mask, and the
proposal's estimated cost needs a lower-bound proof before it can safely
prune detailed states. ATD also has a geometry-only reduced snapshot path
for oversized areas. Its capture halo provides the context to evaluate
terrain work, and its restricted failure stays inconclusive.
[Hybrid result handling](../../src/Access/AccessHybridSearch.cs#L69) · [Reduced snapshots ADR](../adr/0008-shrink-oversized-access-snapshots-with-geometry-only-masked-corridors.md)

The existing Access Search Laboratory can compare a sparse proposal against
the current hybrid and ordinary searches on identical captured requests.
Measure time spent building the proposal, time to the first valid route,
final cost under the existing rules, and how often the full search is needed.
Cases with narrow passes, multiple crossings, or a long grade-constrained
ramp would expose failures hidden by an easy straight route.
[Access Search Laboratory](../dev/planned/access-search-laboratory.md) · [Replay comparison modes](../../tools/AccessV2FixtureRunner/Program.cs#L63)
