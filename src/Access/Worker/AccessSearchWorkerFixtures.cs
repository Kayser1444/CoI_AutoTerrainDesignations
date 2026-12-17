using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Mafi;

namespace AutoTerrainDesignations.Access.Worker
{
    internal static class AccessSearchWorkerFixtures
    {
#if ATD_REPLAY_LAB
        // Standalone runner only. Exercise the actual background thread,
        // embedded model and review handoff without a Unity UI or live world.
        internal static string ValidateReview(AccessPathRequest request, string action)
        {
            if (request.RequiredWidth is not (1 or 2) || (action != "accept" && action != "refine" && action != "cancel"))
                throw new ArgumentException("Expected V1 or V2 and accept, refine or cancel.");
            if (request.RequiredWidth == 1)
            {
                ValidateNarrowCorridor();
                ValidateIntermediateGround();
            }
            var worker = AccessSearchWorker.Shared;
            const int world = 82001;
            worker.SetCurrentWorld(world);
            var review = new AccessRouteReview();
            var job = new AccessSearchWorkerJob(8200101, world, request, review: review);
            var timer = Stopwatch.StartNew();
            if (!worker.TrySubmit(job, out string failure))
                throw new InvalidOperationException(failure);
            try
            {
                AccessSearchExecutionOutcome? first = null, previous = null;
                double firstMs = 0;
                int offers = 0;
                while (timer.Elapsed.TotalSeconds < request.Snapshot.Policy.SearchTimeoutSeconds + 5)
                {
                    bool finished = worker.TryConsumeTerminal(job.JobId, world, out var terminal);
                    if (terminal?.IsFaulted == true)
                        throw new InvalidOperationException(terminal.Fault + terminal.Stack);
                    review.Poll(terminal);
                    var shown = review.Displayed ?? review.Accepted;
                    if (shown != null && !ReferenceEquals(shown, previous))
                    {
                        if (!shown.SearchResult.Success || !shown.Plan.IsValid
                            || (shown.SearchResult.V2Route == null) != (request.RequiredWidth == 1)
                            || AccessRouteReview.PreviewPoints(shown.SearchResult).Count() < 2
                            || (previous != null && (shown.SearchResult.Cost >= previous.SearchResult.Cost
                                || review.TryAccept(previous))))
                            throw new InvalidOperationException("Invalid offer or stale button accepted.");
                        offers++;
                        previous = shown;
                        if (first == null)
                        {
                            first = shown;
                            firstMs = timer.Elapsed.TotalMilliseconds;
                            if (action != "refine")
                            {
                                if (finished) throw new InvalidOperationException("No active refinement to interrupt.");
                                if (action == "accept" && (!review.TryAccept(shown) || review.TryAccept(shown)))
                                    throw new InvalidOperationException("Expected exactly one acceptance.");
                                worker.Cancel(job.JobId, "FixtureStopRefinement");
                            }
                        }
                    }
                    if (finished)
                    {
                        if (first == null || terminal?.Outcome == null || review.FirstOffer == null
                            || review.FirstOffer.Value.ReadyMs > firstMs
                            || review.FirstOffer.Value.Cost < first.SearchResult.Cost)
                            throw new InvalidOperationException("Missing or inconsistent first offer or terminal.");
                        if (action == "refine")
                        {
                            if (shown == null || review.Displayed != null
                                || !ReferenceEquals(review.Accepted, terminal.Outcome) || review.TryAccept(shown))
                                throw new InvalidOperationException("Final route was not accepted exactly once.");
                            // Completion can race the first paint, or arrive with a
                            // cancellation after a previous offer has been painted.
                            var fast = new AccessRouteReview();
                            fast.Poll(terminal);
                            if (!ReferenceEquals(fast.Accepted, shown))
                                throw new InvalidOperationException("Fast completion lost the valid route.");
                            var cancelled = new AccessRouteReview();
                            cancelled.Publish(first, "first", firstMs);
                            cancelled.Poll(null);
                            cancelled.Poll(AccessSearchWorkerTerminal.Completed(job,
                                AccessSearchExecutionCore.CreateCancelled(request, "Test")));
                            if (cancelled.Accepted != null || cancelled.TryAccept(first))
                                throw new InvalidOperationException("Cancellation accepted an obsolete route.");
                            // Simulate a publication between painting and clicking.
                            var race = new AccessRouteReview();
                            race.Publish(first, "first", firstMs);
                            race.Poll(null);
                            race.Publish(shown, "last", timer.Elapsed.TotalMilliseconds);
                            if (!race.TryAccept(first))
                                throw new InvalidOperationException("Displayed route could not be accepted.");
                            race.Poll(terminal);
                            if (!ReferenceEquals(race.Accepted, first))
                                throw new InvalidOperationException("Concurrent improvement changed the selection.");
                        }
                        else if (terminal.Outcome.SearchResult.FailureReason != "SearchCancelled"
                            || !ReferenceEquals(review.Accepted, action == "accept" ? first : null))
                            throw new InvalidOperationException("Interrupted refinement lost the decision.");
                        string hash = review.Accepted == null ? "none" : AccessSearchReplayRecorder.Sha256(
                            AccessSearchReplayCanonical.Serialize(review.Accepted.SearchResult, review.Accepted.Plan));
                        return FormattableString.Invariant(
                            $"action={action} width={request.RequiredWidth} offers={offers} firstMs={firstMs:0.000} totalMs={timer.Elapsed.TotalMilliseconds:0.000} firstCost={first.SearchResult.Cost:R} selectedCost={review.Accepted?.SearchResult.Cost:R} hash={hash}");
                    }
                    Thread.Sleep(5);
                }
                throw new TimeoutException("No hybrid terminal.");
            }
            finally { worker.Abandon(job.JobId, "FixtureDisposed"); }
        }

