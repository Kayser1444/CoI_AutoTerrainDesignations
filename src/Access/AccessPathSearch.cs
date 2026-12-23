using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Mafi;
using Mafi.Core.Terrain.Designation;
using AutoTerrainDesignations.Access.V2;

namespace AutoTerrainDesignations.Access
{
    internal sealed class AccessSearchSessionBuildDiagnostics
    {
        public double TotalMilliseconds;
        public double RequestHeightEnvelopeMilliseconds;
        public double RequestGroundGraphMilliseconds;
        public double PotentialFieldMilliseconds;
        public double V2SessionMilliseconds;
        public double V1GoalCollectionMilliseconds;
        public double V1GoalIndexMilliseconds;
        public double V1InitialExpansionMilliseconds;
    }

    internal static partial class AccessPathSearch
    {
        private static readonly Tile2i[] s_originDirections =
        {
            new Tile2i(4, 0), new Tile2i(-4, 0), new Tile2i(0, 4), new Tile2i(0, -4)
        };

        private static readonly RelTile2i[] s_tileDirections =
        {
            new RelTile2i(1, 0), new RelTile2i(-1, 0),
            new RelTile2i(0, 1), new RelTile2i(0, -1),
            new RelTile2i(1, 1), new RelTile2i(1, -1),
            new RelTile2i(-1, 1), new RelTile2i(-1, -1),
        };
        private const float GroundDiagonalCost = 1.41421356237f;

        private static readonly AccessSearchMode[] s_vModes =
        {
            AccessSearchMode.Flat,
            AccessSearchMode.XPositive,
            AccessSearchMode.XNegative,
            AccessSearchMode.YPositive,
            AccessSearchMode.YNegative
        };

        internal static int GetVehicleDisturbanceRadius(int vehicleClearance)
            => vehicleClearance >= 5 ? 2 : 1;

        internal static int GetMaxHandoffSpanLength(int vehicleWidth)
            => 1 + (Math.Max(1, vehicleWidth) + 3) / 4;

        public static bool ValidateCoreTransitions(out string failure)
        {
            if (!AccessPropTerrainRemovalFixtures.Validate(out failure))
                return false;
            var noPathResult = new AccessSearchResult(
                false, "NoPath", Tile2i.Zero,
                Array.Empty<AccessSearchNode>(), 0f, 0,
                new Dictionary<string, int>());
            var noFeasibleV2StartResult = new AccessSearchResult(
                false, "V2NoFeasibleStart", Tile2i.Zero,
                Array.Empty<AccessSearchNode>(), 0f, 0,
                new Dictionary<string, int>());
            string[] interruptedReasons =
            {
                "SearchTimeLimit",
                "SearchCancelled",
                "VisitedLimit",
                "CostLimitExceeded",
            };
            if (!noPathResult.SearchSpaceExhausted
                || !noFeasibleV2StartResult.SearchSpaceExhausted
                || interruptedReasons.Any(reason =>
                    new AccessSearchResult(
                        false, reason, Tile2i.Zero,
                        Array.Empty<AccessSearchNode>(), 0f, 0,
                        new Dictionary<string, int>())
                    .SearchSpaceExhausted))
            {
                failure = "outside-area fallback must retry after a drained or empty in-area frontier, never after a search interruption";
                return false;
            }
            if (Math.Abs(AutoDepthDesignation.InterpolateRaySlopeBounds(
                        0.8f, 1f, 1f) - 0.53333336f) > 0.0001f
                || Math.Abs(AutoDepthDesignation.InterpolateRaySlopeBounds(
                        0.8f, 1f, 0.5f) - 0.6f) > 0.0001f
                || Math.Abs(AutoDepthDesignation.InterpolateRaySlopeBounds(
                        0.8f, 1f, 0f) - 0.6666667f) > 0.0001f)
            { failure = "ray conservatism must interpolate intact material slope bounds from runniest to steepest"; return false; }
            if (Math.Abs(AutoDepthDesignation.InterpolateRaySlopeBounds(
                        0.8f, 1f, 1.5f) - 0.46666667f) > 0.0001f)
            { failure = "ray conservatism above one must extrapolate beyond the runniest stable bound up to 1.5"; return false; }

            AccessHeightProfile.TryForMode(AccessSearchMode.Flat, 0, out AccessHeightProfile flat);
            AccessHeightProfile.TryForMode(AccessSearchMode.XPositive, 1, out AccessHeightProfile xPositive);

            if (!TrySolveSuccessor(flat, new Tile2i(4, 0), AccessSearchMode.XPositive, out AccessHeightProfile rise)
                || rise.Center2 != 1)
            { failure = "F-to-X+ should rise by half a level"; return false; }
            if (!TrySolveSuccessor(xPositive, new Tile2i(4, 0), AccessSearchMode.XPositive, out AccessHeightProfile continueRise)
                || continueRise.Center2 != 3)
            { failure = "X+ continuation should rise by one level"; return false; }
            if (!TrySolveSuccessor(xPositive, new Tile2i(4, 0), AccessSearchMode.Flat, out AccessHeightProfile landing)
                || landing.Center2 != 2)
            { failure = "X+ should terminate on a flat landing"; return false; }
            if (!TrySolveSuccessor(xPositive, new Tile2i(0, 4), AccessSearchMode.XPositive, out AccessHeightProfile strafe)
                || strafe.Center2 != xPositive.Center2)
            { failure = "perpendicular X+ strafe should preserve height"; return false; }
            if (TrySolveSuccessor(xPositive, new Tile2i(0, 4), AccessSearchMode.XNegative, out _))
            { failure = "opposite signed perpendicular slopes must fight"; return false; }
            if (TrySolveSuccessor(xPositive, new Tile2i(4, 0), AccessSearchMode.YPositive, out _))
            { failure = "axis turn must require a flat landing"; return false; }

            var groundHeights = new Dictionary<Tile2i, int>();
            for (int x = 0; x <= 20; x++)
                for (int y = 0; y <= 20; y++)
                    groundHeights[new Tile2i(x, y)] = 0;
            var terrainCenters = new Dictionary<Tile2i, int>();
            for (int x = 0; x <= 16; x += 4)
                for (int y = 0; y <= 16; y += 4)
                    terrainCenters[new Tile2i(x, y)] = 0;
            Tile2i fixtureStart = new Tile2i(4, 4);
            Tile2i fixtureWorkNeighbor = new Tile2i(8, 4);
            Tile2i fixtureGoal = new Tile2i(10, 6);
            Tile2i fixtureDirectEdgeGround = new Tile2i(0, 1);
            var fixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>
                {
                    [fixtureStart] = flat,
                    [fixtureWorkNeighbor] = flat,
                },
                new[] { fixtureStart, fixtureWorkNeighbor },
                new[] { fixtureGoal, fixtureDirectEdgeGround },
                new[] { fixtureGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                new[] { new AccessDurabilityCorner(new Tile2i(16, 16), 0) });
            if (!fixture.IsDurabilityBlocked(new Tile2i(17, 17), 4))
            { failure = "nearby higher point should be durability-blocked"; return false; }
            if (!fixture.IsDurabilityBlocked(new Tile2i(17, 17), -4))
            { failure = "nearby lower point should be durability-blocked"; return false; }
            if (fixture.IsDurabilityBlocked(new Tile2i(16, 0), 4))
            { failure = "distant same-axis point must not be durability-blocked"; return false; }
            if (fixture.IsDurabilityBlocked(new Tile2i(17, 17), 0))
            { failure = "equal-height point must not be durability-blocked"; return false; }
            Tile2i projectedFillTile = new Tile2i(6, 6);
            Tile2i connectedDesignation = new Tile2i(8, 8);
            Tile2i unrelatedDesignation = new Tile2i(12, 12);
            var projectedSourceFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, true, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(),
                projectedFillDisturbedTiles: new[] { projectedFillTile },
                projectedFillSourcesByTile:
                    new Dictionary<Tile2i, HashSet<Tile2i>>
                    {
                        [projectedFillTile] = new HashSet<Tile2i>
                        {
                            connectedDesignation,
                        },
                    });
            AccessHeightProfile.TryForMode(AccessSearchMode.Flat, 8, out var fillBank);
            AccessHeightProfile.TryForMode(AccessSearchMode.Flat, -8, out var cutBank);
            var banks = new[]
            {
                new AccessPlannedDesignation(fixtureStart, AccessSearchMode.Flat, fillBank),
                new AccessPlannedDesignation(new Tile2i(12, 4), AccessSearchMode.Flat, cutBank)
            };
            var operations = new Dictionary<Tile2i, AccessHandoffOperation>();
            var singleBank = new[] { banks[0] };

            // A V2 ramp can meet a future mine floor below the captured hill.
            // The same footprint on the unworked hill must still be blocked.
            AccessSearchSnapshot RampTerrain(Dictionary<Tile2i, AccessHeightProfile> profiles)
                => new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(20, 20), fixtureGoal,
                    -8, 8, true, true, false, 1f, 1f, groundHeights, terrainCenters,
                    profiles, profiles.Keys, groundHeights.Keys, new[] { fixtureGoal },
                    Array.Empty<Tile2i>(), Array.Empty<Tile2i>(), Array.Empty<AccessDurabilityCorner>(),
                    vehicleClearanceRadius: 2, vehicleWidth: 5);
            var mineFloor = RampTerrain(new() { [fixtureWorkNeighbor] = cutBank });
            var unworked = RampTerrain(new());
            var rampCut = new[] { new AccessPlannedDesignation(fixtureStart, AccessSearchMode.Flat, cutBank) };
            if (AccessRouteWork.Project(mineFloor, rampCut, operations).BlocksGround(mineFloor, fixtureGoal)
                || !AccessRouteWork.Project(unworked, rampCut, operations).BlocksGround(unworked, fixtureGoal))
            { failure = "V2 ramp cut must use the planned mine floor and still block unworked ground"; return false; }
            if (!AccessRouteWork.Project(mineFloor, singleBank, operations).BlocksGround(mineFloor, fixtureGoal))
            { failure = "V2 fill spilling onto a future mine floor must still obstruct the route"; return false; }

            var spill = AccessRouteWork.Project(projectedSourceFixture, singleBank, operations);
            var detourMap = new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(20, 20), fixtureGoal,
                -2, 8, true, true, true, 1f, 1f, groundHeights, terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(), Array.Empty<Tile2i>(),
                groundHeights.Keys, Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(), Array.Empty<AccessDurabilityCorner>());
            var straight = Enumerable.Range(0, 14).Select(y =>
                new AccessSearchNode(new Tile2i(11, y), 0, AccessSearchMode.Ground)).ToArray();
            var detour = FindGroundDetour(detourMap, straight, spill, new HashSet<Tile2i>(), () => false);
            if (detour == null || !detour[0].Equals(straight[0]) || !detour.Last().Equals(straight.Last())
                || !detour.Any(n => n.Position.X > 11)
                || spill.BlocksGroundPath(detourMap, detour.Select(n => (Tile2i?)n.Position)))
            { failure = "a local fill must allow a ground detour with both contacts and diagonal clearance"; return false; }
            if (FindGroundDetour(detourMap, straight.Skip(6).ToArray(), spill, new HashSet<Tile2i>(), () => false) != null
                || FindGroundDetour(detourMap, straight, spill, new HashSet<Tile2i>(), () => true) != null)
            { failure = "a blocked contact or cancellation cannot return a ground detour"; return false; }
            if (!ValidateLocalRefinement(out failure)) return false;
            var projectionCache = new AccessSearchWorkspace(projectedSourceFixture).RouteWork;
            var cached = projectionCache.Project(singleBank, operations);
            if (!ReferenceEquals(cached, projectionCache.Project(new[] { banks[0] }, operations))
                || !cached.BlocksGround(projectedSourceFixture, fixtureGoal)
                || ReferenceEquals(cached, new AccessSearchWorkspace(projectedSourceFixture)
                    .RouteWork.Project(singleBank, operations)))
            { failure = "equal work must reuse the projection only within one workspace"; return false; }
            operations[fixtureStart] = AccessHandoffOperation.Mining;
            if (projectionCache.Project(singleBank, operations).BlocksGround(projectedSourceFixture, fixtureGoal))
            { failure = "changing the handoff must invalidate projected fill"; return false; }
            operations.Clear();
            var normal = projectionCache.Project(singleBank, operations);
            singleBank[0] = new AccessPlannedDesignation(fixtureStart, AccessSearchMode.Flat, flat);
            if (ReferenceEquals(normal, projectionCache.Project(singleBank, operations)))
            { failure = "editing a profile in place must invalidate the projection"; return false; }
            singleBank[0] = banks[0];
            if (!projectionCache.Project(banks, operations).OpposingWork)
            { failure = "adding a neighboring bank must invalidate the projection"; return false; }
            if (!spill.BlocksGround(projectedSourceFixture, new Tile2i(10, 6))
                || !spill.BlocksGround(projectedSourceFixture, new Tile2i(11, 6))
                || spill.BlocksGround(projectedSourceFixture, new Tile2i(12, 6)))
            { failure = "even one flat fill must protect ground clearance up to the last actual deposit"; return false; }
            var beforeTurn = new Tile2i(12, 10);
            var afterTurn = new Tile2i(11, 11);
            var approach = new List<AccessSearchNode>
            {
                new AccessSearchNode(beforeTurn, 0, AccessSearchMode.Ground),
                new AccessSearchNode(afterTurn, 0, AccessSearchMode.Ground),
                new AccessSearchNode(fixtureStart, fillBank.Center2, AccessSearchMode.Flat),
                new AccessSearchNode(fixtureGoal, 0, AccessSearchMode.Ground, AccessHandoffOperation.Dumping),
            };
            if (!projectionCache.Project(singleBank, operations).BlocksGroundPath(projectedSourceFixture,
                    approach.Select(n => n.IsGround ? n.Position : (Tile2i?)null), out int blockedAt)
                || blockedAt != 1)
            { failure = "a swept corner conflict must include both ends of the diagonal"; return false; }
            projectionCache.RememberBlockedApproach(fixtureStart, approach, blockedAt);
            approach.Add(new AccessSearchNode(new Tile2i(12, 6), 0, AccessSearchMode.Ground));
            bool BlocksFinish(Tile2i seed, IReadOnlyList<AccessSearchNode> nodes)
            {
                var start = new AccessSearchNode(seed, 0, AccessSearchMode.Existing);
                var links = new Dictionary<AccessSearchNode, AccessSearchNode>();
                for (int i = 0; i < nodes.Count; i++) links[nodes[i]] = i == 0 ? start : nodes[i - 1];
                return projectionCache.BlocksGroundFinish(start, nodes[nodes.Count - 1], links);
            }
            if (!BlocksFinish(fixtureStart, approach) || BlocksFinish(fixtureGoal, approach))
            { failure = "only an unchanged blocked approach can eliminate a ground finish"; return false; }
            var altered = approach.ToArray();
            altered[0] = new AccessSearchNode(new Tile2i(12, 11), 0, AccessSearchMode.Ground);
            if (BlocksFinish(fixtureStart, altered))
            { failure = "a different approach must get its own clearance check"; return false; }
            altered[0] = approach[0];
            altered[3] = new AccessSearchNode(fixtureGoal, 0, AccessSearchMode.Ground, AccessHandoffOperation.Mining);
            if (BlocksFinish(fixtureStart, altered))
            { failure = "a different handoff can change which ground is disturbed"; return false; }
            altered[3] = approach[3];
            altered[4] = new AccessSearchNode(new Tile2i(12, 4), 0, AccessSearchMode.Flat);
            if (BlocksFinish(fixtureStart, altered))
            { failure = "additional work can change exposed edges and must remain searchable"; return false; }
            // A conflict in the final ground run proves nothing about an
            // earlier fork that passes around it.
            projectionCache.RememberBlockedApproach(fixtureStart, approach, 4);
            altered[4] = new AccessSearchNode(new Tile2i(12, 7), 0, AccessSearchMode.Ground);
            if (BlocksFinish(fixtureStart, altered) || BlocksFinish(fixtureStart, approach.Take(4).ToList()))
            { failure = "the final ground run may fork before the blocked step"; return false; }
            if (spill.BlocksGroundPath(projectedSourceFixture, new Tile2i?[] { beforeTurn, null, afterTurn })
                || !spill.BlocksGroundPath(projectedSourceFixture, new Tile2i?[] { beforeTurn, afterTurn }))
            { failure = "a diagonal cannot clip a corner fan between two clear centers"; return false; }
            // C7 on the sand deposit. Only one swept corner of a diagonal
            // is disturbed by a later ramp. Both actual centers are clear.
            var first = new AccessV2RouteStep(default, null, null, beforeTurn);
            var last = new AccessV2RouteStep(default, null, null, afterTurn);
            var middle = new Tile2i(12, 11);
            AccessV2SearchResult Turn(float cost, params AccessV2RouteStep[] steps)
                => new AccessV2SearchResult(true, string.Empty, Array.Empty<AccessV2BandState>(),
                    new Dictionary<Tile2i, AccessHeightProfile>(), cost, 4f, cost - 4f, 0f, 0f, 0f, 0f, null,
                    new[] { beforeTurn, afterTurn }, steps, 0, 0, 0, 17, 0, 0, 0,
                    new Dictionary<string, int>(), true, 0, 0);
            bool Disturbed(Tile2i center) => spill.BlocksGround(projectedSourceFixture, center);
            var turn = Turn(10f, first, last);
            var repaired = turn.RepairGroundTurns(Disturbed, 11f);
            float extra = 2f - AccessV2GroundGraph.DiagonalCost;
            if (repaired == null || !repaired.GroundPath.SequenceEqual(new[] { beforeTurn, middle, afterTurn })
                || repaired.RouteSteps.Count != 3 || repaired.RouteSteps[0] != first || repaired.RouteSteps[2] != last
                || repaired.RouteSteps[1].GroundCenter != middle || turn.RouteSteps.Count != 2
                || Math.Abs(repaired.Cost - 10f - extra) > 0.0001f
                || Math.Abs(repaired.TraversalCost - 4f - extra) > 0.0001f
                || repaired.Visited != turn.Visited || repaired.GeneratedWorkCost != turn.GeneratedWorkCost
                || spill.BlocksGroundPath(projectedSourceFixture, repaired.RouteSteps.Select(step => step.GroundCenter)))
            { failure = "C7 must split only the clipped diagonal and charge the extra ground travel"; return false; }
            if (turn.RepairGroundTurns(Disturbed, 10.5f) != null
                || turn.RepairGroundTurns(p => Disturbed(p) || p == middle, 11f) != null
                || turn.RepairGroundTurns(p => Disturbed(p) || p == afterTurn, 11f) != null
                || turn.RepairGroundTurns(p => false, 11f) != null
                || Turn(10f, first, new AccessV2RouteStep(default, null, null, null), last)
                    .RepairGroundTurns(Disturbed, 11f) != null)
            { failure = "turn repair must respect cost, clearance, existing clear paths and separate ground runs"; return false; }
            // Mono can keep an addition in double precision until assignment.
            // An improvement pass must accept the same float cost it published.
            var c7 = Turn(296.7274f, first, last);
            var incumbent = c7.RepairGroundTurns(Disturbed, float.MaxValue);
            if (incumbent == null || c7.RepairGroundTurns(Disturbed, incumbent.Cost) == null)
            { failure = "an identical C7 turn must fit the first pass's cost limit on Mono"; return false; }
            if (!spill.BlocksGroundPath(projectedSourceFixture, new Tile2i?[] { fixtureGoal, null, afterTurn }))
            { failure = "later fill cannot bury the ground approach before the ramp"; return false; }
            if (AccessRouteWork.HasLongFillRay(projectedSourceFixture, fixtureStart, fillBank)
                || !AccessRouteWork.HasLongFillRay(projectedSourceFixture, fixtureStart,
                    new AccessHeightProfile(20, 20, 20, 20)))
            { failure = "the narrow guide must distinguish a local fill from spill beyond the corridor"; return false; }
            if (!AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "opposite banks must reject intersecting work between disjoint footprints"; return false; }
            operations[fixtureStart] = AccessHandoffOperation.Mining;
            if (AccessRouteWork.Project(projectedSourceFixture, singleBank, operations)
                .BlocksGround(projectedSourceFixture, new Tile2i(10, 6)))
            { failure = "a mining-only terminal must not project fill onto the approach"; return false; }
            if (AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "mining-only handoffs must not create fill rays"; return false; }
            operations.Clear();
            banks[1] = new AccessPlannedDesignation(new Tile2i(12, 4), AccessSearchMode.Flat, fillBank);
            if (AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "overlapping fills can share the same bank"; return false; }
            banks[1] = new AccessPlannedDesignation(new Tile2i(16, 4), AccessSearchMode.Flat, cutBank);
            if (AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "separate banks cannot conflict through empty safety tails"; return false; }
            banks[0] = new AccessPlannedDesignation(fixtureStart, AccessSearchMode.Flat,
                new AccessHeightProfile(10, 10, 10, 10));
            banks[1] = new AccessPlannedDesignation(new Tile2i(12, 4), AccessSearchMode.Flat,
                new AccessHeightProfile(-2, -2, -2, -2));
            if (!AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "a cut at the first natural fill contact would restart dumping"; return false; }
            Array.Reverse(banks);
            if (!AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "opposing work must not depend on placement order"; return false; }
            Array.Reverse(banks);
            banks[1] = new AccessPlannedDesignation(new Tile2i(12, 12), AccessSearchMode.Flat,
                new AccessHeightProfile(-10, -10, -10, -10));
            if (!AccessRouteWork.HasConflict(projectedSourceFixture, banks, operations))
            { failure = "outside corner fans can meet without any crossing straight edge rays"; return false; }
            var bankHistory = GeneratedPathHistory.Empty.WithGenerated(fixtureStart, fillBank, Array.Empty<Tile2i>());
            if (!bankHistory.HasContactOrUnstableBank(projectedSourceFixture, new Tile2i(12, 4),
                    cutBank, null, out var bankReason) || bankReason != "PathUnstableBank"
                || bankHistory.HasContactOrUnstableBank(projectedSourceFixture, new Tile2i(16, 4), cutBank, null, out _)
                || bankHistory.HasContactOrUnstableBank(projectedSourceFixture, new Tile2i(8, 8), fillBank, null, out _)
                || !bankHistory.HasContactOrUnstableBank(projectedSourceFixture, new Tile2i(8, 8), flat, null, out _))
            { failure = "switchback spacing and shared corner heights must be checked before scoring"; return false; }
            if (projectedSourceFixture.GetSideRayBlockerReason(
                    projectedFillTile, AccessSideRayOperation.Cut)
                    != "SideRayOpposingDesignationWork"
                || projectedSourceFixture.GetSideRayBlockerReason(
                    projectedFillTile, AccessSideRayOperation.Cut,
                    connectedDesignation) != null)
            { failure = "connected predecessor must alone exempt its source-attributed projected disturbance"; return false; }
            var mixedProjectedSourceFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, true, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(),
                projectedFillDisturbedTiles: new[] { projectedFillTile },
                projectedFillSourcesByTile:
                    new Dictionary<Tile2i, HashSet<Tile2i>>
                    {
                        [projectedFillTile] = new HashSet<Tile2i>
                        {
                            connectedDesignation,
                            unrelatedDesignation,
                        },
                    });
            if (mixedProjectedSourceFixture.GetSideRayBlockerReason(
                    projectedFillTile, AccessSideRayOperation.Cut,
                    connectedDesignation) != "SideRayOpposingDesignationWork")
            { failure = "connected predecessor exemption must retain unrelated projected-work blockers"; return false; }
            var footprintSource = new AccessDurabilityCorner(new Tile2i(16, 16), 0);
            if (!footprintSource.BlocksVehicleFootprint(new Tile2i(19, 16), 4, 1f, 2)
                || footprintSource.BlocksVehicleFootprint(new Tile2i(20, 16), 4, 1f, 2)
                || footprintSource.BlocksVehicleFootprint(new Tile2i(16, 16), 0, 1f, 2))
            { failure = "durability hourglass must expand by vehicle footprint without blocking equal-height traversal"; return false; }
            var scaleSource = new AccessDurabilityCorner(new Tile2i(16, 16), 0);
            if (scaleSource.Blocks(new Tile2i(18, 18), 4, 1f)
                || !scaleSource.Blocks(new Tile2i(18, 18), 4, 2f))
            { failure = "landslide horizontal-run scale should widen the exclusion envelope"; return false; }
            AccessHeightProfile.TryForMode(AccessSearchMode.Flat, 2, out AccessHeightProfile raisedFlat);
            if (fixture.IsCandidateProfileFeasible(new Tile2i(12, 12), raisedFlat, out string miningMismatch)
                || miningMismatch != "RequiresDumping")
            { failure = "mining candidate must reject profiles that require dumping"; return false; }
            var profileWorkspace = new AccessSearchWorkspace(fixture);
            foreach (var origin in new[] { new Tile2i(12, 12), new Tile2i(0, 0), fixtureStart })
            foreach (var profile in new[] { flat, raisedFlat, xPositive, flat, raisedFlat })
            {
                bool expected = fixture.IsGeneratedProfileFeasible(origin, profile, out string expectedReason);
                if (profileWorkspace.IsGeneratedProfileFeasible(origin, profile, out string actualReason) != expected
                    || expectedReason != actualReason)
                { failure = "cached V1 feasibility must preserve snapshot decisions and reasons"; return false; }
            }
            var depressedGround = new Dictionary<Tile2i, int>(groundHeights)
            {
                [new Tile2i(14, 14)] = -2,
            };
            var depressedCenterFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -4, 4, true, false, false, 1f, 1f,
                depressedGround,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            if (depressedCenterFixture.IsCandidateProfileFeasible(new Tile2i(12, 12), flat, out string interiorMismatch)
                || interiorMismatch != "RequiresDumping")
            { failure = "mining candidate must reject a target plane above an interior terrain sample"; return false; }
            var mixedWorkFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -4, 4, true, true, false, 1f, 1f,
                depressedGround,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            if (!mixedWorkFixture.IsCandidateProfileFeasible(new Tile2i(12, 12), flat, out string mixedWorkMismatch))
            { failure = "leveling accessway profiles must allow mixed cut and fill: " + mixedWorkMismatch; return false; }
            var halfLevelProfile = new AccessHeightProfile(1, 1, 1, 1);
            if (mixedWorkFixture.IsCandidateProfileFeasible(
                    new Tile2i(12, 12), halfLevelProfile, out string halfLevelMismatch)
                || halfLevelMismatch != "HalfLevelCorner")
            { failure = "generated profiles with half-level corners must be rejected during expansion"; return false; }
            if (!AutoDepthDesignation.TrySelectHandoffOperationForProfile(
                    0, 1.5f, out AccessHandoffOperation singleOriginOperation)
                || singleOriginOperation != AccessHandoffOperation.Mining)
            { failure = "single-origin handoff should infer mining from the terminal profile when no predecessor exists"; return false; }
            if (AutoDepthDesignation.TrySelectHandoffOperationForProfile(
                    32, 16.1f, out AccessHandoffOperation flatOperation)
                || flatOperation != AccessHandoffOperation.None)
            { failure = "a profile matching quantized ground height must not create a topology handoff"; return false; }
            if (!AccessHandoffEvaluator.TrySelectHandoffOperationFromEdge(
                    new[] { -1, -1, 0, -1, -1 },
                    out AccessHandoffOperation edgeMining)
                || edgeMining != AccessHandoffOperation.Mining
                || !AccessHandoffEvaluator.TrySelectHandoffOperationFromEdge(
                    new[] { 0, 1, 1, 1, 0 },
                    out AccessHandoffOperation edgeDumping)
                || edgeDumping != AccessHandoffOperation.Dumping
                || !AccessHandoffEvaluator.TrySelectHandoffOperationFromEdge(
                    new[] { 0, 0, 0, 0, 0 },
                    out AccessHandoffOperation levelEdgeDumping)
                || levelEdgeDumping != AccessHandoffOperation.Dumping
                || AccessHandoffEvaluator.TrySelectHandoffOperationFromEdge(
                    new[] { -1, -1, 0, 1, 1 }, out _))
            { failure = "handoff operation must come only from a single-operation ground-facing edge"; return false; }
            if (!AccessHandoffEvaluator.TrySelectV2CornerCrestOperation(
                    new[] { -1, -1 }, new[] { 0, 0 },
                    smoothLevelingAvailable: true,
                    out AccessHandoffOperation smoothLeveling)
                || smoothLeveling != AccessHandoffOperation.Leveling
                || !AccessHandoffEvaluator.TrySelectV2CornerCrestOperation(
                    new[] { -1, -1 }, new[] { 0, 0 },
                    smoothLevelingAvailable: false,
                    out AccessHandoffOperation roughMining)
                || roughMining != AccessHandoffOperation.Mining
                || !AccessHandoffEvaluator.TrySelectV2CornerCrestOperation(
                    new[] { 1, 1 }, new[] { 0, 0 },
                    smoothLevelingAvailable: false,
                    out AccessHandoffOperation roughDumping)
                || roughDumping != AccessHandoffOperation.Dumping
                || AccessHandoffEvaluator.TrySelectV2CornerCrestOperation(
                    new[] { -1, 1 }, new[] { 0, 0 },
                    smoothLevelingAvailable: false, out _))
            { failure = "V2 corner crests must level only a smooth face and otherwise select coherent mining or dumping"; return false; }
            var postWorkTerrain = new Dictionary<Tile2i, float>();
            var postWorkGround2 = new Dictionary<Tile2i, int>();
            for (int y = 0; y <= 20; y++)
                for (int x = 0; x <= 20; x++)
                {
                    var tile = new Tile2i(x, y);
                    postWorkTerrain[tile] = 0f;
                    postWorkGround2[tile] = 0;
                }
            postWorkTerrain[new Tile2i(11, 10)] = 1f;
            postWorkGround2[new Tile2i(11, 10)] = 2;
            // This sample is immediately outside the five-wide mask centered
            // at (10,10). It must not become an accidental sixth fringe tile.
            postWorkTerrain[new Tile2i(13, 10)] = 4f;
            postWorkGround2[new Tile2i(13, 10)] = 8;
            var postWorkSnapshot = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20),
                new Tile2i(18, 18), -4, 4,
                true, false, false, 1f, 1f,
                postWorkGround2,
                new Dictionary<Tile2i, int>(),
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(),
                preciseTerrainHeights: postWorkTerrain,
                vehicleWidth: 5,
                propCleanupByTile:
                    new Dictionary<Tile2i, AccessPropCleanupInfo>
                    {
                        [new Tile2i(10, 10)] =
                            AccessPropCleanupInfo.HardBlocked(
                                new Tile2i(8, 8),
                                AccessPropBlockerKind.UnderlyingTerrain),
                    });
            var postWorkOrigin = new Tile2i(8, 8);
            AccessV2History postWorkHistory = AccessV2History.Empty.ApplyValidated(
                new[] { new AccessV2OriginProfile(postWorkOrigin, flat) },
                Array.Empty<AccessRayHeightConstraint>(),
                Array.Empty<string>());
            if (postWorkSnapshot.IsV2HandoffCenterPathable(
                    postWorkOrigin, AccessHandoffOperation.Mining,
                    new Tile2i(10, 10), postWorkHistory)
                || !postWorkSnapshot.IsV2HandoffCorridorCenterPathable(
                    postWorkOrigin, AccessHandoffOperation.Mining,
                    new Tile2i(10, 10), postWorkHistory,
                    new[] { postWorkOrigin })
                || !postWorkSnapshot.IsV2HandoffCorridorCenterPathable(
                    postWorkOrigin, AccessHandoffOperation.Mining,
                    new Tile2i(7, 10), postWorkHistory,
                    new[] { postWorkOrigin }))
            { failure = "V2 mining handoff must validate the complete post-work Mega mask instead of requiring work at its center point"; return false; }
            if (!AutoDepthDesignation.IsHandoffOperationCompatibleWithProfileSigns(
                    new[] { -1, 0, -1, 0 }, AccessHandoffOperation.Mining)
                || AutoDepthDesignation.IsHandoffOperationCompatibleWithProfileSigns(
                    new[] { -1, 0, 1, 0 }, AccessHandoffOperation.Mining)
                || !AutoDepthDesignation.IsHandoffOperationCompatibleWithProfileSigns(
                    new[] { 1, 0, 1, 0 }, AccessHandoffOperation.Dumping)
                || AutoDepthDesignation.IsHandoffOperationCompatibleWithProfileSigns(
                    new[] { 1, 0, -1, 0 }, AccessHandoffOperation.Dumping))
            { failure = "handoff proto must be able to create every work cell in the terminal profile"; return false; }
            if (AccessHandoffEvaluator.IsInteriorHandoffEdgeTile(0, 0, 0)
                || AccessHandoffEvaluator.IsInteriorHandoffEdgeTile(0, 4, 0)
                || !AccessHandoffEvaluator.IsInteriorHandoffEdgeTile(0, 2, 0)
                || AccessHandoffEvaluator.IsInteriorHandoffEdgeTile(0, 0, 2)
                || AccessHandoffEvaluator.IsInteriorHandoffEdgeTile(4, 0, 2)
                || !AccessHandoffEvaluator.IsInteriorHandoffEdgeTile(2, 0, 2))
            { failure = "handoff contact must cross the interior of an edge, not touch only a corner"; return false; }
            if (!AccessHandoffEvaluator.IsClearanceValidHandoffLane(1, 3)
                || !AccessHandoffEvaluator.IsClearanceValidHandoffLane(2, 3)
                || AccessHandoffEvaluator.IsClearanceValidHandoffLane(0, 3)
                || AccessHandoffEvaluator.IsClearanceValidHandoffLane(3, 3)
                || AccessHandoffEvaluator.IsClearanceValidHandoffLane(4, 3)
                || AccessHandoffEvaluator.IsClearanceValidHandoffLane(2, 5)
                || AccessHandoffEvaluator.IsClearanceValidHandoffLane(1, 5)
                || AccessHandoffEvaluator.IsClearanceValidHandoffLane(3, 5))
            { failure = "one-cell handoffs must reject mega vehicle clearance"; return false; }
            if (GetMaxHandoffSpanLength(1) != 2
                || GetMaxHandoffSpanLength(3) != 2
                || GetMaxHandoffSpanLength(5) != 3)
            { failure = "handoff span bound must be 1 + ceil(vehicle width / 4)"; return false; }
            if (GetRisingMode(new Tile2i(4, 0)) != AccessSearchMode.XPositive
                || GetRisingMode(new Tile2i(-4, 0)) != AccessSearchMode.XNegative
                || GetRisingMode(new Tile2i(0, 4)) != AccessSearchMode.YPositive
                || GetRisingMode(new Tile2i(0, -4)) != AccessSearchMode.YNegative)
            { failure = "forward terminal handoffs must extend flat or continue rising in the travel direction"; return false; }
            if (!TryGetHandoffAggressionRank(
                    AccessSearchMode.XPositive, new Tile2i(4, 0),
                    AccessHandoffOperation.Mining, out int miningUpRank)
                || !TryGetHandoffAggressionRank(
                    AccessSearchMode.Flat, new Tile2i(4, 0),
                    AccessHandoffOperation.Mining, out int miningFlatRank)
                || !TryGetHandoffAggressionRank(
                    AccessSearchMode.XNegative, new Tile2i(4, 0),
                    AccessHandoffOperation.Mining, out int miningDownRank)
                || miningUpRank != 0 || miningFlatRank != 1
                || miningDownRank != 2
                || !TryGetHandoffAggressionRank(
                    AccessSearchMode.XNegative, new Tile2i(4, 0),
                    AccessHandoffOperation.Dumping, out int dumpingDownRank)
                || !TryGetHandoffAggressionRank(
                    AccessSearchMode.Flat, new Tile2i(4, 0),
                    AccessHandoffOperation.Dumping, out int dumpingFlatRank)
                || !TryGetHandoffAggressionRank(
                    AccessSearchMode.XPositive, new Tile2i(4, 0),
                    AccessHandoffOperation.Dumping, out int dumpingUpRank)
                || dumpingDownRank != 0 || dumpingFlatRank != 1
                || dumpingUpRank != 2)
            { failure = "V-to-G cost dominance must order mining up/flat/down and dumping down/flat/up"; return false; }
            if (!IsSmoothLevelHandoffFace(
                    new[] { 7.5f, 7.5f, 7.5f, 7.5f, 7.5f })
                || !IsSmoothLevelHandoffFace(
                    new[] { 9f, 9.00001f, 8.99999f, 9f, 9f })
                || IsSmoothLevelHandoffFace(
                    new[] { 7.5f, 7.5f, 7.51f, 7.5f, 7.5f })
                || IsSmoothLevelHandoffFace(Array.Empty<float>()))
            { failure = "smooth handoff face must compare ground samples to one another within epsilon, independent of the V target"; return false; }
            if (!IsLevelingHandoffHeightCompatible(2.00005f, 2f)
                || IsLevelingHandoffHeightCompatible(2.0002f, 2f))
            { failure = "smooth-face leveling must require the designation landing to equal the ground level within epsilon"; return false; }
            var dominanceCache = new AccessV1HandoffDominanceCache();
            var dominanceParent = new AccessSearchNode(
                new Tile2i(4, 4), 0, AccessSearchMode.Flat,
                entryDirection: new Tile2i(4, 0));
            var miningUp = new AccessSearchNode(
                new Tile2i(8, 4), 1, AccessSearchMode.XPositive,
                entryDirection: new Tile2i(4, 0));
            var miningFlat = new AccessSearchNode(
                new Tile2i(8, 4), 0, AccessSearchMode.Flat,
                entryDirection: new Tile2i(4, 0));
            var dominanceHandoff = new AccessGroundHandoff(
                new Tile2i(13, 6), AccessHandoffOperation.Mining,
                new[] { new Tile2i(12, 6), new Tile2i(13, 6) }, 1);
            if (!dominanceCache.RecordSuccess(
                    dominanceParent, miningUp, dominanceHandoff, 10f)
                || !dominanceCache.IsDominated(
                    dominanceParent, miningFlat, dominanceHandoff, 11f)
                || dominanceCache.IsDominated(
                    dominanceParent, miningFlat, dominanceHandoff, 9f)
                || dominanceCache.IsDominated(
                    dominanceParent, miningFlat,
                    new AccessGroundHandoff(
                        new Tile2i(13, 7), AccessHandoffOperation.Mining,
                        dominanceHandoff.EscapeTiles, 1), 11f))
            { failure = "V1 handoff dominance must require cheaper success and exact exit geometry"; return false; }
            Tile2i spanFirstOrigin = new Tile2i(8, 8);
            Tile2i spanSecondOrigin = new Tile2i(12, 8);
            Tile2i spanEscapeTile = new Tile2i(9, 9);
            GeneratedPathHistory spanHistory = GeneratedPathHistory.Empty
                .WithGenerated(spanFirstOrigin, flat, Array.Empty<Tile2i>())
                .WithGenerated(spanSecondOrigin, flat, Array.Empty<Tile2i>());
            var spanCells = new[]
            {
                new AccessHandoffSpanCell(
                    spanFirstOrigin, flat, new Tile2i(4, 0)),
                new AccessHandoffSpanCell(
                    spanSecondOrigin, flat, new Tile2i(4, 0)),
            };
            var spanRays = new IReadOnlyList<Tile2i>[]
            {
                Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
            };
            if (!spanHistory.TryReplaceLatestGeneratedSpan(
                    spanCells, spanRays, new[] { spanEscapeTile },
                    out GeneratedPathHistory replacedSpanHistory)
                || replacedSpanHistory.IsGroundDisturbed(spanEscapeTile)
                || !replacedSpanHistory.IsGroundDisturbed(new Tile2i(10, 10)))
            { failure = "multi-cell handoff history must preserve an escape corridor across every reclassified cell"; return false; }
            AccessHandoffEvaluator.GetHandoffLaneCoordinates(
                3, 2, out int northEdgeX, out int northEdgeY,
                out int northInsideX, out int northInsideY);
            AccessHandoffEvaluator.GetHandoffLaneCoordinates(
                1, 2, out int eastEdgeX, out int eastEdgeY,
                out int eastInsideX, out int eastInsideY);
            if (northEdgeX != 2 || northEdgeY != 4
                || northInsideX != 2 || northInsideY != 3
                || eastEdgeX != 4 || eastEdgeY != 2
                || eastInsideX != 3 || eastInsideY != 2)
            { failure = "+X/+Y handoffs must compare ground at the boundary while entering from the inside footprint tile"; return false; }
            Tile2i laneOrigin = new Tile2i(8, 8);
            for (int edge = 0; edge < 4; edge++)
            for (int lane = 1; lane <= 2; lane++)
            {
                AccessHandoffEvaluator.GetHandoffLaneCoordinates(edge, lane, out int x, out int y, out _, out _);
                Tile2i boundary = laneOrigin + new RelTile2i(x, y);
                if (!CanReachHandoffEdge(boundary, laneOrigin)
                    || !CanReachHandoffEdge(boundary + AccessHandoffEvaluator.GetHandoffOutwardDirection(edge), laneOrigin))
                { failure = "V1 candidate filtering must retain both leveling and exterior handoff lanes"; return false; }
            }
            if (!IsV1HandoffLaneEligible(laneOrigin, new Tile2i(7, 9), new Tile2i(4, 0))
                || !IsV1HandoffLaneEligible(laneOrigin, new Tile2i(12, 10), new Tile2i(-4, 0))
                || IsV1HandoffLaneEligible(laneOrigin, new Tile2i(7, 8), new Tile2i(4, 0))
                || IsV1HandoffLaneEligible(laneOrigin, new Tile2i(12, 11), new Tile2i(-4, 0))
                || !IsV1HandoffLaneEligible(laneOrigin, new Tile2i(9, 7), new Tile2i(0, 4))
                || !IsV1HandoffLaneEligible(laneOrigin, new Tile2i(10, 12), new Tile2i(0, -4))
                || IsV1HandoffLaneEligible(laneOrigin, new Tile2i(8, 7), new Tile2i(0, 4))
                || IsV1HandoffLaneEligible(laneOrigin, new Tile2i(11, 12), new Tile2i(0, -4)))
            { failure = "V1 handoffs must use only middle lanes 1 and 2"; return false; }
            AccessV1LevelingEdgeSeed[] xSeeds =
                EnumerateV1LevelingEdgeSeeds(new Tile2i(8, 1)).ToArray();
            AccessV1LevelingEdgeSeed[] negativeXSeeds =
                EnumerateV1LevelingEdgeSeeds(new Tile2i(-8, -2)).ToArray();
            AccessV1LevelingEdgeSeed[] ySeeds =
                EnumerateV1LevelingEdgeSeeds(new Tile2i(1, 8)).ToArray();
            AccessV1LevelingEdgeSeed[] excludedSeeds =
                EnumerateV1LevelingEdgeSeeds(new Tile2i(7, 7)).ToArray();
            if (xSeeds.Length != 2
                || !xSeeds.Any(seed => seed.Origin == new Tile2i(8, 0)
                    && seed.OutwardDirection == new Tile2i(-4, 0))
                || !xSeeds.Any(seed => seed.Origin == new Tile2i(4, 0)
                    && seed.OutwardDirection == new Tile2i(4, 0))
                || negativeXSeeds.Length != 2
                || !negativeXSeeds.Any(seed => seed.Origin == new Tile2i(-8, -4)
                    && seed.OutwardDirection == new Tile2i(-4, 0))
                || !negativeXSeeds.Any(seed => seed.Origin == new Tile2i(-12, -4)
                    && seed.OutwardDirection == new Tile2i(4, 0))
                || ySeeds.Length != 2
                || !ySeeds.Any(seed => seed.Origin == new Tile2i(0, 8)
                    && seed.OutwardDirection == new Tile2i(0, -4))
                || !ySeeds.Any(seed => seed.Origin == new Tile2i(0, 4)
                    && seed.OutwardDirection == new Tile2i(0, 4))
                || excludedSeeds.Length != 0)
            { failure = "V1 leveling edge seeds must be sign-symmetric"; return false; }
            bool foundDirectWest = TryGetV1DirectLevelingEdgeHandoff(
                fixture, Tile2i.Zero, flat, fixtureDirectEdgeGround,
                out Tile2i directWest);
            bool foundRaisedDirect = TryGetV1DirectLevelingEdgeHandoff(
                fixture, Tile2i.Zero, raisedFlat, fixtureDirectEdgeGround,
                out _);
            if (!foundDirectWest
                || directWest != new Tile2i(-4, 0)
                || foundRaisedDirect)
            {
                failure = "V1 direct leveling must use a level shared edge: "
                    + $"flat={foundDirectWest}/{directWest} raised={foundRaisedDirect}";
                return false;
            }
            var mixedCleanup = AccessPropCleanupPolicy.BuildOriginInfo(
                new Tile2i(0, 0),
                new[]
                {
                    new AccessPropSample(new Tile2i(0, 0), true, false, true),
                    new AccessPropSample(new Tile2i(1, 0), false, true, true),
                });
            if (!mixedCleanup.IsEligible || !mixedCleanup.HasTreeCleanup || !mixedCleanup.HasDenseDebrisCleanup)
            { failure = "prop cleanup helper must preserve mixed tree and dense-debris classes"; return false; }
            if (AccessPropCleanupPolicy.GetCleanupLandscapingCost(
                    isTree: true, policy: fixture.Policy) != 0f
                || AccessPropCleanupPolicy.GetCleanupLandscapingCost(
                    isTree: false, policy: fixture.Policy)
                    != fixture.Policy.PropCleanupLandscapingCost)
            { failure = "trees must remain cost-free while dense prop cleanup retains its configured route cost"; return false; }
            AccessPropCleanupInfo treeOne = AccessPropCleanupPolicy.BuildOriginInfo(
                new Tile2i(1, 0), new[]
                {
                    new AccessPropSample(new Tile2i(1, 0), true, false, true),
                });
            AccessPropCleanupInfo treeTwo = AccessPropCleanupPolicy.BuildOriginInfo(
                new Tile2i(2, 0), new[]
                {
                    new AccessPropSample(new Tile2i(2, 0), true, false, true),
                });
            var groundGoalDistance = new AccessV1GroundGoalDistance(
                new[] { Tile2i.Zero, new Tile2i(3, 0), new Tile2i(10, 10) },
                new Dictionary<Tile2i, AccessPropCleanupInfo>
                {
                    [treeOne.Origin] = treeOne,
                    [treeTwo.Origin] = treeTwo,
                },
                new[] { new Tile2i(3, 0) });
            var incrementalGroundGoalBuild =
                new AccessV1GroundGoalDistance.BuildSession(
                    new HashSet<Tile2i>
                    {
                        Tile2i.Zero,
                        new Tile2i(3, 0),
                        new Tile2i(10, 10),
                    },
                    new Dictionary<Tile2i, AccessPropCleanupInfo>
                    {
                        [treeOne.Origin] = treeOne,
                        [treeTwo.Origin] = treeTwo,
                    },
                    new[] { new Tile2i(3, 0) },
                    takeOwnership: false);
            int groundGoalBuildAdvances = 0;
            while (!incrementalGroundGoalBuild.IsComplete
                && groundGoalBuildAdvances < 64)
            {
                incrementalGroundGoalBuild.Advance(maxWorkItems: 1);
                groundGoalBuildAdvances++;
            }
            if (!incrementalGroundGoalBuild.IsComplete
                || groundGoalBuildAdvances <= 1
                || !incrementalGroundGoalBuild.Result.TryGetDistance(
                    Tile2i.Zero, out float incrementalTreeCorridorDistance)
                || Math.Abs(incrementalTreeCorridorDistance - 3f) > 0.0001f)
            {
                failure =
                    "V1 snapshot ground-goal preparation must advance "
                    + "incrementally without changing its distances";
                return false;
            }
            if (!groundGoalDistance.TryGetDistance(Tile2i.Zero, out float treeCorridorDistance)
                || Math.Abs(treeCorridorDistance - 3f) > 0.0001f
                || !groundGoalDistance.EnumerateDescendingSteps(Tile2i.Zero)
                    .Contains(new Tile2i(1, 0))
                || groundGoalDistance.TryGetDistance(new Tile2i(10, 10), out _))
            { failure = "V1 ground potential must follow tree cleanup corridors without crossing disconnected G"; return false; }
            AccessPropCleanupInfo durabilityCleanup =
                AccessPropCleanupPolicy.BuildOriginInfo(
                    new Tile2i(0, 0),
                    new[] { new AccessPropSample(
                        new Tile2i(0, 0), false, true, true) },
                    AccessPropBlockerKind.Durability);
            if (durabilityCleanup.IsEligible
                || !durabilityCleanup.IsEligibleWithinGeneratedV
                || !durabilityCleanup.HasDenseDebrisCleanup
                || durabilityCleanup.Samples.Count != 1)
            { failure = "durability-blocked cleanup must retain removable samples for an exact V profile without becoming G-eligible"; return false; }
            AccessPropCleanupInfo terrainBlockedCleanup =
                AccessPropCleanupPolicy.BuildOriginInfo(
                    new Tile2i(0, 0),
                    new[] { new AccessPropSample(
                        new Tile2i(0, 0), false, true, true) },
                    AccessPropBlockerKind.UnderlyingTerrain);
            if (terrainBlockedCleanup.IsEligible
                || !terrainBlockedCleanup.IsEligibleWithinGeneratedV
                || !terrainBlockedCleanup.HasDenseDebrisCleanup)
            { failure = "terrain-blocked cleanup must remain unavailable to G while retaining removable samples for generated V terrain repair"; return false; }
            var hardCleanup = AccessPropCleanupPolicy.BuildOriginInfo(
                new Tile2i(0, 0),
                new[] { new AccessPropSample(new Tile2i(0, 0), false, true, false) });
            if (hardCleanup.IsEligible || hardCleanup.BlockerKind != AccessPropBlockerKind.HardBlocker)
            { failure = "non-removable prop sample must classify as a hard blocker"; return false; }
            var capturedDebris = new AccessCapturedProp(
                isTree: false,
                isDenseDebris: true,
                cleanupObjectKey: "prop:assisted",
                occupiedTiles: new[] { Tile2i.Zero });
            if (!capturedDebris.IsRemovable)
            { failure = "captured dense debris must remain removable even without an automatic terrain cleanup origin"; return false; }
            if (AccessPropCleanupPolicy.OperationRemovesNonTreeProp(AccessHandoffOperation.Mining, 4, 4)
                || AccessPropCleanupPolicy.OperationRemovesNonTreeProp(AccessHandoffOperation.Leveling, 4, 4)
                || !AccessPropCleanupPolicy.OperationRemovesNonTreeProp(AccessHandoffOperation.Dumping, 2, 4)
                || AccessPropCleanupPolicy.OperationRemovesNonTreeProp(AccessHandoffOperation.Dumping, 2, 3)
                || AccessPropCleanupPolicy.DoesDumpingDestroyNonTreeProp(
                    2f, 2.5f, 0.5f)
                || !AccessPropCleanupPolicy.DoesDumpingDestroyNonTreeProp(
                    2f, 2.5001f, 0.5f)
                || !AccessPropCleanupPolicy.DoesTerrainDeltaDestroyTree(AccessHandoffOperation.Mining, 4, 3)
                || AccessPropCleanupPolicy.DoesTerrainDeltaDestroyTree(AccessHandoffOperation.Dumping, 2, 3))
            { failure = "prop terrain-removal policy helper failed"; return false; }
            var exactPropSample = new AccessPropSample(
                new Tile2i(1, 1), false, true, true,
                dumpBurialProbeTile: new Tile2i(1, 1),
                dumpBurialProbeOffsetX: 0.5f,
                dumpBurialProbeOffsetY: 0.5f,
                placedHeight: 2f,
                dumpBurialThreshold: 0.5f);
            var flatAtProp = new DesignationData(Tile2i.Zero,
                new HeightTilesI(2));
            var buriedProp = new DesignationData(Tile2i.Zero,
                new HeightTilesI(3));
            var cutProp = new DesignationData(Tile2i.Zero,
                new HeightTilesI(1));
            if (AccessPropCleanupPolicy.PlannedOperationRemovesNonTreeProp(
                    AccessHandoffOperation.Mining, flatAtProp,
                    exactPropSample)
                || AccessPropCleanupPolicy.PlannedOperationRemovesNonTreeProp(
                    AccessHandoffOperation.Leveling, buriedProp,
                    exactPropSample)
                || !AccessPropCleanupPolicy.PlannedOperationRemovesNonTreeProp(
                    AccessHandoffOperation.Mining, cutProp,
                    exactPropSample)
                || !AccessPropCleanupPolicy.PlannedOperationRemovesNonTreeProp(
                    AccessHandoffOperation.Leveling, cutProp,
                    exactPropSample)
                || AccessPropCleanupPolicy.PlannedOperationRemovesNonTreeProp(
                    AccessHandoffOperation.Dumping, flatAtProp,
                    exactPropSample)
                || !AccessPropCleanupPolicy.PlannedOperationRemovesNonTreeProp(
                    AccessHandoffOperation.Dumping, buriedProp,
                    exactPropSample))
            { failure = "exact-position accessway prop classifier failed"; return false; }
            for (int fixedCoordinate = -5; fixedCoordinate <= 5; fixedCoordinate++)
            {
                for (int start = -5; start <= 5; start++)
                {
                    bool horizontalRetained = false;
                    bool verticalRetained = false;
                    for (int offset = 0; offset <= 4; offset++)
                    {
                        horizontalRetained |= AccessSearchSnapshot.IsDiagonalGoalTile(
                            new Tile2i(start + offset, fixedCoordinate));
                        verticalRetained |= AccessSearchSnapshot.IsDiagonalGoalTile(
                            new Tile2i(fixedCoordinate, start + offset));
                    }
                    if (!horizontalRetained || !verticalRetained)
                    { failure = "every five-tile V/G handoff edge must retain a diagonal goal"; return false; }
                }
            }
            AccessHeightProfile.TryForMode(AccessSearchMode.YNegative, 1, out AccessHeightProfile edgeContactSlope);
            Tile2i handoffOrigin = new Tile2i(12, 12);
            Tile2i handoffCenter = new Tile2i(14, 14);
            Tile2i handoffSw = new Tile2i(12, 16);
            Tile2i handoffSe = new Tile2i(16, 16);
            var handoffFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -4, 4, true, true, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                new[] { handoffCenter, handoffSw, handoffSe },
                new[] { handoffSw, handoffSe },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            // This focused transition fixture exercises the legacy geometric
            // fallback: its two expected contacts are perimeter corners, while
            // the production snapshot evaluator deliberately applies the
            // vehicle-clearance seam and returns exterior rank-two contacts.
            var handoffFixtureWorkspace = new AccessSearchWorkspace(
                handoffFixture, EmptyAccessSearchEvaluator.Instance);
            if (ContainsHandoffTile(
                    handoffFixture, handoffFixtureWorkspace,
                    handoffOrigin, edgeContactSlope, handoffCenter)
                || !ContainsHandoffTile(
                    handoffFixture, handoffFixtureWorkspace,
                    handoffOrigin, edgeContactSlope, handoffSw)
                || !ContainsHandoffTile(
                    handoffFixture, handoffFixtureWorkspace,
                    handoffOrigin, edgeContactSlope, handoffSe))
            { failure = "V/G handoff must use matching edge contacts, not a mismatched center"; return false; }
            var oceanPreciseHeights = new Dictionary<Tile2i, float>();
            foreach (KeyValuePair<Tile2i, int> pair in groundHeights)
                oceanPreciseHeights[pair.Key] = pair.Value / 2f;
            oceanPreciseHeights[new Tile2i(14, 14)] = 1f;
            var oceanFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -4, 4, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                new[] { new Tile2i(14, 14) },
                Array.Empty<AccessDurabilityCorner>(),
                preciseTerrainHeights: oceanPreciseHeights);
            if (oceanFixture.IsCandidateProfileFeasible(new Tile2i(12, 12), flat, out string oceanMismatch)
                || oceanMismatch != "OceanBelowMinimum")
            { failure = "V profiles below height 1 must not visit ocean"; return false; }
            var allowedOceanFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                new[] { new Tile2i(14, 14) },
                Array.Empty<AccessDurabilityCorner>(),
                preciseTerrainHeights: oceanPreciseHeights,
                avoidOcean: false);
            if (!allowedOceanFixture.IsCandidateProfileFeasible(
                new Tile2i(12, 12), flat, out string allowedOceanMismatch))
            { failure = "disabling ocean avoidance must permit V profiles to overlap the ocean envelope: " + allowedOceanMismatch; return false; }
            var dumpingFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -4, 4, false, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            AccessHeightProfile.TryForMode(AccessSearchMode.Flat, -2, out AccessHeightProfile loweredFlat);
            if (dumpingFixture.IsCandidateProfileFeasible(new Tile2i(12, 12), loweredFlat, out string dumpingMismatch)
                || dumpingMismatch != "RequiresMining")
            { failure = "dumping candidate must reject profiles that require mining"; return false; }
            float baselineGeneratedEntryCost = CalculateGeneratedEntryCost(
                fixture, new Tile2i(12, 12), raisedFlat,
                Tile2i.Zero, AccessHandoffOperation.Leveling,
                out AccessLandscapingCost baselineLandscapingCost,
                out float baselineFixedCost, out _);
            float miningOnlyInterior = EstimateDirectWorkCost(
                fixture, new Tile2i(12, 12), raisedFlat,
                AccessHandoffOperation.Mining);
            float dumpingOnlyInterior = EstimateDirectWorkCost(
                fixture, new Tile2i(12, 12), raisedFlat,
                AccessHandoffOperation.Dumping);
            float creditedDumpingInterior = EstimateDirectWorkCost(
                fixture, new Tile2i(12, 12), raisedFlat,
                AccessHandoffOperation.Dumping,
                _ => new AccessProjectedTerrainEffect
                {
                    HasFillWork = true,
                    FillFloor = 0.5f,
                });
            if (Math.Abs(baselineLandscapingCost.DirectWorkCost - 16f) > 0.0001f
                || miningOnlyInterior != 0f
                || Math.Abs(dumpingOnlyInterior - 16f) > 0.0001f
                || Math.Abs(creditedDumpingInterior - 8f) > 0.0001f
                || baselineLandscapingCost.LeftSideRayCost != 0f
                || baselineLandscapingCost.RightSideRayCost != 0f
                || baselineLandscapingCost.UnresolvedPenalty != 0f
                || baselineLandscapingCost.IsFatal
                || Math.Abs(baselineFixedCost - fixture.Policy.GeneratedVFixedCost) > 0.0001f
                || Math.Abs(baselineGeneratedEntryCost
                    - (fixture.Policy.DirectWorkWeight * 16f * fixture.LandscapingCostDistanceScale
                        + fixture.Policy.GeneratedVFixedCost)) > 0.0001f)
            { failure = "generated interior cost must preserve flat-cell normalization, respect work direction, and credit compatible projected work"; return false; }
            Tile2i preciseTerrainTile = new Tile2i(2, 2);
            Tile2i preciseOceanTile = new Tile2i(2, 3);
            var raySnapshotFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -4, 8, true, true, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                new[] { preciseOceanTile },
                Array.Empty<AccessDurabilityCorner>(),
                preciseTerrainHeights: new Dictionary<Tile2i, float>
                {
                    [preciseTerrainTile] = 0.375f,
                    [preciseOceanTile] = -2.25f,
                },
                terrainColumns: new Dictionary<Tile2i, AccessTerrainColumn>
                {
                    [preciseTerrainTile] = new AccessTerrainColumn(new[]
                    {
                        new AccessTerrainLayer(4f, 2f, 0.5f, "Topsoil"),
                        new AccessTerrainLayer(2f, -20f, 1.5f, "Rock"),
                    }),
                },
                physicalTerrainMin: new Tile2i(0, 0),
                physicalTerrainMax: new Tile2i(20, 20),
                dumpingMaterialSlope: 0.4f,
                fallbackMiningSlope: 0.3f,
                dumpingSlopeUsedFallback: false,
                hasDumpingMaterial: false);
            if (raySnapshotFixture.GetSideRayTerrainSample(
                    new Tile2i(-1, 2), out _) != AccessTerrainSampleKind.PhysicalMapEdge
                || raySnapshotFixture.GetSideRayTerrainSample(
                    new Tile2i(3, 3), out _) != AccessTerrainSampleKind.MissingSnapshot
                || raySnapshotFixture.GetSideRayTerrainSample(
                    preciseOceanTile, out float oceanHeight) != AccessTerrainSampleKind.Ocean
                || Math.Abs(oceanHeight - -2.25f) > 0.0001f
                || raySnapshotFixture.GetSideRayTerrainSample(
                    preciseTerrainTile, out float preciseHeight) != AccessTerrainSampleKind.Terrain
                || Math.Abs(preciseHeight - 0.375f) > 0.0001f)
            { failure = "side-ray snapshot must distinguish physical edge, missing capture, ocean, and precise terrain"; return false; }
            if (!raySnapshotFixture.TryGetMiningMaterialSlope(
                    preciseTerrainTile, 1f,
                    out float deepSlope, out string deepMaterial, out bool deepFallback)
                || deepFallback
                || Math.Abs(deepSlope - 1.5f) > 0.0001f
                || deepMaterial != "Rock"
                || !raySnapshotFixture.TryGetMiningMaterialSlope(
                    preciseTerrainTile, 3f,
                    out float surfaceSlope, out string surfaceMaterial, out bool surfaceFallback)
                || surfaceFallback
                || Math.Abs(surfaceSlope - 0.5f) > 0.0001f
                || surfaceMaterial != "Topsoil"
                || !raySnapshotFixture.TryGetMiningMaterialSlope(
                    new Tile2i(4, 4), 0f,
                    out float fallbackSlope, out _, out bool usedFallback)
                || !usedFallback
                || Math.Abs(fallbackSlope - 0.3f) > 0.0001f
                || Math.Abs(raySnapshotFixture.DumpingMaterialSlope - 0.4f) > 0.0001f
                || raySnapshotFixture.DumpingSlopeUsedFallback)
            { failure = "side-ray snapshot must select cut material at planned depth and preserve resolved/fallback slopes"; return false; }
            AccessSideRayResult noDumpingMaterial = ScoreExitCorner(
                raySnapshotFixture,
                preciseTerrainTile,
                1f,
                new Tile2i(1, 0),
                AccessHandoffOperation.Leveling);
            if (raySnapshotFixture.HasDumpingMaterial
                || noDumpingMaterial.FatalReason != "SideRayNoDumpingMaterial")
            { failure = "an explicit empty dumping rule set must reject fill, including leveling fill"; return false; }
            AccessSideRayResult exactTerrainMatch = ScoreExitCorner(
                raySnapshotFixture,
                preciseTerrainTile,
                0.375f,
                new Tile2i(1, 0),
                AccessHandoffOperation.Leveling);
            if (exactTerrainMatch.TotalCost != 0f
                || exactTerrainMatch.SampleCount != 0
                || exactTerrainMatch.DisturbedDistance != 0
                || exactTerrainMatch.IsFatal
                || exactTerrainMatch.IsUnresolved)
            { failure = "a side-ray corner that matches terrain within epsilon must remain a true no-op"; return false; }
            AccessSideRayResult noOpRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 0f,
                AccessSideRayOperation.None, 1f);
            AccessSideRayResult resolvedFillRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 4f,
                AccessSideRayOperation.Fill, 1f);
            AccessSideRayResult resolvedCutRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 4f),
                Tile2i.Zero, new Tile2i(1, 0), 0f,
                AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult stepOneCutWithBufferedOcean =
                AccessSideRayCost.Score(
                    tile => tile.X == 3
                        ? new AccessSideRayTerrainSample(
                            AccessTerrainSampleKind.Ocean, 0f)
                        : new AccessSideRayTerrainSample(
                            AccessTerrainSampleKind.Terrain, 0f),
                    Tile2i.Zero, new Tile2i(1, 0), -1f,
                    AccessSideRayOperation.Cut, 1f,
                    postTerminationSafetyMargin: 2);
            AccessSideRayResult lowTerrainCutRay =
                AccessSideRayCost.Score(
                    _ => new AccessSideRayTerrainSample(
                        AccessTerrainSampleKind.Terrain, 0f),
                    Tile2i.Zero, new Tile2i(1, 0), -1f,
                    AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult activeBuildingRay =
                AccessSideRayCost.Score(
                    _ => new AccessSideRayTerrainSample(
                        AccessTerrainSampleKind.Terrain, 4f,
                        "SideRayBuilding"),
                    Tile2i.Zero, new Tile2i(1, 0), 0f,
                    AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult bufferedBuildingRay =
                AccessSideRayCost.Score(
                    tile => tile.X == 1
                        ? new AccessSideRayTerrainSample(
                            AccessTerrainSampleKind.Terrain, 0f)
                        : new AccessSideRayTerrainSample(
                            AccessTerrainSampleKind.Terrain, 0f,
                            "SideRayBuilding"),
                    Tile2i.Zero, new Tile2i(1, 0), 1f,
                    AccessSideRayOperation.Fill, 1f,
                    postTerminationSafetyMargin: 2);
            if (noOpRay.TotalCost != 0f || noOpRay.SampleCount != 0
                || noOpRay.IsFatal || noOpRay.IsUnresolved
                || Math.Abs(resolvedFillRay.TotalCost - 6f) > 0.0001f
                || resolvedFillRay.SampleCount != 4
                || resolvedFillRay.IsFatal || resolvedFillRay.IsUnresolved
                || Math.Abs(resolvedCutRay.TotalCost - 6f) > 0.0001f
                || resolvedCutRay.SampleCount != 4
                || resolvedCutRay.IsFatal || resolvedCutRay.IsUnresolved
                || stepOneCutWithBufferedOcean.FatalReason != "SideRayCutOcean"
                || lowTerrainCutRay.IsFatal || lowTerrainCutRay.IsUnresolved
                || lowTerrainCutRay.SampleCount != 2
                || lowTerrainCutRay.DisturbedDistance != 2
                || activeBuildingRay.FatalReason != "SideRayBuilding"
                || bufferedBuildingRay.IsFatal
                || bufferedBuildingRay.DisturbedDistance != 3)
            { failure = "side-ray integrator must preserve true no-op rays and resolved fill/cut rectangle costs"; return false; }

            AccessSideRayResult unresolvedRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 20f,
                AccessSideRayOperation.Fill, 0.1f,
                maxRayCost: 1000f,
                unresolvedPenalty: 7f);
            AccessSideRayResult cappedRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 100f,
                AccessSideRayOperation.Fill, 0.1f,
                maxRayCost: 10f,
                unresolvedPenalty: 7f);
            if (!unresolvedRay.IsUnresolved
                || unresolvedRay.ReachedCostCap
                || unresolvedRay.SampleCount != 16
                || Math.Abs(unresolvedRay.UnresolvedPenalty - 7f) > 0.0001f
                || !cappedRay.IsUnresolved
                || !cappedRay.ReachedCostCap
                || Math.Abs(cappedRay.TotalCost - 10f) > 0.0001f)
            { failure = "side-ray integrator must apply finite unresolved penalties and per-ray caps"; return false; }

            AccessSideRayResult fillMapEdgeRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.PhysicalMapEdge, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 4f,
                AccessSideRayOperation.Fill, 1f);
            AccessSideRayResult cutMapEdgeRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.PhysicalMapEdge, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 0f,
                AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult missingRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.MissingSnapshot, 0f),
                Tile2i.Zero, new Tile2i(1, 0), 4f,
                AccessSideRayOperation.Fill, 1f);
            if (fillMapEdgeRay.FatalReason != "SideRayFillMapEdge"
                || cutMapEdgeRay.IsFatal
                || cutMapEdgeRay.TotalCost != 0f
                || missingRay.FatalReason != "SideRaySnapshotMissing")
            { failure = "side-ray integrator must distinguish fill/cut map boundaries and missing snapshot data"; return false; }

            AccessSideRayResult fillOceanRay = AccessSideRayCost.Score(
                tile => tile.X < 3
                    ? new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, 0f)
                    : new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 2f),
                Tile2i.Zero, new Tile2i(1, 0), 4f,
                AccessSideRayOperation.Fill, 1f);
            AccessSideRayResult allowedFillOceanRay = AccessSideRayCost.Score(
                tile => tile.X < 3
                    ? new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, 0f)
                    : new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 2f),
                Tile2i.Zero, new Tile2i(1, 0), 4f,
                AccessSideRayOperation.Fill, 1f,
                avoidOcean: false);
            AccessSideRayResult zeroWorkOceanRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, 3f),
                Tile2i.Zero, new Tile2i(1, 0), 4f,
                AccessSideRayOperation.Fill, 1f);
            AccessSideRayResult cutOceanRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, 4f),
                Tile2i.Zero, new Tile2i(1, 0), -1f,
                AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult skippedDistanceOceanRay = AccessSideRayCost.Score(
                tile => tile.X == 4
                    ? new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, 4f)
                    : new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 4f),
                Tile2i.Zero, new Tile2i(1, 0), 0f,
                AccessSideRayOperation.Cut, 0.1f);
            AccessSideRayResult postTerminationOceanRay = AccessSideRayCost.Score(
                tile => tile.X == 4
                    ? new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, -2f)
                    : tile.X == 3
                        ? new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, -1f)
                        : new AccessSideRayTerrainSample(AccessTerrainSampleKind.Terrain, 3f),
                Tile2i.Zero, new Tile2i(1, 0), -4f,
                AccessSideRayOperation.Cut, 1f,
                postTerminationSafetyMargin: 1);
            AccessSideRayResult dryOceanCutRay = AccessSideRayCost.Score(
                _ => new AccessSideRayTerrainSample(AccessTerrainSampleKind.Ocean, 4f),
                Tile2i.Zero, new Tile2i(1, 0), 0f,
                AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult sameSortTerminationRay =
                AccessSideRayCost.Score(
                    tile => new AccessSideRayTerrainSample(
                        AccessTerrainSampleKind.Terrain,
                        10f,
                        terminatesSameOperationRay: tile.X == 3),
                    Tile2i.Zero, new Tile2i(1, 0), 0f,
                    AccessSideRayOperation.Cut, 1f);
            AccessSideRayResult heightAwareTerminationRay =
                AccessSideRayCost.Score(
                    tile => new AccessSideRayTerrainSample(
                        AccessTerrainSampleKind.Terrain,
                        tile.X == 3 ? 3f : 10f),
                    Tile2i.Zero, new Tile2i(1, 0), 0f,
                    AccessSideRayOperation.Cut, 1f,
                    postTerminationSafetyMargin: 2);
            AccessSideRayResult heightAwareContinuationRay =
                AccessSideRayCost.Score(
                    tile => new AccessSideRayTerrainSample(
                        AccessTerrainSampleKind.Terrain,
                        tile.X == 3 || tile.X == 5 ? 3f : 10f),
                    Tile2i.Zero, new Tile2i(1, 0), -2f,
                    AccessSideRayOperation.Cut, 1f,
                    maxTraceDistance: 5);
            if (fillOceanRay.IsFatal
                || fillOceanRay.IsUnresolved
                || Math.Abs(fillOceanRay.TotalCost - 5f) > 0.0001f
                || allowedFillOceanRay.IsFatal
                || allowedFillOceanRay.IsUnresolved
                || Math.Abs(allowedFillOceanRay.TotalCost - 5f) > 0.0001f
                || zeroWorkOceanRay.IsFatal
                || zeroWorkOceanRay.TotalCost != 0f
                || cutOceanRay.FatalReason != "SideRayCutOcean"
                || skippedDistanceOceanRay.FatalReason != "SideRayCutOcean"
                || postTerminationOceanRay.FatalReason != "SideRayCutOcean"
                || dryOceanCutRay.IsFatal
                || sameSortTerminationRay.IsUnresolved
                || sameSortTerminationRay.IsFatal
                || sameSortTerminationRay.DisturbedDistance != 3
                || sameSortTerminationRay.SampleCount != 3
                || Math.Abs(sameSortTerminationRay.TotalCost - 17f) > 0.0001f
                || heightAwareTerminationRay.IsFatal
                || heightAwareTerminationRay.IsUnresolved
                || Math.Abs(heightAwareTerminationRay.TotalCost - 17f) > 0.0001f
                || heightAwareTerminationRay.DisturbedDistance != 5
                || !heightAwareTerminationRay.IsWorkDistance(1)
                || !heightAwareTerminationRay.IsWorkDistance(2)
                || !heightAwareTerminationRay.IsSafetyOnlyDistance(3)
                || !heightAwareTerminationRay.IsSafetyOnlyDistance(5)
                || heightAwareTerminationRay.IsWorkDistance(3)
                || heightAwareContinuationRay.IsFatal
                || heightAwareContinuationRay.IsUnresolved
                || Math.Abs(heightAwareContinuationRay.TotalCost - 23f) > 0.0001f
                || !heightAwareContinuationRay.IsWorkDistance(3)
                || !heightAwareContinuationRay.IsWorkDistance(4)
                || !heightAwareContinuationRay.IsSafetyOnlyDistance(5))
            { failure = "side-ray integrator must allow ocean fill and dry cuts, reject cuts below sea level including safety samples, permit zero-work termination, and trace cuts through ocean when disabled"; return false; }

            var directionalHeights = new Dictionary<Tile2i, float>();
            for (int x = -20; x <= 40; x++)
                for (int y = -20; y <= 40; y++)
                    directionalHeights[new Tile2i(x, y)] = 0f;
            int[] rayDistances = { 1, 2, 3, 5, 8, 13, 16 };
            foreach (int distance in rayDistances)
            {
                directionalHeights[new Tile2i(8 - distance, 12)] = 4f;
                directionalHeights[new Tile2i(12 + distance, 12)] = 4f;
            }
            directionalHeights[new Tile2i(8, 12)] = 0f;
            directionalHeights[new Tile2i(12, 12)] = 0f;
            var directionalSnapshot = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(24, 24), new Tile2i(20, 20),
                -10, 10, true, true, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(),
                preciseTerrainHeights: directionalHeights,
                physicalTerrainMin: new Tile2i(-20, -20),
                physicalTerrainMax: new Tile2i(40, 40),
                dumpingMaterialSlope: 1f,
                fallbackMiningSlope: 1f,
                dumpingSlopeUsedFallback: false);
            AccessHeightProfile.TryForMode(
                AccessSearchMode.Flat, 8, out AccessHeightProfile highFlat);
            AccessHeightProfile.TryForMode(
                AccessSearchMode.Flat, -8, out AccessHeightProfile lowFlat);
            float alongXCost = CalculateGeneratedEntryCost(
                directionalSnapshot, new Tile2i(8, 8), highFlat,
                new Tile2i(4, 0), AccessHandoffOperation.Leveling,
                out AccessLandscapingCost alongX, out _, out string alongXRejection);
            float alongYCost = CalculateGeneratedEntryCost(
                directionalSnapshot, new Tile2i(8, 8), highFlat,
                new Tile2i(0, 4), AccessHandoffOperation.Leveling,
                out AccessLandscapingCost alongY, out _, out string alongYRejection);
            CalculateGeneratedEntryCost(
                directionalSnapshot, new Tile2i(8, 8), highFlat,
                new Tile2i(4, 0), AccessHandoffOperation.Mining,
                out AccessLandscapingCost miningIgnoresFill, out _, out _);
            CalculateGeneratedEntryCost(
                directionalSnapshot, new Tile2i(8, 8), lowFlat,
                new Tile2i(4, 0), AccessHandoffOperation.Dumping,
                out AccessLandscapingCost dumpingIgnoresCut, out _, out _);
            CalculateGeneratedEntryCost(
                directionalSnapshot, new Tile2i(8, 8), lowFlat,
                new Tile2i(4, 0), AccessHandoffOperation.Mining,
                out AccessLandscapingCost miningScoresCut, out _, out string miningCutRejection);
            if (!string.IsNullOrEmpty(alongXRejection)
                || !string.IsNullOrEmpty(alongYRejection)
                || !string.IsNullOrEmpty(miningCutRejection)
                || alongX.LeftSideRayCost <= 0f
                || alongX.RightSideRayCost <= 0f
                || Math.Abs(alongX.LeftSideRayCost - alongX.RightSideRayCost) > 0.0001f
                || alongY.LeftSideRayCost != 0f
                || alongY.RightSideRayCost != 0f
                || (fixture.Policy.SideRayWeight > 0f && alongXCost <= alongYCost)
                || miningIgnoresFill.LeftSideRayCost != 0f
                || miningIgnoresFill.RightSideRayCost != 0f
                || dumpingIgnoresCut.LeftSideRayCost != 0f
                || dumpingIgnoresCut.RightSideRayCost != 0f
                || miningScoresCut.LeftSideRayCost <= 0f
                || miningScoresCut.RightSideRayCost <= 0f
                || Math.Abs(miningScoresCut.LeftSideRayCost
                    - miningScoresCut.RightSideRayCost) > 0.0001f)
            { failure = "generated entry cost must be direction-aware and filter fill/cut by designation operation"; return false; }
            var directionStateX = new AccessSearchNode(
                new Tile2i(8, 8), 8, AccessSearchMode.Flat,
                entryDirection: new Tile2i(4, 0));
            var directionStateY = new AccessSearchNode(
                new Tile2i(8, 8), 8, AccessSearchMode.Flat,
                entryDirection: new Tile2i(0, 4));
            if (directionStateX.Equals(directionStateY))
            { failure = "generated search state must retain entry direction for direction-dependent cost"; return false; }
            Tile2i historyOrigin = new Tile2i(8, 8);
            Tile2i historyRayTile = new Tile2i(14, 10);
            GeneratedPathHistory disturbanceHistory =
                GeneratedPathHistory.Empty.WithGenerated(
                    historyOrigin,
                    highFlat,
                    new[] { historyRayTile });
            if (IsCompatibleWithPathHistory(
                    null, historyOrigin, highFlat, disturbanceHistory, null,
                    out string identicalRevisitReason)
                || identicalRevisitReason != "PathSelfContact")
            { failure = "generated history must reject an identical origin/profile revisit before search expansion"; return false; }
            Tile2i adjacentHistoryOrigin = historyOrigin + new RelTile2i(4, 0);
            if (IsCompatibleWithPathHistory(
                    null, adjacentHistoryOrigin, highFlat, disturbanceHistory, null,
                    out string adjacentContactReason)
                || adjacentContactReason != "PathAdjacentSelfContact")
            { failure = "generated history must reject nonlocal edge contact before search expansion"; return false; }
            if (!IsCompatibleWithPathHistory(
                    null, adjacentHistoryOrigin, highFlat, disturbanceHistory, historyOrigin,
                    out _))
            { failure = "generated history must allow the immediate predecessor edge"; return false; }
            if (!IsCompatibleWithPathHistory(
                    null, historyOrigin + new RelTile2i(4, 4), highFlat,
                    disturbanceHistory, null, out _))
            { failure = "generated history must allow diagonal corner contact"; return false; }
            if (!disturbanceHistory.IsGroundDisturbed(new Tile2i(10, 10))
                || !disturbanceHistory.IsGroundDisturbed(historyRayTile)
                || disturbanceHistory.IsGroundDisturbed(
                    new Tile2i(12, 10), historyOrigin)
                || !disturbanceHistory.IsGroundDisturbed(
                    historyRayTile, historyOrigin)
                || disturbanceHistory.IsGroundDisturbed(new Tile2i(20, 20)))
            { failure = "generated history must block V footprints and ray wedges while exempting only the current V footprint at handoff"; return false; }
            Tile2i rayEnvelopeTile = new Tile2i(18, 10);
            GeneratedPathHistory cutEnvelopeHistory =
                GeneratedPathHistory.Empty.WithGenerated(
                    historyOrigin, highFlat, Array.Empty<Tile2i>(),
                    rayHeightConstraints: new[]
                    {
                        new AccessRayHeightConstraint(
                            rayEnvelopeTile, AccessSideRayOperation.Cut, 1f),
                    });
            GeneratedPathHistory fillEnvelopeHistory =
                GeneratedPathHistory.Empty.WithGenerated(
                    historyOrigin, highFlat, Array.Empty<Tile2i>(),
                    rayHeightConstraints: new[]
                    {
                        new AccessRayHeightConstraint(
                            rayEnvelopeTile, AccessSideRayOperation.Fill, 1f),
                    });
            GeneratedPathHistory sameSortCutEnvelopeHistory =
                GeneratedPathHistory.Empty.WithGenerated(
                    historyOrigin, highFlat, Array.Empty<Tile2i>(),
                    rayHeightConstraints: new[]
                    {
                        new AccessRayHeightConstraint(
                            rayEnvelopeTile, AccessSideRayOperation.Cut, -5f),
                    });
            GeneratedPathHistory sameSortFillEnvelopeHistory =
                GeneratedPathHistory.Empty.WithGenerated(
                    historyOrigin, highFlat, Array.Empty<Tile2i>(),
                    rayHeightConstraints: new[]
                    {
                        new AccessRayHeightConstraint(
                            rayEnvelopeTile, AccessSideRayOperation.Fill, 5f),
                    });
            if (!cutEnvelopeHistory.IsProfileBlockedByRayEnvelope(
                    new Tile2i(16, 8), highFlat, out AccessSideRayOperation cutBlock)
                || cutBlock != AccessSideRayOperation.Cut
                || cutEnvelopeHistory.IsProfileBlockedByRayEnvelope(
                    new Tile2i(16, 8), lowFlat, out _)
                || !fillEnvelopeHistory.IsProfileBlockedByRayEnvelope(
                    new Tile2i(16, 8), lowFlat, out AccessSideRayOperation fillBlock)
                || fillBlock != AccessSideRayOperation.Fill)
            { failure = "generated cut rays must block V profiles above their ceiling and fill rays must block profiles below their floor"; return false; }
            if (sameSortCutEnvelopeHistory.IsProfileBlockedByRayEnvelope(
                    directionalSnapshot, new Tile2i(16, 8), lowFlat, out _)
                || sameSortFillEnvelopeHistory.IsProfileBlockedByRayEnvelope(
                    directionalSnapshot, new Tile2i(16, 8), highFlat, out _))
            { failure = "V1 cut rays must merge with new cut work and fill rays with new fill work"; return false; }
            Tile2i mergeRayTile = new Tile2i(20, 6);
            GeneratedPathHistory mergeRayHistory =
                GeneratedPathHistory.Empty.WithGenerated(
                    historyOrigin, highFlat, Array.Empty<Tile2i>(),
                    rayHeightConstraints: new[]
                    {
                        new AccessRayHeightConstraint(
                            mergeRayTile, AccessSideRayOperation.Cut, -2f),
                    });
            AccessSideRayResult mergedV1Ray = ScoreExitCorner(
                directionalSnapshot,
                new Tile2i(20, 8), -4f, new Tile2i(0, -1),
                AccessHandoffOperation.Leveling,
                terminatesAtSameOperationRay:
                    (tile, operation) =>
                        mergeRayHistory.HasRayAt(tile, operation));
            if (mergedV1Ray.IsFatal
                || mergedV1Ray.IsUnresolved
                || mergedV1Ray.DisturbedDistance
                    != 5 + fixture.Policy.RayEndBuffer
                || mergedV1Ray.SampleCount
                    != 5 + fixture.Policy.RayEndBuffer)
            { failure = "V1 generated rays must honor same-sort contact, the dry-cut extension, and the ordinary safety tail"; return false; }
            if (GetVehicleDisturbanceRadius(3) != 1
                || GetVehicleDisturbanceRadius(5) != 2)
            { failure = "vehicle disturbance radius must map T1/T2 clearance to 1 and T3 clearance to 2"; return false; }
            IReadOnlyList<Tile2i> t3DisturbedTiles = BuildDisturbedRayTiles(
                new Tile2i(0, 0), new Tile2i(1, 0), 1,
                Tile2i.Zero, Tile2i.Zero, 0,
                GetVehicleDisturbanceRadius(5));
            var t3DisturbedTileSet = new HashSet<Tile2i>(t3DisturbedTiles);
            if (!t3DisturbedTileSet.Contains(new Tile2i(3, 0))
                || t3DisturbedTileSet.Contains(new Tile2i(4, 0)))
            { failure = "T3 disturbance rays must block a two-tile radius around each disturbed ray cell"; return false; }
            foreach (var direction in s_originDirections)
            for (int radius = 0; radius <= 2; radius++)
            {
                if (!TryGetExitRayGeometry(fixtureStart, flat, direction,
                    out var left, out _, out var leftDir, out var right, out _, out var rightDir))
                { failure = "missing exit ray geometry"; return false; }
                var expectedTiles = new HashSet<Tile2i>();
                void AddSquares(Tile2i corner, Tile2i ray, int steps)
                {
                    for (int i = 1; i <= steps; i++)
                    for (int x = -radius; x <= radius; x++)
                    for (int y = -radius; y <= radius; y++)
                        expectedTiles.Add(new Tile2i(corner.X + ray.X * i + x, corner.Y + ray.Y * i + y));
                }
                AddSquares(left, leftDir, 5);
                AddSquares(right, rightDir, 3);
                var actualTiles = BuildDisturbedRayTiles(left, leftDir, 5, right, rightDir, 3, radius);
                if (actualTiles.Count != expectedTiles.Count || !expectedTiles.SetEquals(actualTiles))
                { failure = "ray strips must cover exactly the union of clearance squares"; return false; }
            }
            AccessSearchResult fixtureResult = FindFixturePath(
                fixture, new[] { fixtureStart });
            if (!fixtureResult.Success || fixtureResult.Path.Count < 2
                || fixtureResult.Path[0].Position != fixtureWorkNeighbor
                || fixtureResult.Path[0].Mode != AccessSearchMode.Existing
                || fixtureResult.Path[fixtureResult.Path.Count - 1].Mode != AccessSearchMode.Ground)
            {
                failure = "synthetic work-origin traversal and V-to-G Dijkstra fixture failed"
                    + $":success={fixtureResult.Success} reason={fixtureResult.FailureReason}"
                    + $" path={fixtureResult.Path.Count}"
                    + (fixtureResult.Path.Count > 0
                        ? $" first={fixtureResult.Path[0]}"
                            + $" last={fixtureResult.Path[fixtureResult.Path.Count - 1]}"
                        : string.Empty);
                return false;
            }
            var rootedRequest = new AccessPathRequest(
                "fixture-rooted-network",
                fixture,
                new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { fixtureStart }),
                new AccessPathEndpoint(AccessPathEndpointKind.GroundTiles, fixture.GoalGroundNodes),
                1,
                AccessPathIntent.ConstructAccessway);
            AccessSearchResult requestResult = FindFixturePath(rootedRequest);
            if (!requestResult.Success
                || requestResult.Path.Count != fixtureResult.Path.Count)
            { failure = "rooted access request adapter changed path-search behavior"; return false; }
            var pairedGoalIndex = HeightAwareGoalIndex.Build(
                fixture,
                new Dictionary<int, List<Tile2i>>
                {
                    [0] = new List<Tile2i> { new Tile2i(20, 0) },
                    [10] = new List<Tile2i> { new Tile2i(0, 0) },
                });
            if (Math.Abs(pairedGoalIndex.GetLowerBound(new Tile2i(0, 0), 0) - 10f) > 0.0001f)
            { failure = "height-aware heuristic must pair distance and height from the same goal"; return false; }
            var tieBreakQueue = new MinQueue();
            var highHeuristicNode = new AccessSearchNode(
                new Tile2i(4, 4), 0, AccessSearchMode.Ground);
            var lowHeuristicNode = new AccessSearchNode(
                new Tile2i(8, 8), 0, AccessSearchMode.Ground);
            tieBreakQueue.Push(new QueueEntry(
                highHeuristicNode, pathCost: 2f,
                priority: 10f, heuristic: 8f));
            tieBreakQueue.Push(new QueueEntry(
                lowHeuristicNode, pathCost: 8f,
                priority: 10f, heuristic: 2f));
            if (!tieBreakQueue.Pop().Node.Equals(lowHeuristicNode))
            { failure = "V1 A* equal-f queue entries must prefer lower remaining heuristic"; return false; }
            float[] diagonalGoalDistance = AccessSearchSnapshot.BuildGoalDistance(
                new Tile2i(0, 0), new Tile2i(2, 2),
                new HashSet<Tile2i> { new Tile2i(2, 2) });
            if (Math.Abs(diagonalGoalDistance[0]
                    - 2f * GroundDiagonalCost) > 0.0001f)
            { failure = "V1 A* ground heuristic must use octile distance"; return false; }
            Tile2i outsideAreaGround = new Tile2i(24, 18);
            var astarFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, true, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>
                {
                    [fixtureStart] = flat,
                    [fixtureWorkNeighbor] = flat,
                },
                new[] { fixtureStart, fixtureWorkNeighbor },
                new[] { fixtureGoal, outsideAreaGround },
                new[] { fixtureGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                new[] { new AccessDurabilityCorner(new Tile2i(16, 16), 0) });
            int fixtureGoalHeight2 = groundHeights[fixtureGoal];
            float outsideExpected = OctileDistance(outsideAreaGround, fixtureGoal);
            var outsideGoalIndex = HeightAwareGoalIndex.Build(
                astarFixture,
                new Dictionary<int, List<Tile2i>>
                {
                    [fixtureGoalHeight2] = new List<Tile2i> { fixtureGoal },
                });
            if (Math.Abs(astarFixture.GetGoalTravelLowerBound(
                    outsideAreaGround, fixtureGoalHeight2) - outsideExpected)
                    > 0.0001f
                || Math.Abs(outsideGoalIndex.GetLowerBound(
                    outsideAreaGround, fixtureGoalHeight2) - outsideExpected)
                    > 0.0001f)
            { failure = "V1 A* heuristic must cover captured G nodes outside the tower bounds"; return false; }
            var astarRequest = new AccessPathRequest(
                "fixture-height-aware-astar",
                astarFixture,
                rootedRequest.Start,
                new AccessPathEndpoint(
                    Array.Empty<Tile2i>(),
                    astarFixture.GoalGroundNodes),
                1,
                AccessPathIntent.ConstructAccessway);
            AccessPathSearchSessionBuilder incrementalSessionBuilder =
                CreateFixtureSessionBuilder(astarRequest);
            int sessionPreparationAdvances = 0;
            while (!incrementalSessionBuilder.IsComplete
                && sessionPreparationAdvances < 4096)
            {
                incrementalSessionBuilder.Advance(maxWorkItems: 1);
                sessionPreparationAdvances++;
            }
            if (!incrementalSessionBuilder.IsComplete
                || sessionPreparationAdvances <= 1)
            {
                failure =
                    "V1 A* session preparation must advance incrementally "
                    + "instead of draining its goal index atomically";
                return false;
            }
            AccessPathSearchSession incrementalSession =
                incrementalSessionBuilder.Session;
            while (!incrementalSession.IsComplete)
                incrementalSession.Step(int.MaxValue);
            AccessSearchResult astarResult = FindFixturePath(astarRequest);
            if (!astarResult.Success
                || !incrementalSession.Result.Success
                || Math.Abs(incrementalSession.Result.Cost
                    - astarResult.Cost) > 0.0001f
                || incrementalSession.Result.Path.Count
                    != astarResult.Path.Count
                || Math.Abs(astarResult.Cost - requestResult.Cost) > 0.0001f
                || !CostBreakdownsMatch(astarResult, requestResult)
                || !CostBreakdownSumsToTotal(astarResult)
                || !CostBreakdownSumsToTotal(requestResult)
                || astarResult.Path.Count != requestResult.Path.Count)
            { failure = "height-aware A* must match Dijkstra fixture route, cost, and cost breakdown"; return false; }
            for (int i = 0; i < astarResult.Path.Count; i++)
            {
                if (!astarResult.Path[i].Equals(requestResult.Path[i])
                    || !incrementalSession.Result.Path[i].Equals(
                        astarResult.Path[i]))
                { failure = "height-aware A* must reproduce the Dijkstra fixture path"; return false; }
            }
            Tile2i startHandoffGoal = fixtureStart + new RelTile2i(2, 2);
            var startHandoffFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile> { [fixtureStart] = flat },
                new[] { fixtureStart },
                new[] { startHandoffGoal },
                new[] { startHandoffGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            AccessSearchResult startHandoffResult = FindFixturePath(
                startHandoffFixture, new[] { fixtureStart });
            AccessDesignationPlan startHandoffPlan = AccessPathMaterializer.Materialize(
                new AccessSearchWorkspace(
                    startHandoffFixture, EmptyAccessSearchEvaluator.Instance),
                startHandoffResult);
            if (!startHandoffResult.Success
                || startHandoffResult.Path.Count != 1
                || !startHandoffResult.Path[0].IsGround
                || !startHandoffPlan.IsValid
                || startHandoffPlan.Designations.Count != 0
                || startHandoffPlan.GroundNodeCount != 1)
            {
                failure = "start fixed profile must allow immediate V-to-G handoff"
                    + $":success={startHandoffResult.Success}"
                    + $" reason={startHandoffResult.FailureReason}"
                    + $" path={startHandoffResult.Path.Count}"
                    + $" planValid={startHandoffPlan.IsValid}"
                    + $" planReason={startHandoffPlan.FailureReason}"
                    + $" designations={startHandoffPlan.Designations.Count}"
                    + $" groundNodes={startHandoffPlan.GroundNodeCount}";
                return false;
            }
            var v2WidthRequest = new AccessPathRequest(
                "fixture-width-two",
                fixture,
                rootedRequest.Start,
                rootedRequest.Goal,
                2,
                AccessPathIntent.ConstructAccessway);
            AccessSearchResult v2WidthResult = FindFixturePath(v2WidthRequest);
            if (v2WidthResult.Success
                || v2WidthResult.FailureReason != "V2FrontagesMissing")
            { failure = "Width-two request must dispatch to the V2 frontage boundary"; return false; }
            var unsupportedStartRequest = new AccessPathRequest(
                "fixture-ground-start",
                fixture,
                new AccessPathEndpoint(AccessPathEndpointKind.GroundTiles, new[] { fixtureGoal }),
                rootedRequest.Goal,
                1,
                AccessPathIntent.ConstructAccessway);
            AccessSearchResult unsupportedStartResult = FindFixturePath(
                unsupportedStartRequest);
            if (unsupportedStartResult.Success
                || unsupportedStartResult.FailureReason != "UnsupportedStartEndpoint")
            { failure = "V1 rooted request must reject non-fixed-profile starts"; return false; }
            var fixedGoalRequest = new AccessPathRequest(
                "fixture-fixed-goal",
                fixture,
                rootedRequest.Start,
                new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { fixtureWorkNeighbor }),
                1,
                AccessPathIntent.ConstructAccessway);
            AccessSearchResult fixedGoalResult = FindFixturePath(fixedGoalRequest);
            AccessDesignationPlan fixedGoalPlan = AccessPathMaterializer.Materialize(fixture, fixedGoalResult);
            if (!fixedGoalResult.Success
                || !fixedGoalPlan.IsValid
                || fixedGoalPlan.Designations.Count != 0
                || fixedGoalPlan.ReusedNodeCount != 1)
            { failure = "V1 rooted request must support fixed-profile goals"; return false; }
            var mergedFixedWinnerRequest = new AccessPathRequest(
                "fixture-merged-fixed-winner",
                fixture,
                rootedRequest.Start,
                new AccessPathEndpoint(
                    new[] { fixtureWorkNeighbor },
                    fixture.GoalGroundNodes),
                1,
                AccessPathIntent.ConstructAccessway);
            AccessSearchResult mergedFixedWinner = FindFixturePath(
                mergedFixedWinnerRequest);
            if (!mergedFixedWinner.Success
                || mergedFixedWinner.ReachedGoalKind != AccessReachedGoalKind.FixedNetwork)
            { failure = "merged goals must report a cheaper fixed-network terminal"; return false; }
            var mergedGroundWinnerRequest = new AccessPathRequest(
                "fixture-merged-ground-winner",
                fixture,
                rootedRequest.Start,
                new AccessPathEndpoint(
                    new[] { new Tile2i(16, 12) },
                    fixture.GoalGroundNodes),
                1,
                AccessPathIntent.ConstructAccessway);
            AccessSearchResult mergedGroundWinner = FindFixturePath(
                mergedGroundWinnerRequest);
            if (!mergedGroundWinner.Success
                || mergedGroundWinner.ReachedGoalKind != AccessReachedGoalKind.TowerGround)
            { failure = "merged goals must retain reachable tower-ground terminals"; return false; }
            var unsupportedIntentRequest = new AccessPathRequest(
                "fixture-inspect-intent",
                fixture,
                rootedRequest.Start,
                rootedRequest.Goal,
                1,
                AccessPathIntent.InspectExistingRoute);
            AccessSearchResult unsupportedIntentResult = FindFixturePath(
                unsupportedIntentRequest);
            if (unsupportedIntentResult.Success
                || unsupportedIntentResult.FailureReason != "UnsupportedIntent")
            { failure = "V1 rooted request must reject unsupported request intents"; return false; }
            AccessDesignationPlan reusedPlan = AccessPathMaterializer.Materialize(
                new AccessSearchWorkspace(
                    fixture, EmptyAccessSearchEvaluator.Instance),
                fixtureResult);
            if (!reusedPlan.IsValid || reusedPlan.Designations.Count != 0 || reusedPlan.ReusedNodeCount != 1)
            { failure = "synthetic reused-path materialization fixture failed"; return false; }

            Tile2i cleanupStart = new Tile2i(12, 4);
            Tile2i cleanupGoal = cleanupStart + new RelTile2i(2, 2);
            var cleanupFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile> { [cleanupStart] = flat },
                new[] { cleanupStart },
                new[] { fixtureGoal },
                new[] { cleanupGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(),
                propCleanupByOrigin: new Dictionary<Tile2i, AccessPropCleanupInfo>
                {
                    [cleanupStart] = new AccessPropCleanupInfo(cleanupStart,
                        AccessPropCleanupClass.DenseDebris, AccessPropBlockerKind.None, true),
                });
            if (!cleanupFixture.IsGroundOrCleanupNode(cleanupGoal)
                || !cleanupFixture.TryGetCleanupInfoForTile(cleanupGoal, out AccessPropCleanupInfo selectedCleanup)
                || !selectedCleanup.HasDenseDebrisCleanup)
            { failure = "snapshot cleanup overlay must admit eligible cleanup ground without ordinary G membership"; return false; }
            var cleanupResult = new AccessSearchResult(true, string.Empty, cleanupStart,
                new[]
                {
                    new AccessSearchNode(cleanupGoal, 0, AccessSearchMode.Ground),
                }, cleanupFixture.Policy.PropCleanupLandscapingCost + 1f, 1,
                new Dictionary<string, int>());
            AccessDesignationPlan cleanupPlan = AccessPathMaterializer.Materialize(
                new AccessSearchWorkspace(
                    cleanupFixture, EmptyAccessSearchEvaluator.Instance),
                cleanupResult);
            if (!cleanupPlan.IsValid || cleanupPlan.CleanupOrigins.Count != 1
                || !cleanupPlan.CleanupOrigins[0].HasDenseDebrisCleanup)
            { failure = "cleanup ground metadata must materialize separately from generated V designations"; return false; }
            // A fixed source has no incoming step. Only one of its four
            // possible approaches admits this first ground tile.
            var directionalStart = new AccessSearchWorkspace(cleanupFixture,
                new CooperativeAccessSearchEvaluator(workableHandoffs:
                    (origin, profile, predecessor, previousProfile) =>
                        predecessor == origin + new RelTile2i(0, -4)
                            ? new[] { new AccessGroundHandoff(cleanupGoal, AccessHandoffOperation.None) }
                            : Array.Empty<AccessGroundHandoff>()));
            if (!AccessPathMaterializer.Materialize(directionalStart, cleanupResult).IsValid)
            { failure = "initial ground handoff must replay the search's source orientations"; return false; }
            Tile2i cleanupGeneratedOrigin = cleanupStart + new RelTile2i(4, 0);
            Tile2i cleanupGeneratedGoal = cleanupGeneratedOrigin + new RelTile2i(2, 2);
            var cleanupGeneratedFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(24, 20), new Tile2i(22, 18),
                -2, 2, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile> { [cleanupStart] = flat },
                new[] { cleanupStart },
                new[] { fixtureGoal, cleanupGeneratedGoal },
                new[] { cleanupGeneratedGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(),
                propCleanupByOrigin: new Dictionary<Tile2i, AccessPropCleanupInfo>
                {
                    [cleanupGeneratedOrigin] = new AccessPropCleanupInfo(cleanupGeneratedOrigin,
                        AccessPropCleanupClass.DenseDebris, AccessPropBlockerKind.None, true),
                });
            var cleanupGeneratedResult = new AccessSearchResult(true, string.Empty, cleanupStart,
                new[]
                {
                    new AccessSearchNode(cleanupGeneratedOrigin, 0, AccessSearchMode.Flat),
                    new AccessSearchNode(cleanupGeneratedGoal, 0, AccessSearchMode.Ground),
                }, 2f, 2, new Dictionary<string, int>());
            AccessDesignationPlan cleanupGeneratedPlan =
                AccessPathMaterializer.Materialize(
                    new AccessSearchWorkspace(
                        cleanupGeneratedFixture,
                        EmptyAccessSearchEvaluator.Instance),
                    cleanupGeneratedResult);
            if (!cleanupGeneratedPlan.IsValid
                || cleanupGeneratedPlan.Designations.Count != 0
                || cleanupGeneratedPlan.CleanupOrigins.Count != 1)
            { failure = "exact-terrain generated V over dense cleanup must omit no-op terrain work and materialize explicit cleanup"; return false; }

            Tile2i alternateGoal = fixtureGoal + new RelTile2i(1, 0);
            var goalContinuationFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                groundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile>
                {
                    [fixtureStart] = flat,
                    [fixtureWorkNeighbor] = flat,
                },
                new[] { fixtureStart, fixtureWorkNeighbor },
                new[] { fixtureGoal, alternateGoal },
                new[] { fixtureGoal, alternateGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            AccessSearchResult continuationResult = FindFixturePath(
                goalContinuationFixture,
                new[] { fixtureStart },
                candidate => candidate.Path[candidate.Path.Count - 1].Position == fixtureGoal
                    ? "InjectedGoalRejection"
                    : null);
            if (!continuationResult.Success
                || continuationResult.Path[continuationResult.Path.Count - 1].Position != alternateGoal
                || !continuationResult.Rejections.ContainsKey("GoalInjectedGoalRejection"))
            { failure = "search must continue through a rejected goal to another valid goal"; return false; }

            Tile2i generatedOrigin = new Tile2i(4, 8);
            Tile2i generatedGoal = new Tile2i(6, 10);
            var generatedGroundHeights = new Dictionary<Tile2i, int>(groundHeights)
            {
                // Keep this as a genuine generated mining fixture. A flat
                // profile over perfectly flat terrain is now intentionally
                // omitted as a no-op during materialization.
                [generatedOrigin + new RelTile2i(2, 2)] = 2,
            };
            var generatedFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                generatedGroundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile> { [fixtureStart] = flat },
                new[] { fixtureStart },
                new[] { generatedGoal },
                new[] { generatedGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            var generatedWorkspace = new AccessSearchWorkspace(
                generatedFixture,
                new CooperativeAccessSearchEvaluator(
                    workableHandoffs:
                        (origin, profile, predecessorOrigin, predecessorProfile) =>
                            new[]
                            {
                                new AccessGroundHandoff(
                                    generatedGoal,
                                    AccessHandoffOperation.Mining),
                            }));
            var generatedResult = new AccessSearchResult(true, string.Empty, fixtureStart,
                new AccessSearchNode[]
                {
                    new AccessSearchNode(generatedOrigin, 0, AccessSearchMode.Flat),
                    new AccessSearchNode(generatedGoal, 0, AccessSearchMode.Ground,
                        AccessHandoffOperation.Mining),
                }, 6f, 2, new Dictionary<string, int>());
            AccessDesignationPlan generatedPlan =
                AccessPathMaterializer.Materialize(
                    generatedWorkspace, generatedResult);
            if (!generatedPlan.IsValid || generatedPlan.Designations.Count != 1
                || generatedPlan.Designations[0].Origin != generatedOrigin
                || generatedPlan.Designations[0].Mode != AccessSearchMode.Flat
                || generatedPlan.HandoffOperation != AccessHandoffOperation.Mining)
            { failure = "synthetic generated-path materialization fixture failed"; return false; }

            Tile2i turnStart = new Tile2i(4, 12);
            var turnGroundHeights = new Dictionary<Tile2i, int>(groundHeights)
            {
                // Give every generated leg genuine cut work so this fixture
                // continues to exercise shared-corner materialization. Exact-
                // terrain legs are intentionally omitted as no-ops.
                [new Tile2i(5, 9)] = 2,
                [new Tile2i(5, 5)] = 2,
                [new Tile2i(9, 5)] = 2,
            };
            var turnFixture = new AccessSearchSnapshot(
                new Tile2i(0, 0), new Tile2i(20, 20), new Tile2i(18, 18),
                -2, 2, true, false, false, 1f, 1f,
                turnGroundHeights,
                terrainCenters,
                new Dictionary<Tile2i, AccessHeightProfile> { [turnStart] = flat },
                new[] { turnStart },
                new[] { fixtureGoal },
                new[] { fixtureGoal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            var turnResult = new AccessSearchResult(true, string.Empty, turnStart,
                new AccessSearchNode[]
                {
                    new AccessSearchNode(new Tile2i(4, 8), 0, AccessSearchMode.Flat),
                    new AccessSearchNode(new Tile2i(4, 4), 0, AccessSearchMode.Flat),
                    new AccessSearchNode(new Tile2i(8, 4), 0, AccessSearchMode.Flat),
                    new AccessSearchNode(fixtureGoal, 0, AccessSearchMode.Ground),
                }, 14f, 4, new Dictionary<string, int>());
            AccessDesignationPlan turnPlan = AccessPathMaterializer.Materialize(
                new AccessSearchWorkspace(
                    turnFixture, EmptyAccessSearchEvaluator.Instance),
                turnResult);
            if (!turnPlan.IsValid || turnPlan.Designations.Count != 3)
            { failure = "legal diagonal self-contact at flat turn should materialize"; return false; }

            var repeatedOriginPath = new AccessSearchNode[]
            {
                new AccessSearchNode(new Tile2i(4, 8), 0, AccessSearchMode.Flat),
                new AccessSearchNode(new Tile2i(4, 4), 0, AccessSearchMode.Flat),
                new AccessSearchNode(new Tile2i(4, 8), 0, AccessSearchMode.Flat),
                new AccessSearchNode(fixtureGoal, 0, AccessSearchMode.Ground),
            };
            if (ValidateGeneratedPath(repeatedOriginPath, turnFixture, out string repeatedOriginReason)
                || !repeatedOriginReason.StartsWith("FinalOriginRevisit@", StringComparison.Ordinal))
            { failure = "a V path must never revisit an origin, even with the same profile"; return false; }
            var adjacentSelfContactPath = new AccessSearchNode[]
            {
                new AccessSearchNode(new Tile2i(4, 8), 0, AccessSearchMode.Flat),
                new AccessSearchNode(new Tile2i(4, 4), 0, AccessSearchMode.Flat),
                new AccessSearchNode(new Tile2i(8, 4), 0, AccessSearchMode.Flat),
                new AccessSearchNode(new Tile2i(8, 8), 0, AccessSearchMode.Flat),
                new AccessSearchNode(fixtureGoal, 0, AccessSearchMode.Ground),
            };
            if (ValidateGeneratedPath(
                    adjacentSelfContactPath, turnFixture,
                    out string adjacentSelfContactReason)
                || !adjacentSelfContactReason.StartsWith(
                    "FinalAdjacentSelfContact@", StringComparison.Ordinal))
            { failure = "a V path must reject nonlocal cardinal edge contact during final replay"; return false; }

            failure = string.Empty;
            return true;
        }

        private static AccessSearchResult FindFixturePath(
            AccessSearchSnapshot snapshot,
            IReadOnlyList<Tile2i> clusterOrigins,
            Func<AccessSearchResult, string?>? rejectGoal = null)
        {
            // These pre-worker transition fixtures intentionally exercise the
            // legacy geometric fallback. Production snapshots use the
            // snapshot-owned evaluator; its clearance-aware seam is covered
            // by the architecture fixtures instead.
            var workspace = new AccessSearchWorkspace(
                snapshot, EmptyAccessSearchEvaluator.Instance);
            AccessPathSearchSession session = CreateSession(
                workspace,
                snapshot,
                clusterOrigins,
                rejectGoal,
                fixedGoalOrigins: null,
                includeGroundGoals: true,
                useAStarHeuristic: true,
                maxCostLimit: float.MaxValue);
            while (!session.IsComplete)
                session.Step(int.MaxValue);
            return session.Result;
        }

        private static AccessSearchResult FindFixturePath(
            AccessPathRequest request)
            => FindPath(
                request,
                new AccessSearchWorkspace(
                    request.Snapshot, EmptyAccessSearchEvaluator.Instance));

        private static AccessPathSearchSessionBuilder CreateFixtureSessionBuilder(
            AccessPathRequest request)
            => CreateSessionBuilder(
                request,
                new AccessSearchWorkspace(
                    request.Snapshot, EmptyAccessSearchEvaluator.Instance));

        private static bool CostBreakdownsMatch(
            AccessSearchResult left,
            AccessSearchResult right)
            => Math.Abs(left.TraversalCost - right.TraversalCost) <= 0.0001f
                && Math.Abs(left.GeneratedWorkCost - right.GeneratedWorkCost) <= 0.0001f
                && Math.Abs(left.GeneratedFixedCost - right.GeneratedFixedCost) <= 0.0001f
                && Math.Abs(left.TreeCleanupCost - right.TreeCleanupCost) <= 0.0001f
                && Math.Abs(left.DenseDebrisCleanupCost - right.DenseDebrisCleanupCost) <= 0.0001f
                && Math.Abs(left.GeneratedDirectWorkCost - right.GeneratedDirectWorkCost) <= 0.0001f
                && Math.Abs(left.LeftSideRayCost - right.LeftSideRayCost) <= 0.0001f
                && Math.Abs(left.RightSideRayCost - right.RightSideRayCost) <= 0.0001f
                && Math.Abs(left.SideRayUnresolvedPenalty - right.SideRayUnresolvedPenalty) <= 0.0001f
                && left.SideRaySampleCount == right.SideRaySampleCount;

        private static bool CostBreakdownSumsToTotal(AccessSearchResult result)
            => Math.Abs(result.Cost
                - (result.TraversalCost
                    + result.GeneratedWorkCost
                    + result.GeneratedFixedCost
                    + result.TreeCleanupCost
                    + result.DenseDebrisCleanupCost)) <= 0.0001f;

        public static AccessSearchResult FindPath(
            AccessSearchSnapshot snapshot,
            IReadOnlyList<Tile2i> clusterOrigins)
            => FindPath(snapshot, clusterOrigins, null);

        public static AccessSearchResult FindPath(AccessPathRequest request)
            => FindPath(request, new AccessSearchWorkspace(request.Snapshot));

        public static AccessSearchResult FindPath(
            AccessPathRequest request, AccessSearchWorkspace workspace)
        {
            if (!ReferenceEquals(request.Snapshot, workspace.Snapshot))
                throw new ArgumentException(
                    "The search workspace must belong to the request snapshot.",
                    nameof(workspace));
            AccessPathSearchSession session = CreateSession(request, workspace);
            while (!session.IsComplete)
                session.Step(int.MaxValue);
            return session.Result;
        }

        public static AccessPathSearchSession CreateSession(AccessPathRequest request)
            => CreateSession(request, out _);

        public static AccessPathSearchSession CreateSession(
            AccessPathRequest request, AccessSearchWorkspace workspace)
        {
            if (!ReferenceEquals(request.Snapshot, workspace.Snapshot))
                throw new ArgumentException(
                    "The search workspace must belong to the request snapshot.",
                    nameof(workspace));
            return CreateSession(request, workspace, out _);
        }

        internal static AccessPathSearchSession CreateSession(
            AccessPathRequest request,
            out AccessSearchSessionBuildDiagnostics buildDiagnostics)
            => CreateSession(request, new AccessSearchWorkspace(request.Snapshot),
                out buildDiagnostics);

        internal static AccessPathSearchSession CreateSession(
            AccessPathRequest request,
            AccessSearchWorkspace workspace,
            out AccessSearchSessionBuildDiagnostics buildDiagnostics)
        {
            AccessPathSearchSessionBuilder build =
                CreateSessionBuilder(request, workspace);
            while (!build.IsComplete)
                build.Advance(int.MaxValue);
            buildDiagnostics = build.Diagnostics;
            return build.Session;
        }

        internal static AccessPathSearchSessionBuilder CreateSessionBuilder(
            AccessPathRequest request)
            => CreateSessionBuilder(request, new AccessSearchWorkspace(request.Snapshot));

        internal static AccessPathSearchSessionBuilder CreateSessionBuilder(
            AccessPathRequest request, AccessSearchWorkspace workspace)
        {
            if (!ReferenceEquals(request.Snapshot, workspace.Snapshot))
                throw new ArgumentException(
                    "The search workspace must belong to the request snapshot.",
                    nameof(workspace));
            return new AccessPathSearchSessionBuilder(request, workspace);
        }

        internal sealed class AccessPathSearchSessionBuilder
        {
            private readonly AccessPathRequest m_request;
            private readonly AccessSearchWorkspace m_workspace;
            private readonly Dictionary<int, List<Tile2i>>
                m_goalsByHeight2 = new();
            private IEnumerator<Tile2i>? m_groundGoalEnumerator;
            private IReadOnlyList<Tile2i>? m_fixedGoalOrigins;
            private int m_fixedGoalIndex;
            private HeightAwareGoalIndex.BuildSession? m_goalIndexBuild;
            private HeightAwareGoalIndex? m_prebuiltV1GoalIndex;
            private AccessPathSearchSession? m_session;

            public bool IsComplete => m_session != null;
            public AccessPathSearchSession Session => m_session
                ?? throw new InvalidOperationException(
                    "Search session preparation is not complete.");
            public AccessSearchSessionBuildDiagnostics Diagnostics { get; } =
                new AccessSearchSessionBuildDiagnostics();
            public string Phase { get; private set; } =
                "Preparing search session";

            internal AccessPathSearchSessionBuilder(
                AccessPathRequest request, AccessSearchWorkspace workspace)
            {
                m_request = request;
                m_workspace = workspace;
                if (!CanBuildV1GoalIndexIncrementally(request)) return;
                bool includeGroundGoals =
                    request.Goal.GroundTileNodes.Count > 0;
                m_groundGoalEnumerator = includeGroundGoals
                    ? request.Snapshot.GoalGroundNodes.GetEnumerator()
                    : null;
                m_fixedGoalOrigins = request.Goal.FixedProfileNodes;
                Phase = "Collecting search goals";
            }

            public int Advance(int maxWorkItems)
            {
                if (IsComplete) return 0;
                long advanceStart = AtdDiagnostics.Timestamp();
                int processed = 0;
                if (m_groundGoalEnumerator != null
                    || m_fixedGoalOrigins != null)
                {
                    long goalCollectionStart = AtdDiagnostics.Timestamp();
                    processed = CollectV1Goals(maxWorkItems);
                    Diagnostics.V1GoalCollectionMilliseconds +=
                        AtdDiagnostics.ElapsedSince(goalCollectionStart)
                        * 1000d / Stopwatch.Frequency;
                }
                else if (m_goalIndexBuild != null)
                {
                    long goalIndexStart = AtdDiagnostics.Timestamp();
                    processed = m_goalIndexBuild.Advance(maxWorkItems);
                    Diagnostics.V1GoalIndexMilliseconds +=
                        AtdDiagnostics.ElapsedSince(goalIndexStart)
                        * 1000d / Stopwatch.Frequency;
                    if (m_goalIndexBuild.IsComplete)
                    {
                        m_prebuiltV1GoalIndex = m_goalIndexBuild.Result;
                        m_goalIndexBuild = null;
                        Phase = "Finalizing search session";
                    }
                }
                else
                {
                    m_session = CreateSessionCore(
                        m_request, m_workspace, Diagnostics, m_prebuiltV1GoalIndex);
                    Phase = "Search session ready";
                    processed = 1;
                }
                Diagnostics.TotalMilliseconds +=
                    AtdDiagnostics.ElapsedSince(advanceStart)
                    * 1000d / Stopwatch.Frequency;
                return processed;
            }

            private int CollectV1Goals(int maxWorkItems)
            {
                int remaining = Math.Max(1, maxWorkItems);
                int processed = 0;
                while (m_groundGoalEnumerator != null && remaining > 0)
                {
                    if (!m_groundGoalEnumerator.MoveNext())
                    {
                        m_groundGoalEnumerator.Dispose();
                        m_groundGoalEnumerator = null;
                        break;
                    }
                    Tile2i goal = m_groundGoalEnumerator.Current;
                    if (m_request.Snapshot.TryGetGroundHeight2(
                        goal, out int height2))
                        AddV1Goal(m_goalsByHeight2, height2, goal);
                    remaining--;
                    processed++;
                }
                while (m_groundGoalEnumerator == null
                    && m_fixedGoalOrigins != null
                    && m_fixedGoalIndex < m_fixedGoalOrigins.Count
                    && remaining > 0)
                {
                    Tile2i goal =
                        m_fixedGoalOrigins[m_fixedGoalIndex++];
                    if (m_request.Snapshot.TryGetFixedProfile(
                        goal, out AccessHeightProfile profile))
                        AddV1Goal(
                            m_goalsByHeight2,
                            profile.Center2,
                            goal + new RelTile2i(2, 2));
                    remaining--;
                    processed++;
                }
                if (m_groundGoalEnumerator == null
                    && m_fixedGoalOrigins != null
                    && m_fixedGoalIndex >= m_fixedGoalOrigins.Count)
                {
                    bool includeGroundGoals =
                        m_request.Goal.GroundTileNodes.Count > 0;
                    m_fixedGoalOrigins = null;
                    m_goalIndexBuild =
                        new HeightAwareGoalIndex.BuildSession(
                            m_request.Snapshot,
                            m_goalsByHeight2,
                            includeGroundGoals);
                    Phase = "Building goal distance index";
                }
                return processed;
            }

            private static bool CanBuildV1GoalIndexIncrementally(
                AccessPathRequest request)
                => request.RequiredWidth == 1
                    && request.Snapshot.UseAStar
                    && request.Start.Kind
                        == AccessPathEndpointKind.FixedProfiles
                    && (request.Goal.Kind
                        == AccessPathEndpointKind.GroundTiles
                        || request.Goal.Kind
                            == AccessPathEndpointKind.FixedProfiles
                        || request.Goal.Kind
                            == AccessPathEndpointKind.CombinedGoals)
                    && request.Intent
                        == AccessPathIntent.ConstructAccessway;
        }

        private static AccessPathSearchSession CreateSessionCore(
            AccessPathRequest request,
            AccessSearchWorkspace workspace,
            AccessSearchSessionBuildDiagnostics buildDiagnostics,
            HeightAwareGoalIndex? prebuiltV1GoalIndex = null)
        {
            var rejections = new Dictionary<string, int>(StringComparer.Ordinal);
            var diagnostics = new AccessSearchDiagnostics();
            Tile2i start = request.Start.Nodes.Count > 0 ? request.Start.Nodes[0] : default;
            if (request.RequiredWidth == 2)
            {
                if (request.V2Endpoints == null)
                    return AccessPathSearchSession.Completed(Failed(
                        "V2FrontagesMissing", start, 0, rejections));
                if (request.V2Endpoints.Starts.Count == 0)
                    return AccessPathSearchSession.Completed(Failed(
                        "NoWidth2StartCompanion", start, 0, rejections));
                long requestEnvelopeStart = AtdDiagnostics.Timestamp();
                AccessUsefulHeightEnvelope? requestHeightEnvelope =
                    BuildRequestUsefulHeightEnvelope(
                        request.Snapshot,
                        request.Start.FixedProfileNodes.Concat(
                            request.Goal.FixedProfileNodes),
                        useV2: true);
                buildDiagnostics.RequestHeightEnvelopeMilliseconds =
                    AtdDiagnostics.ElapsedSince(requestEnvelopeStart)
                    * 1000d / Stopwatch.Frequency;
                long groundGraphStart = AtdDiagnostics.Timestamp();
                AccessV2GroundGraph v2GroundGraph =
                    BuildV2RequestGroundGraph(
                        request.Snapshot.V2GroundGraph!,
                        request.Snapshot.V2FixedNavigationGraph!,
                        new HashSet<Tile2i>(
                            request.Goal.FixedProfileNodes),
                        out HashSet<Tile2i> v2FixedGoalCenters);
                buildDiagnostics.RequestGroundGraphMilliseconds =
                    AtdDiagnostics.ElapsedSince(groundGraphStart)
                    * 1000d / Stopwatch.Frequency;
                bool useV2AStar = ShouldUseV2AStar(request, workspace);
                long potentialBuildStart = AtdDiagnostics.Timestamp();
                AccessV2PotentialField? v2Potential = useV2AStar
                    ? new AccessV2PotentialField(
                        request.BoundsMin,
                        request.BoundsMax,
                        request.Snapshot.PotentialGeneratedOrigins,
                        request.Snapshot.V2PotentialVPrimeOrigins,
                        v2GroundGraph,
                        request.Snapshot.V2FixedNavigationGraph,
                        request.Snapshot.Policy.GeneratedVFixedCost,
                        AccessV2CostModel.GetCenterSpokeCost(
                            request.Snapshot.Policy.GeneratedVFixedCost))
                    : null;
                buildDiagnostics.PotentialFieldMilliseconds =
                    AtdDiagnostics.ElapsedSince(potentialBuildStart)
                    * 1000d / Stopwatch.Frequency;
                diagnostics.V2PotentialBuildTicks = v2Potential != null
                    ? AtdDiagnostics.ElapsedSince(potentialBuildStart)
                    : 0;
                diagnostics.V2PotentialGeneratedNodes =
                    v2Potential?.GeneratedNodeCount ?? 0;
                diagnostics.V2PotentialFixedNodes =
                    v2Potential?.FixedNodeCount ?? 0;
                long v2SessionStart = AtdDiagnostics.Timestamp();
                var v2Session = new AccessV2SearchSession(
                    request.V2Endpoints,
                    request.BoundsMin,
                    request.BoundsMax,
                    (current, transition, history, connectedFixedOrigin)
                        => EvaluateV2Transition(
                            request.Snapshot, current, transition,
                            history, connectedFixedOrigin,
                            diagnostics: diagnostics),
                    request.Snapshot.Policy.MaxVisitedNodes,
                    request.MaxCostLimit,
                    request.Snapshot.V2GroundGraph != null
                        && workspace.Evaluator.HasV2WorkableHandoffEvaluator
                            ? (recent, history, requiredGroundEntry) =>
                                EvaluateV2Handoffs(
                                    request.Snapshot, workspace, recent, history,
                                    requiredGroundEntry, diagnostics)
                            : (AccessV2HandoffEvaluator?)null,
                    groundToVHandoffEvaluator:
                        request.Snapshot.V2GroundGraph != null
                            && workspace.Evaluator.HasV2WorkableHandoffEvaluator
                                ? (state, groundEntry, operation, history) =>
                                    EvaluateV2GroundToVHandoff(
                                        request.Snapshot, workspace, state, groundEntry,
                                        operation, history, diagnostics)
                                : (AccessV2GroundToVHandoffEvaluator?)null,
                    terminalTransitionEvaluator:
                        (current, transition, history, connectedFixedOrigin,
                            operation) => EvaluateV2Transition(
                            request.Snapshot, current, transition,
                                history, connectedFixedOrigin, operation,
                                diagnostics),
                    terminalSingleLaneHandoffEvaluator:
                        request.Snapshot.V2GroundGraph != null
                            && workspace.Evaluator.HasV2WorkableHandoffEvaluator
                                ? workspace.Evaluator.GetV2WorkableHandoffs
                                : (AccessV2SingleLaneHandoffEvaluator?)null,
                    terminalLaneSpanHandoffEvaluator:
                        request.Snapshot.V2GroundGraph != null
                            && workspace.Evaluator.HasV2WorkableHandoffEvaluator
                                ? workspace.Evaluator.GetV2WorkableHandoffSpans
                                : (AccessV2LaneSpanHandoffEvaluator?)null,
                    terminalCrestEvaluator:
                        request.Snapshot.V2GroundGraph != null
                            ? workspace.Evaluator.ClassifyV2TerminalCrest
                            : (AccessV2TerminalCrestEvaluator?)null,
                    terminalCenterEvaluator:
                        request.Snapshot.V2GroundGraph != null
                            ? (origin, operation, center, history, origins) =>
                                request.Snapshot.IsV2HandoffCorridorCenterPathable(
                                    origin, operation, center, history, origins)
                            : (AccessV2HandoffCenterEvaluator?)null,
                    terminalGroundEntryEvaluator:
                        request.Snapshot.V2GroundGraph != null
                            ? (center, origins, history) =>
                                request.Snapshot.IsV2HandoffGroundEntryPathable(
                                    center, origins, history)
                            : (AccessV2HandoffGroundEntryEvaluator?)null,
                    terminalProjectedCenterValidator:
                        request.Snapshot.IsProjectedV2CenterPathable,
                    terminalTransitionValidator:
                        transition => AccessV2SearchSession
                            .IsTransitionWithinUsefulHeightEnvelope(
                            requestHeightEnvelope, transition, out _),
                    heuristicEvaluator: null,
                    groundGraph: v2GroundGraph,
                    groundValidator: request.Snapshot.IsProjectedV2CenterPathable,
                    cleanupCostScale:
                        request.Snapshot.LandscapingCostDistanceScale,
                    potentialField: v2Potential,
                    groundHeightProvider: tile => request.Snapshot.TryGetGroundHeight2(
                        tile, out int height2) ? height2 : (int?)null,
                    terrainCenterHeightProvider:
                        request.Snapshot.GetTerrainCenterHeight2,
                    usefulHeightEnvelope: requestHeightEnvelope,
                    generatedOriginValidator:
                        request.Snapshot.IsGeneratedVOriginEligible,
                    diagnostics: diagnostics,
                    preciseTerrainHeightProvider: tile =>
                        request.Snapshot.TryGetPreciseTerrainHeight(
                            tile, out float height) ? height : (float?)null,
                    groundToVCenterSpokeCost:
                        AccessV2CostModel.GetCenterSpokeCost(
                            request.Snapshot.Policy.GeneratedVFixedCost),
                    fixedProfileProvider: origin =>
                        request.Snapshot.TryGetFixedProfile(
                            origin, out AccessHeightProfile fixedProfile)
                                ? fixedProfile
                                : (AccessHeightProfile?)null,
                    fixedNavigationGraph:
                        request.Snapshot.V2FixedNavigationGraph,
                    generatedVPrimeOriginValidator:
                        request.Snapshot.IsGeneratedVPrimeOriginEligible,
                    vehicleWidth: request.Snapshot.VehicleWidth,
                    corridorContains: workspace.CorridorContains,
                    globalGuide: workspace.GlobalPairGuide);
                buildDiagnostics.V2SessionMilliseconds =
                    AtdDiagnostics.ElapsedSince(v2SessionStart)
                    * 1000d / Stopwatch.Frequency;
                return new AccessPathSearchSession(
                    workspace, v2Session, start, diagnostics,
                    v2FixedGoalCenters);
            }
            if (request.RequiredWidth != 1)
                return AccessPathSearchSession.Completed(Failed("UnsupportedWidth", start, 0, rejections));
            if (request.Start.Kind != AccessPathEndpointKind.FixedProfiles)
                return AccessPathSearchSession.Completed(Failed("UnsupportedStartEndpoint", start, 0, rejections));
            if (request.Goal.Kind != AccessPathEndpointKind.GroundTiles
                && request.Goal.Kind != AccessPathEndpointKind.FixedProfiles
                && request.Goal.Kind != AccessPathEndpointKind.CombinedGoals)
                return AccessPathSearchSession.Completed(Failed("UnsupportedGoalEndpoint", start, 0, rejections));
            if (request.Intent != AccessPathIntent.ConstructAccessway)
                return AccessPathSearchSession.Completed(Failed("UnsupportedIntent", start, 0, rejections));
            HashSet<Tile2i>? fixedGoalOrigins =
                request.Goal.FixedProfileNodes.Count > 0
                    ? new HashSet<Tile2i>(request.Goal.FixedProfileNodes)
                    : null;
            bool includeGroundGoals = request.Goal.GroundTileNodes.Count > 0;
            return CreateSession(workspace, request.Snapshot, request.Start.Nodes, null, fixedGoalOrigins,
                includeGroundGoals, useAStarHeuristic: request.Snapshot.UseAStar,
                maxCostLimit: request.MaxCostLimit,
                buildDiagnostics: buildDiagnostics,
                prebuiltGoalIndex: prebuiltV1GoalIndex);
        }

        internal static AccessV2GroundGraph BuildV2RequestGroundGraph(
            AccessV2GroundGraph baseGroundGraph,
            AccessV2FixedNavigationGraph fixedNavigationGraph,
            ISet<Tile2i> fixedGoalOrigins,
            out HashSet<Tile2i> fixedGoalCenters)
        {
            fixedGoalCenters =
                fixedNavigationGraph.CollectCentersForFixedOrigins(
                    fixedGoalOrigins);
            return fixedGoalCenters.Count == 0
                ? baseGroundGraph
                : baseGroundGraph.WithAdditionalGoals(fixedGoalCenters);
        }

        private static AccessSearchResult FindPath(
            AccessSearchSnapshot snapshot,
            IReadOnlyList<Tile2i> clusterOrigins,
            Func<AccessSearchResult, string?>? rejectGoal,
            HashSet<Tile2i>? fixedGoalOrigins = null,
            bool useAStarHeuristic = true)
        {
            AccessPathSearchSession session = CreateSession(
                new AccessSearchWorkspace(snapshot), snapshot, clusterOrigins,
                rejectGoal, fixedGoalOrigins,
                includeGroundGoals: fixedGoalOrigins == null,
                useAStarHeuristic, float.MaxValue);
            while (!session.IsComplete)
                session.Step(int.MaxValue);
            return session.Result;
        }

        private static AccessPathSearchSession CreateSession(
            AccessSearchWorkspace workspace,
            AccessSearchSnapshot snapshot,
            IReadOnlyList<Tile2i> clusterOrigins,
            Func<AccessSearchResult, string?>? rejectGoal,
            HashSet<Tile2i>? fixedGoalOrigins,
            bool includeGroundGoals,
            bool useAStarHeuristic,
            float maxCostLimit,
            AccessSearchSessionBuildDiagnostics? buildDiagnostics = null,
            HeightAwareGoalIndex? prebuiltGoalIndex = null)
        {
            var rejections = new Dictionary<string, int>(StringComparer.Ordinal);
            var diagnostics = new AccessSearchDiagnostics();
            Tile2i startOrigin = SelectStart(clusterOrigins);
            if (clusterOrigins.Count == 0)
                return AccessPathSearchSession.Completed(Failed("NoStart", startOrigin, 0, rejections));
            int fixedGoalCount = fixedGoalOrigins?.Count ?? 0;
            int groundGoalCount = includeGroundGoals ? snapshot.GoalCount : 0;
            if (fixedGoalCount == 0 && groundGoalCount == 0)
                return AccessPathSearchSession.Completed(Failed("NoGoals", startOrigin, 0, rejections));
            if (!snapshot.TryGetFixedProfile(startOrigin, out AccessHeightProfile startProfile))
                return AccessPathSearchSession.Completed(Failed("NoStartProfile", startOrigin, 0, rejections));
            if (snapshot.IsProfileOceanBlocked(startOrigin, startProfile))
                return AccessPathSearchSession.Completed(Failed("OceanStartBelowMinimum", startOrigin, 0, rejections));
            long requestEnvelopeStart = AtdDiagnostics.Timestamp();
            AccessUsefulHeightEnvelope? requestHeightEnvelope =
                BuildRequestUsefulHeightEnvelope(
                    snapshot,
                    fixedGoalOrigins == null
                        ? clusterOrigins
                        : clusterOrigins.Concat(fixedGoalOrigins),
                    useV2: false);
            if (buildDiagnostics != null)
                buildDiagnostics.RequestHeightEnvelopeMilliseconds =
                    AtdDiagnostics.ElapsedSince(requestEnvelopeStart)
                    * 1000d / Stopwatch.Frequency;

            long goalIndexStart = AtdDiagnostics.Timestamp();
            HeightAwareGoalIndex goalIndex = prebuiltGoalIndex
                ?? (snapshot.UseAStar && useAStarHeuristic
                    ? HeightAwareGoalIndex.Build(
                        snapshot,
                        BuildV1GoalsByHeight(
                            snapshot,
                            fixedGoalOrigins,
                            includeGroundGoals),
                        includeGroundGoals)
                    : HeightAwareGoalIndex.Empty);
            if (buildDiagnostics != null && prebuiltGoalIndex == null)
                buildDiagnostics.V1GoalIndexMilliseconds =
                    AtdDiagnostics.ElapsedSince(goalIndexStart)
                    * 1000d / Stopwatch.Frequency;

            var distance = new Dictionary<AccessSearchNode, float>();
            var previous = new Dictionary<AccessSearchNode, AccessSearchNode>();
            var generatedHistory = new Dictionary<AccessSearchNode, GeneratedPathHistory>();
            var handoffDominance = new AccessV1HandoffDominanceCache();
            var queue = new MinQueue();
            var startNode = new AccessSearchNode(startOrigin, startProfile.Center2, AccessSearchMode.Existing);
            distance[startNode] = 0f;
            generatedHistory[startNode] = GeneratedPathHistory.Empty;
            List<AccessSearchNode>? lastRejectedGoalPath = null;
            string lastGoalRejectionReason = string.Empty;
            float lastRejectedGoalCost = 0f;

            long initialExpansionStart = AtdDiagnostics.Timestamp();
            ExpandOrigin(snapshot, workspace, requestHeightEnvelope,
                startNode, startProfile, 0f,
                distance, previous, generatedHistory, queue, rejections,
                useAStarHeuristic, goalIndex, diagnostics, handoffDominance);
            if (buildDiagnostics != null)
                buildDiagnostics.V1InitialExpansionMilliseconds =
                    AtdDiagnostics.ElapsedSince(initialExpansionStart)
                    * 1000d / Stopwatch.Frequency;

            if (queue.Count == 0)
                return AccessPathSearchSession.Completed(Failed("NoInitialSuccessor", startOrigin, 0, rejections));

            return new AccessPathSearchSession(workspace, snapshot, requestHeightEnvelope,
                startOrigin, startNode,
                fixedGoalOrigins, includeGroundGoals, rejectGoal,
                useAStarHeuristic, goalIndex, maxCostLimit,
                distance, previous, generatedHistory, queue, rejections, diagnostics, lastRejectedGoalPath,
                lastGoalRejectionReason, lastRejectedGoalCost,
                handoffDominance);
        }

        private static Dictionary<int, List<Tile2i>> BuildV1GoalsByHeight(
            AccessSearchSnapshot snapshot,
            HashSet<Tile2i>? fixedGoalOrigins,
            bool includeGroundGoals)
        {
            var goalsByHeight2 = new Dictionary<int, List<Tile2i>>();
            if (includeGroundGoals)
            {
                foreach (Tile2i goal in snapshot.GoalGroundNodes)
                    if (snapshot.TryGetGroundHeight2(goal, out int height2))
                        AddV1Goal(goalsByHeight2, height2, goal);
            }
            if (fixedGoalOrigins != null)
            {
                foreach (Tile2i goal in fixedGoalOrigins)
                {
                    if (snapshot.TryGetFixedProfile(
                        goal, out AccessHeightProfile profile))
                        AddV1Goal(
                            goalsByHeight2,
                            profile.Center2,
                            goal + new RelTile2i(2, 2));
                }
            }
            return goalsByHeight2;
        }

        private static void AddV1Goal(
            Dictionary<int, List<Tile2i>> goalsByHeight2,
            int height2,
            Tile2i goal)
        {
            if (!goalsByHeight2.TryGetValue(
                height2, out List<Tile2i> goals))
            {
                goals = new List<Tile2i>();
                goalsByHeight2.Add(height2, goals);
            }
            goals.Add(goal);
        }

        private static AccessUsefulHeightEnvelope?
            BuildRequestUsefulHeightEnvelope(
                AccessSearchSnapshot snapshot,
                IEnumerable<Tile2i> fixedEndpointOrigins,
                bool useV2)
            => snapshot.UsefulHeightEnvelope?.WithExtendedFixedEndpoints(
                snapshot.FixedProfiles, fixedEndpointOrigins, useV2);

        internal static bool ShouldUseV2AStar(AccessPathRequest request)
            => ShouldUseV2AStar(request, new AccessSearchWorkspace(request.Snapshot));

        internal static bool ShouldUseV2AStar(
            AccessPathRequest request, AccessSearchWorkspace workspace)
            => request.RequiredWidth == 2
                && request.Snapshot.UseAStar
                && request.V2Endpoints != null
                && request.Snapshot.V2GroundGraph != null
                && workspace.Evaluator.HasV2WorkableHandoffEvaluator
                && request.Snapshot.GoalCount > 0;

        public sealed class AccessPathSearchSession
        {
            private readonly AccessV2SearchSession? m_v2Session;
            private readonly HashSet<Tile2i> m_v2FixedGoalCenters;
            private readonly AccessSearchWorkspace m_workspace;
            private readonly AccessSearchSnapshot m_snapshot;
            private readonly AccessUsefulHeightEnvelope? m_usefulHeightEnvelope;
            private readonly Tile2i m_startOrigin;
            private readonly AccessSearchNode m_startNode;
            private readonly HashSet<Tile2i>? m_fixedGoalOrigins;
            private readonly bool m_includeGroundGoals;
            private readonly Func<AccessSearchResult, string?>? m_rejectGoal;
            private readonly bool m_useAStarHeuristic;
            private readonly Dictionary<AccessSearchNode, float> m_distance;
            private readonly Dictionary<AccessSearchNode, AccessSearchNode> m_previous;
            private readonly Dictionary<AccessSearchNode, GeneratedPathHistory> m_generatedHistory;
            private readonly MinQueue m_queue;
            private readonly Dictionary<string, int> m_rejections;
            private readonly AccessSearchDiagnostics m_diagnostics;
            private readonly AccessV1HandoffDominanceCache m_handoffDominance;
            private List<AccessSearchNode>? m_lastRejectedGoalPath;
            private string m_lastGoalRejectionReason;
            private float m_lastRejectedGoalCost;
            private int m_visited;
            private readonly HeightAwareGoalIndex m_goalIndex;
            private readonly float m_maxCostLimit;
            private Action<Tile2i, int, bool, int?>? m_nodeExplored;

            private bool m_isComplete;
            public bool IsComplete
            {
                get => m_v2Session?.IsComplete ?? m_isComplete;
                private set => m_isComplete = value;
            }
            public AccessSearchResult Result { get; private set; }
            internal AccessDesignationPlan? MaterializedPlan { get; private set; }
            internal double MaterializationMilliseconds { get; private set; }
            public int VisitedNodes => m_v2Session?.Visited ?? m_visited;
            public int PendingNodes => m_v2Session != null
                ? m_v2Session.Pending
                : IsComplete || m_queue == null ? 0 : m_queue.Count;
            internal string Phase => m_v2Session?.Phase ?? "Searching";
            internal Func<bool> StopGroundRepair { get; set; } = () => false;
            // Diagnostic-only hook used by the access search overlay.
            internal Action<Tile2i, int, bool, int?>? NodeExplored
            {
                get => m_nodeExplored;
                set
                {
                    m_nodeExplored = value;
                    if (m_v2Session != null)
                        m_v2Session.NodeExplored = value;
                }
            }
            internal Action<AccessV2ExpansionTrace>? ExpansionTraced
            {
                set
                {
                    if (m_v2Session != null)
                        m_v2Session.ExpansionTraced = value;
                }
            }
            internal Action<AccessV2GroundExpansionOutcomeTrace>?
                GroundExpansionOutcomeTraced
            {
                set
                {
                    if (m_v2Session != null)
                        m_v2Session.GroundExpansionOutcomeTraced = value;
                }
            }
            public Dictionary<string, int> Rejections => m_rejections;
            internal AccessSearchDiagnostics Diagnostics => m_diagnostics;
            internal IReadOnlyList<AccessV2PotentialSample> V2PotentialSamples
                => m_v2Session?.PotentialSamples
                    ?? Array.Empty<AccessV2PotentialSample>();

            internal static AccessPathSearchSession Completed(AccessSearchResult result)
                => new AccessPathSearchSession(result);

            private AccessPathSearchSession(AccessSearchResult result)
            {
                m_v2Session = null;
                m_v2FixedGoalCenters = new HashSet<Tile2i>();
                m_workspace = null!;
                m_snapshot = null!;
                m_usefulHeightEnvelope = null;
                m_startOrigin = result.StartOrigin;
                m_startNode = default;
                m_fixedGoalOrigins = null;
                m_includeGroundGoals = false;
                m_rejectGoal = null;
                m_useAStarHeuristic = false;
                m_distance = null!;
                m_previous = null!;
                m_generatedHistory = null!;
                m_queue = null!;
                m_rejections = new Dictionary<string, int>(StringComparer.Ordinal);
                m_diagnostics = result.Diagnostics.Clone();
                m_handoffDominance = null!;
                foreach (KeyValuePair<string, int> pair in result.Rejections)
                    m_rejections[pair.Key] = pair.Value;
                m_lastGoalRejectionReason = string.Empty;
                m_goalIndex = HeightAwareGoalIndex.Empty;
                m_maxCostLimit = float.MaxValue;
                Result = result;
                IsComplete = true;
            }

            internal AccessPathSearchSession(
                AccessSearchWorkspace workspace,
                AccessSearchSnapshot snapshot,
                AccessUsefulHeightEnvelope? usefulHeightEnvelope,
                Tile2i startOrigin,
                AccessSearchNode startNode,
                HashSet<Tile2i>? fixedGoalOrigins,
                bool includeGroundGoals,
                Func<AccessSearchResult, string?>? rejectGoal,
                bool useAStarHeuristic,
                HeightAwareGoalIndex goalIndex,
                float maxCostLimit,
                Dictionary<AccessSearchNode, float> distance,
                Dictionary<AccessSearchNode, AccessSearchNode> previous,
                Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
                MinQueue queue,
                Dictionary<string, int> rejections,
                AccessSearchDiagnostics diagnostics,
                List<AccessSearchNode>? lastRejectedGoalPath,
                string lastGoalRejectionReason,
                float lastRejectedGoalCost,
                AccessV1HandoffDominanceCache handoffDominance)
            {
                m_v2Session = null;
                m_v2FixedGoalCenters = new HashSet<Tile2i>();
                m_workspace = workspace;
                m_snapshot = snapshot;
                m_usefulHeightEnvelope = usefulHeightEnvelope;
                m_startOrigin = startOrigin;
                m_startNode = startNode;
                m_fixedGoalOrigins = fixedGoalOrigins;
                m_includeGroundGoals = includeGroundGoals;
                m_rejectGoal = rejectGoal;
                m_useAStarHeuristic = useAStarHeuristic;
                m_goalIndex = goalIndex;
                m_maxCostLimit = maxCostLimit;
                m_distance = distance;
                m_previous = previous;
                m_generatedHistory = generatedHistory;
                m_queue = queue;
                m_rejections = rejections;
                m_diagnostics = diagnostics;
                m_handoffDominance = handoffDominance;
                m_lastRejectedGoalPath = lastRejectedGoalPath;
                m_lastGoalRejectionReason = lastGoalRejectionReason;
                m_lastRejectedGoalCost = lastRejectedGoalCost;
                Result = Failed("SearchNotComplete", startOrigin, 0, rejections);
            }

            public int Step(int maxVisitedNodes)
                => Step(maxVisitedNodes, null);

            public int Step(
                int maxVisitedNodes,
                AccessSearchSliceBudget? sliceBudget)
            {
                if (IsComplete) return 0;
                if (m_v2Session != null)
                {
                    int visited = m_v2Session.Step(
                        maxVisitedNodes, sliceBudget);
                    if (m_v2Session.IsComplete)
                        FinishV2(m_v2Session);
                    return visited;
                }
                if (maxVisitedNodes <= 0) maxVisitedNodes = 1;

                int visitedThisStep = 0;
                while (m_queue.Count > 0
                    && m_visited < m_snapshot.Policy.MaxVisitedNodes
                    && visitedThisStep < maxVisitedNodes)
                {
                    QueueEntry entry = m_queue.Pop();
                    if (entry.Priority > m_maxCostLimit)
                    {
                        CompleteFailed("CostLimitExceeded");
                        break;
                    }
                    if (!m_distance.TryGetValue(entry.Node, out float known) || entry.PathCost > known + 0.0001f)
                    {
                        m_diagnostics.QueueStalePops++;
                        continue;
                    }

                    AccessSearchNode current = entry.Node;
                    m_visited++;
                    visitedThisStep++;
                    m_nodeExplored?.Invoke(
                        current.Position,
                        current.Height2,
                        current.IsGround,
                        m_snapshot.TryGetGroundHeight2(current.Position, out int groundHeight2)
                            ? groundHeight2
                            : (int?)null);
                    AccessReachedGoalKind reachedGoalKind =
                        m_includeGroundGoals
                        && current.IsGround
                        && m_snapshot.IsGoalGroundNode(current.Position)
                            ? AccessReachedGoalKind.TowerGround
                            : m_fixedGoalOrigins != null
                                && current.Mode == AccessSearchMode.Existing
                                && m_fixedGoalOrigins.Contains(current.Position)
                                    ? AccessReachedGoalKind.FixedNetwork
                                    : AccessReachedGoalKind.None;
                    bool isGoal = reachedGoalKind != AccessReachedGoalKind.None;
                    if (isGoal)
                    {
                        m_diagnostics.GoalPops++;
                        List<AccessSearchNode> path = Reconstruct(current, m_startNode, m_previous);
                        string goalFailure = "PlanGroundDisturbed";
                        if (!current.IsGround || !BlockedGroundFinish(current))
                        {
                            var candidate = BuildResult(
                                true, string.Empty, m_startOrigin, m_startNode, path, known,
                                m_visited, m_rejections, m_snapshot, reachedGoalKind, m_diagnostics);
                            goalFailure = ValidateGoal(ref candidate);
                            if (string.IsNullOrEmpty(goalFailure))
                            {
#if ATD_REPLAY_LAB
                                GlobalSearchProfile.Current?.Goal(m_visited, current.Position, candidate.Cost, m_maxCostLimit, string.Empty, false);
#endif
                                m_diagnostics.GoalAcceptedAtVisited = m_visited;
                                Result = candidate;
                                IsComplete = true;
                                return visitedThisStep;
                            }
                        }
#if ATD_REPLAY_LAB
                        GlobalSearchProfile.Current?.Goal(m_visited, current.Position, known, m_maxCostLimit, goalFailure, false);
#endif
                        m_diagnostics.GoalRejected++;
                        Reject(m_rejections, "Goal" + goalFailure);
                        m_lastRejectedGoalPath = path;
                        m_lastGoalRejectionReason = goalFailure;
                        m_lastRejectedGoalCost = known;
                    }

                    if (current.IsGround)
                    {
                        if (m_includeGroundGoals
                            && m_snapshot.UseAStar
                            && m_useAStarHeuristic
                            && TryBuildGroundGoalSuffix(
                                current, known,
                                out AccessSearchResult suffixCandidate))
                        {
                            string suffixFailure = ValidateGoal(ref suffixCandidate);
#if ATD_REPLAY_LAB
                            GlobalSearchProfile.Current?.Goal(m_visited, suffixCandidate.Path[suffixCandidate.Path.Count - 1].Position,
                                suffixCandidate.Cost, m_maxCostLimit, suffixFailure, true);
#endif
                            if (string.IsNullOrEmpty(suffixFailure))
                            {
                                m_diagnostics.V1GroundSuffixSuccesses++;
                                m_diagnostics.GoalAcceptedAtVisited = m_visited;
                                Result = suffixCandidate;
                                IsComplete = true;
                                return visitedThisStep;
                            }

                            m_diagnostics.GoalRejected++;
                            m_diagnostics.V1GroundSuffixFallbacks++;
                            Reject(m_rejections, "Goal" + suffixFailure);
                            m_lastRejectedGoalPath =
                                suffixCandidate.Path.ToList();
                            m_lastGoalRejectionReason = suffixFailure;
                            m_lastRejectedGoalCost = suffixCandidate.Cost;
                        }
                        long phaseStart = AtdDiagnostics.Timestamp();
                        ExpandGround(m_snapshot, m_workspace, m_usefulHeightEnvelope,
                            current, known, m_distance, m_previous, m_generatedHistory, m_queue, m_rejections,
                            m_useAStarHeuristic, m_goalIndex, m_diagnostics);
                        m_diagnostics.GroundExpansionTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                    }
                    else if (TryGetProfile(m_snapshot, current, out AccessHeightProfile currentProfile))
                    {
                        long phaseStart = AtdDiagnostics.Timestamp();
                        ExpandOrigin(m_snapshot, m_workspace, m_usefulHeightEnvelope,
                            current, currentProfile, known, m_distance, m_previous, m_generatedHistory, m_queue, m_rejections,
                            m_useAStarHeuristic, m_goalIndex, m_diagnostics,
                            m_handoffDominance);
                        m_diagnostics.OriginExpansionTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                    }
                    else
                        Reject(m_rejections, "MissingProfile");
                }

                if (!IsComplete
                    && (m_queue.Count == 0
                        || m_visited >= m_snapshot.Policy.MaxVisitedNodes))
                    CompleteFailed();

                return visitedThisStep;
            }

            private string ValidateGoal(ref AccessSearchResult candidate)
            {
                var plan = AccessPathMaterializer.Materialize(m_workspace, candidate, out var obstruction);
                // A later cut or fill can obstruct an earlier drive. Changing
                // just the destination tile will never fix that approach.
                // Keep the work and both ramp contacts, then reprice and
                // validate the entire route before offering a detour.
                if (obstruction != null && m_snapshot.GlobalOrigins != null)
                {
                    m_diagnostics.V1GroundRepairAttempts++;
                    var path = RepairGround(m_snapshot, candidate, obstruction, StopGroundRepair);
                    if (path != null && !StopGroundRepair())
                    {
                        var repaired = BuildResult(true, string.Empty, m_startOrigin, m_startNode,
                            path, candidate.Cost, m_visited, m_rejections, m_snapshot,
                            candidate.ReachedGoalKind, m_diagnostics, refinementOf: candidate);
                        if (repaired.Success && repaired.Cost <= m_maxCostLimit
                            && AccessPathMaterializer.Materialize(m_workspace, repaired).IsValid)
                        {
                            string failure = m_rejectGoal?.Invoke(repaired) ?? string.Empty;
                            if (failure.Length != 0) return failure;
                            repaired.Diagnostics.V1GroundRepairSuccesses = ++m_diagnostics.V1GroundRepairSuccesses;
                            candidate = repaired;
                            return string.Empty;
                        }
                    }
                }
                return plan.IsValid ? m_rejectGoal?.Invoke(candidate) ?? string.Empty
                    : string.IsNullOrEmpty(plan.FailureReason) ? "Materialization" : plan.FailureReason;
            }

            private bool BlockedGroundFinish(AccessSearchNode current)
            {
#if ATD_REPLAY_LAB
                if (GlobalSearchProfile.Current?.DisableEarlyRejection == true) return false;
#endif
                if (!m_workspace.RouteWork.BlocksGroundFinish(m_startNode, current, m_previous)) return false;
                m_diagnostics.V1BlockedGroundFinishes++;
                return true;
            }

            private bool TryBuildGroundGoalSuffix(
                AccessSearchNode current,
                float currentCost,
                out AccessSearchResult candidate)
            {
                candidate = null!;
                AccessV1GroundGoalDistance? field =
                    m_snapshot.V1GroundGoalDistance;
                if (field == null
                    || !field.TryGetDistance(
                        current.Position, out float remaining)
                    || remaining <= 0.0001f)
                    return false;

                // This optional shortcut only appends plain ground. Keep
                // expanding the node so alternate terrain work remains possible.
                if (BlockedGroundFinish(current)) return false;
                m_diagnostics.V1GroundSuffixAttempts++;
#if ATD_REPLAY_LAB
                using var suffixTiming = GlobalSearchProfile.Current?.Suffix.Measure();
#endif
                if (!m_generatedHistory.TryGetValue(
                        current, out GeneratedPathHistory history))
                    history = GeneratedPathHistory.Empty;
                var path = Reconstruct(current, m_startNode, m_previous);
                AccessSearchNode cursor = current;
                float cost = currentCost;
                int incomingX = 0;
                int incomingY = 0;
                if (m_previous.TryGetValue(
                        current, out AccessSearchNode parent)
                    && parent.IsGround)
                {
                    incomingX = Math.Sign(
                        current.Position.X - parent.Position.X);
                    incomingY = Math.Sign(
                        current.Position.Y - parent.Position.Y);
                }

                int maxSteps = Math.Max(1, field.ReachableNodeCount);
                for (int step = 0; step < maxSteps; step++)
                {
                    if (m_snapshot.IsGoalGroundNode(cursor.Position))
                    {
                        candidate = BuildResult(
                            true, string.Empty, m_startOrigin, m_startNode,
                            path, cost, m_visited, m_rejections, m_snapshot,
                            AccessReachedGoalKind.TowerGround, m_diagnostics);
                        return true;
                    }

                    bool advanced = false;
                    foreach (Tile2i nextTile in
                        field.EnumerateDescendingSteps(cursor.Position))
                    {
                        int dx = Math.Sign(nextTile.X - cursor.Position.X);
                        int dy = Math.Sign(nextTile.Y - cursor.Position.Y);
                        if (incomingX * dx + incomingY * dy < 0)
                            continue;
                        bool nextIsGround = m_snapshot.IsGroundNode(nextTile);
                        bool nextIsCleanup = !nextIsGround
                            && m_snapshot.CanTraverseToCleanupGround(
                                cursor.Position, nextTile);
                        if (!nextIsGround && !nextIsCleanup)
                            continue;
                        if (dx != 0 && dy != 0)
                        {
                            Tile2i sideX = new Tile2i(
                                nextTile.X, cursor.Position.Y);
                            Tile2i sideY = new Tile2i(
                                cursor.Position.X, nextTile.Y);
                            if (!m_snapshot.IsGroundNode(sideX)
                                || !m_snapshot.IsGroundNode(sideY)
                                || history.IsGroundDisturbed(sideX)
                                || history.IsGroundDisturbed(sideY))
                                continue;
                        }
                        if (history.IsGroundDisturbed(nextTile)
                            || !m_snapshot.TryGetGroundHeight2(
                                nextTile, out int height2))
                            continue;

                        var next = new AccessSearchNode(
                            nextTile, height2, AccessSearchMode.Ground);
                        float stepCost = dx != 0 && dy != 0
                            ? GroundDiagonalCost : 1f;
                        float nextCost = cost + stepCost
                            + GetCleanupEntryCost(
                                m_snapshot, cursor.Position, nextTile);
                        if (nextCost > m_maxCostLimit + 0.0001f)
                            continue;

                        path.Add(next);
                        cursor = next;
                        cost = nextCost;
                        incomingX = dx;
                        incomingY = dy;
                        m_diagnostics.V1GroundSuffixSteps++;
                        advanced = true;
                        break;
                    }

                    if (!advanced)
                    {
                        m_diagnostics.V1GroundSuffixFallbacks++;
                        return false;
                    }
                }

                m_diagnostics.V1GroundSuffixFallbacks++;
                return false;
            }

            private void FinishV2(AccessV2SearchSession session)
            {
                var route = session.Result;
                var candidate = ConvertV2Result(route);
                var snapshot = m_workspace.Snapshot;
                if (route.Success && snapshot.GlobalOrigins == null
                    && route.GeneratedProfiles.Count > 0 && route.GroundPath.Count > 0
                    && !StopGroundRepair())
                {
                    // Project the whole mine route before accepting the goal.
                    // Both sliced and worker callers reuse the checked plan.
                    var timer = Stopwatch.StartNew();
                    var plan = AccessPathMaterializer.Materialize(m_workspace, candidate, out var obstruction);
                    if (obstruction != null && !StopGroundRepair())
                    {
                        var repaired = route.RepairGroundTurns(
                            center => obstruction.BlocksGround(snapshot, center),
                            session.MaxCost, snapshot.V2GroundGraph);
                        if (repaired != null)
                        {
                            var alternative = ConvertV2Result(repaired);
                            var check = AccessPathMaterializer.Materialize(m_workspace, alternative);
                            if (check.IsValid)
                            {
                                candidate = alternative;
                                plan = check;
                            }
                            else
                                candidate = ConvertV2Result(route);
                        }
                        if (!plan.IsValid && !StopGroundRepair() && session.TryAlternateStartDirection())
                            return;
                    }
                    MaterializationMilliseconds = timer.Elapsed.TotalMilliseconds;
                    MaterializedPlan = plan;
                }
                Result = candidate;
            }

            private AccessSearchResult ConvertV2Result(
                AccessV2SearchResult v2Result)
            {
                string FormatLogDecimal(float value)
                    => value.ToString(
                        "0.##", System.Globalization.CultureInfo.InvariantCulture);

                float groundTravel = 0f;
                int vToG = 0;
                int gToV = 0;
                for (int index = 1; index < v2Result.RouteSteps.Count; index++)
                {
                    AccessV2RouteStep previous = v2Result.RouteSteps[index - 1];
                    AccessV2RouteStep current = v2Result.RouteSteps[index];
                    if (previous.IsGround && current.IsGround)
                        groundTravel += AccessV2GroundGraph.GetStepCost(
                            previous.GroundCenter!.Value,
                            current.GroundCenter!.Value);
                    else if (!previous.IsGround && current.IsGround)
                        vToG++;
                    else if (previous.IsGround && !current.IsGround)
                        gToV++;
                }

                m_rejections.Clear();
                foreach (KeyValuePair<string, int> pair in v2Result.Rejections)
                    m_rejections[pair.Key] = pair.Value;
                if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
                    m_diagnostics.V2DryRunSummary =
                    $"algorithm={(v2Result.UsedAStar ? "A*" : "Dijkstra")} " +
                    $"success={v2Result.Success} states={v2Result.States.Count} " +
                    $"generatedOrigins={v2Result.GeneratedProfiles.Count} " +
                    $"cost={FormatLogDecimal(v2Result.Cost)} visited={v2Result.Visited} " +
                    $"costs=[travel:{FormatLogDecimal(v2Result.TraversalCost)}," +
                    $"work:{FormatLogDecimal(v2Result.GeneratedWorkCost)}," +
                    $"direct:{FormatLogDecimal(v2Result.DirectWorkCost)}," +
                    $"fixed:{FormatLogDecimal(v2Result.GeneratedFixedCost)}," +
                    $"rays:{FormatLogDecimal(v2Result.ExteriorRayCost)}," +
                    $"cleanup:{FormatLogDecimal(v2Result.CleanupCost)}] " +
                    $"transitions=[straight:{v2Result.StraightTransitions}," +
                    $"strafe:{v2Result.StrafeTransitions}," +
                    $"turn:{v2Result.TurnTransitions}] " +
                    $"pending={v2Result.Pending} " +
                    $"maxHistoryOrigins={v2Result.MaxHistoryOrigins} " +
                    $"maxRayConstraints={v2Result.MaxRayConstraints} " +
                    $"ground=[states:{v2Result.GroundPath.Count}," +
                    $"travel:{FormatLogDecimal(groundTravel)}," +
                    $"v2g:{vToG},g2v:{gToV}] " +
                    $"handoffs=[evaluated:{v2Result.HandoffEvaluations}," +
                    $"quickAccepted:{v2Result.QuickHandoffAccepts}," +
                    $"generalEvaluated:{v2Result.HandoffEvaluations - v2Result.QuickHandoffAccepts}] " +
                    $"handoff={(v2Result.Handoff == null ? "none" : v2Result.Handoff.ToString())}";
                if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                    m_diagnostics.V2DryRunPath = v2Result.RouteSteps.Count > 0
                        ? string.Join(" -> ", v2Result.RouteSteps.Select(step =>
                            step.IsGround
                                ? $"G@{step.GroundCenter!.Value}"
                                : $"V@{step.State}"))
                        : string.Join(" -> ",
                            v2Result.States.Select(state => state.ToString()));
                if (!v2Result.Success)
                    return Failed(
                        v2Result.FailureReason,
                        m_startOrigin,
                        v2Result.Visited,
                        m_rejections,
                        diagnostics: m_diagnostics);

                var route = new AccessV2RouteData(
                    v2Result.States,
                    v2Result.GeneratedProfiles,
                    v2Result.Handoff,
                    v2Result.GroundPath,
                    v2Result.RouteSteps,
                    m_v2Session!.VehicleWidth,
                    m_v2FixedGoalCenters);
                Tile2i? terminalGroundCenter = v2Result.GroundPath.Count > 0
                    ? v2Result.GroundPath[v2Result.GroundPath.Count - 1]
                    : (Tile2i?)null;
                AccessReachedGoalKind reachedGoalKind =
                    terminalGroundCenter.HasValue
                    && m_v2FixedGoalCenters.Contains(
                        terminalGroundCenter.Value)
                        ? AccessReachedGoalKind.FixedNetwork
                        : AccessReachedGoalKind.TowerGround;
                return new AccessSearchResult(
                    true, string.Empty, m_startOrigin,
                    Array.Empty<AccessSearchNode>(),
                    v2Result.Cost, v2Result.Visited,
                    m_rejections,
                    v2Result.TraversalCost,
                    v2Result.GeneratedWorkCost - v2Result.GeneratedFixedCost,
                    v2Result.GeneratedFixedCost,
                    0f,
                    v2Result.CleanupCost,
                    reachedGoalKind,
                    v2Result.DirectWorkCost,
                    0f,
                    v2Result.ExteriorRayCost,
                    0f,
                    0,
                    m_diagnostics,
                    route);
            }

            private void CompleteFailed(string? reason = null)
            {
                if (m_lastRejectedGoalPath != null)
                {
                    string finalReason = reason ?? (m_visited >= m_snapshot.Policy.MaxVisitedNodes
                        ? "VisitedLimitAfterGoalRejection"
                        : m_lastGoalRejectionReason);
                    Result = new AccessSearchResult(false, finalReason, m_startOrigin, m_lastRejectedGoalPath,
                        m_lastRejectedGoalCost, m_visited, m_rejections,
                        m_lastRejectedGoalCost, 0f, 0f, 0f, 0f,
                        AccessReachedGoalKind.None, diagnostics: m_diagnostics);
                }
                else
                {
                    string finalReason = reason ?? (m_visited >= m_snapshot.Policy.MaxVisitedNodes ? "VisitedLimit" : "NoPath");
                    Result = Failed(finalReason, m_startOrigin, m_visited, m_rejections, m_diagnostics);
                }
                IsComplete = true;
            }

            internal AccessPathSearchSession(
                AccessV2SearchSession v2Session,
                Tile2i startOrigin,
                AccessSearchDiagnostics diagnostics,
                HashSet<Tile2i>? v2FixedGoalCenters = null)
                : this(new AccessSearchWorkspace(
                        new AccessSearchSnapshot(
                            Tile2i.Zero, Tile2i.Zero, Tile2i.Zero, 0, 0,
                            false, false, false, 1f, 1f,
                            new Dictionary<Tile2i, int>(),
                            new Dictionary<Tile2i, int>(),
                            new Dictionary<Tile2i, AccessHeightProfile>(),
                            Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                            Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                            Array.Empty<Tile2i>(),
                            Array.Empty<AccessDurabilityCorner>())),
                    v2Session, startOrigin, diagnostics, v2FixedGoalCenters)
            {
            }

            internal AccessPathSearchSession(
                AccessSearchWorkspace workspace,
                AccessV2SearchSession v2Session,
                Tile2i startOrigin,
                AccessSearchDiagnostics diagnostics,
                HashSet<Tile2i>? v2FixedGoalCenters = null)
            {
                m_v2Session = v2Session;
                m_v2FixedGoalCenters = v2FixedGoalCenters
                    ?? new HashSet<Tile2i>();
                m_workspace = workspace;
                m_snapshot = null!;
                m_usefulHeightEnvelope = null;
                m_startOrigin = startOrigin;
                m_startNode = default;
                m_fixedGoalOrigins = null;
                m_includeGroundGoals = false;
                m_rejectGoal = null;
                m_useAStarHeuristic = false;
                m_distance = null!;
                m_previous = null!;
                m_generatedHistory = null!;
                m_queue = null!;
                m_rejections = v2Session.LiveRejections;
                m_diagnostics = diagnostics;
                m_handoffDominance = null!;
                m_lastGoalRejectionReason = string.Empty;
                m_goalIndex = HeightAwareGoalIndex.Empty;
                m_maxCostLimit = float.MaxValue;
                Result = Failed(
                    "V2SearchNotComplete", startOrigin, 0,
                    m_rejections, diagnostics: m_diagnostics);
                if (v2Session.IsComplete)
                    Result = ConvertV2Result(v2Session.Result);
            }
        }

        private static Tile2i SelectStart(IReadOnlyList<Tile2i> origins)
        {
            if (origins.Count == 0) return default;
            long sumX = 0, sumY = 0;
            foreach (Tile2i origin in origins) { sumX += origin.X + 2; sumY += origin.Y + 2; }
            Tile2i best = origins[0];
            long bestDistance = long.MaxValue;
            foreach (Tile2i origin in origins)
            {
                long dx = Math.Abs((long)(origin.X + 2) * origins.Count - sumX);
                long dy = Math.Abs((long)(origin.Y + 2) * origins.Count - sumY);
                long candidate = dx + dy;
                if (candidate < bestDistance
                    || (candidate == bestDistance && (origin.X < best.X || (origin.X == best.X && origin.Y < best.Y))))
                { best = origin; bestDistance = candidate; }
            }
            return best;
        }

        private static void ExpandOrigin(
            AccessSearchSnapshot snapshot,
            AccessSearchWorkspace workspace,
            AccessUsefulHeightEnvelope? usefulHeightEnvelope,
            AccessSearchNode current,
            AccessHeightProfile currentProfile, float currentCost,
            Dictionary<AccessSearchNode, float> distance,
            Dictionary<AccessSearchNode, AccessSearchNode> previous,
            Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
            MinQueue queue, Dictionary<string, int> rejections,
            bool useAStarHeuristic, HeightAwareGoalIndex goalIndex,
            AccessSearchDiagnostics diagnostics,
            AccessV1HandoffDominanceCache handoffDominance)
        {
            diagnostics.OriginExpansions++;
            var handoffs = new List<AccessGroundHandoff>();
            var emittedHandoffs = new HashSet<(Tile2i Tile, AccessHandoffOperation Operation, int SpanLength)>();
            if (!generatedHistory.TryGetValue(
                    current, out GeneratedPathHistory currentHistory))
                currentHistory = GeneratedPathHistory.Empty;
            List<AccessHandoffSpanCell> recentSpanCells =
                BuildRecentStraightGeneratedSpan(
                    snapshot, current, previous,
                    GetMaxHandoffSpanLength(snapshot.VehicleWidth));
            if (previous.TryGetValue(current, out AccessSearchNode immediatePredecessor))
            {
                AccessHeightProfile predecessorProfile = !immediatePredecessor.IsGround
                    && TryGetProfile(snapshot, immediatePredecessor, out AccessHeightProfile foundPredecessorProfile)
                        ? foundPredecessorProfile
                        : currentProfile;
                AddHandoffs(GetHandoffs(snapshot, workspace, current.Position, currentProfile,
                    immediatePredecessor.Position, predecessorProfile));
            }
            else
            {
                AddHandoffs(GetInitialHandoffs(workspace, current.Position, currentProfile));
            }
            if (workspace.Evaluator.HasWorkableHandoffSpanEvaluator)
            {
                for (int spanLength = 2;
                    spanLength <= recentSpanCells.Count;
                    spanLength++)
                {
                    int start = recentSpanCells.Count - spanLength;
                    var span = recentSpanCells.GetRange(start, spanLength);
                    foreach (AccessGroundHandoff handoff in
                        workspace.Evaluator.GetWorkableHandoffSpans(span))
                    {
                        if (emittedHandoffs.Add((
                            handoff.Tile, handoff.Operation, handoff.SpanLength)))
                            handoffs.Add(handoff);
                    }
                }
            }

            bool traceFirstGeneratedHandoff = current.Mode != AccessSearchMode.Existing
                && previous.TryGetValue(current, out AccessSearchNode firstPredecessor)
                && firstPredecessor.Mode == AccessSearchMode.Existing
                && !previous.ContainsKey(firstPredecessor);
            if (traceFirstGeneratedHandoff)
                diagnostics.RecordFirstGeneratedHandoff(
                    $"origin={current.Position} mode={current.Mode} " +
                    $"profile={FormatProfile(currentProfile)} raw={handoffs.Count}");

            foreach (AccessGroundHandoff handoff in handoffs)
            {
                float handoffBaseCost = currentCost;
                if (!snapshot.TryGetGroundHeight2(handoff.Tile, out int groundHeight2))
                {
                    if (traceFirstGeneratedHandoff)
                        diagnostics.RecordFirstGeneratedHandoff(
                            $"origin={current.Position} tile={handoff.Tile} reject=NoGroundHeight");
                    continue;
                }
                if (currentHistory.IsGroundDisturbed(
                    handoff.Tile, current.Position))
                {
                    Reject(rejections, "GroundOverlapsPriorGeneratedWork");
                    if (traceFirstGeneratedHandoff)
                        diagnostics.RecordFirstGeneratedHandoff(
                            $"origin={current.Position} tile={handoff.Tile} " +
                            "reject=GroundOverlapsPriorGeneratedWork");
                    continue;
                }
                var ground = new AccessSearchNode(handoff.Tile, groundHeight2,
                    AccessSearchMode.Ground, handoff.Operation,
                    handoffSpanLength: handoff.SpanLength);
                GeneratedPathHistory? correctedHandoffHistory = null;
                if (current.Mode != AccessSearchMode.Existing
                    && handoff.Operation != AccessHandoffOperation.None)
                {
                    int spanLength = Math.Max(1, handoff.SpanLength);
                    if (recentSpanCells.Count < spanLength)
                    {
                        Reject(rejections, "HandoffSpanHistoryMissing");
                        continue;
                    }
                    List<AccessHandoffSpanCell> span = recentSpanCells.GetRange(
                        recentSpanCells.Count - spanLength, spanLength);
                    var correctedRays = new List<IReadOnlyList<Tile2i>>(spanLength);
                    float handoffCostDelta = 0f;
                    bool spanRejected = false;
                    AccessSearchNode spanStartNode = current;
                    for (int back = 1; back < spanLength; back++)
                    {
                        if (!previous.TryGetValue(
                                spanStartNode, out AccessSearchNode priorSpanNode))
                        {
                            spanRejected = true;
                            break;
                        }
                        spanStartNode = priorSpanNode;
                    }
                    if (spanRejected)
                    {
                        Reject(rejections, "HandoffSpanHistoryMissing");
                        continue;
                    }
                    for (int spanIndex = 0; spanIndex < span.Count; spanIndex++)
                    {
                        AccessHandoffSpanCell cell = span[spanIndex];
                        float correctedEntryCost = CalculateGeneratedEntryCost(
                            snapshot, cell.Origin, cell.Profile,
                            cell.EntryDirection, handoff.Operation,
                            out AccessLandscapingCost correctedLandscapingCost,
                            out _, out string correctedRejection, diagnostics);
                        if (!string.IsNullOrEmpty(correctedRejection))
                        {
                            Reject(rejections, correctedRejection);
                            spanRejected = true;
                            break;
                        }
                        float levelingEntryCost = CalculateGeneratedEntryCost(
                            snapshot, cell.Origin, cell.Profile,
                            cell.EntryDirection, AccessHandoffOperation.Leveling,
                            out _, out _, out _, diagnostics);
                        float correctedPropCost = CalculateGeneratedPropCleanupCost(
                            snapshot, cell.Origin, cell.Profile, handoff.Operation,
                            out string correctedPropRejection, out _, out _);
                        if (!string.IsNullOrEmpty(correctedPropRejection))
                        {
                            Reject(rejections, correctedPropRejection);
                            spanRejected = true;
                            break;
                        }
                        float levelingPropCost = CalculateGeneratedPropCleanupCost(
                            snapshot, cell.Origin, cell.Profile,
                            AccessHandoffOperation.Leveling, out _, out _, out _);
                        // The queued V state has already paid its provisional
                        // leveling cost.  Never refund that cost here: a negative
                        // terminal edge would invalidate Dijkstra/A* ordering.
                        // Charge only any additional operation-specific work.
                        handoffCostDelta += Math.Max(0f,
                            correctedEntryCost - levelingEntryCost
                            + correctedPropCost - levelingPropCost);
                        IReadOnlyList<Tile2i> correctedDisturbedTiles =
                            correctedLandscapingCost.DisturbedRayTiles;
                        if (spanIndex == 0
                            && previous.TryGetValue(
                                spanStartNode, out AccessSearchNode turnPredecessor)
                            && !turnPredecessor.IsGround
                            && TryGetProfile(snapshot, turnPredecessor,
                                out AccessHeightProfile turnPredecessorProfile))
                        {
                            AccessSideRayResult turnOuterRay = ScoreTurnOuterCorner(
                                snapshot,
                                turnPredecessor.Position,
                                turnPredecessorProfile,
                                turnPredecessor.EntryDirection,
                                cell.EntryDirection,
                                GetGeneratedWorkOperation(
                                    turnPredecessor.HandoffOperation),
                                diagnostics,
                                null,
                                out Tile2i turnCorner,
                                out Tile2i turnDirection);
                            correctedDisturbedTiles = MergeDisturbedRayTiles(
                                correctedDisturbedTiles,
                                turnCorner,
                                turnDirection,
                                turnOuterRay.DisturbedDistance,
                                snapshot.VehicleClearanceRadius);
                        }
                        correctedRays.Add(correctedDisturbedTiles);
                    }
                    if (spanRejected)
                        continue;
                    if (!currentHistory.TryReplaceLatestGeneratedSpan(
                            span, correctedRays, handoff.EscapeTiles,
                            out correctedHandoffHistory))
                    {
                        Reject(rejections, "HandoffSpanHistoryMismatch");
                        continue;
                    }
                    if (correctedHandoffHistory.IsGroundDisturbed(handoff.Tile))
                    {
                        Reject(rejections, "HandoffOverlapsFinalizedGeneratedWork");
                        continue;
                    }
                    handoffBaseCost += handoffCostDelta;
                }
                float handoffCleanupCost = GetCleanupEntryCost(
                    snapshot, current.Position, handoff.Tile);
                float finalHandoffCost = handoffBaseCost
                    + Manhattan(current.CostPosition, handoff.Tile)
                    + handoffCleanupCost;
                if (previous.TryGetValue(
                        current, out AccessSearchNode dominanceParent)
                    && !dominanceParent.IsGround
                    && handoffDominance.IsDominated(
                        dominanceParent, current, handoff,
                        finalHandoffCost))
                {
                    diagnostics.V1HandoffDominancePrunes++;
                    continue;
                }
                if (traceFirstGeneratedHandoff)
                    diagnostics.RecordFirstGeneratedHandoff(
                        $"origin={current.Position} tile={handoff.Tile} " +
                        $"operation={handoff.Operation} span={handoff.SpanLength} " +
                        $"acceptedCost={finalHandoffCost.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}");
                Relax(snapshot, current, ground,
                    finalHandoffCost,
                    distance, previous, generatedHistory, queue,
                    useAStarHeuristic, goalIndex, diagnostics,
                    nextHistoryOverride: correctedHandoffHistory);
                if (previous.TryGetValue(
                        current, out dominanceParent)
                    && !dominanceParent.IsGround
                    && handoffDominance.RecordSuccess(
                        dominanceParent, current, handoff,
                        finalHandoffCost))
                    diagnostics.V1HandoffDominanceSuccesses++;
            }

            AddForwardTerminalHandoffs();

            void AddForwardTerminalHandoffs()
            {
                int maxSpanLength = GetMaxHandoffSpanLength(snapshot.VehicleWidth);
                Tile2i direction = current.EntryDirection;
                if (maxSpanLength < 2
                    || !workspace.Evaluator.HasWorkableHandoffSpanEvaluator
                    || current.Mode == AccessSearchMode.Existing
                    || !IsOriginStep(direction))
                    return;

                var span = new List<AccessHandoffSpanCell>(maxSpanLength)
                {
                    new AccessHandoffSpanCell(
                        current.Position, currentProfile, direction)
                };
                var syntheticNodes = new List<AccessSearchNode>(maxSpanLength - 1);
                Extend(current, currentProfile, currentHistory);

                void Extend(
                    AccessSearchNode predecessorNode,
                    AccessHeightProfile predecessorProfile,
                    GeneratedPathHistory provisionalHistory)
                {
                    if (span.Count >= maxSpanLength)
                        return;

                    Tile2i nextOrigin = new Tile2i(
                        predecessorNode.Position.X + direction.X,
                        predecessorNode.Position.Y + direction.Y);
                    if (!snapshot.IsOriginInside(nextOrigin)
                        || !workspace.AllowsSingleLane(nextOrigin)
                        || snapshot.TryGetFixedProfile(nextOrigin, out _))
                        return;

                    AccessSearchMode risingMode = GetRisingMode(direction);
                    AccessSearchMode[] modes = risingMode == AccessSearchMode.Flat
                        ? new[] { AccessSearchMode.Flat }
                        : new[] { AccessSearchMode.Flat, risingMode };
                    var emittedProfiles = new HashSet<AccessHeightProfile>();
                    foreach (AccessSearchMode mode in modes)
                    {
                        if (!TrySolveSuccessor(
                                predecessorProfile, direction, mode,
                                out AccessHeightProfile nextProfile)
                            || !emittedProfiles.Add(nextProfile)
                            || !workspace.AllowsSingleLane(nextOrigin, nextProfile.Center2))
                            continue;
                        if (!workspace.IsGeneratedProfileFeasible(
                                nextOrigin, nextProfile, out string reason))
                        {
                            Reject(rejections, "ForwardHandoff" + reason);
                            continue;
                        }
                        if (!IsCompatibleWithPathHistory(
                                snapshot, nextOrigin, nextProfile, provisionalHistory,
                                predecessorNode.Position,
                                out string historyReason))
                        {
                            Reject(rejections, "ForwardHandoff" + historyReason);
                            continue;
                        }

                        var syntheticNode = new AccessSearchNode(
                            nextOrigin, nextProfile.Center2, mode,
                            entryDirection: direction);
                        span.Add(new AccessHandoffSpanCell(
                            nextOrigin, nextProfile, direction));
                        syntheticNodes.Add(syntheticNode);

                        IReadOnlyList<AccessGroundHandoff> spanHandoffs =
                            workspace.Evaluator.GetWorkableHandoffSpans(span);
                        if (spanHandoffs.Count == 0)
                            Reject(rejections, "ForwardHandoffNoWorkableExit");
                        else
                            TryEmitSpanHandoffs(spanHandoffs);

                        if (span.Count < maxSpanLength)
                        {
                            CalculateGeneratedEntryCost(
                                snapshot, nextOrigin, nextProfile, direction,
                                AccessHandoffOperation.Leveling,
                                out AccessLandscapingCost levelingLandscaping,
                                out _, out string levelingRejection, diagnostics,
                                provisionalHistory);
                            CalculateGeneratedPropCleanupCost(
                                snapshot, nextOrigin, nextProfile,
                                AccessHandoffOperation.Leveling,
                                out string propRejection, out _, out _);
                            if (!string.IsNullOrEmpty(levelingRejection))
                                Reject(rejections, "ForwardHandoff" + levelingRejection);
                            else if (!string.IsNullOrEmpty(propRejection))
                                Reject(rejections, "ForwardHandoff" + propRejection);
                            else
                            {
                                GeneratedPathHistory nextProvisionalHistory =
                                    provisionalHistory.WithGenerated(
                                        nextOrigin, nextProfile,
                                        levelingLandscaping.DisturbedRayTiles,
                                        rayHeightConstraints:
                                            levelingLandscaping.RayHeightConstraints);
                                Extend(syntheticNode, nextProfile,
                                    nextProvisionalHistory);
                            }
                        }

                        syntheticNodes.RemoveAt(syntheticNodes.Count - 1);
                        span.RemoveAt(span.Count - 1);
                    }
                }

                void TryEmitSpanHandoffs(
                    IReadOnlyList<AccessGroundHandoff> spanHandoffs)
                {
                    foreach (AccessGroundHandoff handoff in spanHandoffs)
                    {
                        if (handoff.SpanLength != span.Count
                            || !snapshot.TryGetGroundHeight2(
                                handoff.Tile, out int groundHeight2))
                            continue;
                        if (!TryBuildFinalHistory(
                                handoff, out GeneratedPathHistory finalHistory,
                                out float terminalCost,
                                out List<IReadOnlyList<Tile2i>> correctedRays))
                            continue;
                        if (finalHistory.IsGroundDisturbed(handoff.Tile))
                        {
                            Reject(rejections,
                                "ForwardHandoffOverlapsFinalizedGeneratedWork");
                            continue;
                        }

                        AccessSearchNode chainPredecessor = current;
                        float chainCost = terminalCost;
                        bool chainRejected = false;
                        for (int index = 0; index < syntheticNodes.Count; index++)
                        {
                            AccessSearchNode provisional = syntheticNodes[index];
                            var terminalNode = new AccessSearchNode(
                                provisional.Position, provisional.Height2,
                                provisional.Mode, handoff.Operation,
                                provisional.EntryDirection,
                                handoffSpanLength: span.Count);
                            float cellCost = 4f + GetCorrectedCellCost(
                                span[index + 1], handoff.Operation,
                                correctedRays[index + 1], out _);
                            chainCost += cellCost;
                            if (distance.TryGetValue(terminalNode, out float knownCost)
                                && knownCost <= chainCost + 0.0001f)
                            {
                                chainRejected = true;
                                break;
                            }
                            distance[terminalNode] = chainCost;
                            previous[terminalNode] = chainPredecessor;
                            generatedHistory[terminalNode] = finalHistory;
                            chainPredecessor = terminalNode;
                        }
                        if (chainRejected)
                            continue;

                        var ground = new AccessSearchNode(
                            handoff.Tile, groundHeight2,
                            AccessSearchMode.Ground, handoff.Operation,
                            handoffSpanLength: handoff.SpanLength);
                        float cleanupCost = GetCleanupEntryCost(
                            snapshot, chainPredecessor.Position, handoff.Tile);
                        Relax(snapshot, chainPredecessor, ground,
                            chainCost
                                + Manhattan(chainPredecessor.CostPosition,
                                    handoff.Tile)
                                + cleanupCost,
                            distance, previous, generatedHistory, queue,
                            useAStarHeuristic, goalIndex, diagnostics,
                            nextHistoryOverride: finalHistory);
                    }
                }

                bool TryBuildFinalHistory(
                    AccessGroundHandoff handoff,
                    out GeneratedPathHistory finalHistory,
                    out float terminalCost,
                    out List<IReadOnlyList<Tile2i>> correctedRays)
                {
                    correctedRays = new List<IReadOnlyList<Tile2i>>(span.Count);
                    terminalCost = currentCost;
                    finalHistory = currentHistory;
                    float currentCorrected = GetCorrectedCellCost(
                        span[0], handoff.Operation, null,
                        out IReadOnlyList<Tile2i> currentRays);
                    if (float.IsPositiveInfinity(currentCorrected))
                        return false;
                    float currentLeveling = GetCorrectedCellCost(
                        span[0], AccessHandoffOperation.Leveling, null,
                        out _);
                    if (float.IsPositiveInfinity(currentLeveling))
                        return false;
                    terminalCost += Math.Max(0f,
                        currentCorrected - currentLeveling);
                    correctedRays.Add(currentRays);

                    for (int index = 1; index < span.Count; index++)
                    {
                        float corrected = GetCorrectedCellCost(
                            span[index], handoff.Operation, null,
                            out IReadOnlyList<Tile2i> rays);
                        if (float.IsPositiveInfinity(corrected))
                            return false;
                        correctedRays.Add(rays);
                    }

                    if (!currentHistory.TryReplaceLatestGeneratedSpan(
                            new[] { span[0] },
                            new[] { correctedRays[0] },
                            handoff.EscapeTiles,
                            out finalHistory))
                    {
                        Reject(rejections, "ForwardHandoffHistoryMismatch");
                        return false;
                    }
                    for (int index = 1; index < span.Count; index++)
                        finalHistory = finalHistory.WithGenerated(
                            span[index].Origin, span[index].Profile,
                            correctedRays[index], handoff.EscapeTiles);
                    return true;
                }

                float GetCorrectedCellCost(
                    AccessHandoffSpanCell cell,
                    AccessHandoffOperation operation,
                    IReadOnlyList<Tile2i>? knownRays,
                    out IReadOnlyList<Tile2i> rays)
                {
                    float entryCost = CalculateGeneratedEntryCost(
                        snapshot, cell.Origin, cell.Profile,
                        cell.EntryDirection, operation,
                        out AccessLandscapingCost landscaping,
                        out _, out string entryRejection, diagnostics);
                    if (!string.IsNullOrEmpty(entryRejection))
                    {
                        Reject(rejections, "ForwardHandoff" + entryRejection);
                        rays = Array.Empty<Tile2i>();
                        return float.PositiveInfinity;
                    }
                    float propCost = CalculateGeneratedPropCleanupCost(
                        snapshot, cell.Origin, cell.Profile, operation,
                        out string propRejection, out _, out _);
                    if (!string.IsNullOrEmpty(propRejection))
                    {
                        Reject(rejections, "ForwardHandoff" + propRejection);
                        rays = Array.Empty<Tile2i>();
                        return float.PositiveInfinity;
                    }
                    rays = knownRays ?? landscaping.DisturbedRayTiles;
                    return entryCost + propCost;
                }
            }

            void AddHandoffs(IEnumerable<AccessGroundHandoff> candidates)
            {
                foreach (AccessGroundHandoff handoff in candidates)
                {
                    if (emittedHandoffs.Add((
                        handoff.Tile, handoff.Operation, handoff.SpanLength)))
                        handoffs.Add(handoff);
                }
            }

            foreach (Tile2i direction in s_originDirections)
            {
                diagnostics.OriginNeighborChecks++;
                Tile2i nextOrigin = new Tile2i(current.Position.X + direction.X, current.Position.Y + direction.Y);
                if (previous.TryGetValue(current, out AccessSearchNode groundPredecessor)
                    && groundPredecessor.IsGround
                    && current.HandoffOperation != AccessHandoffOperation.None
                    && !IsGroundToGeneratedContinuation(
                        snapshot, workspace, current.Position, currentProfile,
                        groundPredecessor.Position, current.HandoffOperation, nextOrigin))
                {
                    Reject(rejections, "GToVHandoffDirection");
                    continue;
                }
                if (previous.TryGetValue(current, out AccessSearchNode parent)
                    && !parent.IsGround
                    && parent.Position == nextOrigin)
                {
                    Reject(rejections, "OriginRevisit");
                    continue;
                }
                AddOriginSuccessors(snapshot, workspace, usefulHeightEnvelope,
                    current.Position, currentProfile, nextOrigin, direction,
                    current, true, currentCost, distance, previous, generatedHistory, queue, rejections, useAStarHeuristic,
                    goalIndex, diagnostics, !previous.ContainsKey(current));
            }
        }

        private static void AddOriginSuccessors(
            AccessSearchSnapshot snapshot,
            AccessSearchWorkspace workspace,
            AccessUsefulHeightEnvelope? usefulHeightEnvelope,
            Tile2i currentOrigin, AccessHeightProfile currentProfile, Tile2i nextOrigin, Tile2i direction,
            AccessSearchNode current, bool hasCurrent, float baseCost,
            Dictionary<AccessSearchNode, float> distance,
            Dictionary<AccessSearchNode, AccessSearchNode> previous,
            Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
            MinQueue queue, Dictionary<string, int> rejections,
            bool useAStarHeuristic, HeightAwareGoalIndex goalIndex,
            AccessSearchDiagnostics diagnostics,
            bool traceStartSuccessors)
        {
            void Trace(AccessSearchMode mode, AccessHeightProfile? profile, string outcome)
            {
                if (!traceStartSuccessors
                    || !AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace)) return;
                diagnostics.RecordStartSuccessor(
                    $"from={currentOrigin} start={FormatProfile(currentProfile)} " +
                    $"direction={direction} next={nextOrigin} mode={mode} " +
                    $"profile={(profile.HasValue ? FormatProfile(profile.Value) : "none")} " +
                    $"outcome={outcome}");
            }

            if (!snapshot.IsOriginInside(nextOrigin))
            {
                Reject(rejections, "HorizontalBounds");
                Trace(AccessSearchMode.Flat, null, "HorizontalBounds");
                return;
            }

            if (snapshot.TryGetFixedProfile(nextOrigin, out AccessHeightProfile fixedProfile))
            {
                diagnostics.FixedProfileSuccessorChecks++;
                if (snapshot.IsProfileOceanBlocked(nextOrigin, fixedProfile))
                {
                    Reject(rejections, "OceanBelowMinimum");
                    Trace(AccessSearchMode.Existing, fixedProfile, "OceanBelowMinimum");
                    return;
                }
                if (!EdgesMatch(currentProfile, fixedProfile, direction))
                {
                    Reject(rejections, "FixedEdgeMismatch");
                    Trace(AccessSearchMode.Existing, fixedProfile, "FixedEdgeMismatch");
                    return;
                }
                var existing = new AccessSearchNode(nextOrigin, fixedProfile.Center2, AccessSearchMode.Existing);
                diagnostics.FixedProfileRelaxations++;
                Trace(AccessSearchMode.Existing, fixedProfile, "RelaxedFixed");
                Relax(snapshot, current, existing, baseCost + 4f, distance, previous, generatedHistory, queue, useAStarHeuristic,
                    goalIndex, diagnostics, hasCurrent);
                return;
            }

            if (!workspace.AllowsSingleLane(nextOrigin)) return;
            foreach (AccessSearchMode mode in s_vModes)
            {
                diagnostics.GeneratedModeAttempts++;
                if (!TrySolveSuccessor(currentProfile, direction, mode, out AccessHeightProfile nextProfile))
                {
                    Reject(rejections, "EdgeProfile");
                    Trace(mode, null, "EdgeProfile");
                    continue;
                }
                if (!workspace.AllowsSingleLane(nextOrigin, nextProfile.Center2)) continue;
                if (!IsGeneratedCenterWithinUsefulHeightEnvelope(
                        usefulHeightEnvelope, nextOrigin, nextProfile, diagnostics,
                        out string heightEnvelopeRejection))
                {
                    Reject(rejections, heightEnvelopeRejection);
                    Trace(mode, nextProfile, heightEnvelopeRejection);
                    continue;
                }
                diagnostics.GeneratedProfileFeasibleChecks++;
                long phaseStart = AtdDiagnostics.Timestamp();
                bool profileFeasible = workspace.IsGeneratedProfileFeasible(
                    nextOrigin, nextProfile, out string reason);
                diagnostics.ProfileFeasibilityTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                if (!profileFeasible)
                {
                    diagnostics.GeneratedProfileFeasibleFailures++;
                    Reject(rejections, reason);
                    Trace(mode, nextProfile, reason);
                    continue;
                }
                phaseStart = AtdDiagnostics.Timestamp();
                string historyReason = string.Empty;
                bool historyCompatible = !hasCurrent
                    || IsCompatibleWithPathHistory(
                        snapshot, nextOrigin, nextProfile, current, generatedHistory,
                        out historyReason);
                diagnostics.PathHistoryTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                if (!historyCompatible)
                {
                    diagnostics.GeneratedPathHistoryFailures++;
                    Reject(rejections, string.IsNullOrEmpty(historyReason)
                        ? "PathSelfContact" : historyReason);
                    Trace(mode, nextProfile, string.IsNullOrEmpty(historyReason)
                        ? "PathSelfContact" : historyReason);
                    continue;
                }

                var next = new AccessSearchNode(
                    nextOrigin, nextProfile.Center2, mode,
                    entryDirection: direction);
                float lowerBoundCost = baseCost + 4f;
                if (IsKnownDistanceNoWorse(distance, next, lowerBoundCost))
                {
                    Trace(mode, nextProfile, "KnownDistanceNoWorse");
                    continue;
                }
                diagnostics.SideRayCostChecks++;
                phaseStart = AtdDiagnostics.Timestamp();
                if (!generatedHistory.TryGetValue(
                        current, out GeneratedPathHistory currentRayHistory))
                    currentRayHistory = GeneratedPathHistory.Empty;
                float generatedEntryCost = CalculateGeneratedEntryCost(
                    snapshot, nextOrigin, nextProfile,
                    direction, AccessHandoffOperation.Leveling,
                    out AccessLandscapingCost landscapingCost, out _, out string sideRayRejection,
                    diagnostics, currentRayHistory);
                diagnostics.SideRayCostTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                diagnostics.SideRayCostSamples += landscapingCost.RaySampleCount;
                if (!string.IsNullOrEmpty(sideRayRejection))
                {
                    diagnostics.SideRayCostRejections++;
                    Reject(rejections, sideRayRejection);
                    Trace(mode, nextProfile, sideRayRejection);
                    continue;
                }
                phaseStart = AtdDiagnostics.Timestamp();
                AccessSideRayResult turnOuterRay = ScoreTurnOuterCorner(
                    snapshot, current.Position, currentProfile,
                    current.EntryDirection, direction,
                    GetGeneratedWorkOperation(current.HandoffOperation), diagnostics,
                    (tile, rayOperation) =>
                        currentRayHistory.HasRayAt(tile, rayOperation),
                    out Tile2i turnCorner, out Tile2i turnDirection);
                diagnostics.SideRayCostTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                diagnostics.SideRayCostSamples += turnOuterRay.SampleCount;
                if (turnOuterRay.IsFatal)
                {
                    diagnostics.SideRayCostRejections++;
                    Reject(rejections, turnOuterRay.FatalReason!);
                    Trace(mode, nextProfile, turnOuterRay.FatalReason!);
                    continue;
                }
                diagnostics.PropCleanupChecks++;
                phaseStart = AtdDiagnostics.Timestamp();
                float propCleanupCost = CalculateGeneratedPropCleanupCost(
                    snapshot, nextOrigin, nextProfile, AccessHandoffOperation.Leveling,
                    out string propCleanupRejection, out _, out _);
                diagnostics.PropCleanupTicks += AtdDiagnostics.ElapsedSince(phaseStart);
                if (!string.IsNullOrEmpty(propCleanupRejection))
                {
                    diagnostics.PropCleanupRejections++;
                    Reject(rejections, propCleanupRejection);
                    Trace(mode, nextProfile, propCleanupRejection);
                    continue;
                }
                if (propCleanupCost > 0f) diagnostics.PropCleanupHits++;
                float turnOuterCost = snapshot.LandscapingCostDistanceScale
                    * snapshot.Policy.SideRayWeight * turnOuterRay.TotalCost;
                float nextCost = baseCost + 4f + generatedEntryCost
                    + turnOuterCost + propCleanupCost;
                if (traceStartSuccessors)
                    Trace(mode, nextProfile,
                        "RelaxedCost=" + nextCost.ToString(
                            "0.##", System.Globalization.CultureInfo.InvariantCulture));
                if (IsKnownDistanceNoWorse(distance, next, nextCost)) continue;
                IReadOnlyList<AccessRayHeightConstraint> historyRayConstraints =
                    MergeRayHeightConstraints(
                        landscapingCost.RayHeightConstraints,
                        BuildRayHeightConstraints(
                            snapshot, turnCorner,
                            GetProfileCornerHeight(
                                current.Position, currentProfile, turnCorner),
                            turnDirection, turnOuterRay,
                            GetGeneratedWorkOperation(current.HandoffOperation),
                            snapshot.VehicleClearanceRadius));
                diagnostics.GeneratedRelaxations++;
                Relax(snapshot, current, next, nextCost, distance, previous, generatedHistory, queue, useAStarHeuristic,
                    goalIndex, diagnostics, hasCurrent,
                    MergeDisturbedRayTiles(
                        landscapingCost.DisturbedRayTiles,
                        turnCorner, turnDirection, turnOuterRay.DisturbedDistance,
                        snapshot.VehicleClearanceRadius),
                    historyRayConstraints);
            }
        }

        private static void ExpandGround(
            AccessSearchSnapshot snapshot,
            AccessSearchWorkspace workspace,
            AccessUsefulHeightEnvelope? usefulHeightEnvelope,
            AccessSearchNode current, float currentCost,
            Dictionary<AccessSearchNode, float> distance,
            Dictionary<AccessSearchNode, AccessSearchNode> previous,
            Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
            MinQueue queue, Dictionary<string, int> rejections,
            bool useAStarHeuristic, HeightAwareGoalIndex goalIndex,
            AccessSearchDiagnostics diagnostics)
        {
            diagnostics.GroundExpansions++;
            if (!generatedHistory.TryGetValue(
                    current, out GeneratedPathHistory currentHistory))
                currentHistory = GeneratedPathHistory.Empty;
            int incomingX = 0;
            int incomingY = 0;
            if (previous.TryGetValue(current, out AccessSearchNode groundParent)
                && groundParent.IsGround)
            {
                incomingX = Math.Sign(current.Position.X - groundParent.Position.X);
                incomingY = Math.Sign(current.Position.Y - groundParent.Position.Y);
            }
            bool currentHandoffClearsProp =
                (current.HandoffOperation == AccessHandoffOperation.Mining
                    || current.HandoffOperation == AccessHandoffOperation.Leveling)
                && snapshot.HasRemovableNonTreePropAtTile(current.Position);
            foreach (RelTile2i direction in s_tileDirections)
            {
                if (incomingX * direction.X + incomingY * direction.Y < 0)
                    continue;
                Tile2i nextTile = current.Position + direction;
                diagnostics.GroundSuccessorChecks++;
                bool nextIsGround = snapshot.IsGroundNode(nextTile);
                bool nextIsCleanup = !nextIsGround
                    && snapshot.CanTraverseToCleanupGround(
                        current.Position, nextTile, currentHandoffClearsProp);
                if (!nextIsGround && !nextIsCleanup)
                    continue;
                if (direction.X != 0 && direction.Y != 0)
                {
                    // A diagonal may only cross the corner after both cardinal
                    // corridors have independently proved clear.  Keep those
                    // intermediates ordinary ground: unlike V2's swept-center
                    // bookkeeping, V1 has no side-cleanup materialization edge.
                    Tile2i sideX = new Tile2i(nextTile.X, current.Position.Y);
                    Tile2i sideY = new Tile2i(current.Position.X, nextTile.Y);
                    if (!snapshot.IsGroundNode(sideX)
                        || !snapshot.IsGroundNode(sideY)
                        || currentHistory.IsGroundDisturbed(sideX)
                        || currentHistory.IsGroundDisturbed(sideY))
                        continue;
                }
                if (!nextIsGround) diagnostics.CleanupGroundSuccessorChecks++;
                if (!snapshot.TryGetGroundHeight2(nextTile, out int height2))
                    continue;
                if (currentHistory.IsGroundDisturbed(nextTile))
                {
                    Reject(rejections, "GroundOverlapsGeneratedWork");
                    continue;
                }
                var next = new AccessSearchNode(nextTile, height2, AccessSearchMode.Ground);
                float cleanupCost = GetCleanupEntryCost(snapshot, current.Position, nextTile);
                if (nextIsGround) diagnostics.GroundRelaxations++;
                else diagnostics.CleanupGroundRelaxations++;
                float stepCost = direction.X != 0 && direction.Y != 0
                    ? GroundDiagonalCost
                    : 1f;
                float nextCost = currentCost + stepCost + cleanupCost;
                Relax(snapshot, current, next, nextCost,
                    distance, previous, generatedHistory, queue,
                    useAStarHeuristic, goalIndex, diagnostics);
            }

            var directProfiles = new HashSet<AccessV1GroundToVProfileKey>();
            if (snapshot.TryGetPreciseTerrainHeight(
                    current.Position, out float directGroundHeight))
            {
                int directLevel = (int)Math.Round(directGroundHeight);
                if (Math.Abs(directGroundHeight - directLevel) <= 0.0001f)
                foreach (AccessV1LevelingEdgeSeed seed in
                    EnumerateV1LevelingEdgeSeeds(current.Position))
                {
                    Tile2i origin = seed.Origin;
                    if (!workspace.AllowsSingleLane(origin)) continue;
                    diagnostics.GroundToGeneratedOriginChecks++;
                    if (!snapshot.IsOriginInside(origin))
                    {
                        Reject(rejections, "HorizontalBounds");
                        continue;
                    }
                    foreach (AccessSearchMode mode in s_vModes)
                    {
                        Tile2i travel = new Tile2i(
                            -seed.OutwardDirection.X,
                            -seed.OutwardDirection.Y);
                        if (!TryProfileAtEntryLevel(
                                mode, directLevel, travel,
                                out AccessHeightProfile profile))
                            continue;
                        if (!TryGetV1DirectLevelingEdgeHandoff(
                                snapshot, origin, profile,
                                current.Position,
                                out Tile2i directEntryDirection)
                            || directEntryDirection
                                != seed.OutwardDirection)
                            continue;
                        var key = new AccessV1GroundToVProfileKey(
                            origin, profile);
                        if (!directProfiles.Add(key))
                            continue;
                        EvaluateProfile(
                            origin, mode, profile,
                            directLeveling: true,
                            directEntryDirection);
                    }
                }
            }

            foreach (Tile2i origin in
                CandidateOriginsAtGroundTile(current.Position))
            {
                // Snapshot handoffs use the two middle lanes, either on the
                // leveling edge or one tile beyond it. Other evaluators may
                // also offer interior handoffs.
                if (workspace.Evaluator is SnapshotAccessSearchEvaluator
                    && snapshot.VehicleWidth > 0
                    && !CanReachHandoffEdge(current.Position, origin))
                    continue;
                if (!workspace.AllowsSingleLane(origin)) continue;
                diagnostics.GroundToGeneratedOriginChecks++;
                if (!snapshot.IsOriginInside(origin))
                {
                    Reject(rejections, "HorizontalBounds");
                    continue;
                }
                foreach (AccessSearchMode mode in s_vModes)
                {
                    int center2 = snapshot.GetTerrainCenterHeight2(origin);
                    for (int delta = -3; delta <= 3; delta++)
                    {
                        if (!AccessHeightProfile.TryForMode(mode, center2 + delta, out AccessHeightProfile profile)) continue;
                        if (directProfiles.Contains(
                                new AccessV1GroundToVProfileKey(origin, profile)))
                            continue;
                        EvaluateProfile(
                            origin, mode, profile,
                            directLeveling: false, default);
                    }
                }
            }

            void EvaluateProfile(
                Tile2i origin,
                AccessSearchMode mode,
                AccessHeightProfile profile,
                bool directLeveling,
                Tile2i directEntryDirection)
            {
                if (!workspace.AllowsSingleLane(origin, profile.Center2)) return;
                diagnostics.GroundToGeneratedProfileAttempts++;
                if (!IsGeneratedCenterWithinUsefulHeightEnvelope(
                        usefulHeightEnvelope, origin, profile, diagnostics,
                        out string heightEnvelopeRejection))
                {
                    Reject(rejections, heightEnvelopeRejection);
                    return;
                }
                AccessHandoffOperation handoffOperation =
                    AccessHandoffOperation.None;
                Tile2i entryDirection = default;
                if (directLeveling)
                {
                    handoffOperation = AccessHandoffOperation.Leveling;
                    entryDirection = directEntryDirection;
                    var directNode = new AccessSearchNode(
                        origin, profile.Center2, mode,
                        handoffOperation, entryDirection);
                    float directLowerBound = currentCost
                        + Manhattan(current.Position, directNode.CostPosition);
                    if (IsKnownDistanceNoWorse(
                            distance, directNode, directLowerBound))
                        return;
                }
                diagnostics.GeneratedProfileFeasibleChecks++;
                long phaseStart = AtdDiagnostics.Timestamp();
                bool profileFeasible = workspace.IsGeneratedProfileFeasible(
                    origin, profile, out string reason);
                diagnostics.ProfileFeasibilityTicks +=
                    AtdDiagnostics.ElapsedSince(phaseStart);
                if (!profileFeasible)
                {
                    diagnostics.GeneratedProfileFeasibleFailures++;
                    Reject(rejections, reason);
                    return;
                }
                phaseStart = AtdDiagnostics.Timestamp();
                bool historyCompatible = IsCompatibleWithPathHistory(
                    snapshot, origin, profile, current, generatedHistory,
                    out string historyReason);
                diagnostics.PathHistoryTicks +=
                    AtdDiagnostics.ElapsedSince(phaseStart);
                if (!historyCompatible)
                {
                    diagnostics.GeneratedPathHistoryFailures++;
                    Reject(rejections, historyReason);
                    return;
                }
                if (!directLeveling)
                {
                    long handoffStart = AtdDiagnostics.Timestamp();
                    bool hasHandoff = TryGetGroundToGeneratedHandoff(
                        snapshot, workspace, origin, profile, current.Position,
                        out handoffOperation, out entryDirection);
                    diagnostics.HandoffValidationTicks +=
                        AtdDiagnostics.ElapsedSince(handoffStart);
                    if (!hasHandoff)
                    {
                        diagnostics.GroundToGeneratedHandoffFailures++;
                        return;
                    }
                }
                var next = new AccessSearchNode(
                    origin, profile.Center2, mode,
                    handoffOperation, entryDirection);
                float lowerBoundCost = currentCost
                    + Manhattan(current.Position, next.CostPosition);
                if (IsKnownDistanceNoWorse(distance, next, lowerBoundCost))
                    return;
                diagnostics.SideRayCostChecks++;
                phaseStart = AtdDiagnostics.Timestamp();
                if (!generatedHistory.TryGetValue(
                        current, out GeneratedPathHistory currentRayHistory))
                    currentRayHistory = GeneratedPathHistory.Empty;
                float generatedEntryCost = CalculateGeneratedEntryCost(
                    snapshot, origin, profile,
                    entryDirection, handoffOperation,
                    out AccessLandscapingCost landscapingCost, out _,
                    out string sideRayRejection, diagnostics,
                    currentRayHistory);
                diagnostics.SideRayCostTicks +=
                    AtdDiagnostics.ElapsedSince(phaseStart);
                diagnostics.SideRayCostSamples += landscapingCost.RaySampleCount;
                if (!string.IsNullOrEmpty(sideRayRejection))
                {
                    diagnostics.SideRayCostRejections++;
                    Reject(rejections, sideRayRejection);
                    return;
                }
                diagnostics.PropCleanupChecks++;
                phaseStart = AtdDiagnostics.Timestamp();
                float propCleanupCost = CalculateGeneratedPropCleanupCost(
                    snapshot, origin, profile,
                    GetGeneratedWorkOperation(handoffOperation),
                    out string propCleanupRejection, out _, out _);
                diagnostics.PropCleanupTicks +=
                    AtdDiagnostics.ElapsedSince(phaseStart);
                if (!string.IsNullOrEmpty(propCleanupRejection))
                {
                    diagnostics.PropCleanupRejections++;
                    Reject(rejections, propCleanupRejection);
                    return;
                }
                if (propCleanupCost > 0f) diagnostics.PropCleanupHits++;
                float cost = currentCost
                    + Manhattan(current.Position, next.CostPosition)
                    + generatedEntryCost + propCleanupCost;
                diagnostics.GeneratedRelaxations++;
                if (directLeveling)
                    diagnostics.V1GroundToVDirectLevelingAccepts++;
                Relax(snapshot, current, next, cost,
                    distance, previous, generatedHistory, queue,
                    useAStarHeuristic, goalIndex, diagnostics,
                    generatedDisturbedRayTiles:
                        landscapingCost.DisturbedRayTiles,
                    generatedRayHeightConstraints:
                        landscapingCost.RayHeightConstraints);
            }
        }

        private static bool IsCompatibleWithPathHistory(
            AccessSearchSnapshot snapshot,
            Tile2i nextOrigin,
            AccessHeightProfile nextProfile,
            AccessSearchNode current,
            Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
            out string reason)
        {
            if (!generatedHistory.TryGetValue(current, out GeneratedPathHistory history))
                history = GeneratedPathHistory.Empty;
            Tile2i? allowedEdgeNeighbor = !current.IsGround
                && current.Mode != AccessSearchMode.Existing
                    ? current.Position
                    : (Tile2i?)null;
            return IsCompatibleWithPathHistory(
                snapshot, nextOrigin, nextProfile,
                history, allowedEdgeNeighbor, out reason);
        }

        private static bool IsGeneratedCenterWithinUsefulHeightEnvelope(
            AccessUsefulHeightEnvelope? envelope,
            Tile2i origin,
            AccessHeightProfile profile,
            AccessSearchDiagnostics diagnostics,
            out string rejection)
        {
            if (envelope == null)
            {
                rejection = string.Empty;
                return true;
            }

            diagnostics.HeightEnvelopeChecks++;
            Tile2i center = origin + new RelTile2i(2, 2);
            if (!envelope.TryGetBand(center, out _, out _))
            {
                // A partial snapshot must never turn the access gate into
                // an unexpected hard rejection.
                diagnostics.HeightEnvelopeMissingSamples++;
                rejection = string.Empty;
                return true;
            }

            if (!envelope.IsV1CenterHeightUseful(
                    center, checked(profile.Center2 * 16), out rejection))
            {
                if (rejection == "HeightEnvelopeAbove")
                    diagnostics.HeightEnvelopeAboveRejections++;
                else if (rejection == "HeightEnvelopeBelow")
                    diagnostics.HeightEnvelopeBelowRejections++;
                return false;
            }

            rejection = string.Empty;
            return true;
        }

        private static bool IsCompatibleWithPathHistory(
            AccessSearchSnapshot? snapshot,
            Tile2i nextOrigin,
            AccessHeightProfile nextProfile,
            GeneratedPathHistory history,
            Tile2i? allowedEdgeNeighbor,
            out string reason)
        {
            if (history.HasContactOrUnstableBank(snapshot, nextOrigin, nextProfile,
                    allowedEdgeNeighbor, out reason)) return false;

            if (history.IsProfileBlockedByRayEnvelope(
                    snapshot, nextOrigin, nextProfile,
                    out AccessSideRayOperation blockingOperation))
            {
                reason = blockingOperation == AccessSideRayOperation.Cut
                    ? "PathRayCutCeiling"
                    : "PathRayFillFloor";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        private static AccessSearchMode GetRisingMode(Tile2i direction)
        {
            if (direction.X > 0) return AccessSearchMode.XPositive;
            if (direction.X < 0) return AccessSearchMode.XNegative;
            if (direction.Y > 0) return AccessSearchMode.YPositive;
            if (direction.Y < 0) return AccessSearchMode.YNegative;
            return AccessSearchMode.Flat;
        }

        internal readonly struct AccessV1LevelingEdgeSeed
        {
            public Tile2i Origin { get; }
            public Tile2i OutwardDirection { get; }

            public AccessV1LevelingEdgeSeed(
                Tile2i origin,
                Tile2i outwardDirection)
            {
                Origin = origin;
                OutwardDirection = outwardDirection;
            }
        }

        /// <summary>
        /// Derives both V1 cells adjacent to a canonical grid-edge ground
        /// center. Face orientation selects the side of the shared edge; the
        /// transverse center must remain in V1's middle lanes one or two.
        /// </summary>
        internal static IEnumerable<AccessV1LevelingEdgeSeed>
            EnumerateV1LevelingEdgeSeeds(Tile2i groundTile)
        {
            int x = groundTile.X & 3;
            int y = groundTile.Y & 3;

            if (x == 0 && (y == 1 || y == 2))
            {
                int originY = groundTile.Y - y;
                yield return new AccessV1LevelingEdgeSeed(
                    new Tile2i(groundTile.X, originY),
                    new Tile2i(-4, 0));
                yield return new AccessV1LevelingEdgeSeed(
                    new Tile2i(groundTile.X - 4, originY),
                    new Tile2i(4, 0));
            }
            if (y == 0 && (x == 1 || x == 2))
            {
                int originX = groundTile.X - x;
                yield return new AccessV1LevelingEdgeSeed(
                    new Tile2i(originX, groundTile.Y),
                    new Tile2i(0, -4));
                yield return new AccessV1LevelingEdgeSeed(
                    new Tile2i(originX, groundTile.Y - 4),
                    new Tile2i(0, 4));
            }
        }

        private static bool CanReachHandoffEdge(Tile2i tile, Tile2i origin)
        {
            int x = tile.X - origin.X, y = tile.Y - origin.Y;
            return (x is 1 or 2 && y is -1 or 0 or 4 or 5)
                || (y is 1 or 2 && x is -1 or 0 or 4 or 5);
        }

        private static IEnumerable<Tile2i> CandidateOriginsAtGroundTile(
            Tile2i tile)
        {
            var seen = new HashSet<Tile2i>();
            int baseX = tile.X & -4;
            int baseY = tile.Y & -4;
            Tile2i[] candidates =
            {
                new Tile2i(baseX, baseY),
                new Tile2i(baseX - 4, baseY),
                new Tile2i(baseX, baseY - 4),
                new Tile2i(baseX - 4, baseY - 4),
                new Tile2i(tile.X - 2, tile.Y - 2),
            };
            foreach (Tile2i candidate in candidates)
                if ((candidate.X & 3) == 0
                    && (candidate.Y & 3) == 0
                    && seen.Add(candidate))
                    yield return candidate;
        }

        internal readonly struct AccessV1GroundToVProfileKey :
            IEquatable<AccessV1GroundToVProfileKey>
        {
            private readonly Tile2i m_origin;
            private readonly int m_nw2;
            private readonly int m_ne2;
            private readonly int m_se2;
            private readonly int m_sw2;

            public AccessV1GroundToVProfileKey(
                Tile2i origin,
                AccessHeightProfile profile)
            {
                m_origin = origin;
                m_nw2 = profile.Nw2;
                m_ne2 = profile.Ne2;
                m_se2 = profile.Se2;
                m_sw2 = profile.Sw2;
            }

            public bool Equals(AccessV1GroundToVProfileKey other)
                => m_origin == other.m_origin
                    && m_nw2 == other.m_nw2
                    && m_ne2 == other.m_ne2
                    && m_se2 == other.m_se2
                    && m_sw2 == other.m_sw2;

            public override bool Equals(object? obj)
                => obj is AccessV1GroundToVProfileKey other
                    && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = m_origin.GetHashCode();
                    hash = (hash * 397) ^ m_nw2;
                    hash = (hash * 397) ^ m_ne2;
                    hash = (hash * 397) ^ m_se2;
                    hash = (hash * 397) ^ m_sw2;
                    return hash;
                }
            }
        }

        /// <summary>
        /// Remembers fully accepted V-to-G exits for sibling slope profiles.
        /// The geometry is part of the key: success on one exit never claims
        /// that another exit is pathable. It only suppresses a strictly more
        /// aggressive cut/fill for the same already-proved exit.
        /// </summary>
        internal sealed class AccessV1HandoffDominanceCache
        {
            private readonly Dictionary<Key, Success> m_best =
                new Dictionary<Key, Success>();

            public bool IsDominated(
                AccessSearchNode parent,
                AccessSearchNode current,
                AccessGroundHandoff handoff,
                float candidateCost)
            {
                if (!TryGetHandoffAggressionRank(
                        current.Mode, current.EntryDirection,
                        handoff.Operation, out int rank))
                    return false;
                return m_best.TryGetValue(
                        new Key(parent, current.Position, handoff),
                        out Success best)
                    && best.Rank < rank
                    && best.Cost <= candidateCost + 0.0001f;
            }

            public bool RecordSuccess(
                AccessSearchNode parent,
                AccessSearchNode current,
                AccessGroundHandoff handoff,
                float cost)
            {
                if (!TryGetHandoffAggressionRank(
                        current.Mode, current.EntryDirection,
                        handoff.Operation, out int rank))
                    return false;
                var key = new Key(parent, current.Position, handoff);
                if (m_best.TryGetValue(key, out Success best)
                    && best.Rank <= rank
                    && best.Cost <= cost + 0.0001f)
                    return false;
                m_best[key] = new Success(rank, cost);
                return true;
            }

            private readonly struct Success
            {
                public int Rank { get; }
                public float Cost { get; }

                public Success(int rank, float cost)
                {
                    Rank = rank;
                    Cost = cost;
                }
            }

            private readonly struct Key : IEquatable<Key>
            {
                private readonly AccessSearchNode m_parent;
                private readonly Tile2i m_origin;
                private readonly Tile2i m_groundEntry;
                private readonly AccessHandoffOperation m_operation;
                private readonly int m_spanLength;
                private readonly IReadOnlyList<Tile2i> m_escapeTiles;

                public Key(
                    AccessSearchNode parent,
                    Tile2i origin,
                    AccessGroundHandoff handoff)
                {
                    m_parent = parent;
                    m_origin = origin;
                    m_groundEntry = handoff.Tile;
                    m_operation = handoff.Operation;
                    m_spanLength = handoff.SpanLength;
                    m_escapeTiles = handoff.EscapeTiles;
                }

                public bool Equals(Key other)
                    => m_parent.Equals(other.m_parent)
                        && m_origin == other.m_origin
                        && m_groundEntry == other.m_groundEntry
                        && m_operation == other.m_operation
                        && m_spanLength == other.m_spanLength
                        && m_escapeTiles.SequenceEqual(other.m_escapeTiles);

                public override bool Equals(object? obj)
                    => obj is Key other && Equals(other);

                public override int GetHashCode()
                {
                    unchecked
                    {
                        int hash = m_parent.GetHashCode();
                        hash = (hash * 397) ^ m_origin.GetHashCode();
                        hash = (hash * 397) ^ m_groundEntry.GetHashCode();
                        hash = (hash * 397) ^ (int)m_operation;
                        hash = (hash * 397) ^ m_spanLength;
                        for (int index = 0; index < m_escapeTiles.Count; index++)
                            hash = (hash * 397)
                                ^ m_escapeTiles[index].GetHashCode();
                        return hash;
                    }
                }
            }
        }

        internal static bool TryGetHandoffAggressionRank(
            AccessSearchMode mode,
            Tile2i travelDirection,
            AccessHandoffOperation operation,
            out int rank)
        {
            rank = 0;
            if (operation != AccessHandoffOperation.Mining
                && operation != AccessHandoffOperation.Dumping)
                return false;
            AccessSearchMode rising = GetRisingMode(travelDirection);
            AccessSearchMode falling = GetRisingMode(new Tile2i(
                -travelDirection.X, -travelDirection.Y));
            int slopeOrder = mode == rising ? 0
                : mode == AccessSearchMode.Flat ? 1
                : mode == falling ? 2
                : -1;
            if (slopeOrder < 0)
                return false;
            rank = operation == AccessHandoffOperation.Mining
                ? slopeOrder
                : 2 - slopeOrder;
            return true;
        }

        internal static bool IsSmoothLevelHandoffFace(
            IReadOnlyList<float> groundHeights)
        {
            if (groundHeights.Count == 0)
                return false;
            const float epsilon = 0.0001f;
            float minimum = groundHeights[0];
            float maximum = groundHeights[0];
            for (int index = 1; index < groundHeights.Count; index++)
            {
                minimum = Math.Min(minimum, groundHeights[index]);
                maximum = Math.Max(maximum, groundHeights[index]);
                if (maximum - minimum > epsilon)
                    return false;
            }
            return true;
        }

        internal static bool IsLevelingHandoffHeightCompatible(
            float targetHeight,
            float groundLevel)
            => Math.Abs(targetHeight - groundLevel) <= 0.0001f;

        private static List<AccessHandoffSpanCell> BuildRecentStraightGeneratedSpan(
            AccessSearchSnapshot snapshot,
            AccessSearchNode current,
            Dictionary<AccessSearchNode, AccessSearchNode> previous,
            int maxLength)
        {
            var reversed = new List<AccessHandoffSpanCell>(Math.Max(1, maxLength));
            if (current.IsGround || current.Mode == AccessSearchMode.Existing
                || !TryGetProfile(snapshot, current, out AccessHeightProfile currentProfile))
                return reversed;

            Tile2i direction = current.EntryDirection;
            if (!IsOriginStep(direction))
                return reversed;
            AccessSearchNode cursor = current;
            AccessHeightProfile cursorProfile = currentProfile;
            while (reversed.Count < maxLength)
            {
                reversed.Add(new AccessHandoffSpanCell(
                    cursor.Position, cursorProfile, cursor.EntryDirection));
                if (!previous.TryGetValue(cursor, out AccessSearchNode parent)
                    || parent.IsGround
                    || parent.Mode == AccessSearchMode.Existing
                    || parent.EntryDirection != direction
                    || cursor.Position != new Tile2i(
                        parent.Position.X + direction.X,
                        parent.Position.Y + direction.Y)
                    || !TryGetProfile(snapshot, parent, out cursorProfile))
                    break;
                cursor = parent;
            }
            reversed.Reverse();
            return reversed;
        }

        private static bool IsOriginStep(Tile2i direction)
            => (Math.Abs(direction.X) == 4 && direction.Y == 0)
                || (Math.Abs(direction.Y) == 4 && direction.X == 0);

        internal static IEnumerable<AccessGroundHandoff> GetInitialHandoffs(
            AccessSearchWorkspace workspace, Tile2i origin, AccessHeightProfile profile)
        {
            foreach (Tile2i direction in s_originDirections)
            {
                var predecessor = new Tile2i(origin.X + direction.X, origin.Y + direction.Y);
                foreach (var handoff in GetHandoffs(workspace.Snapshot, workspace,
                    origin, profile, predecessor, profile))
                    yield return handoff;
            }
        }

        private static IEnumerable<AccessGroundHandoff> GetHandoffs(
            AccessSearchSnapshot snapshot, AccessSearchWorkspace workspace,
            Tile2i origin, AccessHeightProfile profile,
            Tile2i predecessorOrigin, AccessHeightProfile predecessorProfile)
        {
            var emitted = new HashSet<Tile2i>();
            if (workspace.Evaluator.HasWorkableHandoffEvaluator)
            {
                foreach (AccessGroundHandoff handoff in workspace.Evaluator.GetWorkableHandoffs(
                    origin, profile, predecessorOrigin, predecessorProfile))
                {
                    Tile2i corridorDirection = new Tile2i(
                        predecessorOrigin.X - origin.X,
                        predecessorOrigin.Y - origin.Y);
                    if (IsV1HandoffLaneEligible(origin, handoff.Tile, corridorDirection)
                        && emitted.Add(handoff.Tile))
                        yield return handoff;
                }
                yield break;
            }

            Tile2i center = origin + new RelTile2i(2, 2);
            Tile2i[] corners =
            {
                origin, origin + new RelTile2i(4, 0), origin + new RelTile2i(4, 4), origin + new RelTile2i(0, 4)
            };
            int[] heights = { profile.Nw2, profile.Ne2, profile.Se2, profile.Sw2 };
            bool centerMatches = MatchesGround(snapshot, center, profile.Center2)
                && snapshot.IsGroundOrCleanupNode(center);
            var matchingCorners = new bool[corners.Length];
            int matchingCornerCount = 0;
            for (int i = 0; i < corners.Length; i++)
            {
                matchingCorners[i] = MatchesGround(snapshot, corners[i], heights[i])
                    && snapshot.IsGroundOrCleanupNode(corners[i]);
                if (matchingCorners[i]) matchingCornerCount++;
            }
            if (!centerMatches && matchingCornerCount < 2) yield break;

            if (centerMatches)
            {
                if (emitted.Add(center))
                    yield return new AccessGroundHandoff(center, AccessHandoffOperation.None);
            }
            for (int i = 0; i < corners.Length; i++)
                if (matchingCorners[i])
                {
                    if (emitted.Add(corners[i]))
                        yield return new AccessGroundHandoff(corners[i], AccessHandoffOperation.None);
                }
        }

        internal static bool TryGetGroundToGeneratedHandoff(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i groundTile,
            out AccessHandoffOperation operation,
            out Tile2i entryDirection)
            => TryGetGroundToGeneratedHandoff(
                snapshot, new AccessSearchWorkspace(snapshot), origin, profile,
                groundTile, out operation, out entryDirection);

        internal static bool TryGetGroundToGeneratedHandoff(
            AccessSearchSnapshot snapshot,
            AccessSearchWorkspace workspace,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i groundTile,
            out AccessHandoffOperation operation,
            out Tile2i entryDirection)
        {
            if (TryGetV1DirectLevelingEdgeHandoff(
                    snapshot, origin, profile, groundTile,
                    out entryDirection))
            {
                operation = AccessHandoffOperation.Leveling;
                return true;
            }
            foreach (Tile2i direction in s_originDirections)
            {
                if (workspace.Evaluator.HasWorkableHandoffEvaluator
                    && !IsV1HandoffLaneEligible(origin, groundTile, direction))
                    continue;
                Tile2i connectedPredecessor = new Tile2i(
                    origin.X + direction.X, origin.Y + direction.Y);
                foreach (AccessGroundHandoff candidate in GetHandoffs(
                    snapshot, workspace, origin, profile, connectedPredecessor, profile))
                {
                    if (candidate.Tile != groundTile) continue;
                    operation = candidate.Operation;
                    entryDirection = new Tile2i(-direction.X, -direction.Y);
                    return true;
                }
            }

            operation = AccessHandoffOperation.None;
            entryDirection = default;
            return false;
        }

        internal static bool TryGetV1DirectLevelingEdgeHandoff(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i groundTile,
            out Tile2i entryDirection)
        {
            entryDirection = default;
            if (!profile.HasIntegerCorners
                || !snapshot.IsGroundOrCleanupNode(groundTile))
                return false;
            foreach (AccessV1LevelingEdgeSeed seed in
                EnumerateV1LevelingEdgeSeeds(groundTile))
            {
                if (seed.Origin != origin
                    || !TryGetPreciseIntegerLevel(
                        snapshot, groundTile, out int level))
                    continue;
                Tile2i travel = new Tile2i(
                    -seed.OutwardDirection.X,
                    -seed.OutwardDirection.Y);
                int localX = travel.X > 0 ? 0
                    : travel.X < 0 ? 4 : 2;
                int localY = travel.Y > 0 ? 0
                    : travel.Y < 0 ? 4 : 2;
                int target = checked(level * 32);
                if (profile.GetHeight2NumeratorAt(localX, localY) != target)
                    continue;
                profile.GetEdge(seed.OutwardDirection,
                    out int first2, out int second2);
                if (first2 != second2 || first2 != level * 2)
                    continue;
                entryDirection = seed.OutwardDirection;
                return true;
            }
            return false;
        }

        private static bool TryGetPreciseIntegerLevel(
            AccessSearchSnapshot snapshot,
            Tile2i groundTile,
            out int level)
        {
            level = 0;
            if (!snapshot.TryGetPreciseTerrainHeight(
                    groundTile, out float height))
                return false;
            level = (int)Math.Round(height);
            return Math.Abs(height - level) <= 0.0001f;
        }

        internal static bool TryProfileAtEntryLevel(
            AccessSearchMode mode,
            int level,
            Tile2i travelDirection,
            out AccessHeightProfile profile)
        {
            int localX = travelDirection.X > 0 ? 0
                : travelDirection.X < 0 ? 4 : 2;
            int localY = travelDirection.Y > 0 ? 0
                : travelDirection.Y < 0 ? 4 : 2;
            int target = checked(level * 32);
            for (int delta = -2; delta <= 2; delta++)
                if (AccessHeightProfile.TryForMode(
                        mode, checked(level * 2 + delta), out profile)
                    && profile.GetHeight2NumeratorAt(localX, localY)
                        == target)
                    return true;
            profile = default;
            return false;
        }

        internal static bool IsV1HandoffLaneEligible(
            Tile2i origin,
            Tile2i groundTile,
            Tile2i corridorDirection)
        {
            if (corridorDirection.X != 0)
            {
                int lane = PositiveMod4(groundTile.Y - origin.Y);
                return lane == 1 || lane == 2;
            }
            if (corridorDirection.Y != 0)
            {
                int lane = PositiveMod4(groundTile.X - origin.X);
                return lane == 1 || lane == 2;
            }
            return false;
        }

        private static int PositiveMod4(int value)
        {
            int result = value % 4;
            return result < 0 ? result + 4 : result;
        }

        private static bool ContainsHandoffTile(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i groundTile)
            => ContainsHandoffTile(
                snapshot, new AccessSearchWorkspace(snapshot), origin, profile,
                groundTile);

        private static bool ContainsHandoffTile(
            AccessSearchSnapshot snapshot,
            AccessSearchWorkspace workspace,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i groundTile)
            => TryGetGroundToGeneratedHandoff(
                snapshot, workspace, origin, profile, groundTile, out _, out _);

        internal static bool IsGroundToGeneratedContinuation(
            AccessSearchSnapshot snapshot,
            Tile2i handoffOrigin,
            AccessHeightProfile handoffProfile,
            Tile2i groundTile,
            AccessHandoffOperation operation,
            Tile2i nextGeneratedOrigin)
            => IsGroundToGeneratedContinuation(
                snapshot, new AccessSearchWorkspace(snapshot), handoffOrigin,
                handoffProfile, groundTile, operation, nextGeneratedOrigin);

        internal static bool IsGroundToGeneratedContinuation(
            AccessSearchSnapshot snapshot,
            AccessSearchWorkspace workspace,
            Tile2i handoffOrigin,
            AccessHeightProfile handoffProfile,
            Tile2i groundTile,
            AccessHandoffOperation operation,
            Tile2i nextGeneratedOrigin)
        {
            if (operation == AccessHandoffOperation.Leveling
                && TryGetV1DirectLevelingEdgeHandoff(
                    snapshot, handoffOrigin, handoffProfile, groundTile,
                    out Tile2i outwardDirection)
                && nextGeneratedOrigin == new Tile2i(
                    handoffOrigin.X - outwardDirection.X,
                    handoffOrigin.Y - outwardDirection.Y))
                return true;
            foreach (AccessGroundHandoff candidate in GetHandoffs(
                snapshot, workspace, handoffOrigin, handoffProfile,
                nextGeneratedOrigin, handoffProfile))
            {
                if (candidate.Tile == groundTile
                    && candidate.Operation == operation)
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool ContainsHandoff(AccessSearchSnapshot snapshot, Tile2i origin,
            AccessHeightProfile profile, Tile2i predecessorOrigin,
            AccessHeightProfile predecessorProfile, Tile2i tile,
            AccessHandoffOperation operation)
            => ContainsHandoff(
                snapshot, origin, new AccessSearchWorkspace(snapshot), profile,
                predecessorOrigin, predecessorProfile, tile, operation);

        internal static bool ContainsHandoff(AccessSearchSnapshot snapshot, Tile2i origin,
            AccessSearchWorkspace workspace,
            AccessHeightProfile profile, Tile2i predecessorOrigin,
            AccessHeightProfile predecessorProfile, Tile2i tile,
            AccessHandoffOperation operation)
        {
            foreach (AccessGroundHandoff candidate in GetHandoffs(
                snapshot, workspace, origin, profile, predecessorOrigin, predecessorProfile))
                if (candidate.Tile == tile && candidate.Operation == operation) return true;
            return false;
        }

        private static bool MatchesGround(AccessSearchSnapshot snapshot, Tile2i tile, int targetHeight2)
        {
            if (!snapshot.TryGetGroundHeight2(tile, out int groundHeight2)) return false;
            return targetHeight2 == groundHeight2;
        }

        private static string FormatProfile(AccessHeightProfile profile)
            => $"[{profile.Nw2},{profile.Ne2},{profile.Se2},{profile.Sw2}]";

        internal static bool TrySolveSuccessor(AccessHeightProfile current, Tile2i direction,
            AccessSearchMode mode, out AccessHeightProfile successor)
        {
            current.GetEdge(direction, out int currentFirst2, out int currentSecond2);
            int templateCenter2 = mode == AccessSearchMode.Flat ? 0 : 1;
            if (!AccessHeightProfile.TryForMode(mode, templateCenter2, out AccessHeightProfile template))
            { successor = default; return false; }
            template.GetEdge(new Tile2i(-direction.X, -direction.Y), out int templateFirst2, out int templateSecond2);
            int firstOffset2 = templateFirst2 - templateCenter2;
            int secondOffset2 = templateSecond2 - templateCenter2;
            int center2 = currentFirst2 - firstOffset2;
            if (currentSecond2 - secondOffset2 != center2
                || !AccessHeightProfile.TryForMode(mode, center2, out successor))
            { successor = default; return false; }
            return true;
        }

        private static bool IsKnownDistanceNoWorse(
            Dictionary<AccessSearchNode, float> distance,
            AccessSearchNode node,
            float lowerBoundCost)
            => distance.TryGetValue(node, out float existing)
                && existing <= lowerBoundCost + 0.0001f;

        internal static bool EdgesMatch(AccessHeightProfile current, AccessHeightProfile next, Tile2i direction)
        {
            current.GetEdge(direction, out int a, out int b);
            next.GetEdge(new Tile2i(-direction.X, -direction.Y), out int c, out int d);
            return a == c && b == d;
        }

        internal static bool TryGetProfile(AccessSearchSnapshot snapshot, AccessSearchNode node, out AccessHeightProfile profile)
        {
            if (node.Mode == AccessSearchMode.Existing)
                return snapshot.TryGetFixedProfile(node.Position, out profile);
            return AccessHeightProfile.TryForMode(node.Mode, node.Height2, out profile);
        }

        private static void Relax(AccessSearchSnapshot snapshot, AccessSearchNode current, AccessSearchNode next,
            float nextCost, Dictionary<AccessSearchNode, float> distance,
            Dictionary<AccessSearchNode, AccessSearchNode> previous,
            Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
            MinQueue queue,
            bool useAStarHeuristic, HeightAwareGoalIndex goalIndex,
            AccessSearchDiagnostics diagnostics,
            bool hasCurrent = true,
            IReadOnlyList<Tile2i>? generatedDisturbedRayTiles = null,
            IReadOnlyList<AccessRayHeightConstraint>? generatedRayHeightConstraints = null,
            GeneratedPathHistory? nextHistoryOverride = null)
        {
            if (distance.TryGetValue(next, out float existing) && existing <= nextCost + 0.0001f) return;
            diagnostics.QueueRelaxations++;
            distance[next] = nextCost;
            if (hasCurrent)
            {
                previous[next] = current;
                generatedHistory[next] = nextHistoryOverride
                    ?? BuildGeneratedHistory(
                        snapshot, current, next, generatedHistory,
                        generatedDisturbedRayTiles,
                        generatedRayHeightConstraints, diagnostics);
            }
            else
            {
                generatedHistory[next] = GeneratedPathHistory.Empty;
            }
            float heuristic = GetHeuristic(
                next, snapshot, useAStarHeuristic, goalIndex);
            queue.Push(new QueueEntry(
                next, nextCost, nextCost + heuristic, heuristic));
        }

        private static GeneratedPathHistory BuildGeneratedHistory(
            AccessSearchSnapshot snapshot,
            AccessSearchNode current,
            AccessSearchNode next,
            Dictionary<AccessSearchNode, GeneratedPathHistory> generatedHistory,
            IReadOnlyList<Tile2i>? generatedDisturbedRayTiles,
            IReadOnlyList<AccessRayHeightConstraint>? generatedRayHeightConstraints,
            AccessSearchDiagnostics diagnostics)
        {
            if (!generatedHistory.TryGetValue(current, out GeneratedPathHistory currentHistory))
                currentHistory = GeneratedPathHistory.Empty;
            if (next.IsGround || next.Mode == AccessSearchMode.Existing)
                return currentHistory;
            if (!TryGetProfile(snapshot, next, out AccessHeightProfile profile))
                return currentHistory;
            IReadOnlyList<Tile2i> disturbedRayTiles;
            IReadOnlyList<AccessRayHeightConstraint> rayHeightConstraints;
            if (generatedDisturbedRayTiles != null)
            {
                diagnostics.GeneratedHistoryCostReuses++;
                disturbedRayTiles = generatedDisturbedRayTiles;
                rayHeightConstraints = generatedRayHeightConstraints
                    ?? Array.Empty<AccessRayHeightConstraint>();
            }
            else
            {
                diagnostics.GeneratedHistoryCostRecalculations++;
                CalculateGeneratedEntryCost(
                    snapshot,
                    next.Position,
                    profile,
                    next.EntryDirection,
                    next.HandoffOperation,
                    out AccessLandscapingCost landscapingCost,
                    out _,
                    out _,
                    diagnostics,
                    currentHistory);
                disturbedRayTiles = landscapingCost.DisturbedRayTiles;
                rayHeightConstraints = landscapingCost.RayHeightConstraints;
            }
            GeneratedPathHistory nextHistory = currentHistory.WithGenerated(
                next.Position,
                profile,
                disturbedRayTiles,
                rayHeightConstraints: rayHeightConstraints);
            diagnostics.GeneratedHistoryNodesCreated++;
            if (nextHistory.Depth > diagnostics.GeneratedHistoryMaxDepth)
                diagnostics.GeneratedHistoryMaxDepth = nextHistory.Depth;
            return nextHistory;
        }

        private static float GetHeuristic(
            AccessSearchNode node,
            AccessSearchSnapshot snapshot,
            bool useAStarHeuristic,
            HeightAwareGoalIndex goalIndex)
        {
            if (!snapshot.UseAStar || !useAStarHeuristic)
                return 0f;
            return goalIndex.GetLowerBound(
                node.CostPosition, node.Height2, node.IsGround);
        }

        internal sealed class HeightAwareGoalIndex
        {
            public static readonly HeightAwareGoalIndex Empty =
                new HeightAwareGoalIndex(default, 0, 0, Array.Empty<GoalHeightBand>());

            private readonly Tile2i m_boundsMin;
            private readonly int m_width;
            private readonly int m_height;
            private readonly GoalHeightBand[] m_bands;
            private readonly AccessV1GroundGoalDistance? m_groundGoalDistance;

            private HeightAwareGoalIndex(
                Tile2i boundsMin,
                int width,
                int height,
                GoalHeightBand[] bands,
                AccessV1GroundGoalDistance? groundGoalDistance = null)
            {
                m_boundsMin = boundsMin;
                m_width = width;
                m_height = height;
                m_bands = bands;
                m_groundGoalDistance = groundGoalDistance;
            }

            public static HeightAwareGoalIndex Build(
                AccessSearchSnapshot snapshot,
                IReadOnlyDictionary<int, List<Tile2i>> goalsByHeight2,
                bool includeGroundGoals = false)
            {
                var build = new BuildSession(
                    snapshot, goalsByHeight2, includeGroundGoals);
                while (!build.IsComplete)
                    build.Advance(int.MaxValue);
                return build.Result;
            }

            internal sealed class BuildSession
            {
                private readonly AccessSearchSnapshot m_snapshot;
                private readonly bool m_includeGroundGoals;
                private readonly List<KeyValuePair<int, List<Tile2i>>> m_sources;
                private readonly List<GoalHeightBand> m_bands;
                private int m_sourceIndex;
                private AccessGoalDistanceBuildSession? m_distanceBuild;
                private HeightAwareGoalIndex? m_result;

                public bool IsComplete => m_result != null;
                public HeightAwareGoalIndex Result => m_result
                    ?? throw new InvalidOperationException(
                        "Goal index preparation is not complete.");

                public BuildSession(
                    AccessSearchSnapshot snapshot,
                    IReadOnlyDictionary<int, List<Tile2i>> goalsByHeight2,
                    bool includeGroundGoals)
                {
                    m_snapshot = snapshot;
                    m_includeGroundGoals = includeGroundGoals;
                    m_sources = goalsByHeight2
                        .Where(pair => pair.Value.Count > 0)
                        .ToList();
                    m_bands = new List<GoalHeightBand>(m_sources.Count);
                    CompleteIfFinished();
                }

                public int Advance(int maxWorkItems)
                {
                    if (IsComplete) return 0;
                    int remaining = Math.Max(1, maxWorkItems);
                    int processed = 0;
                    while (!IsComplete && remaining > 0)
                    {
                        if (m_snapshot.GlobalOrigins != null)
                        {
                            var band = m_sources[m_sourceIndex++];
                            m_bands.Add(new GoalHeightBand(band.Key, band.Value));
                            processed++;
                            remaining--;
                            CompleteIfFinished();
                            continue;
                        }
                        if (m_distanceBuild == null)
                        {
                            KeyValuePair<int, List<Tile2i>> source =
                                m_sources[m_sourceIndex];
                            m_distanceBuild =
                                new AccessGoalDistanceBuildSession(
                                    m_snapshot.GoalDistanceMin,
                                    m_snapshot.GoalDistanceMax,
                                    source.Value);
                        }
                        int advanced = m_distanceBuild.Advance(remaining);
                        if (advanced == 0 && m_distanceBuild.IsComplete)
                            advanced = 1;
                        processed += advanced;
                        remaining -= advanced;
                        if (!m_distanceBuild.IsComplete)
                            break;
                        m_bands.Add(new GoalHeightBand(
                            m_sources[m_sourceIndex].Key,
                            m_distanceBuild.Result));
                        m_distanceBuild = null;
                        m_sourceIndex++;
                        CompleteIfFinished();
                    }
                    return processed;
                }

                private void CompleteIfFinished()
                {
                    if (m_sourceIndex < m_sources.Count) return;
                    m_result = new HeightAwareGoalIndex(
                        m_snapshot.GoalDistanceMin,
                        m_snapshot.GoalDistanceWidth,
                        m_snapshot.GoalDistanceHeight,
                        m_bands.ToArray(),
                        m_includeGroundGoals
                            ? m_snapshot.V1GroundGoalDistance
                            : null);
                }
            }

            public float GetLowerBound(
                Tile2i tile, int height2, bool isGround = false)
            {
                if (isGround && m_groundGoalDistance != null
                    && m_groundGoalDistance.TryGetDistance(tile, out float groundDistance))
                    return groundDistance;
                if (m_bands.Length == 0) return 0f;
                int x = tile.X - m_boundsMin.X;
                int y = tile.Y - m_boundsMin.Y;
                if (x < 0 || x >= m_width || y < 0 || y >= m_height)
                    return 0f;

                int index = y * m_width + x;
                float best = float.PositiveInfinity;
                for (int i = 0; i < m_bands.Length; i++)
                {
                    float horizontalDistance = m_bands[i].Distance(tile, index);
                    if (horizontalDistance < 0) continue;
                    float lowerBound = Math.Max(
                        horizontalDistance,
                        Math.Abs(height2 - m_bands[i].Height2));
                    if (lowerBound < best) best = lowerBound;
                }
                return float.IsPositiveInfinity(best) ? 0f : best;
            }

            private readonly struct GoalHeightBand
            {
                public int Height2 { get; }
                private readonly float[]? m_distances;
                private readonly Tile2i m_min;
                private readonly Tile2i m_max;

                public GoalHeightBand(int height2, float[] distances)
                {
                    Height2 = height2;
                    m_distances = distances;
                    m_min = m_max = default;
                }

                // Distance to the bounding box of a height band is a lower
                // bound even for concave destinations. Storage is constant.
                public GoalHeightBand(int height2, List<Tile2i> goals)
                {
                    Height2 = height2;
                    m_distances = null;
                    m_min = new Tile2i(goals.Min(t => t.X), goals.Min(t => t.Y));
                    m_max = new Tile2i(goals.Max(t => t.X), goals.Max(t => t.Y));
                }

                public float Distance(Tile2i tile, int index)
                {
                    if (m_distances != null) return m_distances[index];
                    int dx = Math.Max(0, Math.Max(m_min.X - tile.X, tile.X - m_max.X));
                    int dy = Math.Max(0, Math.Max(m_min.Y - tile.Y, tile.Y - m_max.Y));
                    return Math.Max(dx, dy) + 0.4142135f * Math.Min(dx, dy);
                }
            }
        }

#if ATD_REPLAY_LAB
        // Sample the same single-designation work and side rays as a straight
        // V1 successor. Path-dependent conflicts remain the search's job.
        internal static float ProbeSingleLaneWork(AccessSearchSnapshot snapshot,
            Tile2i origin, Tile2i direction, int start, int rise)
        {
            var profile = direction.X != 0
                ? new AccessHeightProfile(start * 2, (start + rise) * 2,
                    (start + rise) * 2, start * 2)
                : new AccessHeightProfile(start * 2, start * 2,
                    (start + rise) * 2, (start + rise) * 2);
            if (!snapshot.IsGeneratedProfileFeasible(origin, profile, out _)) return -1f;
            float cost = CalculateGeneratedEntryCost(snapshot, origin, profile,
                direction, AccessHandoffOperation.Leveling, out _, out float fixedCost,
                out string rejection);
            if (!string.IsNullOrEmpty(rejection)) return -1f;
            float cleanup = CalculateGeneratedPropCleanupCost(snapshot, origin, profile,
                AccessHandoffOperation.Leveling, out rejection, out _, out _);
            return string.IsNullOrEmpty(rejection)
                ? (cost - fixedCost + cleanup) / snapshot.LandscapingCostDistanceScale : -1f;
        }
#endif

        private static float CalculateGeneratedEntryCost(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i entryDirection,
            AccessHandoffOperation handoffOperation,
            out AccessLandscapingCost landscapingCost,
            out float fixedCost,
            out string rejectionReason,
            AccessSearchDiagnostics? diagnostics = null,
            GeneratedPathHistory? history = null)
        {
            AccessHandoffOperation workOperation =
                handoffOperation == AccessHandoffOperation.None
                    ? AccessHandoffOperation.Leveling
                    : handoffOperation;
            float directWorkCost = EstimateDirectWorkCost(
                snapshot, origin, profile, workOperation);
            fixedCost = snapshot.Policy.GeneratedVFixedCost;
            rejectionReason = string.Empty;
            if (entryDirection == Tile2i.Zero)
            {
                landscapingCost = new AccessLandscapingCost(directWorkCost);
                return snapshot.LandscapingCostDistanceScale
                    * GetWeightedLandscapingCost(snapshot.Policy, landscapingCost)
                    + fixedCost;
            }
            if (!TryGetExitRayGeometry(
                    origin, profile, entryDirection,
                    out Tile2i leftCorner, out float leftHeight,
                    out Tile2i leftDirection,
                    out Tile2i rightCorner, out float rightHeight,
                    out Tile2i rightDirection))
            {
                landscapingCost = new AccessLandscapingCost(
                    directWorkCost, fatalReason: "SideRayInvalidEntryDirection");
                rejectionReason = landscapingCost.FatalReason!;
                return float.MaxValue;
            }

            Tile2i predecessorOrigin = new Tile2i(
                origin.X - entryDirection.X,
                origin.Y - entryDirection.Y);
            Tile2i? connectedFixedDesignationOrigin =
                snapshot.TryGetFixedProfile(predecessorOrigin, out _)
                    ? predecessorOrigin
                    : (Tile2i?)null;
            Func<Tile2i, AccessSideRayOperation, bool>? rayTermination =
                history != null && history.RayConstraintCount > 0
                    ? history.HasRayAt
                    : null;

            AccessSideRayResult left = ScoreExitCorner(
                snapshot, leftCorner, leftHeight, leftDirection, workOperation,
                diagnostics, connectedFixedDesignationOrigin,
                rayTermination);
            if (left.IsFatal)
            {
                landscapingCost = new AccessLandscapingCost(
                    directWorkCost,
                    raySampleCount: left.SampleCount,
                    fatalReason: left.FatalReason);
                rejectionReason = left.FatalReason!;
                return float.MaxValue;
            }
            AccessSideRayResult right = ScoreExitCorner(
                snapshot, rightCorner, rightHeight, rightDirection, workOperation,
                diagnostics, connectedFixedDesignationOrigin,
                rayTermination);
            if (right.IsFatal)
            {
                landscapingCost = new AccessLandscapingCost(
                    directWorkCost,
                    left.IntegratedCost,
                    unresolvedPenalty: left.UnresolvedPenalty,
                    raySampleCount: left.SampleCount + right.SampleCount,
                    fatalReason: right.FatalReason);
                rejectionReason = right.FatalReason!;
                return float.MaxValue;
            }

            landscapingCost = new AccessLandscapingCost(
                directWorkCost,
                left.IntegratedCost,
                right.IntegratedCost,
                left.UnresolvedPenalty + right.UnresolvedPenalty,
                left.SampleCount + right.SampleCount,
                disturbedRayTiles: BuildDisturbedRayTiles(
                    leftCorner, leftDirection, left.DisturbedDistance,
                    rightCorner, rightDirection, right.DisturbedDistance,
                    snapshot.VehicleClearanceRadius),
                rayHeightConstraints: MergeRayHeightConstraints(
                    BuildRayHeightConstraints(
                        snapshot, leftCorner, leftHeight, leftDirection,
                        left, workOperation, snapshot.VehicleClearanceRadius),
                    BuildRayHeightConstraints(
                        snapshot, rightCorner, rightHeight, rightDirection,
                        right, workOperation, snapshot.VehicleClearanceRadius)));
            return snapshot.LandscapingCostDistanceScale
                * GetWeightedLandscapingCost(snapshot.Policy, landscapingCost)
                + fixedCost;
        }

        private static IReadOnlyList<Tile2i> BuildDisturbedRayTiles(
            Tile2i leftCorner,
            Tile2i leftDirection,
            int leftDistance,
            Tile2i rightCorner,
            Tile2i rightDirection,
            int rightDistance,
            int clearanceRadius)
        {
            if (leftDistance <= 0 && rightDistance <= 0) return Array.Empty<Tile2i>();
            // Exit rays run outwards from corners four tiles apart. Their first
            // centers are six tiles apart, so radii up to two cannot overlap.
            // Emit the first square and then only each new leading strip.
            if (clearanceRadius <= 2)
            {
                int width = 2 * clearanceRadius + 1;
                int Length(int steps) => steps > 0 ? (steps + 2 * clearanceRadius) * width : 0;
                var result = new Tile2i[Length(leftDistance) + Length(rightDistance)];
                int index = 0;
                Append(leftCorner, leftDirection, leftDistance);
                Append(rightCorner, rightDirection, rightDistance);
                return result;

                void Append(Tile2i corner, Tile2i direction, int distance)
                {
                    if (distance <= 0) return;
                    int x = corner.X + direction.X, y = corner.Y + direction.Y;
                    for (int dx = -clearanceRadius; dx <= clearanceRadius; dx++)
                        for (int dy = -clearanceRadius; dy <= clearanceRadius; dy++)
                            result[index++] = new Tile2i(x + dx, y + dy);
                    for (int step = 2; step <= distance; step++)
                    {
                        x = corner.X + direction.X * (step + clearanceRadius);
                        y = corner.Y + direction.Y * (step + clearanceRadius);
                        for (int offset = -clearanceRadius; offset <= clearanceRadius; offset++)
                            result[index++] = direction.X == 0
                                ? new Tile2i(x + offset, y)
                                : new Tile2i(x, y + offset);
                    }
                }
            }
            var tiles = new HashSet<Tile2i>();
            Add(leftCorner, leftDirection, leftDistance);
            Add(rightCorner, rightDirection, rightDistance);
            return new List<Tile2i>(tiles).ToArray();

            void Add(Tile2i corner, Tile2i direction, int distance)
            {
                for (int step = 1; step <= distance; step++)
                {
                    Tile2i disturbed = new Tile2i(
                        corner.X + direction.X * step,
                        corner.Y + direction.Y * step);
                    for (int dx = -clearanceRadius; dx <= clearanceRadius; dx++)
                        for (int dy = -clearanceRadius; dy <= clearanceRadius; dy++)
                            tiles.Add(new Tile2i(disturbed.X + dx, disturbed.Y + dy));
                }
            }
        }

        private static IReadOnlyList<AccessRayHeightConstraint> BuildRayHeightConstraints(
            AccessSearchSnapshot snapshot,
            Tile2i corner,
            float plannedHeight,
            Tile2i direction,
            AccessSideRayResult ray,
            AccessHandoffOperation workOperation,
            int clearanceRadius)
        {
            AccessTerrainSampleKind cornerKind =
                snapshot.GetSideRayTerrainSample(corner, out float terrainHeight);
            if (ray.DisturbedDistance <= 0
                || cornerKind == AccessTerrainSampleKind.MissingSnapshot
                || cornerKind == AccessTerrainSampleKind.PhysicalMapEdge)
                return Array.Empty<AccessRayHeightConstraint>();

            const float epsilon = 0.0001f;
            AccessSideRayOperation operation = plannedHeight > terrainHeight + epsilon
                ? AccessSideRayOperation.Fill
                : plannedHeight < terrainHeight - epsilon
                    ? AccessSideRayOperation.Cut
                    : AccessSideRayOperation.None;
            if ((operation == AccessSideRayOperation.Fill
                    && workOperation == AccessHandoffOperation.Mining)
                || (operation == AccessSideRayOperation.Cut
                    && workOperation == AccessHandoffOperation.Dumping)
                || operation == AccessSideRayOperation.None)
                return Array.Empty<AccessRayHeightConstraint>();

            float materialSlope;
            if (operation == AccessSideRayOperation.Fill)
                materialSlope = snapshot.DumpingMaterialSlope;
            else if (!snapshot.TryGetMiningMaterialSlope(
                    corner, plannedHeight, out materialSlope, out _, out _))
                return Array.Empty<AccessRayHeightConstraint>();
            if (materialSlope <= 0f)
                return Array.Empty<AccessRayHeightConstraint>();

            int width = 2 * clearanceRadius + 1;
            var result = new List<AccessRayHeightConstraint>(ray.DisturbedDistance * width * width);
            for (int distance = 1; distance <= ray.DisturbedDistance; distance++)
            {
                bool isWork = ray.IsWorkDistance(distance);
                bool isSafetyOnly = ray.IsSafetyOnlyDistance(distance);
                // Results constructed by older callers carry no span masks;
                // retain their historical all-work interpretation.
                if (!isWork && !isSafetyOnly)
                    isWork = true;
                Tile2i rayTile = new Tile2i(
                    corner.X + direction.X * distance,
                    corner.Y + direction.Y * distance);
                float projectedHeight = operation == AccessSideRayOperation.Fill
                    ? plannedHeight - distance * materialSlope
                    : plannedHeight + distance * materialSlope;
                for (int dx = -clearanceRadius; dx <= clearanceRadius; dx++)
                    for (int dy = -clearanceRadius; dy <= clearanceRadius; dy++)
                        result.Add(new AccessRayHeightConstraint(
                            new Tile2i(rayTile.X + dx, rayTile.Y + dy),
                            operation, projectedHeight,
                            isSafetyOnly: !isWork));
            }
            return result;
        }

        private static IReadOnlyList<AccessRayHeightConstraint> MergeRayHeightConstraints(
            IReadOnlyList<AccessRayHeightConstraint> first,
            IReadOnlyList<AccessRayHeightConstraint> second)
        {
            if (first.Count == 0) return second;
            if (second.Count == 0) return first;
            var result = new AccessRayHeightConstraint[first.Count + second.Count];
            for (int index = 0; index < first.Count; index++)
                result[index] = first[index];
            for (int index = 0; index < second.Count; index++)
                result[first.Count + index] = second[index];
            return result;
        }

        private static float GetProfileCornerHeight(
            Tile2i origin, AccessHeightProfile profile, Tile2i corner)
        {
            if (corner == origin) return profile.Nw2 / 2f;
            if (corner == origin + new RelTile2i(4, 0)) return profile.Ne2 / 2f;
            if (corner == origin + new RelTile2i(4, 4)) return profile.Se2 / 2f;
            if (corner == origin + new RelTile2i(0, 4)) return profile.Sw2 / 2f;
            return profile.Center2 / 2f;
        }

        private static float GetWeightedLandscapingCost(
            AccessSearchPolicySnapshot policy,
            AccessLandscapingCost landscapingCost)
            => policy.DirectWorkWeight * landscapingCost.DirectWorkCost
                + policy.SideRayWeight
                    * (landscapingCost.LeftSideRayCost
                        + landscapingCost.RightSideRayCost
                        + landscapingCost.UnresolvedPenalty);

        private static AccessSideRayResult ScoreExitCorner(
            AccessSearchSnapshot snapshot,
            Tile2i corner,
            float plannedHeight,
            Tile2i lateralDirection,
            AccessHandoffOperation workOperation,
            AccessSearchDiagnostics? diagnostics = null,
            Tile2i? exemptDesignationOrigin = null,
            Func<Tile2i, AccessSideRayOperation, bool>?
                terminatesAtSameOperationRay = null,
            Func<Tile2i, AccessSideRayOperation, AccessProjectedTerrainEffect>?
                projectedTerrainAt = null,
            Func<Tile2i, string?>? additionalBlockerAt = null,
            AccessSearchWorkspace? workspace = null)
        {
            AccessSearchWorkspace cacheWorkspace =
                workspace ?? AccessSearchWorkspace.For(snapshot);
            int plannedHeight2 = (int)Math.Round(plannedHeight * 2f);
            var cacheKey = new AccessSideRayCacheKey(
                corner, plannedHeight2, lateralDirection, workOperation,
                exemptDesignationOrigin);
            if (terminatesAtSameOperationRay == null
                && projectedTerrainAt == null
                && additionalBlockerAt == null
                && cacheWorkspace.TryGetCachedSideRay(
                    cacheKey, out AccessSideRayResult cached))
            {
                if (diagnostics != null) diagnostics.SideRayCacheHits++;
                return cached;
            }
            if (diagnostics != null) diagnostics.SideRayCacheMisses++;

            AccessSideRayResult result;
            AccessTerrainSampleKind sampleKind =
                snapshot.GetSideRayTerrainSample(corner, out float terrainHeight);
            if (sampleKind == AccessTerrainSampleKind.MissingSnapshot)
                result = new AccessSideRayResult(
                    0f, 0f, 0, false, false, "SideRaySnapshotMissing");
            else if (sampleKind == AccessTerrainSampleKind.PhysicalMapEdge)
                result = new AccessSideRayResult(
                    0f, 0f, 0, false, false, "SideRayFootprintMapEdge");
            else
            {
                const float epsilon = 0.0001f;
                AccessSideRayOperation operation = plannedHeight > terrainHeight + epsilon
                    ? AccessSideRayOperation.Fill
                    : plannedHeight < terrainHeight - epsilon
                        ? AccessSideRayOperation.Cut
                        : AccessSideRayOperation.None;
                if ((operation == AccessSideRayOperation.Fill
                        && workOperation == AccessHandoffOperation.Mining)
                    || (operation == AccessSideRayOperation.Cut
                        && workOperation == AccessHandoffOperation.Dumping))
                    operation = AccessSideRayOperation.None;
                if (operation == AccessSideRayOperation.None)
                {
                    // Matching the captured terrain within epsilon means no
                    // slope is introduced at this corner. Do not manufacture
                    // a cut/fill safety envelope for a zero-length ray.
                    result = new AccessSideRayResult(
                        0f, 0f, 0, false, false);
                }
                else
                {
                    float materialSlope;
                    if (operation == AccessSideRayOperation.Fill)
                    {
                        if (!snapshot.HasDumpingMaterial)
                        {
                            result = new AccessSideRayResult(
                                0f, 0f, 0, false, false,
                                "SideRayNoDumpingMaterial");
                            cacheWorkspace.CacheSideRay(cacheKey, result);
                            return result;
                        }
                        materialSlope = snapshot.DumpingMaterialSlope;
                    }
                    else if (!snapshot.TryGetMiningMaterialSlope(
                            corner, plannedHeight,
                            out materialSlope, out _, out _))
                    {
                        result = new AccessSideRayResult(
                            0f, 0f, 0, false, false, "SideRayMiningMaterialMissing");
                        cacheWorkspace.CacheSideRay(cacheKey, result);
                        return result;
                    }
                    result = AccessSideRayCost.Score(
                        snapshot,
                        corner,
                        lateralDirection,
                        plannedHeight,
                        operation,
                        materialSlope,
                        maxRayCost: snapshot.Policy.RayMaxCost,
                        unresolvedPenalty: snapshot.Policy.RayUnresolvedPenalty,
                        postTerminationSafetyMargin:
                            snapshot.Policy.RayEndBuffer,
                        maxTraceDistance:
                            snapshot.Policy.CandidateRayMaxDistance,
                        exemptDesignationOrigin: exemptDesignationOrigin,
                        terminatesAtSameOperationRay:
                            terminatesAtSameOperationRay,
                        projectedTerrainAt: projectedTerrainAt,
                        additionalBlockerAt: additionalBlockerAt);
                }
            }
            if (terminatesAtSameOperationRay == null
                && projectedTerrainAt == null
                && additionalBlockerAt == null)
                cacheWorkspace.CacheSideRay(cacheKey, result);
            return result;
        }

        private static bool TryGetExitRayGeometry(
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i entryDirection,
            out Tile2i leftCorner,
            out float leftHeight,
            out Tile2i leftDirection,
            out Tile2i rightCorner,
            out float rightHeight,
            out Tile2i rightDirection)
        {
            if (entryDirection.X > 0 && entryDirection.Y == 0)
            {
                leftCorner = origin + new RelTile2i(4, 0);
                leftHeight = profile.Ne2 / 2f;
                leftDirection = new Tile2i(0, -1);
                rightCorner = origin + new RelTile2i(4, 4);
                rightHeight = profile.Se2 / 2f;
                rightDirection = new Tile2i(0, 1);
                return true;
            }
            if (entryDirection.X < 0 && entryDirection.Y == 0)
            {
                leftCorner = origin;
                leftHeight = profile.Nw2 / 2f;
                leftDirection = new Tile2i(0, -1);
                rightCorner = origin + new RelTile2i(0, 4);
                rightHeight = profile.Sw2 / 2f;
                rightDirection = new Tile2i(0, 1);
                return true;
            }
            if (entryDirection.Y > 0 && entryDirection.X == 0)
            {
                leftCorner = origin + new RelTile2i(0, 4);
                leftHeight = profile.Sw2 / 2f;
                leftDirection = new Tile2i(-1, 0);
                rightCorner = origin + new RelTile2i(4, 4);
                rightHeight = profile.Se2 / 2f;
                rightDirection = new Tile2i(1, 0);
                return true;
            }
            if (entryDirection.Y < 0 && entryDirection.X == 0)
            {
                leftCorner = origin;
                leftHeight = profile.Nw2 / 2f;
                leftDirection = new Tile2i(-1, 0);
                rightCorner = origin + new RelTile2i(4, 0);
                rightHeight = profile.Ne2 / 2f;
                rightDirection = new Tile2i(1, 0);
                return true;
            }

            leftCorner = default;
            leftHeight = 0f;
            leftDirection = default;
            rightCorner = default;
            rightHeight = 0f;
            rightDirection = default;
            return false;
        }

        private static bool TryGetRearFaceRayGeometry(
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i entryDirection,
            out Tile2i firstCorner,
            out float firstHeight,
            out Tile2i secondCorner,
            out float secondHeight,
            out Tile2i rearDirection)
        {
            if (entryDirection.X > 0 && entryDirection.Y == 0)
            {
                firstCorner = origin;
                firstHeight = profile.Nw2 / 2f;
                secondCorner = origin + new RelTile2i(0, 4);
                secondHeight = profile.Sw2 / 2f;
                rearDirection = new Tile2i(-1, 0);
                return true;
            }
            if (entryDirection.X < 0 && entryDirection.Y == 0)
            {
                firstCorner = origin + new RelTile2i(4, 0);
                firstHeight = profile.Ne2 / 2f;
                secondCorner = origin + new RelTile2i(4, 4);
                secondHeight = profile.Se2 / 2f;
                rearDirection = new Tile2i(1, 0);
                return true;
            }
            if (entryDirection.Y > 0 && entryDirection.X == 0)
            {
                firstCorner = origin;
                firstHeight = profile.Nw2 / 2f;
                secondCorner = origin + new RelTile2i(4, 0);
                secondHeight = profile.Ne2 / 2f;
                rearDirection = new Tile2i(0, -1);
                return true;
            }
            if (entryDirection.Y < 0 && entryDirection.X == 0)
            {
                firstCorner = origin + new RelTile2i(0, 4);
                firstHeight = profile.Sw2 / 2f;
                secondCorner = origin + new RelTile2i(4, 4);
                secondHeight = profile.Se2 / 2f;
                rearDirection = new Tile2i(0, 1);
                return true;
            }

            firstCorner = default;
            firstHeight = 0f;
            secondCorner = default;
            secondHeight = 0f;
            rearDirection = default;
            return false;
        }

        private static AccessSideRayResult ScoreTurnOuterCorner(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i oldDirection,
            Tile2i newDirection,
            AccessHandoffOperation workOperation,
            AccessSearchDiagnostics? diagnostics,
            Func<Tile2i, AccessSideRayOperation, bool>?
                terminatesAtSameOperationRay,
            out Tile2i corner,
            out Tile2i rayDirection)
        {
            corner = default;
            rayDirection = default;
            Tile2i oldUnit = UnitDirection(oldDirection);
            Tile2i newUnit = UnitDirection(newDirection);
            if (oldUnit == Tile2i.Zero || newUnit == Tile2i.Zero
                || oldUnit.X * newUnit.X + oldUnit.Y * newUnit.Y != 0
                || !TryGetExitRayGeometry(
                    origin, profile, oldDirection,
                    out Tile2i leftCorner, out float leftHeight, out Tile2i leftDirection,
                    out Tile2i rightCorner, out float rightHeight, out Tile2i rightDirection))
                return new AccessSideRayResult(0f, 0f, 0, false, false);

            Tile2i outsideTurnDirection = new Tile2i(-newUnit.X, -newUnit.Y);
            float plannedHeight;
            if (leftDirection == outsideTurnDirection)
            {
                corner = leftCorner;
                plannedHeight = leftHeight;
            }
            else if (rightDirection == outsideTurnDirection)
            {
                corner = rightCorner;
                plannedHeight = rightHeight;
            }
            else
                return new AccessSideRayResult(
                    0f, 0f, 0, false, false, "SideRayInvalidTurnGeometry");

            rayDirection = oldUnit;
            return ScoreExitCorner(
                snapshot, corner, plannedHeight, rayDirection,
                workOperation, diagnostics,
                terminatesAtSameOperationRay:
                    terminatesAtSameOperationRay);
        }

        private static Tile2i UnitDirection(Tile2i direction)
            => new Tile2i(Math.Sign(direction.X), Math.Sign(direction.Y));

        private static IReadOnlyList<Tile2i> MergeDisturbedRayTiles(
            IReadOnlyList<Tile2i> existing,
            Tile2i corner,
            Tile2i direction,
            int distance,
            int snapshotClearanceRadius)
        {
            if (distance <= 0 || direction == Tile2i.Zero)
                return existing;
            var merged = new HashSet<Tile2i>(existing);
            for (int step = 1; step <= distance; step++)
            {
                Tile2i disturbed = new Tile2i(
                    corner.X + direction.X * step,
                    corner.Y + direction.Y * step);
                for (int dx = -snapshotClearanceRadius; dx <= snapshotClearanceRadius; dx++)
                    for (int dy = -snapshotClearanceRadius; dy <= snapshotClearanceRadius; dy++)
                        merged.Add(new Tile2i(disturbed.X + dx, disturbed.Y + dy));
            }
            return new List<Tile2i>(merged).ToArray();
        }

        private static float EstimateDirectWorkCost(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            AccessHandoffOperation operation,
            Func<Tile2i, AccessProjectedTerrainEffect>?
                projectedTerrainAt = null)
        {
            float cost = 0f;
            AddCorner(0, 0);
            AddCorner(4, 0);
            AddCorner(4, 4);
            AddCorner(0, 4);
            return cost;

            void AddCorner(int localX, int localY)
            {
                Tile2i tile = origin + new RelTile2i(localX, localY);
                AccessTerrainSampleKind sampleKind =
                    snapshot.GetSideRayTerrainSample(tile, out float terrainHeight);
                if (sampleKind == AccessTerrainSampleKind.MissingSnapshot
                    || sampleKind == AccessTerrainSampleKind.PhysicalMapEdge)
                    return;

                float plannedHeight = profile.GetHeight2NumeratorAt(localX, localY) / 32f;
                AccessProjectedTerrainEffect projected =
                    projectedTerrainAt?.Invoke(tile) ?? default;
                float cutBase = projected.HasCutWork
                    ? Math.Min(terrainHeight, projected.CutCeiling)
                    : terrainHeight;
                float fillBase = projected.HasFillWork
                    ? Math.Max(terrainHeight, projected.FillFloor)
                    : terrainHeight;
                float delta = plannedHeight - terrainHeight;
                float operationGap = operation == AccessHandoffOperation.Mining
                    ? Math.Max(0f, cutBase - plannedHeight)
                    : operation == AccessHandoffOperation.Dumping
                        ? Math.Max(0f, plannedHeight - fillBase)
                        : delta < 0f
                            ? Math.Max(0f, cutBase - plannedHeight)
                            : Math.Max(0f, plannedHeight - fillBase);

                // Each corner represents one quarter of the 4x4 designation footprint.
                // Four uniform one-level gaps therefore preserve the previous cost of 16.
                cost += 4f * operationGap;
            }
        }

        private static bool IsV2ProfileBlockedByProjectedTerrain(
            AccessSearchSnapshot snapshot,
            AccessV2History history,
            Tile2i origin,
            AccessHeightProfile profile,
            IReadOnlyCollection<Tile2i>? exemptSnapshotSafetyOrigins,
            IReadOnlyCollection<Tile2i>? exemptHistorySafetyOwners,
            out string reason,
            AccessSearchDiagnostics? diagnostics)
        {
            const float epsilon = 0.0001f;
            for (int y = 0; y <= 4; y++)
            {
                for (int x = 0; x <= 4; x++)
                {
                    Tile2i tile = origin + new RelTile2i(x, y);
                    AccessProjectedTerrainEffect projected =
                        snapshot.GetProjectedDesignationEffectExcept(
                            tile, exemptSnapshotSafetyOrigins);
                    projected.Merge(history.GetProjectedTerrainEffect(
                        tile, exemptHistorySafetyOwners, diagnostics,
                        includeSafety:
                            history.RequiresStrictSelfDisruptionChecks));
                    float height =
                        profile.GetHeight2NumeratorAt(x, y) / 32f;
                    bool hasTerrain = snapshot.TryGetPreciseTerrainHeight(
                        tile, out float terrainHeight);
                    bool isCutting = hasTerrain
                        && height < terrainHeight - epsilon;
                    bool isFilling = hasTerrain
                        && height > terrainHeight + epsilon;
                    if ((projected.HasCutSafety && !isCutting)
                        || (projected.HasFillSafety && !isFilling))
                    {
                        reason = "ProjectedTerrainSafety";
                        return true;
                    }
                    if (projected.HasAmbiguousWork)
                    {
                        reason = "ProjectedTerrainAmbiguous";
                        return true;
                    }
                    if (projected.HasCutWork
                        && height > projected.CutCeiling + epsilon
                        && isFilling)
                    {
                        reason = "ProjectedTerrainReversesCut";
                        return true;
                    }
                    if (projected.HasFillWork
                        && height < projected.FillFloor - epsilon
                        && isCutting)
                    {
                        reason = "ProjectedTerrainReversesFill";
                        return true;
                    }
                }
            }
            reason = string.Empty;
            return false;
        }

        internal static AccessV2TransitionEvaluation EvaluateV2Transition(
            AccessSearchSnapshot snapshot,
            AccessV2BandState? current,
            AccessV2Transition transition,
            AccessV2History history,
            Tile2i? connectedFixedOrigin,
            AccessHandoffOperation operation =
                AccessHandoffOperation.Leveling,
            AccessSearchDiagnostics? diagnostics = null)
        {
            if (diagnostics != null)
            {
                diagnostics.V2RayOverlayMaxRawConstraints = Math.Max(
                    diagnostics.V2RayOverlayMaxRawConstraints,
                    history.RayConstraintCount);
                diagnostics.V2RayOverlayMaxCollapsedEntries = Math.Max(
                    diagnostics.V2RayOverlayMaxCollapsedEntries,
                    history.CollapsedRayEntryCount);
            }
            float traversalCost = current.HasValue
                ? Manhattan(
                    GetV2CanonicalCenter(current.Value),
                    GetV2CanonicalCenter(transition.Next))
                : 0f;

            // A projected-ground adapter is an already scheduled, exact fixed
            // frontage used only to represent the G-to-V seam in replay. It
            // owns no generated work and contributes no V traversal or rays;
            // the handoff records the physical center travel separately.
            if (transition.Kind
                == AccessV2TransitionKind.ProjectedGroundAdapter)
            {
                for (int lane = 0; lane < 2; lane++)
                {
                    AccessV2OriginProfile item =
                        transition.Next.GetLane(lane);
                    if (!snapshot.TryGetFixedProfile(
                            item.Origin, out AccessHeightProfile fixedProfile)
                        || !AccessV2BandProfile.ProfilesEqual(
                            item.Profile, fixedProfile))
                        return AccessV2TransitionEvaluation.Reject(
                            "ProjectedGroundAdapterFixedMismatch");
                }
                return new AccessV2TransitionEvaluation(
                    true, string.Empty, 0f, 0f, 0f);
            }

            var rayConstraints = new List<AccessRayHeightConstraint>();
            var cleanupKeys = new HashSet<string>(StringComparer.Ordinal);
            float directCost = 0f;
            float fixedCost = 0f;
            float rayCost = 0f;
            float cleanupCost = 0f;
            IReadOnlyCollection<Tile2i>? supersededRayOwners =
                current.HasValue
                    ? new[]
                    {
                        current.Value.GetLaneOrigin(0),
                        current.Value.GetLaneOrigin(1),
                    }
                    : null;
            var snapshotSafetyExemptOrigins = new HashSet<Tile2i>(
                history.GetSnapshotSafetyExemptOrigins());
            if (connectedFixedOrigin.HasValue)
                snapshotSafetyExemptOrigins.Add(
                    connectedFixedOrigin.Value);
            if (current.HasValue)
            {
                for (int lane = 0; lane < 2; lane++)
                {
                    Tile2i predecessorOrigin =
                        current.Value.GetLaneOrigin(lane);
                    if (snapshot.TryGetFixedProfile(
                            predecessorOrigin, out _))
                        snapshotSafetyExemptOrigins.Add(
                            predecessorOrigin);
                }
            }
            foreach (Tile2i contextOrigin
                in transition.LocalContextOrigins)
                if (snapshot.TryGetFixedProfile(contextOrigin, out _))
                    snapshotSafetyExemptOrigins.Add(contextOrigin);

            for (int index = 0; index < transition.Delta.Count; index++)
            {
                AccessV2OriginProfile item = transition.Delta[index];
                if (IsV2ProfileBlockedByProjectedTerrain(
                        snapshot, history, item.Origin, item.Profile,
                        snapshotSafetyExemptOrigins,
                        supersededRayOwners,
                        out string projectedReason, diagnostics))
                    return AccessV2TransitionEvaluation.Reject(
                        projectedReason);
                if (!snapshot.IsCandidateProfileFeasible(
                        item.Origin, item.Profile, out string profileReason))
                    return AccessV2TransitionEvaluation.Reject(profileReason);

                directCost += snapshot.LandscapingCostDistanceScale
                    * snapshot.Policy.DirectWorkWeight
                    * EstimateDirectWorkCost(
                        snapshot, item.Origin, item.Profile,
                        operation,
                        tile =>
                        {
                            AccessProjectedTerrainEffect projected =
                                snapshot.GetProjectedDesignationEffect(tile);
                            projected.Merge(
                                history.GetProjectedTerrainEffect(
                                    tile, null, diagnostics));
                        return projected;
                        });
                bool reusesExactSourceTerrain =
                    transition.ScoreOnlyGeneratedExteriorRays
                    && !AccessPathMaterializer
                        .ProfileHasTerrainDelta(
                            snapshot, item.Origin, item.Profile);
                if (!reusesExactSourceTerrain)
                    fixedCost += snapshot.Policy.GeneratedVFixedCost;

                CalculateGeneratedPropCleanupCost(
                    snapshot, item.Origin, item.Profile,
                    operation,
                    out string cleanupReason, out _, out _);
                if (!string.IsNullOrEmpty(cleanupReason))
                    return AccessV2TransitionEvaluation.Reject(cleanupReason);
                if (snapshot.TryGetPropCleanupInfo(
                        item.Origin, out AccessPropCleanupInfo cleanupInfo)
                    && cleanupInfo.IsEligibleWithinGeneratedV
                    && cleanupInfo.HasDenseDebrisCleanup)
                {
                    if (cleanupInfo.Samples.Count == 0)
                    {
                        AddCleanupKey(
                            $"cleanup-origin:{cleanupInfo.Origin.X},{cleanupInfo.Origin.Y}",
                            isTree: false);
                    }
                    else
                    {
                        for (int sampleIndex = 0;
                            sampleIndex < cleanupInfo.Samples.Count;
                            sampleIndex++)
                        {
                            AccessPropSample sample = cleanupInfo.Samples[sampleIndex];
                            if (sample.IsDenseDebris)
                                AddCleanupKey(sample.CleanupObjectKey, isTree: false);
                        }
                    }
                }
            }

            if (!TryAddV2ExteriorRays(
                    snapshot, current, transition,
                    connectedFixedOrigin, operation, history,
                    supersededRayOwners,
                    rayConstraints, ref rayCost,
                    out string rayReason, diagnostics))
                return AccessV2TransitionEvaluation.Reject(rayReason);

            return new AccessV2TransitionEvaluation(
                true, string.Empty,
                traversalCost,
                directCost + fixedCost + rayCost,
                cleanupCost,
                rayConstraints,
                cleanupKeys,
                directCost,
                fixedCost,
                rayCost);

            void AddCleanupKey(string key, bool isTree)
            {
                if (history.ContainsCleanupKey(key)
                    || !cleanupKeys.Add(key))
                    return;
                cleanupCost += snapshot.LandscapingCostDistanceScale
                    * (isTree ? 0f : snapshot.Policy.PropCleanupLandscapingCost);
            }
        }

        internal static IReadOnlyList<AccessV2HandoffCandidate>
            EvaluateV2Handoffs(
                AccessSearchSnapshot snapshot,
                IReadOnlyList<AccessV2BandState> recentNewestFirst,
                AccessV2History history,
                Tile2i? requiredGroundEntry = null,
                AccessSearchDiagnostics? diagnostics = null)
            => EvaluateV2Handoffs(
                snapshot, new AccessSearchWorkspace(snapshot), recentNewestFirst,
                history, requiredGroundEntry, diagnostics);

        internal static IReadOnlyList<AccessV2HandoffCandidate>
            EvaluateV2Handoffs(
                AccessSearchSnapshot snapshot,
                AccessSearchWorkspace workspace,
                IReadOnlyList<AccessV2BandState> recentNewestFirst,
                AccessV2History history,
                Tile2i? requiredGroundEntry = null,
                AccessSearchDiagnostics? diagnostics = null)
        {
            if (snapshot.V2GroundGraph == null
                || !workspace.Evaluator.HasV2WorkableHandoffEvaluator)
                return Array.Empty<AccessV2HandoffCandidate>();
            return AccessV2Handoffs.Evaluate(
                recentNewestFirst,
                history,
                snapshot.V2GroundGraph,
                workspace.Evaluator.GetV2WorkableHandoffs,
                workspace.Evaluator.GetV2WorkableHandoffSpans,
                snapshot.LandscapingCostDistanceScale,
                snapshot.IsProjectedV2CenterPathable,
                snapshot.DoesProjectedV2CenterOverlapWork,
                snapshot.IsV2HandoffCorridorCenterPathable,
                snapshot.IsV2HandoffGroundEntryPathable,
                snapshot.VehicleWidth,
                    AccessV2CostModel.GetCenterSpokeCost(
                    snapshot.Policy.GeneratedVFixedCost),
                requiredGroundEntry,
                diagnostics);
        }

        // Legacy save replay only. Production V2 search uses
        // AccessV2TerminalEvaluator directly at straight expansion.
        internal static IReadOnlyList<AccessV2HandoffCandidate>
            EvaluateV2StaggeredHandoffs(
                AccessSearchSnapshot snapshot,
                IReadOnlyList<AccessV2BandState> terminalOldestFirst,
                int extensionLane,
                AccessHandoffOperation operation,
                AccessV2History history,
                AccessSearchDiagnostics? diagnostics = null)
            => EvaluateV2StaggeredHandoffs(
                snapshot, new AccessSearchWorkspace(snapshot), terminalOldestFirst,
                extensionLane, operation, history, diagnostics);

        internal static IReadOnlyList<AccessV2HandoffCandidate>
            EvaluateV2StaggeredHandoffs(
                AccessSearchSnapshot snapshot,
                AccessSearchWorkspace workspace,
                IReadOnlyList<AccessV2BandState> terminalOldestFirst,
                int extensionLane,
                AccessHandoffOperation operation,
                AccessV2History history,
                AccessSearchDiagnostics? diagnostics = null)
        {
            if (snapshot.V2GroundGraph == null
                || !workspace.Evaluator.HasV2WorkableHandoffEvaluator)
                return Array.Empty<AccessV2HandoffCandidate>();
            int diagnosticBudget = 24;
            bool PostWorkCenter(
                Tile2i origin,
                AccessHandoffOperation candidateOperation,
                Tile2i center,
                AccessV2History candidateHistory,
                IReadOnlyCollection<Tile2i> handoffOrigins)
            {
                bool valid = snapshot.IsV2HandoffCorridorCenterPathable(
                    origin, candidateOperation, center,
                    candidateHistory, handoffOrigins);
                if (!valid && diagnostics != null
                    && diagnosticBudget-- > 0
                    && AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                    diagnostics.RecordFirstGeneratedHandoff(
                        $"v2-postwork center={center} owner={origin} " +
                        $"op={candidateOperation} reject=" +
                        snapshot.DescribeV2HandoffCorridorCenterRejection(
                            origin, candidateOperation, center,
                            candidateHistory, handoffOrigins));
                return valid;
            }
            return AccessV2Handoffs.EvaluateStaggeredExtension(
                terminalOldestFirst, extensionLane, operation,
                history, snapshot.V2GroundGraph,
                workspace.Evaluator.GetV2WorkableHandoffs,
                workspace.Evaluator.GetV2WorkableHandoffSpans,
                snapshot.LandscapingCostDistanceScale,
                snapshot.IsProjectedV2CenterPathable,
                PostWorkCenter,
                snapshot.IsV2HandoffGroundEntryPathable,
                AccessV2CostModel.GetCenterSpokeCost(
                    snapshot.Policy.GeneratedVFixedCost),
                diagnostics);
        }

        internal static AccessV2HandoffCandidate?
            EvaluateV2GroundToVHandoff(
                AccessSearchSnapshot snapshot,
                AccessV2BandState state,
                Tile2i groundEntry,
                AccessHandoffOperation operation,
                AccessV2History history,
                AccessSearchDiagnostics? diagnostics = null)
            => EvaluateV2GroundToVHandoff(
                snapshot, new AccessSearchWorkspace(snapshot), state, groundEntry,
                operation, history, diagnostics);

        internal static AccessV2HandoffCandidate?
            EvaluateV2GroundToVHandoff(
                AccessSearchSnapshot snapshot,
                AccessSearchWorkspace workspace,
                AccessV2BandState state,
                Tile2i groundEntry,
                AccessHandoffOperation operation,
                AccessV2History history,
                AccessSearchDiagnostics? diagnostics = null)
        {
            return AccessV2Handoffs.TryCreateDeterministicGroundToVBridge(
                state, groundEntry, operation, snapshot.VehicleWidth,
                AccessV2CostModel.GetCenterSpokeCost(
                    snapshot.Policy.GeneratedVFixedCost),
                (Tile2i tile, out float height) =>
                    snapshot.TryGetV2GroundToVPostWorkHeight(
                        state, operation, tile, history, out height),
                tile => snapshot.HasV2DumpingPropBlockerAtTile(state, tile),
                out AccessV2HandoffCandidate candidate,
                diagnostics)
                    ? candidate
                    : null;
        }

        private static bool TryAddV2ExteriorRays(
            AccessSearchSnapshot snapshot,
            AccessV2BandState? current,
            AccessV2Transition transition,
            Tile2i? connectedFixedOrigin,
            AccessHandoffOperation operation,
            AccessV2History history,
            IReadOnlyCollection<Tile2i>? supersededRayOwners,
            ICollection<AccessRayHeightConstraint> constraints,
            ref float rayCost,
            out string reason,
            AccessSearchDiagnostics? diagnostics)
        {
            AccessV2BandState next = transition.Next;
            if (transition.Kind == AccessV2TransitionKind.Strafe
                && current.HasValue)
                return TryAddV2StrafeExteriorRays(
                    snapshot, transition, connectedFixedOrigin,
                    operation, history, supersededRayOwners,
                    constraints, ref rayCost, out reason, diagnostics);

            if (transition.Kind == AccessV2TransitionKind.Turn
                && current.HasValue)
            {
                float landingHeight = current.Value.Band.Lane0.Center2 / 2f;
                for (int index = 0;
                    index < transition.OldDirectionTurnRays.Count;
                    index++)
                {
                    AccessV2TurnRay turnRay = transition.OldDirectionTurnRays[index];
                    if (!TryAddV2Ray(
                            snapshot, constraints, ref rayCost,
                            null,
                            turnRay.Source, landingHeight,
                            UnitDirection(turnRay.Direction), null, operation,
                            history, supersededRayOwners,
                            out reason, diagnostics))
                        return false;
                }
                reason = string.Empty;
                return true;
            }

            bool scoreLane0 = transition.Delta.Any(
                item => item.Origin == next.GetLaneOrigin(0));
            bool scoreLane1 = transition.Delta.Any(
                item => item.Origin == next.GetLaneOrigin(1));
            bool isSyntheticSourceBand = !current.HasValue
                && connectedFixedOrigin.HasValue
                && transition.Kind == AccessV2TransitionKind.Strafe
                && !transition.ScoreOnlyGeneratedExteriorRays;
            if ((!transition.ScoreOnlyGeneratedExteriorRays
                    && transition.Kind != AccessV2TransitionKind.Strafe)
                || isSyntheticSourceBand)
            {
                // Ordinary route transitions own a complete new band. Source
                // launches instead resolve fixed reuse explicitly and charge
                // exterior work only for their generated origins.
                scoreLane0 = true;
                scoreLane1 = true;
            }

            Tile2i? lane0Exemption = connectedFixedOrigin;
            Tile2i? lane1Exemption = connectedFixedOrigin;
            if (current.HasValue
                && transition.Kind == AccessV2TransitionKind.Straight)
            {
                Tile2i lane0Source = current.Value.GetLaneOrigin(0);
                Tile2i lane1Source = current.Value.GetLaneOrigin(1);
                if (snapshot.TryGetFixedProfile(lane0Source, out _))
                    lane0Exemption = lane0Source;
                if (snapshot.TryGetFixedProfile(lane1Source, out _))
                    lane1Exemption = lane1Source;
            }

            if (!TryGetExitRayGeometry(
                    next.GetLaneOrigin(0), next.Band.Lane0,
                    next.EntryDirection,
                    out Tile2i lane0OuterCorner,
                    out float lane0OuterHeight,
                    out Tile2i lane0OuterDirection,
                    out _, out _, out _)
                || !TryGetExitRayGeometry(
                    next.GetLaneOrigin(1), next.Band.Lane1,
                    next.EntryDirection,
                    out _, out _, out _,
                    out Tile2i lane1OuterCorner,
                    out float lane1OuterHeight,
                    out Tile2i lane1OuterDirection))
            {
                reason = "SideRayInvalidEntryDirection";
                return false;
            }

            if (scoreLane0 && !TryAddV2Ray(
                    snapshot, constraints, ref rayCost,
                    next.GetLaneOrigin(0),
                    lane0OuterCorner, lane0OuterHeight,
                    lane0OuterDirection, lane0Exemption, operation,
                    history, supersededRayOwners,
                    out reason, diagnostics))
                return false;
            if (scoreLane1 && !TryAddV2Ray(
                    snapshot, constraints, ref rayCost,
                    next.GetLaneOrigin(1),
                    lane1OuterCorner, lane1OuterHeight,
                    lane1OuterDirection, lane1Exemption, operation,
                    history, supersededRayOwners,
                    out reason, diagnostics))
                return false;

            reason = string.Empty;
            return true;
        }

        private static bool TryAddV2StrafeExteriorRays(
            AccessSearchSnapshot snapshot,
            AccessV2Transition transition,
            Tile2i? connectedFixedOrigin,
            AccessHandoffOperation operation,
            AccessV2History history,
            IReadOnlyCollection<Tile2i>? supersededRayOwners,
            ICollection<AccessRayHeightConstraint> constraints,
            ref float rayCost,
            out string reason,
            AccessSearchDiagnostics? diagnostics)
        {
            AccessV2BandState next = transition.Next;
            bool ownsLane0 = transition.Delta.Any(
                item => item.Origin == next.GetLaneOrigin(0));
            bool ownsLane1 = transition.Delta.Any(
                item => item.Origin == next.GetLaneOrigin(1));
            int transverseSign = ownsLane0 && !ownsLane1 ? -1
                : ownsLane1 && !ownsLane0 ? 1
                : 0;
            if (transverseSign == 0)
            {
                reason = "StrafeRayInvalidShift";
                return false;
            }
            AccessV2OriginProfile predecessorOuter = default;
            bool hasPredecessorOuter = false;
            for (int index = 0; index < transition.Delta.Count; index++)
            {
                AccessV2OriginProfile candidate = transition.Delta[index];
                Tile2i successorOrigin = AccessV2Geometry.Add(
                    candidate.Origin, next.EntryDirection);
                if (!transition.Delta.Any(
                        item => item.Origin == successorOrigin))
                    continue;
                predecessorOuter = candidate;
                hasPredecessorOuter = true;
                break;
            }
            if (!hasPredecessorOuter
                || !TryGetRearFaceRayGeometry(
                    predecessorOuter.Origin,
                    predecessorOuter.Profile,
                    next.EntryDirection,
                    out Tile2i rearFirstCorner,
                    out float rearFirstHeight,
                    out Tile2i rearSecondCorner,
                    out float rearSecondHeight,
                    out Tile2i rearDirection))
            {
                reason = "StrafeRearRayInvalidGeometry";
                return false;
            }
            if (!TryAddV2Ray(
                    snapshot, constraints, ref rayCost,
                    predecessorOuter.Origin,
                    rearFirstCorner, rearFirstHeight,
                    rearDirection, connectedFixedOrigin, operation,
                    history, supersededRayOwners, out reason,
                    diagnostics)
                || !TryAddV2Ray(
                    snapshot, constraints, ref rayCost,
                    predecessorOuter.Origin,
                    rearSecondCorner, rearSecondHeight,
                    rearDirection, connectedFixedOrigin, operation,
                    history, supersededRayOwners, out reason,
                    diagnostics))
                return false;
            for (int index = 0; index < transition.Delta.Count; index++)
            {
                AccessV2OriginProfile item = transition.Delta[index];
                if (!TryGetExitRayGeometry(
                        item.Origin, item.Profile,
                        next.EntryDirection,
                        out Tile2i lowCorner, out float lowHeight,
                        out Tile2i lowDirection,
                        out Tile2i highCorner, out float highHeight,
                        out Tile2i highDirection))
                {
                    reason = "StrafeRayInvalidGeometry";
                    return false;
                }
                if (!TryAddV2Ray(
                        snapshot, constraints, ref rayCost,
                        item.Origin,
                        transverseSign < 0 ? lowCorner : highCorner,
                        transverseSign < 0 ? lowHeight : highHeight,
                        transverseSign < 0 ? lowDirection : highDirection,
                        connectedFixedOrigin, operation,
                        history, supersededRayOwners, out reason,
                        diagnostics))
                    return false;
            }
            reason = string.Empty;
            return true;
        }

        private static bool TryAddV2Ray(
            AccessSearchSnapshot snapshot,
            ICollection<AccessRayHeightConstraint> constraints,
            ref float rayCost,
            Tile2i? ownerOrigin,
            Tile2i corner,
            float height,
            Tile2i direction,
            Tile2i? exemption,
            AccessHandoffOperation operation,
            AccessV2History history,
            IReadOnlyCollection<Tile2i>? supersededRayOwners,
            out string reason,
            AccessSearchDiagnostics? diagnostics)
        {
            AccessSideRayResult ray = ScoreExitCorner(
                snapshot, corner, height, direction,
                operation,
                exemptDesignationOrigin: exemption,
                projectedTerrainAt:
                    history.RayConstraintCount == 0
                        ? null
                        : (tile, rayOperation) =>
                            history.GetProjectedTerrainEffect(
                                tile, supersededRayOwners,
                                diagnostics,
                                includeSafety:
                                    history.RequiresStrictSelfDisruptionChecks),
                additionalBlockerAt:
                    history.RequiresStrictSelfDisruptionChecks
                        ? tile => history.HasGeneratedProfileAt(
                                tile, supersededRayOwners)
                            ? "SideRayPathOrigin"
                            : null
                        : null);
            if (ray.IsFatal)
            {
                reason = ray.FatalReason ?? "SideRayRejected";
                return false;
            }
            IReadOnlyList<AccessRayHeightConstraint> added =
                BuildRayHeightConstraints(
                    snapshot, corner, height, direction,
                    ray, operation,
                    snapshot.VehicleClearanceRadius);
            float projectedWorkCost =
                EstimateMarginalProjectedRayWorkCost(
                    snapshot, history, constraints, added, diagnostics);
            float cappedRayCost = Math.Min(
                snapshot.Policy.RayMaxCost,
                projectedWorkCost + ray.UnresolvedPenalty);
            rayCost += snapshot.LandscapingCostDistanceScale
                * snapshot.Policy.SideRayWeight * cappedRayCost;
            for (int index = 0; index < added.Count; index++)
            {
                AccessRayHeightConstraint constraint = added[index];
                constraints.Add(new AccessRayHeightConstraint(
                    constraint.Tile,
                    constraint.Operation,
                    constraint.Height,
                    ownerOrigin,
                    constraint.IsSafetyOnly));
            }
            reason = string.Empty;
            return true;
        }

        private static float EstimateMarginalProjectedRayWorkCost(
            AccessSearchSnapshot snapshot,
            AccessV2History history,
            IEnumerable<AccessRayHeightConstraint> existingConstraints,
            IReadOnlyList<AccessRayHeightConstraint> addedConstraints,
            AccessSearchDiagnostics? diagnostics)
        {
            var beforeByTile =
                new Dictionary<Tile2i, AccessProjectedTerrainEffect>();
            foreach (AccessRayHeightConstraint existing
                in existingConstraints)
                Merge(existing, beforeByTile);

            var addedByTile =
                new Dictionary<Tile2i, AccessProjectedTerrainEffect>();
            for (int index = 0; index < addedConstraints.Count; index++)
                Merge(addedConstraints[index], addedByTile);

            float cost = 0f;
            foreach (KeyValuePair<Tile2i, AccessProjectedTerrainEffect> pair
                in addedByTile)
            {
                if (!snapshot.TryGetPreciseTerrainHeight(
                        pair.Key, out float terrainHeight))
                    continue;

                AccessProjectedTerrainEffect before =
                    snapshot.GetProjectedDesignationEffect(pair.Key);
                before.Merge(history.GetProjectedTerrainEffect(
                    pair.Key, null, diagnostics, includeSafety: false));
                if (beforeByTile.TryGetValue(
                        pair.Key,
                        out AccessProjectedTerrainEffect pending))
                    before.Merge(pending);

                if (pair.Value.HasCutWork)
                {
                    float oldCeiling = before.HasCutWork
                        ? Math.Min(terrainHeight, before.CutCeiling)
                        : terrainHeight;
                    float newCeiling = Math.Min(
                        oldCeiling, pair.Value.CutCeiling);
                    cost += Math.Max(0f, oldCeiling - newCeiling);
                }
                if (pair.Value.HasFillWork)
                {
                    float oldFloor = before.HasFillWork
                        ? Math.Max(terrainHeight, before.FillFloor)
                        : terrainHeight;
                    float newFloor = Math.Max(
                        oldFloor, pair.Value.FillFloor);
                    cost += Math.Max(0f, newFloor - oldFloor);
                }
            }
            return cost;

            static void Merge(
                AccessRayHeightConstraint constraint,
                IDictionary<Tile2i, AccessProjectedTerrainEffect> effects)
            {
                if (constraint.IsSafetyOnly)
                    return;
                effects.TryGetValue(
                    constraint.Tile, out AccessProjectedTerrainEffect effect);
                if (constraint.Operation == AccessSideRayOperation.Cut
                    && (!effect.HasCutWork
                        || constraint.Height < effect.CutCeiling))
                {
                    effect.HasCutWork = true;
                    effect.CutCeiling = constraint.Height;
                }
                else if (constraint.Operation
                        == AccessSideRayOperation.Fill
                    && (!effect.HasFillWork
                        || constraint.Height > effect.FillFloor))
                {
                    effect.HasFillWork = true;
                    effect.FillFloor = constraint.Height;
                }
                effects[constraint.Tile] = effect;
            }
        }

        internal static Tile2i GetV2CanonicalCenter(AccessV2BandState state)
            => AccessV2PotentialField.GetCanonicalCenter(state);

        private static float GetCleanupEntryCost(AccessSearchSnapshot snapshot, Tile2i fromTile, Tile2i toTile)
        {
            if (!snapshot.TryGetRequiredCleanupInfoForTile(toTile, out AccessPropCleanupInfo info)) return 0f;
            if (!info.HasDenseDebrisCleanup) return 0f;
            HashSet<string> fromKeys = new HashSet<string>(StringComparer.Ordinal);
            if (snapshot.TryGetRequiredCleanupInfoForTile(fromTile, out AccessPropCleanupInfo fromInfo))
            {
                foreach (string key in GetCleanupCostKeys(fromInfo))
                    fromKeys.Add(key);
            }

            float newCleanupCost = 0f;
            var toKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in GetCleanupCostKeys(info))
            {
                if (!toKeys.Add(key) || fromKeys.Contains(key))
                    continue;
                bool isTree = key.StartsWith("tree:", StringComparison.Ordinal);
                newCleanupCost += isTree ? 0f : snapshot.Policy.PropCleanupLandscapingCost;
            }
            if (newCleanupCost == 0f && info.Samples.Count == 0
                && info.HasDenseDebrisCleanup && fromInfoMissingOrDifferentOrigin())
                newCleanupCost = snapshot.Policy.PropCleanupLandscapingCost;
            return snapshot.LandscapingCostDistanceScale
                * newCleanupCost;

            bool fromInfoMissingOrDifferentOrigin()
                => !snapshot.TryGetRequiredCleanupInfoForTile(fromTile, out AccessPropCleanupInfo fallbackFromInfo)
                    || fallbackFromInfo.Origin != info.Origin;
        }

        private static float CalculateGeneratedPropCleanupCost(
            AccessSearchSnapshot snapshot,
            Tile2i origin,
            AccessHeightProfile profile,
            AccessHandoffOperation operation,
            out string rejectionReason,
            out float treeCleanupCost,
            out float denseDebrisCleanupCost)
        {
            rejectionReason = string.Empty;
            treeCleanupCost = 0f;
            denseDebrisCleanupCost = 0f;
            if (!snapshot.TryGetPropCleanupInfo(origin, out AccessPropCleanupInfo info))
                return 0f;
            if (!info.IsEligibleWithinGeneratedV)
            {
                if (operation == AccessHandoffOperation.Dumping
                    && info.HasDenseDebrisCleanup)
                    rejectionReason = "DumpOnlyPropBlocker";
                return 0f;
            }
            if (!info.HasDenseDebrisCleanup)
                return 0f;

            float denseCleanupUnit = snapshot.LandscapingCostDistanceScale
                * snapshot.Policy.PropCleanupLandscapingCost;
            var chargedDenseDebris = new HashSet<string>(StringComparer.Ordinal);

            if (info.Samples.Count == 0)
            {
                if (info.HasDenseDebrisCleanup)
                {
                    if (operation == AccessHandoffOperation.None)
                    {
                        rejectionReason = "ZeroWorkPropBlocker";
                        return 0f;
                    }
                    denseDebrisCleanupCost += denseCleanupUnit;
                }
                return treeCleanupCost + denseDebrisCleanupCost;
            }

            foreach (AccessPropSample sample in info.Samples)
            {
                // Trees remain in the snapshot for post-route harvesting but
                // deliberately contribute no feasibility rejection or cost.
                if (!sample.IsDenseDebris)
                    continue;
                if (operation == AccessHandoffOperation.None)
                {
                    rejectionReason = "ZeroWorkPropBlocker";
                    return 0f;
                }
                else if (chargedDenseDebris.Add(sample.CleanupObjectKey))
                    denseDebrisCleanupCost += denseCleanupUnit;
            }

            return treeCleanupCost + denseDebrisCleanupCost;
        }

        private static IEnumerable<string> GetCleanupCostKeys(AccessPropCleanupInfo info)
        {
            var emitted = new HashSet<string>(StringComparer.Ordinal);
            foreach (AccessPropSample sample in info.Samples)
            {
                string? key = sample.IsDenseDebris
                        ? "dense:" + sample.CleanupObjectKey
                        : null;
                if (key != null && emitted.Add(key))
                    yield return key;
            }
            if (info.Samples.Count == 0)
                yield return $"cleanup-origin:{info.Origin.X},{info.Origin.Y}";
        }

        private static AccessSearchResult BuildResult(bool success, string failureReason, Tile2i startOrigin,
            AccessSearchNode startNode,
            IReadOnlyList<AccessSearchNode> path, float cost, int visited,
            IReadOnlyDictionary<string, int> rejections, AccessSearchSnapshot snapshot,
            AccessReachedGoalKind reachedGoalKind = AccessReachedGoalKind.None,
            AccessSearchDiagnostics? diagnostics = null, AccessSearchResult? refinementOf = null)
        {
            float traversal = 0f, generated = 0f, fixedCost = 0f, tree = 0f, dense = 0f;
            float generatedDirect = 0f, leftRay = 0f, rightRay = 0f, unresolved = 0f;
            int raySamples = 0;
            var chargedCleanup = new HashSet<string>(StringComparer.Ordinal);
            var generatedOperationByPathIndex = new Dictionary<int, AccessHandoffOperation>();
            for (int index = 0; index < path.Count; index++)
            {
                AccessSearchNode pathNode = path[index];
                if (!pathNode.IsGround
                    && pathNode.Mode != AccessSearchMode.Existing
                    && pathNode.HandoffOperation != AccessHandoffOperation.None)
                    generatedOperationByPathIndex[index] = pathNode.HandoffOperation;
                if (!pathNode.IsGround
                    || pathNode.HandoffOperation == AccessHandoffOperation.None)
                    continue;
                int spanLength = Math.Max(1, pathNode.HandoffSpanLength);
                for (int spanIndex = Math.Max(0, index - spanLength);
                    spanIndex < index;
                    spanIndex++)
                    if (!path[spanIndex].IsGround
                        && path[spanIndex].Mode != AccessSearchMode.Existing)
                        generatedOperationByPathIndex[spanIndex] = pathNode.HandoffOperation;
            }
            AccessSearchNode predecessor = startNode;
            GeneratedPathHistory replayHistory = GeneratedPathHistory.Empty;
            for (int pathIndex = 0; pathIndex < path.Count; pathIndex++)
            {
                AccessSearchNode node = path[pathIndex];
                traversal += predecessor.IsGround && node.IsGround
                    ? GroundStepCost(predecessor.Position, node.Position)
                    : Manhattan(predecessor.CostPosition, node.CostPosition);
                if (node.IsGround)
                {
                    if (snapshot.TryGetRequiredCleanupInfoForTile(
                        node.Position, out AccessPropCleanupInfo info))
                    {
                        foreach (string key in GetCleanupCostKeys(info))
                        {
                            if (!chargedCleanup.Add(key))
                                continue;
                            dense += snapshot.LandscapingCostDistanceScale
                                * snapshot.Policy.PropCleanupLandscapingCost;
                        }
                    }
                }
                else if (node.Mode != AccessSearchMode.Existing)
                {
                    if (TryGetProfile(snapshot, node, out AccessHeightProfile profile))
                    {
                        AccessHandoffOperation generatedOperation =
                            generatedOperationByPathIndex.TryGetValue(
                                pathIndex, out AccessHandoffOperation mappedOperation)
                                ? mappedOperation
                                : node.HandoffOperation;
                        if (refinementOf != null && !IsCompatibleWithPathHistory(
                                snapshot, node.Position, profile, replayHistory,
                                predecessor.IsGround || predecessor.Mode == AccessSearchMode.Existing
                                    ? (Tile2i?)null : predecessor.Position, out _))
                            return Rejected();
                        CalculateGeneratedEntryCost(
                            snapshot, node.Position, profile,
                            node.EntryDirection, generatedOperation,
                            out AccessLandscapingCost landscapingCost,
                            out float generatedFixedCost, out _,
                            history: replayHistory);
                        if (refinementOf != null && landscapingCost.IsFatal) return Rejected();
                        generated += snapshot.LandscapingCostDistanceScale
                            * GetWeightedLandscapingCost(snapshot.Policy, landscapingCost);
                        generatedDirect += snapshot.LandscapingCostDistanceScale
                            * landscapingCost.DirectWorkCost;
                        leftRay += snapshot.LandscapingCostDistanceScale
                            * landscapingCost.LeftSideRayCost;
                        rightRay += snapshot.LandscapingCostDistanceScale
                            * landscapingCost.RightSideRayCost;
                        unresolved += snapshot.LandscapingCostDistanceScale
                            * landscapingCost.UnresolvedPenalty;
                        raySamples += landscapingCost.RaySampleCount;
                        AccessSideRayResult turnOuterRay =
                            new AccessSideRayResult(0f, 0f, 0, false, false);
                        Tile2i turnCorner = default;
                        Tile2i turnDirection = default;
                        IReadOnlyList<AccessRayHeightConstraint>
                            turnRayConstraints =
                                Array.Empty<AccessRayHeightConstraint>();
                        if (!predecessor.IsGround
                            && predecessor.Mode != AccessSearchMode.Existing
                            && TryGetProfile(snapshot, predecessor,
                                out AccessHeightProfile predecessorProfile))
                        {
                            turnOuterRay = ScoreTurnOuterCorner(
                                snapshot, predecessor.Position, predecessorProfile,
                                predecessor.EntryDirection, node.EntryDirection,
                                GetGeneratedWorkOperation(predecessor.HandoffOperation),
                                diagnostics: null,
                                terminatesAtSameOperationRay:
                                    (tile, rayOperation) =>
                                        replayHistory.HasRayAt(
                                            tile, rayOperation),
                                out turnCorner, out turnDirection);
                            if (refinementOf != null && turnOuterRay.IsFatal) return Rejected();
                            float turnScale = snapshot.LandscapingCostDistanceScale;
                            generated += turnScale
                                * snapshot.Policy.SideRayWeight
                                * turnOuterRay.TotalCost;
                            // Keep the existing public two-ray breakdown stable:
                            // turn-owned frontal work is grouped with the right ray.
                            rightRay += turnScale * turnOuterRay.IntegratedCost;
                            unresolved += turnScale * turnOuterRay.UnresolvedPenalty;
                            raySamples += turnOuterRay.SampleCount;
                            turnRayConstraints = BuildRayHeightConstraints(
                                snapshot, turnCorner,
                                GetProfileCornerHeight(
                                    predecessor.Position,
                                    predecessorProfile,
                                    turnCorner),
                                turnDirection, turnOuterRay,
                                GetGeneratedWorkOperation(
                                    predecessor.HandoffOperation),
                                snapshot.VehicleClearanceRadius);
                        }
                        IReadOnlyList<AccessRayHeightConstraint>
                            replayRayConstraints = MergeRayHeightConstraints(
                                landscapingCost.RayHeightConstraints,
                                turnRayConstraints);
                        replayHistory = replayHistory.WithGenerated(
                            node.Position, profile,
                            MergeDisturbedRayTiles(
                                landscapingCost.DisturbedRayTiles,
                                turnCorner, turnDirection,
                                turnOuterRay.DisturbedDistance,
                                snapshot.VehicleClearanceRadius),
                            rayHeightConstraints: replayRayConstraints);
                        fixedCost += generatedFixedCost;
                        float generatedPropCleanup = CalculateGeneratedPropCleanupCost(
                            snapshot, node.Position, profile,
                            GetGeneratedWorkOperation(generatedOperation),
                            out string cleanupFailure, out float generatedTreeCleanup,
                            out float generatedDenseCleanup);
                        if (refinementOf != null && cleanupFailure.Length != 0) return Rejected();
                        if (generatedPropCleanup > 0f)
                        {
                            tree += generatedTreeCleanup;
                            dense += generatedDenseCleanup;
                        }
                    }
                }
                predecessor = node;
            }
            // Endpoints and handoff spans are fixed during refinement. Apply
            // the replayed delta so the search's provisional terminal charges
            // are preserved and distant changes to ray termination are priced.
            if (refinementOf != null)
                cost = refinementOf.Cost + (traversal - refinementOf.TraversalCost)
                    + (generated - refinementOf.GeneratedWorkCost) + (fixedCost - refinementOf.GeneratedFixedCost)
                    + (tree - refinementOf.TreeCleanupCost) + (dense - refinementOf.DenseDebrisCleanupCost);
            return new AccessSearchResult(success, failureReason, startOrigin, path, cost, visited, rejections,
                traversal, generated, fixedCost, tree, dense, reachedGoalKind,
                generatedDirect, leftRay, rightRay, unresolved, raySamples, diagnostics);

            AccessSearchResult Rejected() => new AccessSearchResult(false, "InvalidRefinement",
                startOrigin, Array.Empty<AccessSearchNode>(), 0f, visited, rejections);
        }

        private static List<AccessSearchNode> Reconstruct(AccessSearchNode end,
            AccessSearchNode start,
            Dictionary<AccessSearchNode, AccessSearchNode> previous)
        {
            var path = new List<AccessSearchNode>();
            var seen = new HashSet<AccessSearchNode>();
            while (!end.Equals(start) && seen.Add(end))
            {
                path.Add(end);
                if (!previous.TryGetValue(end, out AccessSearchNode parent)) break;
                end = parent;
            }
            path.Reverse();
            return path;
        }

        private static AccessHandoffOperation GetGeneratedWorkOperation(
            AccessHandoffOperation handoffOperation)
            => handoffOperation == AccessHandoffOperation.None
                ? AccessHandoffOperation.Leveling
                : handoffOperation;

        internal static IReadOnlyCollection<Tile2i> BuildFinalGeneratedDisturbedTiles(
            AccessSearchSnapshot snapshot,
            AccessSearchResult result,
            AccessSearchWorkspace? workspace = null,
            IDictionary<Tile2i, AccessProjectedTerrainEffect>? projectedWork = null)
        {
            if (result.V2Route != null)
            {
                var v2Disturbed = new HashSet<Tile2i>();
                if (!AccessV2Replay.TryReplay(
                        snapshot,
                        workspace ?? AccessSearchWorkspace.For(snapshot),
                        result.V2Route,
                        out AccessV2History replayedHistory,
                        out IReadOnlyList<AccessV2OriginProfile> generated,
                        out _, out _))
                    return v2Disturbed;
                for (int index = 0; index < generated.Count; index++)
                    for (int x = 0; x <= 4; x++)
                        for (int y = 0; y <= 4; y++)
                            v2Disturbed.Add(generated[index].Origin
                                + new RelTile2i(x, y));
                v2Disturbed.UnionWith(replayedHistory.CollectRayTiles());
                if (projectedWork != null)
                    foreach (Tile2i tile in replayedHistory.CollectRayTiles())
                        projectedWork[tile] = replayedHistory.GetProjectedTerrainEffect(tile);
                return v2Disturbed;
            }
            var disturbed = new HashSet<Tile2i>();
            var operationByIndex = new Dictionary<int, AccessHandoffOperation>();
            for (int index = 0; index < result.Path.Count; index++)
            {
                AccessSearchNode node = result.Path[index];
                if (!node.IsGround && node.Mode != AccessSearchMode.Existing
                    && node.HandoffOperation != AccessHandoffOperation.None)
                    operationByIndex[index] = node.HandoffOperation;
                if (!node.IsGround || node.HandoffOperation == AccessHandoffOperation.None)
                    continue;
                int spanLength = Math.Max(1, node.HandoffSpanLength);
                for (int spanIndex = Math.Max(0, index - spanLength);
                    spanIndex < index; spanIndex++)
                    if (!result.Path[spanIndex].IsGround
                        && result.Path[spanIndex].Mode != AccessSearchMode.Existing)
                        operationByIndex[spanIndex] = node.HandoffOperation;
            }

            AccessSearchNode? predecessor = null;
            GeneratedPathHistory replayHistory = GeneratedPathHistory.Empty;
            for (int index = 0; index < result.Path.Count; index++)
            {
                AccessSearchNode node = result.Path[index];
                if (!node.IsGround && node.Mode != AccessSearchMode.Existing
                    && TryGetProfile(snapshot, node, out AccessHeightProfile profile))
                {
                    AccessHandoffOperation operation = operationByIndex.TryGetValue(
                        index, out AccessHandoffOperation mapped)
                            ? mapped : node.HandoffOperation;
                    CalculateGeneratedEntryCost(
                        snapshot, node.Position, profile, node.EntryDirection, operation,
                        out AccessLandscapingCost landscaping, out _, out _,
                        history: replayHistory);
                    if (projectedWork != null && landscaping.IsFatal)
                    {
                        projectedWork.Clear();
                        return disturbed;
                    }
                    CollectProjectedWork(landscaping.RayHeightConstraints);
                    foreach (Tile2i tile in landscaping.DisturbedRayTiles)
                        disturbed.Add(tile);
                    for (int x = 0; x <= 4; x++)
                        for (int y = 0; y <= 4; y++)
                            disturbed.Add(node.Position + new RelTile2i(x, y));

                    AccessSideRayResult turnRay =
                        new AccessSideRayResult(0f, 0f, 0, false, false);
                    Tile2i turnCorner = default;
                    Tile2i turnDirection = default;
                    IReadOnlyList<AccessRayHeightConstraint>
                        turnRayConstraints =
                            Array.Empty<AccessRayHeightConstraint>();
                    if (predecessor.HasValue
                        && !predecessor.Value.IsGround
                        && predecessor.Value.Mode != AccessSearchMode.Existing
                        && TryGetProfile(snapshot, predecessor.Value,
                            out AccessHeightProfile predecessorProfile))
                    {
                        AccessHandoffOperation predecessorOperation =
                            operationByIndex.TryGetValue(index - 1,
                                out AccessHandoffOperation mappedPredecessor)
                                    ? mappedPredecessor
                                    : predecessor.Value.HandoffOperation;
                        turnRay = ScoreTurnOuterCorner(
                            snapshot, predecessor.Value.Position, predecessorProfile,
                            predecessor.Value.EntryDirection, node.EntryDirection,
                            GetGeneratedWorkOperation(predecessorOperation), null,
                            (tile, rayOperation) =>
                                replayHistory.HasRayAt(tile, rayOperation),
                            out turnCorner, out turnDirection);
                        foreach (Tile2i tile in MergeDisturbedRayTiles(
                            Array.Empty<Tile2i>(), turnCorner, turnDirection,
                            turnRay.DisturbedDistance, snapshot.VehicleClearanceRadius))
                            disturbed.Add(tile);
                        turnRayConstraints = BuildRayHeightConstraints(
                            snapshot, turnCorner,
                            GetProfileCornerHeight(
                                predecessor.Value.Position,
                                predecessorProfile,
                                turnCorner),
                            turnDirection, turnRay,
                            GetGeneratedWorkOperation(predecessorOperation),
                            snapshot.VehicleClearanceRadius);
                    }
                    if (projectedWork != null && turnRay.IsFatal)
                    {
                        projectedWork.Clear();
                        return disturbed;
                    }
                    CollectProjectedWork(turnRayConstraints);
                    replayHistory = replayHistory.WithGenerated(
                        node.Position, profile,
                        MergeDisturbedRayTiles(
                            landscaping.DisturbedRayTiles,
                            turnCorner, turnDirection,
                            turnRay.DisturbedDistance,
                            snapshot.VehicleClearanceRadius),
                        rayHeightConstraints: MergeRayHeightConstraints(
                            landscaping.RayHeightConstraints,
                            turnRayConstraints));
                }
                predecessor = node;
            }
            return disturbed;

            void CollectProjectedWork(IReadOnlyList<AccessRayHeightConstraint> constraints)
            {
                if (projectedWork == null)
                    return;
                foreach (AccessRayHeightConstraint constraint in constraints)
                {
                    projectedWork.TryGetValue(constraint.Tile, out AccessProjectedTerrainEffect effect);
                    effect.Merge(new AccessProjectedTerrainEffect
                    {
                        HasCutWork = !constraint.IsSafetyOnly && constraint.Operation == AccessSideRayOperation.Cut,
                        CutCeiling = constraint.Height,
                        HasFillWork = !constraint.IsSafetyOnly && constraint.Operation == AccessSideRayOperation.Fill,
                        FillFloor = constraint.Height,
                        HasCutSafety = constraint.IsSafetyOnly && constraint.Operation == AccessSideRayOperation.Cut,
                        HasFillSafety = constraint.IsSafetyOnly && constraint.Operation == AccessSideRayOperation.Fill,
                    });
                    projectedWork[constraint.Tile] = effect;
                }
            }
        }

        private static bool ValidateGeneratedPath(IReadOnlyList<AccessSearchNode> path,
            AccessSearchSnapshot snapshot, out string reason)
        {
            var profilesByOrigin = new Dictionary<Tile2i, AccessHeightProfile>();
            var cornerHeights = new Dictionary<Tile2i, int>();
            AccessSearchNode? predecessor = null;
            foreach (AccessSearchNode node in path)
            {
                if (node.IsGround || node.Mode == AccessSearchMode.Existing)
                {
                    predecessor = node;
                    continue;
                }
                if (!TryGetProfile(snapshot, node, out AccessHeightProfile profile))
                {
                    predecessor = node;
                    continue;
                }
                if (profilesByOrigin.ContainsKey(node.Position))
                {
                    reason = $"FinalOriginRevisit@{node.Position}";
                    return false;
                }
                Tile2i? allowedEdgeNeighbor = predecessor.HasValue
                    && !predecessor.Value.IsGround
                    && predecessor.Value.Mode != AccessSearchMode.Existing
                        ? predecessor.Value.Position
                        : (Tile2i?)null;
                foreach (Tile2i direction in s_originDirections)
                {
                    Tile2i neighbor = node.Position + new RelTile2i(
                        direction.X, direction.Y);
                    if (profilesByOrigin.ContainsKey(neighbor)
                        && (!allowedEdgeNeighbor.HasValue
                            || neighbor != allowedEdgeNeighbor.Value))
                    {
                        reason = $"FinalAdjacentSelfContact@{node.Position}:neighbor={neighbor}";
                        return false;
                    }
                }
                profilesByOrigin[node.Position] = profile;
                bool mismatch = false;
                Tile2i mismatchCorner = default;
                int oldMismatchHeight2 = 0;
                int newMismatchHeight2 = 0;
                profile.AddWorldCorners(node.Position, (p, h) =>
                {
                    if (cornerHeights.TryGetValue(p, out int old) && old != h)
                    {
                        mismatch = true;
                        mismatchCorner = p;
                        oldMismatchHeight2 = old;
                        newMismatchHeight2 = h;
                    }
                    else cornerHeights[p] = h;
                });
                if (mismatch)
                {
                    reason = $"FinalSelfContactCorner@{mismatchCorner}:oldH2={oldMismatchHeight2},newH2={newMismatchHeight2},origin={node.Position}";
                    return false;
                }
                predecessor = node;
            }
            reason = string.Empty;
            return true;
        }

        private static int Manhattan(Tile2i a, Tile2i b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        private static float GroundStepCost(Tile2i from, Tile2i to)
            => from.X != to.X && from.Y != to.Y
                ? GroundDiagonalCost
                : Manhattan(from, to);

        private static float OctileDistance(Tile2i a, Tile2i b)
        {
            int dx = Math.Abs(a.X - b.X);
            int dy = Math.Abs(a.Y - b.Y);
            int diagonal = Math.Min(dx, dy);
            return diagonal * GroundDiagonalCost + Math.Abs(dx - dy);
        }

        private static void Reject(Dictionary<string, int> rejections, string reason)
            => rejections[reason] = rejections.TryGetValue(reason, out int count) ? count + 1 : 1;

        private static AccessSearchResult Failed(string reason, Tile2i start, int visited,
            Dictionary<string, int> rejections,
            AccessSearchDiagnostics? diagnostics = null)
            => new AccessSearchResult(false, reason, start, Array.Empty<AccessSearchNode>(), 0f, visited,
                rejections, 0f, 0f, 0f, 0f, 0f,
                AccessReachedGoalKind.None, diagnostics: diagnostics);

        internal sealed class GeneratedPathHistory
        {
            public static readonly GeneratedPathHistory Empty = new GeneratedPathHistory();

            private readonly GeneratedPathHistory? m_parent;
            private readonly Tile2i m_origin;
            private readonly AccessHeightProfile m_profile;
            private readonly IReadOnlyList<Tile2i> m_rayDisturbedTiles;
            private readonly IReadOnlyList<Tile2i> m_handoffEscapeTiles;
            private readonly Dictionary<Tile2i, float> m_cutSupportCeilings;
            private readonly Dictionary<Tile2i, float> m_fillSurfaceFloors;
            private readonly int m_minRayX = int.MaxValue, m_minRayY = int.MaxValue;
            private readonly int m_maxRayX = int.MinValue, m_maxRayY = int.MinValue;
            private readonly bool m_hasGenerated;

            public int Depth { get; }
            public int RayConstraintCount { get; }

            private GeneratedPathHistory()
            {
                m_rayDisturbedTiles = Array.Empty<Tile2i>();
                m_handoffEscapeTiles = Array.Empty<Tile2i>();
                m_cutSupportCeilings = new Dictionary<Tile2i, float>();
                m_fillSurfaceFloors = new Dictionary<Tile2i, float>();
            }

            private GeneratedPathHistory(
                GeneratedPathHistory parent,
                Tile2i origin,
                AccessHeightProfile profile,
                IReadOnlyList<Tile2i> rayDisturbedTiles,
                IReadOnlyList<Tile2i>? handoffEscapeTiles = null,
                IReadOnlyList<AccessRayHeightConstraint>? rayHeightConstraints = null)
            {
                m_parent = parent;
                m_origin = origin;
                m_profile = profile;
                m_rayDisturbedTiles = rayDisturbedTiles;
                m_handoffEscapeTiles = handoffEscapeTiles ?? Array.Empty<Tile2i>();
                m_cutSupportCeilings = new Dictionary<Tile2i, float>();
                m_fillSurfaceFloors = new Dictionary<Tile2i, float>();
                if (rayHeightConstraints != null)
                {
                    for (int index = 0; index < rayHeightConstraints.Count; index++)
                    {
                        AccessRayHeightConstraint constraint = rayHeightConstraints[index];
                        m_minRayX = Math.Min(m_minRayX, constraint.Tile.X);
                        m_minRayY = Math.Min(m_minRayY, constraint.Tile.Y);
                        m_maxRayX = Math.Max(m_maxRayX, constraint.Tile.X);
                        m_maxRayY = Math.Max(m_maxRayY, constraint.Tile.Y);
                        if (constraint.Operation == AccessSideRayOperation.Cut)
                        {
                            if (!m_cutSupportCeilings.TryGetValue(
                                    constraint.Tile, out float existing)
                                || constraint.Height < existing)
                                m_cutSupportCeilings[constraint.Tile] = constraint.Height;
                        }
                        else if (constraint.Operation == AccessSideRayOperation.Fill)
                        {
                            if (!m_fillSurfaceFloors.TryGetValue(
                                    constraint.Tile, out float existing)
                                || constraint.Height > existing)
                                m_fillSurfaceFloors[constraint.Tile] = constraint.Height;
                        }
                    }
                }
                RayConstraintCount = parent.RayConstraintCount
                    + m_cutSupportCeilings.Count
                    + m_fillSurfaceFloors.Count;
                m_hasGenerated = true;
                Depth = parent.Depth + 1;
            }

            public bool HasContactOrUnstableBank(AccessSearchSnapshot? snapshot,
                Tile2i origin, AccessHeightProfile profile, Tile2i? allowedNeighbor, out string reason)
            {
                float slope2 = snapshot == null ? float.PositiveInfinity
                    : 2f * Math.Min(snapshot.DumpingMaterialSlope, snapshot.FallbackMiningSlope);
                int center = profile.Center2;
                for (var history = this; history != null && history.m_hasGenerated; history = history.m_parent)
                {
                    if (history.m_origin == origin)
                    {
                        reason = "PathSelfContact";
                        return true;
                    }
                    int dx = history.m_origin.X - origin.X, dy = history.m_origin.Y - origin.Y;
                    int absX = Math.Abs(dx), absY = Math.Abs(dy);
                    bool edge = absX + absY == 4 && (dx == 0 || dy == 0);
                    if (edge && history.m_origin != allowedNeighbor)
                    {
                        reason = "PathAdjacentSelfContact";
                        return true;
                    }

                    // Bound the grade across switchbacks even beyond the capped
                    // cost rays. A ramp corner is at most half a level off center.
                    int runX = Math.Max(0, absX - 4);
                    int runY = Math.Max(0, absY - 4);
                    int longest = Math.Max(runX, runY);
                    var other = history.m_profile;
                    if (longest != 0 && (snapshot == null || !snapshot.AllowsMixedWork
                        || Math.Abs(center - other.Center2) + 2 <= slope2 * longest)) continue;
                    // Coincident corners must match exactly, including both
                    // ends of the edge shared with the immediate predecessor.
                    float limit = longest == 0 ? 0f
                        : (longest + 0.41421356f * Math.Min(runX, runY)) * slope2;
                    int ax = dx > 0 ? 4 : 0, ay = dy > 0 ? 4 : 0;
                    int bx = dx < 0 ? 4 : 0, by = dy < 0 ? 4 : 0;
                    if (TooSteep(ax, ay, bx, by)
                        || (dx == 0 && TooSteep(4, ay, 4, by))
                        || (dy == 0 && TooSteep(ax, 4, bx, 4)))
                    {
                        reason = longest == 0 ? "PathSelfContact" : "PathUnstableBank";
                        return true;
                    }

                    bool TooSteep(int x, int y, int u, int v)
                        => Math.Abs(profile.GetHeight2NumeratorAt(x, y)
                            - other.GetHeight2NumeratorAt(u, v)) > limit * 16f + 0.0001f;
                }
                reason = string.Empty;
                return false;
            }

            public bool IsGroundDisturbed(
                Tile2i tile,
                Tile2i? exceptGeneratedOrigin = null)
            {
                for (GeneratedPathHistory? history = this;
                    history != null && history.m_hasGenerated;
                    history = history.m_parent)
                {
                    for (int i = 0; i < history.m_rayDisturbedTiles.Count; i++)
                        if (history.m_rayDisturbedTiles[i] == tile)
                            return true;
                    Tile2i origin = history.m_origin;
                    if (exceptGeneratedOrigin.HasValue
                        && origin == exceptGeneratedOrigin.Value)
                        continue;
                    if (tile.X >= origin.X && tile.X <= origin.X + 4
                        && tile.Y >= origin.Y && tile.Y <= origin.Y + 4)
                    {
                        bool isHandoffEscape = false;
                        for (int i = 0; i < history.m_handoffEscapeTiles.Count; i++)
                            if (history.m_handoffEscapeTiles[i] == tile)
                            {
                                isHandoffEscape = true;
                                break;
                            }
                        if (!isHandoffEscape)
                            return true;
                    }
                }
                return false;
            }

            public bool IsProfileBlockedByRayEnvelope(
                Tile2i origin,
                AccessHeightProfile profile,
                out AccessSideRayOperation blockingOperation)
                => IsProfileBlockedByRayEnvelope(
                    null, origin, profile, out blockingOperation);

            public bool IsProfileBlockedByRayEnvelope(
                AccessSearchSnapshot? snapshot,
                Tile2i origin,
                AccessHeightProfile profile,
                out AccessSideRayOperation blockingOperation)
            {
                const float epsilon = 0.0001f;
                for (GeneratedPathHistory? history = this;
                    history != null && history.m_hasGenerated;
                    history = history.m_parent)
                {
                    if (history.RayConstraintCount == 0) break;
                    if (origin.X > history.m_maxRayX || origin.X + 4 < history.m_minRayX
                        || origin.Y > history.m_maxRayY || origin.Y + 4 < history.m_minRayY)
                        continue;
                    for (int y = 0; y <= 4; y++)
                    {
                        for (int x = 0; x <= 4; x++)
                        {
                            Tile2i tile = origin + new RelTile2i(x, y);
                            bool cut = history.m_cutSupportCeilings.TryGetValue(tile, out float cutCeiling);
                            bool fill = history.m_fillSurfaceFloors.TryGetValue(tile, out float fillFloor);
                            if (!cut && !fill) continue;
                            float height = profile.GetHeight2NumeratorAt(x, y) / 32f;
                            float terrainHeight = 0f;
                            AccessTerrainSampleKind sampleKind = snapshot != null
                                ? snapshot.GetSideRayTerrainSample(
                                    tile, out terrainHeight)
                                : AccessTerrainSampleKind.MissingSnapshot;
                            bool hasTerrain = sampleKind
                                    != AccessTerrainSampleKind.MissingSnapshot
                                && sampleKind
                                    != AccessTerrainSampleKind.PhysicalMapEdge;
                            if (cut && height > cutCeiling + epsilon)
                            {
                                if (hasTerrain && height < terrainHeight - epsilon)
                                    continue;
                                blockingOperation = AccessSideRayOperation.Cut;
                                return true;
                            }
                            if (fill && height < fillFloor - epsilon)
                            {
                                if (hasTerrain && height > terrainHeight + epsilon)
                                    continue;
                                blockingOperation = AccessSideRayOperation.Fill;
                                return true;
                            }
                        }
                    }
                }
                blockingOperation = AccessSideRayOperation.None;
                return false;
            }

            public bool HasRayAt(
                Tile2i tile,
                AccessSideRayOperation operation)
            {
                for (GeneratedPathHistory? history = this;
                    history != null && history.m_hasGenerated;
                    history = history.m_parent)
                {
                    if (history.RayConstraintCount == 0) break;
                    if (tile.X < history.m_minRayX || tile.X > history.m_maxRayX
                        || tile.Y < history.m_minRayY || tile.Y > history.m_maxRayY)
                        continue;
                    if (operation == AccessSideRayOperation.Cut
                        && history.m_cutSupportCeilings.ContainsKey(tile))
                        return true;
                    if (operation == AccessSideRayOperation.Fill
                        && history.m_fillSurfaceFloors.ContainsKey(tile))
                        return true;
                }
                return false;
            }

            public GeneratedPathHistory WithGenerated(
                Tile2i origin,
                AccessHeightProfile profile,
                IEnumerable<Tile2i> disturbedRayTiles,
                IReadOnlyList<Tile2i>? handoffEscapeTiles = null,
                IReadOnlyList<AccessRayHeightConstraint>? rayHeightConstraints = null)
            {
                IReadOnlyList<Tile2i> rayTiles = disturbedRayTiles as IReadOnlyList<Tile2i>
                    ?? new List<Tile2i>(disturbedRayTiles).ToArray();
                return new GeneratedPathHistory(
                    this, origin, profile, rayTiles, handoffEscapeTiles,
                    rayHeightConstraints);
            }

            public GeneratedPathHistory ReplaceLatestGeneratedRays(
                Tile2i origin,
                AccessHeightProfile profile,
                IEnumerable<Tile2i> disturbedRayTiles,
                IReadOnlyList<Tile2i>? handoffEscapeTiles = null)
            {
                if (!m_hasGenerated || m_origin != origin)
                    return this;
                GeneratedPathHistory parent = m_parent ?? Empty;
                IReadOnlyList<Tile2i> rayTiles = disturbedRayTiles as IReadOnlyList<Tile2i>
                    ?? new List<Tile2i>(disturbedRayTiles).ToArray();
                return new GeneratedPathHistory(
                    parent, origin, profile, rayTiles, handoffEscapeTiles);
            }

            public bool TryReplaceLatestGeneratedSpan(
                IReadOnlyList<AccessHandoffSpanCell> cells,
                IReadOnlyList<IReadOnlyList<Tile2i>> disturbedRayTiles,
                IReadOnlyList<Tile2i> handoffEscapeTiles,
                out GeneratedPathHistory replacement)
            {
                replacement = this;
                if (cells.Count == 0 || cells.Count != disturbedRayTiles.Count)
                    return false;

                GeneratedPathHistory? cursor = this;
                for (int index = cells.Count - 1; index >= 0; index--)
                {
                    if (cursor == null || !cursor.m_hasGenerated
                        || cursor.m_origin != cells[index].Origin)
                        return false;
                    cursor = cursor.m_parent;
                }

                GeneratedPathHistory rebuilt = cursor ?? Empty;
                for (int index = 0; index < cells.Count; index++)
                {
                    AccessHandoffSpanCell cell = cells[index];
                    rebuilt = new GeneratedPathHistory(
                        rebuilt,
                        cell.Origin,
                        cell.Profile,
                        disturbedRayTiles[index],
                        handoffEscapeTiles);
                }
                replacement = rebuilt;
                return true;
            }

        }

        internal readonly struct QueueEntry
        {
            public AccessSearchNode Node { get; }
            public float PathCost { get; }
            public float Priority { get; }
            public float Heuristic { get; }
            public QueueEntry(
                AccessSearchNode node,
                float pathCost,
                float priority,
                float heuristic)
            {
                Node = node;
                PathCost = pathCost;
                Priority = priority;
                Heuristic = heuristic;
            }
        }

        internal sealed class MinQueue
        {
            private readonly List<QueueEntry> m_items = new List<QueueEntry>();
            public int Count => m_items.Count;
            public void Push(QueueEntry entry)
            {
                m_items.Add(entry);
                int i = m_items.Count - 1;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (!Less(m_items[i], m_items[parent])) break;
                    (m_items[i], m_items[parent]) = (m_items[parent], m_items[i]);
                    i = parent;
                }
            }
            public QueueEntry Pop()
            {
                QueueEntry result = m_items[0];
                int last = m_items.Count - 1;
                m_items[0] = m_items[last];
                m_items.RemoveAt(last);
                int i = 0;
                while (i < m_items.Count)
                {
                    int left = i * 2 + 1, right = left + 1, smallest = i;
                    if (left < m_items.Count && Less(m_items[left], m_items[smallest])) smallest = left;
                    if (right < m_items.Count && Less(m_items[right], m_items[smallest])) smallest = right;
                    if (smallest == i) break;
                    (m_items[i], m_items[smallest]) = (m_items[smallest], m_items[i]);
                    i = smallest;
                }
                return result;
            }
            private static bool Less(QueueEntry a, QueueEntry b)
            {
                int priority = a.Priority.CompareTo(b.Priority);
                if (priority != 0) return priority < 0;
                int heuristic = a.Heuristic.CompareTo(b.Heuristic);
                if (heuristic != 0) return heuristic < 0;
                int path = a.PathCost.CompareTo(b.PathCost);
                if (path != 0) return path < 0;
                int x = a.Node.Position.X.CompareTo(b.Node.Position.X);
                if (x != 0) return x < 0;
                int y = a.Node.Position.Y.CompareTo(b.Node.Position.Y);
                if (y != 0) return y < 0;
                int height = a.Node.Height2.CompareTo(b.Node.Height2);
                if (height != 0) return height < 0;
                return (int)a.Node.Mode < (int)b.Node.Mode;
            }
        }
    }
}
