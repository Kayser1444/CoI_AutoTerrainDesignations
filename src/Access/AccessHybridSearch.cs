using System;
using System.Collections.Generic;
using System.Diagnostics;
using AutoTerrainDesignations.Access.Worker;
using Mafi;

namespace AutoTerrainDesignations.Access
{
    /// <summary>
    /// Shared by the worker and replay runner. All passes use the captured
    /// policy and a single elapsed-time budget. Only unrestricted exhaustion
    /// may trigger the caller's outside-area fallback.
    /// </summary>
    internal static class AccessHybridSearch
    {
        internal static AccessSearchExecutionOutcome Execute(
            AccessPathRequest request, int budgetSeconds, int padding,
            Func<AccessBandCostNetwork> loadModel, IAccessSearchExecutionControl? owner,
            Action<AccessSearchExecutionOutcome, string, double> publish,
            Action<string, int>? diagnostics = null, Stopwatch? clock = null,
            Action<AccessSearchStage>? stageChanged = null)
        {
            if (padding < 2 || padding > 8)
                throw new ArgumentOutOfRangeException(nameof(padding));
            var timer = clock ?? Stopwatch.StartNew();
            TimeSpan budget = TimeSpan.FromSeconds(budgetSeconds);
            AccessSearchExecutionOutcome? best = null, unrestricted = null;
            AccessBandCostNetwork? network = null;
            int visited = 0;
            string failure = "SearchTimeLimit";
            bool globalPair = request.RequiredWidth == 2 && request.Snapshot.GlobalOrigins != null;
            bool fullPassAlreadyRun = false;
            var improvementBudget = TimeSpan.FromSeconds(Math.Min(8, budgetSeconds * 0.05));
            Attempt("narrow", TimeSpan.FromSeconds(budgetSeconds * 0.25), 1);
            Refine();
            var beforeWide = best;
            var wideDeadline = TimeSpan.FromSeconds(budgetSeconds * 0.65);
            // A cheaper pair can take much longer to disprove than the first
            // route took to find. Only cap improvement of an existing plan.
            if (globalPair && best != null && timer.Elapsed + improvementBudget < wideDeadline)
                wideDeadline = timer.Elapsed + improvementBudget;
            Attempt("neural", wideDeadline, padding);
            if (best != beforeWide) Refine();
            // Global Pathfinder trades exhaustive improvement for a usable
            // crossing. Keep the full pass as a fallback if both guides fail.
            if (best == null || request.Snapshot.GlobalOrigins == null && !fullPassAlreadyRun)
                Attempt("ordinary", budget - TimeSpan.FromMilliseconds(25), null);
            timer.Stop();
            if (owner?.CancellationRequested == true)
                return AccessSearchExecutionCore.CreateCancelled(request, "Hybrid search");
            return best ?? unrestricted
                ?? AccessSearchExecutionCore.CreateHybridFailure(request, timer, visited, failure);

            void Refine()
            {
                if (best == null || best.Plan.Designations.Count == 0
                    || owner?.CancellationRequested == true) return;
                var deadline = timer.Elapsed + improvementBudget;
                stageChanged?.Invoke(AccessSearchStage.Local);
                if (best.SearchResult.V2Route != null)
                {
                    // The paired lanes share turn geometry and must be solved
                    // together. Keep the two-lane solver near the actual route.
                    var mask = new HashSet<Tile2i>();
                    var began = timer.Elapsed;
                    var grades = globalPair
                        ? V2.AccessV2GlobalGuide.LocalGrades(best.SearchResult.V2Route) : null;
                    foreach (var point in AccessRouteReview.PreviewPoints(best.SearchResult))
                    {
                        if (timer.Elapsed >= deadline || owner?.CancellationRequested == true) return;
                        for (int x = -4; x <= 4; x += 4)
                        for (int y = -4; y <= 4; y += 4)
                            mask.Add(AccessCorridor.Cell(point.Tile + new RelTile2i(x, y)));
                    }
                    var bounded = new AccessPathRequest(request.RequestId, request.Snapshot,
                        request.Start, request.Goal, request.RequiredWidth, request.Intent,
                        best.SearchResult.Cost, request.V2Endpoints);
                    var outcome = AccessSearchExecutionCore.Execute(bounded,
                        new AccessCorridor.SearchControl(timer, deadline, mask, owner: owner, localGrades: grades));
                    diagnostics?.Invoke(FormattableString.Invariant(
                        $"localMs={(timer.Elapsed - began).TotalMilliseconds:0.##} localVisited={outcome.SearchResult.VisitedNodes} localValid={outcome.Plan.IsValid} localCost={outcome.SearchResult.Cost:R}"), outcome.SearchResult.VisitedNodes);
                    if (outcome.SearchResult.Success && outcome.Plan.IsValid
                        && outcome.SearchResult.Cost < best.SearchResult.Cost && timer.Elapsed < deadline
                        && owner?.CancellationRequested != true)
                        Improved(outcome);
                    return;
                }
                AccessPathSearch.RefineRoute(request, best, timer, deadline, owner, Improved, diagnostics);

                void Improved(AccessSearchExecutionOutcome outcome)
                {
                    best = outcome;
                    publish(outcome, "local", timer.Elapsed.TotalMilliseconds);
                }
            }

            void Attempt(string name, TimeSpan deadline, int? radius)
            {
                TimeSpan start = timer.Elapsed;
                if (start >= deadline || owner?.CancellationRequested == true)
                {
                    diagnostics?.Invoke(name + "Status=skipped", 0);
                    return;
                }
                stageChanged?.Invoke(radius == 1 ? AccessSearchStage.Guided
                    : radius.HasValue ? AccessSearchStage.Wider
                    : (request.RequiredWidth == 2 ? AccessPathSearch.ShouldUseV2AStar(request)
                        : request.Snapshot.UseAStar) ? AccessSearchStage.FullAStar : AccessSearchStage.FullDijkstra);
                AccessNeuralCorridor? planner = null;
                HashSet<Tile2i>? mask = null;
                if (radius.HasValue)
                {
                    owner?.Publish("Planning access corridor", name, 0, 0);
                    TimeSpan proposalEnd = start + TimeSpan.FromSeconds(5);
                    planner = new AccessNeuralCorridor(timer,
                        proposalEnd < deadline ? proposalEnd : deadline, radius.Value, owner);
                    // V1 starts with one tight learned crossing. V2 keeps its
                    // geometry-first pass. Both widen before unrestricted search.
                    if (request.RequiredWidth == 1 || name == "neural")
                        network ??= loadModel();
                    mask = planner.Build(request, network);
                    if (mask == null || timer.Elapsed >= deadline || owner?.CancellationRequested == true)
                    {
                        diagnostics?.Invoke(FormattableString.Invariant(
                            $"{name}Status=noProposal {name}Ms={(timer.Elapsed - start).TotalMilliseconds:0.000}"), 0);
                        return;
                    }
                }

                float ceiling = Math.Min(request.MaxCostLimit, best?.SearchResult.Cost ?? float.MaxValue);
                var bounded = new AccessPathRequest(request.RequestId, request.Snapshot,
                    request.Start, request.Goal, request.RequiredWidth, request.Intent, ceiling, request.V2Endpoints);
                var control = new AccessCorridor.SearchControl(timer, deadline, mask, keepGround: true,
                    planner: planner, owner: owner);
                var outcome = AccessSearchExecutionCore.Execute(bounded, control);
                TimeSpan finish = timer.Elapsed;
                AccessSearchResult result = outcome.SearchResult;
                visited += result.VisitedNodes;
                if (owner?.CancellationRequested == true) return;
                string status = finish >= deadline ? "deadline" : !result.Success ? "noRoute"
                    : !outcome.Plan.IsValid ? "invalid" : !(result.Cost <= ceiling) ? "overLimit" : "feasible";
                // For ordinary paired towers the corridor is the only change
                // to the search. If it excluded nothing and the incumbent cost
                // stayed the same, an unrestricted pass would repeat it exactly.
                if (radius == padding && request.RequiredWidth == 2 && !globalPair
                    && status == "feasible" && !control.ExcludedCandidate
                    && best != null && result.Cost == best.SearchResult.Cost)
                    fullPassAlreadyRun = true;
                if (radius == null && status == "noRoute")
                    unrestricted = outcome;
                if (radius == null && status == "invalid")
                    failure = "InvalidAccessPlan:" + outcome.Plan.FailureReason;
                if (radius == null && status == "overLimit")
                    failure = "SearchCostLimit";
                if (status == "feasible" && (best == null || result.Cost < best.SearchResult.Cost))
                {
                    best = outcome;
                    publish(outcome, name, finish.TotalMilliseconds);
                }
                diagnostics?.Invoke(FormattableString.Invariant(
                    $"{name}Status={status} {name}Ms={(finish - start).TotalMilliseconds:0.000} {name}EndMs={finish.TotalMilliseconds:0.000} {name}Visited={result.VisitedNodes} {name}Limit={ceiling:R} {name}Cost={(status == "feasible" ? result.Cost : (float?)null):R}"),
                    result.VisitedNodes);
            }
        }
    }
}