        private static void ValidateIntermediateGround()
        {
            // As in New Haven Cluster 2, the first ramp reaches a stretch of
            // drivable terrain. A second ramp must leave it to reach the tower.
            var heights = new Dictionary<Tile2i, int>();
            for (int y = 0; y <= 28; y++)
            for (int x = 0; x <= 76; x++)
                heights[new Tile2i(x, y)] = 8;
            var start = new Tile2i(8, 12);
            var goal = new Tile2i(72, 14);
            var fixedWork = new Dictionary<Tile2i, AccessHeightProfile>
                { [start] = new AccessHeightProfile(8, 8, 8, 8) };
            var centers = new Dictionary<Tile2i, int>
                { [start] = 8, [new Tile2i(12, 12)] = 8, [new Tile2i(60, 12)] = 8 };
            var ground = new HashSet<Tile2i>();
            for (int x = 16; x <= 72; x++)
                if (x <= 60 || x >= 64) ground.Add(new Tile2i(x, 14));

            var network = AccessBandCostNetwork.LoadEmbedded(true);
            HashSet<Tile2i>? Propose(bool useAStar)
            {
                var snapshot = new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(76, 28), goal,
                    4, 12, true, true, useAStar, 1f, 1f, heights, centers, fixedWork, fixedWork.Keys,
                    ground, new[] { goal }, Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                    Array.Empty<AccessDurabilityCorner>(), vehicleWidth: 3,
                    policy: AccessSearchPolicySnapshot.MiningExperiment(1f));
                var request = new AccessPathRequest("intermediate-ground", snapshot,
                    new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { start }),
                    new AccessPathEndpoint(AccessPathEndpointKind.GroundTiles, new[] { goal }),
                    1, AccessPathIntent.ConstructAccessway);
                var planner = new AccessNeuralCorridor(Stopwatch.StartNew(), TimeSpan.FromSeconds(5), 1);
                return planner.Build(request, network);
            }

