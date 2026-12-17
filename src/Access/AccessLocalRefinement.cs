// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoTerrainDesignations.Access.Worker;
using Mafi;

namespace AutoTerrainDesignations.Access;

internal static partial class AccessPathSearch
{
    // Keep the accepted geometry immutable. Slide a short window along each
    // generated run, preserving both end profiles and the handoffs. Release
    // the guide's height and spill limits, but retain the physical checks.
    internal static void RefineRoute(AccessPathRequest request, AccessSearchExecutionOutcome seed,
        Stopwatch timer, TimeSpan deadline, IAccessSearchExecutionControl? owner,
        Action<AccessSearchExecutionOutcome> publish, Action<string, int>? diagnostics)
    {
        var snapshot = request.Snapshot;
        var best = seed.SearchResult;
        if (best.V2Route != null || !snapshot.TryGetFixedProfile(best.StartOrigin, out var start)) return;
        var startNode = new AccessSearchNode(best.StartOrigin, start.Center2, AccessSearchMode.Existing);
        var workspace = new AccessSearchWorkspace(snapshot);
        var began = timer.Elapsed;
        int tried = 0, accepted = 0, detours = 0, rejected = 0, cheaper = 0, obstructed = 0;
        bool Stopped() => timer.Elapsed >= deadline || owner?.CancellationRequested == true;

        // Walk from the goal back to the start, adjusting the window after
        // a splice. The shorter pass can also improve short ramps.
        int maxSpan = GetMaxHandoffSpanLength(snapshot.VehicleWidth);
        foreach (var (width, sidestep) in new[] { (5, false), (3, true), (7, false), (2, false) })
        {
            for (int right = best.Path.Count - 1; right > width && !Stopped(); right--)
            {
                int left = right - width - 1;
                var path = best.Path;
                if (!Editable(path, left, right, maxSpan)) continue;
                var choices = LocalAlternatives(workspace, path, left, right, sidestep, Stopped);
                foreach (var choice in choices)
                {
                    if (Stopped()) break;
                    tried++;
                    owner?.Publish("Local refinement", string.Empty, tried, right);
                    var trial = new List<AccessSearchNode>(path.Count + choice.Length - right + left);
                    for (int i = 0; i <= left; i++) trial.Add(path[i]);
                    trial.AddRange(choice);
                    for (int i = right + 1; i < path.Count; i++) trial.Add(path[i]);
                    var result = Replay(trial);
                    if (!result.Success) rejected++;
                    if (!Cheaper(result)) continue;
                    cheaper++;
                    var plan = AccessPathMaterializer.Materialize(workspace, result, out var obstruction);
                    bool rerouted = obstruction != null;
                    if (obstruction != null)
                    {
                        obstructed++;
                        var repaired = RepairGround(snapshot, result, obstruction, Stopped);
                        if (repaired == null || Stopped()) continue;
                        result = Replay(repaired);
                        if (!Cheaper(result)) continue;
                        plan = AccessPathMaterializer.Materialize(workspace, result);
                    }
                    if (!plan.IsValid || Stopped()) continue;
                    var elapsed = timer.Elapsed - began;
                    best = result;
                    accepted++;
                    if (rerouted) detours++;
                    // Retain the seed's node count and search diagnostics.
                    // A route replay is not a frontier expansion.
                    publish(AccessSearchExecutionOutcome.Completed(result, plan,
                        new AccessSearchPhaseTiming(seed.Timing.PreparationMilliseconds,
                            seed.Timing.SearchMilliseconds + elapsed.TotalMilliseconds,
                            seed.Timing.MaterializationMilliseconds), seed.ProcessingTime + elapsed, 0));
                    right += result.Path.Count - path.Count;
                    break;
                }
            }
        }
        diagnostics?.Invoke(FormattableString.Invariant(
            $"localMs={(timer.Elapsed - began).TotalMilliseconds:0.##} localTried={tried} rejected={rejected} cheaper={cheaper} obstructed={obstructed} localAccepted={accepted} localDetours={detours} localCost={best.Cost:R}"), tried);

        bool Cheaper(AccessSearchResult candidate) => candidate.Success
            && candidate.Cost < best.Cost - 0.01f && candidate.Cost <= request.MaxCostLimit;
        AccessSearchResult Replay(IReadOnlyList<AccessSearchNode> path)
            => BuildResult(true, string.Empty, best.StartOrigin, startNode, path,
                best.Cost, best.VisitedNodes, best.Rejections, snapshot, best.ReachedGoalKind, best.Diagnostics,
                refinementOf: best);
    }

