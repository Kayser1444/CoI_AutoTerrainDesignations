#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoTerrainDesignations.Access.Worker;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    internal static class AccessCorridorReplay
    {
        private const int CellSize = AccessCorridor.CellSize;
        private static Tile2i Cell(Tile2i tile) => AccessCorridor.Cell(tile);
        private const int CorridorPaddingCells = 2;

        internal sealed class Proposal
        {
            internal HashSet<Tile2i> Cells { get; }
            internal Tile2i Goal { get; }

            internal Proposal(HashSet<Tile2i> cells, Tile2i goal)
            {
                Cells = cells;
                Goal = goal;
            }
        }

        internal static IReadOnlyList<Proposal> ProposeMany(
            AccessPathRequest request, Stopwatch timer, TimeSpan deadline, int count)
        {
            var proposals = new List<Proposal>(count);
            while (proposals.Count < count && timer.Elapsed < deadline)
            {
                Proposal? proposal = Propose(request, timer, deadline, proposals);
                if (proposal == null) break;
                proposals.Add(proposal);
            }
            return proposals;
        }

        private static Proposal? Propose(
            AccessPathRequest request, Stopwatch timer, TimeSpan deadline,
            IReadOnlyList<Proposal> previous)
        {
            var starts = request.Start.Nodes.Select(Cell).Distinct()
                .OrderBy(tile => tile.X).ThenBy(tile => tile.Y);
            var goals = new HashSet<Tile2i>(request.Goal.Nodes.Select(Cell));
            if (request.Goal.GroundTileNodes.Count > 0)
                goals.UnionWith(request.Snapshot.GoalGroundNodes.Select(Cell));
            var previousCells = new HashSet<Tile2i>();
            foreach (Proposal proposal in previous)
            {
                previousCells.UnionWith(proposal.Cells);
                // Seek a different approach and a different part of the goal network.
                goals.RemoveWhere(goal => Math.Max(Math.Abs(goal.X - proposal.Goal.X),
                    Math.Abs(goal.Y - proposal.Goal.Y)) <= 7);
            }
            if (goals.Count == 0) return null;

            Tile2i min = Cell(request.BoundsMin);
            Tile2i max = Cell(request.BoundsMax);
            var frontier = new SortedSet<(float Cost, int X, int Y)>();
            var costs = new Dictionary<Tile2i, float>();
            var parents = new Dictionary<Tile2i, Tile2i>();
            var heights = new Dictionary<Tile2i, float?>();
            foreach (Tile2i start in starts)
            {
                if (!GetHeight(start).HasValue) continue;
                costs.Add(start, 0f);
                frontier.Add((0f, start.X, start.Y));
            }

            while (frontier.Count > 0 && timer.Elapsed < deadline)
            {
                var entry = frontier.Min;
                frontier.Remove(entry);
                var here = new Tile2i(entry.X, entry.Y);
                if (entry.Cost != costs[here]) continue;
                if (goals.Contains(here))
                    return new Proposal(WidenPath(here, parents), here);

                float height = GetHeight(here)!.Value;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var next = new Tile2i(here.X + dx, here.Y + dy);
                    float? nextHeight = GetHeight(next);
                    if (!nextHeight.HasValue) continue;
                    float distance = dx != 0 && dy != 0 ? 11.314f : CellSize;
                    // This estimate ranks corridors. V2 scores all actual work.
                    float nextCost = entry.Cost + distance
                        + 4f * Math.Abs(nextHeight.Value - height);
                    if (previousCells.Contains(next)) nextCost += 20f;
                    if (costs.TryGetValue(next, out float known) && known <= nextCost)
                        continue;
                    costs[next] = nextCost;
                    parents[next] = here;
                    frontier.Add((nextCost, next.X, next.Y));
                }
            }
            return null;

            float? GetHeight(Tile2i cell)
            {
                if (cell.X < min.X || cell.X > max.X
                    || cell.Y < min.Y || cell.Y > max.Y)
                    return null;
                if (heights.TryGetValue(cell, out float? known)) return known;
                int x = cell.X * CellSize;
                int y = cell.Y * CellSize;
                float? sample = null;
                // Multiple samples cover edge cells and holes in reduced captures.
                for (int dy = 1; dy < CellSize; dy += 3)
                for (int dx = 1; dx < CellSize; dx += 3)
                {
                    if (request.Snapshot.TryGetPreciseTerrainHeight(
                            new Tile2i(x + dx, y + dy), out float value)
                        && !float.IsNaN(value) && !float.IsInfinity(value))
                        sample = sample.HasValue ? Math.Min(sample.Value, value) : value;
                }
                heights.Add(cell, sample);
                return sample;
            }
        }

        private static HashSet<Tile2i> WidenPath(
            Tile2i end, Dictionary<Tile2i, Tile2i> parents)
        {
            var corridor = new HashSet<Tile2i>();
            Tile2i tile = end;
            do
            {
                for (int dy = -CorridorPaddingCells; dy <= CorridorPaddingCells; dy++)
                for (int dx = -CorridorPaddingCells; dx <= CorridorPaddingCells; dx++)
                    corridor.Add(new Tile2i(tile.X + dx, tile.Y + dy));
            } while (parents.TryGetValue(tile, out tile));
            return corridor;
        }
    }
}
#endif