            foreach (bool useAStar in new[] { true, false })
            {
                var mask = Propose(useAStar);
                if (mask == null || !mask.Contains(AccessCorridor.Cell(new Tile2i(14, 14)))
                    || !mask.Contains(AccessCorridor.Cell(new Tile2i(62, 14)))
                    || mask.Contains(AccessCorridor.Cell(new Tile2i(38, 14))))
                    throw new InvalidOperationException("Lost a ramp across intermediate V1 ground.");
            }
            // Both sides of the cut share a coarse cell. Never join them by proximity.
            ground.Remove(new Tile2i(36, 14));
            if (Propose(true) != null)
                throw new InvalidOperationException("V1 guidance bridged disconnected ground.");
        }

        private static void ValidateNarrowCorridor()
        {
            // Only three collinear origins are available for construction.
            // A second lane or a ground detour is impossible.
            var heights = new Dictionary<Tile2i, int>();
            for (int y = 0; y <= 32; y++)
            for (int x = 0; x <= 32; x++)
                heights[new Tile2i(x, y)] = 6;
            var centers = new Dictionary<Tile2i, int>();
            for (int x = 8; x <= 24; x += 4)
                centers[new Tile2i(x, 12)] = 6;
            Tile2i start = new Tile2i(8, 12), goal = new Tile2i(24, 12);
            var flat = new AccessHeightProfile(8, 8, 8, 8);
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>
                { [start] = flat, [goal] = flat };
            var snapshot = new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(32, 32), goal,
                4, 12, true, true, true, 1f, 1f, heights, centers, profiles, profiles.Keys,
                Array.Empty<Tile2i>(), Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(), Array.Empty<AccessDurabilityCorner>(), vehicleWidth: 3,
                policy: AccessSearchPolicySnapshot.MiningExperiment(1f));
            var request = new AccessPathRequest("one-lane-gap", snapshot,
                new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { start }),
                new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { goal }),
                1, AccessPathIntent.ConstructAccessway);
            var blocked = AccessSearchExecutionCore.Execute(request,
                new AccessCorridor.SearchControl(Stopwatch.StartNew(),
                    TimeSpan.FromSeconds(5), new HashSet<Tile2i>(), keepGround: true));
            if (blocked.SearchResult.Success || blocked.SearchResult.FailureReason != "NoInitialSuccessor")
                throw new InvalidOperationException("V1 escaped the empty construction mask.");

            bool guided = false;
            var route = AccessHybridSearch.Execute(request, 5, 3,
                () => AccessBandCostNetwork.LoadEmbedded(true), null,
                (_, source, __) => guided |= source == "narrow");
            if (!guided || !route.SearchResult.Success || !route.Plan.IsValid
                || route.SearchResult.ReachedGoalKind != AccessReachedGoalKind.FixedNetwork
                || route.SearchResult.Path.Any(n => n.IsGround || n.Position.Y != 12))
                throw new InvalidOperationException("Single-lane fixed goal failed: "
                    + route.SearchResult.FailureReason + " " + route.Plan.FailureReason);

            var review = new AccessRouteReview();
            var job = new AccessSearchWorkerJob(1, 1, request, review: review);
            review.Poll(AccessSearchWorkerTerminal.Completed(job, blocked));
            if (review.Accepted != null || review.Displayed != null)
                throw new InvalidOperationException("An infeasible route was selected.");
        }