    private static bool Editable(IReadOnlyList<AccessSearchNode> path, int left, int right, int maxSpan)
    {
        for (int i = left; i <= right; i++)
            if (path[i].IsGround || path[i].Mode == AccessSearchMode.Existing
                || path[i].HandoffOperation != AccessHandoffOperation.None)
                return false;
        for (int i = right + 1; i < path.Count && i <= right + maxSpan; i++)
            if (path[i].IsGround) return i - right > Math.Max(1, path[i].HandoffSpanLength);
        return true;
    }

    // Regrade the existing footprint, move one step earlier or later,
    // or step sideways and back. Rank by direct work before full replay.
    private static IEnumerable<AccessSearchNode[]> LocalAlternatives(AccessSearchWorkspace workspace,
        IReadOnlyList<AccessSearchNode> path, int left, int right, bool sidestep, Func<bool> stopped)
    {
        var snapshot = workspace.Snapshot;
        const int shortlist = 4;
        var choices = new List<(float Cost, AccessSearchNode[] Nodes)>(shortlist);
        int count = right - left + (sidestep ? 2 : 0);
        var nodes = new AccessSearchNode[count];
        if (!TryGetProfile(snapshot, path[left], out var first)
            || !TryGetProfile(snapshot, path[right], out var last)) return Array.Empty<AccessSearchNode[]>();
        var directions = new Tile2i[count];
        var seen = new HashSet<int>();
        if (sidestep)
        {
            for (int k = 1; k < count - 1; k++) directions[k] = path[left + k].EntryDirection;
            foreach (var shift in s_originDirections)
            {
                if (directions[1].X * shift.X + directions[1].Y * shift.Y != 0
                    || directions[count - 2].X * shift.X + directions[count - 2].Y * shift.Y != 0) continue;
                directions[0] = shift;
                directions[count - 1] = new Tile2i(-shift.X, -shift.Y);
                Extend(0, path[left].Position, first, 0f, true);
            }
        }
        else
        {
            for (int move = 0; move < count; move++)
            for (int insert = 0; insert < count; insert++)
            {
                // Two bits per direction identify duplicate step orders.
                int key = 0;
                for (int k = 0; k < count; k++)
                {
                    int source = k == insert ? move : k >= move && k < insert ? k + 1
                        : k > insert && k <= move ? k - 1 : k;
                    var dir = directions[k] = path[left + 1 + source].EntryDirection;
                    key = key * 4 + (dir.X > 0 ? 0 : dir.X < 0 ? 1 : dir.Y > 0 ? 2 : 3);
                }
                if (seen.Add(key)) Extend(0, path[left].Position, first, 0f, false);
            }
        }
        return choices.Select(c => c.Nodes);

        void Extend(int offset, Tile2i position, AccessHeightProfile previous,
            float score, bool changed)
        {
            if (stopped() || (choices.Count == shortlist && score >= choices[shortlist - 1].Cost)) return;
            int index = left + 1 + offset;
            var direction = directions[offset];
            var origin = position + new RelTile2i(direction.X, direction.Y);
            if (offset == count - 1)
            {
                if (!changed || origin != path[right].Position || !EdgesMatch(previous, last, direction))
                    return;
                nodes[offset] = new AccessSearchNode(origin, last.Center2, path[right].Mode,
                    entryDirection: direction);
                if (choices.Count == shortlist) choices.RemoveAt(shortlist - 1);
                int rank = choices.Count;
                while (rank > 0 && score < choices[rank - 1].Cost) rank--;
                choices.Insert(rank, (score, (AccessSearchNode[])nodes.Clone()));
                return;
            }
            if (!snapshot.IsGeneratedVOriginEligible(origin)) return;
            foreach (var mode in s_vModes)
            {
                if (!TrySolveSuccessor(previous, direction, mode, out var profile)
                    || Math.Abs(profile.Center2 - last.Center2) > 2 * (count - offset - 1)
                    || !workspace.IsGeneratedProfileFeasible(origin, profile, out _)) continue;
                var node = new AccessSearchNode(origin, profile.Center2, mode, entryDirection: direction);
                nodes[offset] = node;
                Extend(offset + 1, origin, profile, score + EstimateDirectWorkCost(
                    snapshot, origin, profile, AccessHandoffOperation.Leveling),
                    changed || !node.Equals(path[index]));
            }
        }
    }

    private static IReadOnlyList<AccessSearchNode>? RepairGround(AccessSearchSnapshot snapshot,
        AccessSearchResult trial, AccessRouteWork work, Func<bool> stopped)
    {
        var path = trial.Path.ToList();
        var reserved = new HashSet<Tile2i>(BuildFinalGeneratedDisturbedTiles(snapshot, trial));
        // Work from the end so earlier run indices survive a splice.
        for (int end = path.Count - 1; end >= 0; end--)
        {
            if (!path[end].IsGround) continue;
            int first = end;
            while (first > 0 && path[first - 1].IsGround) first--;
            var run = path.GetRange(first, end - first + 1);
            if (work.BlocksGroundPath(snapshot, run.Select(n => (Tile2i?)n.Position)))
            {
                var replacement = FindGroundDetour(snapshot, run, work, reserved, stopped);
                if (replacement == null) return null;
                path.RemoveRange(first, run.Count);
                path.InsertRange(first, replacement);
            }
            end = first;
        }
        return path;
    }

    // Ground-only A*. Keep both validated ramp contacts. The old run may
    // use its own handoff escape tiles, but new steps must also avoid the
    // generated footprints and the search's buffered construction rays.
    internal static List<AccessSearchNode>? FindGroundDetour(AccessSearchSnapshot snapshot,
        IReadOnlyList<AccessSearchNode> run, AccessRouteWork work, HashSet<Tile2i> reserved, Func<bool> stopped)
    {
        var start = run[0];
        var end = run[run.Count - 1];
        if (work.BlocksGround(snapshot, start.Position) || work.BlocksGround(snapshot, end.Position))
            return null;
        var original = new HashSet<Tile2i>(run.Select(n => n.Position));
        var clear = new Dictionary<Tile2i, bool>();
        bool Clear(Tile2i tile)
        {
            if (!clear.TryGetValue(tile, out bool ok))
                clear[tile] = ok = (!reserved.Contains(tile) || original.Contains(tile))
                    && !work.BlocksGround(snapshot, tile);
            return ok;
        }

        var distance = new Dictionary<Tile2i, float> { [start.Position] = 0f };
        var previous = new Dictionary<AccessSearchNode, AccessSearchNode>();
        var queue = new MinQueue();
        queue.Push(new QueueEntry(start, 0f, 0f, 0f));
        int remaining = Math.Min(12000, snapshot.Policy.MaxVisitedNodes);
        while (queue.Count != 0 && remaining-- > 0 && !stopped())
        {
            var current = queue.Pop();
            var from = current.Node.Position;
            if (current.PathCost > distance[from]) continue;
            if (from == end.Position)
            {
                var path = Reconstruct(current.Node, start, previous);
                path.Insert(0, start);
                return path;
            }
            foreach (var direction in s_tileDirections)
            {
                var to = from + direction;
                if (!snapshot.IsGroundNode(to) && !snapshot.CanTraverseToCleanupGround(from, to)) continue;
                if (!Clear(to)) continue;
                if (direction.X != 0 && direction.Y != 0)
                {
                    var sideX = new Tile2i(to.X, from.Y);
                    var sideY = new Tile2i(from.X, to.Y);
                    if (!snapshot.IsGroundNode(sideX) || !snapshot.IsGroundNode(sideY)
                        || !Clear(sideX) || !Clear(sideY)) continue;
                }
                float cost = current.PathCost + GroundStepCost(from, to) + GetCleanupEntryCost(snapshot, from, to);
                if (distance.TryGetValue(to, out float known) && cost >= known) continue;
                if (!snapshot.TryGetGroundHeight2(to, out int height2)) continue;
                var next = to == end.Position ? end : new AccessSearchNode(to, height2, AccessSearchMode.Ground);
                distance[to] = cost;
                previous[next] = current.Node;
                float heuristic = OctileDistance(to, end.Position);
                queue.Push(new QueueEntry(next, cost, cost + heuristic, heuristic));
            }
        }
        return null;
    }
}