#endif

        private static void ValidateMineCorridor()
        {
            // A flat mine can drive on its fixed profiles. Only the east
            // end is near the tower, but every interior pair is a start.
            var heights = new Dictionary<Tile2i, int>();
            var centers = new Dictionary<Tile2i, int>();
            var profiles = new Dictionary<Tile2i, AccessHeightProfile>();
            for (int x = 0; x <= 96; x++)
            for (int y = 0; y <= 32; y++)
            {
                var tile = new Tile2i(x, y);
                heights[tile] = 0;
                if (x % 4 != 0 || y % 4 != 0) continue;
                centers[tile] = 0;
                if (x >= 8 && x <= 80 && y >= 8 && y <= 24)
                    profiles[tile] = new AccessHeightProfile(0, 0, 0, 0);
            }
            var goal = new Tile2i(92, 16);
            var snapshot = new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(96, 32), goal,
                -2, 2, true, true, true, 1f, 1f, heights, centers, profiles, profiles.Keys,
                heights.Keys, new[] { goal }, Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>(), vehicleWidth: 5, vehicleClearanceRadius: 2);
            var endpoints = V2.AccessV2FrontageDiscovery.Build(snapshot, profiles.Keys.ToList());
            var request = new AccessPathRequest("paired-mine", snapshot,
                new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, profiles.Keys.ToList()),
                new AccessPathEndpoint(Array.Empty<Tile2i>(), new[] { goal }), 2,
                AccessPathIntent.ConstructAccessway, float.MaxValue, endpoints);
            var timer = Stopwatch.StartNew();
            var planner = new AccessNeuralCorridor(timer, TimeSpan.FromSeconds(5), 1);
            var mask = planner.Build(request, null);
            if (mask == null || mask.Contains(AccessCorridor.Cell(new Tile2i(12, 16))))
                throw new InvalidOperationException("The guided mine crossing included the entire launch area.");

            CheckStages(request, expectFull: false);
            // With only central launches the wider mask no longer covers
            // the far end of this mine. Keep the unrestricted pass then.
            CheckStages(new AccessPathRequest("central-launch", snapshot, request.Start,
                request.Goal, 2, request.Intent, float.MaxValue, endpoints.ForStartTier(0)), expectFull: true);

            void CheckStages(AccessPathRequest input, bool expectFull)
            {
                var stages = new List<AccessSearchStage>();
                var result = AccessHybridSearch.Execute(input, 5, 3,
                    () => AccessBandCostNetwork.LoadEmbedded(false), null, (_, _, _) => { },
                    stageChanged: stages.Add);
                bool full = stages.Contains(AccessSearchStage.FullAStar)
                    || stages.Contains(AccessSearchStage.FullDijkstra);
                if (!result.SearchResult.Success || !result.Plan.IsValid
                    || !stages.Contains(AccessSearchStage.Wider) || full != expectFull)
                    throw new InvalidOperationException($"Unexpected mine search {input.RequestId} "
                        + $"{string.Join(",", stages)} {result.SearchResult.FailureReason} {result.Plan.FailureReason}");
            }
        }

        private static void ValidateHillsideGrade()
        {
            // Eight levels cannot fit in three cells. The relaxed graph used
            // to traverse the same ramp repeatedly at different elevations.
            var heights = new Dictionary<Tile2i, int>();
            for (int y = 0; y <= 48; y++)
            for (int x = 0; x <= 32; x++)
                heights[new Tile2i(x, y)] = 16;

            HashSet<Tile2i>? Propose(bool hillside, int padding = 1)
            {
                var start = new Tile2i(8, 12);
                var goal = new Tile2i(24, hillside ? 40 : 12);
                var profiles = new Dictionary<Tile2i, AccessHeightProfile>
                {
                    [start] = new AccessHeightProfile(8, 8, 8, 8),
                    [goal] = new AccessHeightProfile(24, 24, 24, 24)
                };
                var centers = new Dictionary<Tile2i, int>();
                for (int x = 12; x < goal.X; x += 4)
                    centers[new Tile2i(x, 12)] = 16;
                for (int y = 16; y <= goal.Y; y += 4)
                    centers[new Tile2i(20, y)] = 16;
                var snapshot = new AccessSearchSnapshot(Tile2i.Zero, new Tile2i(32, 48), goal,
                    6, 26, true, true, true, 1f, 1f, heights, centers, profiles, profiles.Keys,
                    Array.Empty<Tile2i>(), Array.Empty<Tile2i>(), Array.Empty<Tile2i>(),
                    Array.Empty<Tile2i>(), Array.Empty<AccessDurabilityCorner>(), vehicleWidth: 3,
                    dumpingMaterialSlope: 0.34f, fallbackMiningSlope: 0.34f);
                var request = new AccessPathRequest("hillside", snapshot,
                    new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { start }),
                    new AccessPathEndpoint(AccessPathEndpointKind.FixedProfiles, new[] { goal }),
                    1, AccessPathIntent.ConstructAccessway);
                var timer = Stopwatch.StartNew();
                var planner = new AccessNeuralCorridor(timer, TimeSpan.FromSeconds(5), padding);
                var mask = planner.Build(request, null);
                if (hillside && mask != null)
                {
                    var control = new AccessCorridor.SearchControl(timer, TimeSpan.FromSeconds(5),
                        mask, keepGround: true, planner: planner);
                    var first = new Tile2i(14, 14);
                    if (!control.Contains!(first, false, 9)
                        || !control.Contains(first, true, 48)
                        || control.Contains(first, false, 48) != (padding > 1))
                        throw new InvalidOperationException("The elevation band must only limit the narrow construction pass.");
                }
                return mask;
            }

            if (Propose(false) != null)
                throw new InvalidOperationException("Guidance gained height by doubling back on the same ramp.");
            if (Propose(true) == null || Propose(true, 2) == null)
                throw new InvalidOperationException("Guidance lost the hillside climb with room for a landing.");
        }

        internal static bool ValidateAll(out string failure)
        {
            try
            {
                ValidateHillsideGrade();
                ValidateMineCorridor();
                if (!AutoDepthDesignation
                    .ValidateCreateDesignationsWorkerCancellationFixture(
                        out failure))
                    return false;

                AccessPathRequest request = CreateRequest("worker-parity");
#if ATD_REPLAY_LAB
                var cooperativeWorkspace =
                    new AccessSearchWorkspace(request.Snapshot);
                AccessSearchResult cooperativeResult =
                    AccessPathSearch.FindPath(request, cooperativeWorkspace);
                AccessDesignationPlan cooperativePlan =
                    cooperativeResult.Success
                        ? AccessPathMaterializer.Materialize(
                            cooperativeWorkspace, cooperativeResult)
                        : AccessDesignationPlan.Invalid(
                            cooperativeResult.FailureReason,
                            cooperativeResult.StartOrigin);
                byte[] expected = AccessSearchReplayCanonical.Serialize(
                    cooperativeResult, cooperativePlan);
#endif

                const int world = 81001;
                AccessSearchWorker worker = AccessSearchWorker.Shared;
                worker.SetCurrentWorld(world);
                var job = new AccessSearchWorkerJob(
                    8100101, world, request, captureOverlay: true);
                if (!worker.TrySubmit(job, out string submitFailure))
                {
                    failure = "Worker parity submit failed: " + submitFailure;
                    return false;
                }
                if (!WaitForTerminal(
                        worker, job, out AccessSearchWorkerTerminal? terminal)
                    || terminal == null
                    || terminal.IsFaulted
                    || terminal.Outcome == null)
                {
                    failure = "Worker parity job did not complete cleanly: "
                        + (terminal?.Fault ?? "timeout");
                    return false;
                }
#if ATD_REPLAY_LAB
                byte[] actual = AccessSearchReplayCanonical.Serialize(
                    terminal.Outcome.SearchResult,
                    terminal.Outcome.Plan);
                if (!expected.SequenceEqual(actual))
                {
                    failure = "Worker and cooperative canonical outcomes differ.";
                    return false;
                }
#endif
                var overlaySamples =
                    new List<AccessSearchWorkerOverlaySample>();
                worker.DrainOverlay(
                    job.JobId, overlaySamples, int.MaxValue);
                if (overlaySamples.Count == 0)
                {
                    failure =
                        "Overlay-enabled worker search delivered zero node samples. "
                        + "visited=" + terminal.Outcome.SearchResult.VisitedNodes
                        + " dropped=" + terminal.DroppedOverlaySamples;
                    return false;
                }

                var cancelledJob = new AccessSearchWorkerJob(
                    8100102, world, CreateRequest("worker-cancel"));
                if (!worker.TrySubmit(
                        cancelledJob, out string cancelSubmitFailure))
                {
                    failure = "Worker cancellation submit failed: "
                        + cancelSubmitFailure;
                    return false;
                }
                Stopwatch cancellation = Stopwatch.StartNew();
                worker.Cancel(cancelledJob.JobId, "FixtureCancellation");
                if (!WaitForTerminal(
                        worker, cancelledJob,
                        out AccessSearchWorkerTerminal? cancelledTerminal)
                    || cancelledTerminal?.Outcome == null
                    || !string.Equals(
                        cancelledTerminal.Outcome.SearchResult.FailureReason,
                        "SearchCancelled", StringComparison.Ordinal))
                {
                    failure = "Worker did not acknowledge cancellation.";
                    return false;
                }
                cancellation.Stop();
                if (cancellation.ElapsedMilliseconds > 250)
                {
                    failure = "Worker cancellation acknowledgment exceeded "
                        + "250 ms: " + cancellation.ElapsedMilliseconds + " ms.";
                    return false;
                }

                var disposableJob = new AccessSearchWorkerJob(
                    8100103, world, CreateRequest("worker-dispose", 200));
                var disposableWork = new ATDAccesswayCoroutineWork(
                    control => RunDisposableWorkerJob(
                        control, worker, disposableJob),
                    () => ATDAccesswayRequestResult.Succeeded(),
                    () => 1);
                if (!disposableWork.Advance())
                {
                    failure = "Disposable worker fixture did not yield.";
                    return false;
                }
                bool activeObserved = SpinWait.SpinUntil(
                    () => worker.TryReadProgress(
                            disposableJob.JobId,
                            out AccessSearchWorkerProgress? progress)
                        && progress != null
                        && !string.Equals(
                            progress.Phase,
                            "Queued for access search worker",
                            StringComparison.Ordinal),
                    millisecondsTimeout: 1000);
                if (!activeObserved)
                {
                    disposableWork.Dispose();
                    worker.TryConsumeTerminal(
                        disposableJob.JobId,
                        disposableJob.WorldGeneration,
                        out _);
                    failure =
                        "Disposable worker fixture did not observe active search.";
                    return false;
                }
                disposableWork.Dispose();

                var recoveryJob = new AccessSearchWorkerJob(
                    8100104, world, CreateRequest("worker-recovery"));
                string recoveryFailure = string.Empty;
                bool recovered = SpinWait.SpinUntil(
                    () => worker.TrySubmit(
                        recoveryJob, out recoveryFailure),
                    millisecondsTimeout: 500);
                if (!recovered)
                {
                    worker.TryConsumeTerminal(
                        disposableJob.JobId,
                        disposableJob.WorldGeneration,
                        out _);
                    failure = "Disposed worker job was not reclaimed: "
                        + recoveryFailure;
                    return false;
                }
                worker.Cancel(recoveryJob.JobId, "FixtureCleanup");
                WaitForTerminal(worker, recoveryJob, out _);

                failure = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                failure = ex.ToString();
                return false;
            }
        }

        private static System.Collections.IEnumerator RunDisposableWorkerJob(
            ExperimentalAccessSliceControl control,
            AccessSearchWorker worker,
            AccessSearchWorkerJob job)
        {
            control.RegisterDisposalCancellation(
                reason => worker.Abandon(job.JobId, reason));
            if (!worker.TrySubmit(job, out string failure))
                throw new InvalidOperationException(failure);
            while (true)
                yield return null;
        }

        private static bool WaitForTerminal(
            AccessSearchWorker worker,
            AccessSearchWorkerJob job,
            out AccessSearchWorkerTerminal? terminal)
        {
            AccessSearchWorkerTerminal? found = null;
            bool completed = SpinWait.SpinUntil(
                () => worker.TryConsumeTerminal(
                    job.JobId, job.WorldGeneration, out found),
                millisecondsTimeout: 5000);
            terminal = found;
            return completed;
        }

        private static AccessPathRequest CreateRequest(
            string id,
            int extent = 12)
        {
            var heights = new Dictionary<Tile2i, int>();
            var ground = new List<Tile2i>();
            for (int y = 0; y <= extent; y++)
                for (int x = 0; x <= extent; x++)
                {
                    var tile = new Tile2i(x, y);
                    heights[tile] = 0;
                    ground.Add(tile);
                }
            var start = new Tile2i(0, 0);
            var goal = new Tile2i(extent - 1, extent - 1);
            var flat = new AccessHeightProfile(0, 0, 0, 0);
            var snapshot = new AccessSearchSnapshot(
                Tile2i.Zero,
                new Tile2i(extent, extent),
                new Tile2i(extent / 2, extent / 2),
                -2,
                2,
                true,
                false,
                false,
                1f,
                1f,
                heights,
                new Dictionary<Tile2i, int>(),
                new Dictionary<Tile2i, AccessHeightProfile>
                {
                    [start] = flat,
                },
                new[] { start },
                ground,
                new[] { goal },
                Array.Empty<Tile2i>(),
                Array.Empty<Tile2i>(),
                Array.Empty<AccessDurabilityCorner>());
            return new AccessPathRequest(
                id,
                snapshot,
                new AccessPathEndpoint(
                    AccessPathEndpointKind.FixedProfiles,
                    new[] { start }),
                new AccessPathEndpoint(
                    AccessPathEndpointKind.GroundTiles,
                    new[] { goal }),
                1,
                AccessPathIntent.ConstructAccessway);
        }
    }
}
