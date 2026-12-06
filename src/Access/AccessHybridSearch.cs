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
            Action<string, int>? diagnostics = null, Stopwatch? clock = null)
        {
            if (padding < 2 || padding > 8)
                throw new ArgumentOutOfRangeException(nameof(padding));
            var timer = clock ?? Stopwatch.StartNew();
            TimeSpan budget = TimeSpan.FromSeconds(budgetSeconds);
            AccessSearchExecutionOutcome? best = null, unrestricted = null;
            AccessBandCostNetwork? network = null;
            int visited = 0;
            string failure = "SearchTimeLimit";
            Attempt("narrow", TimeSpan.FromSeconds(budgetSeconds * 0.25), 1);
            Attempt("neural", TimeSpan.FromSeconds(budgetSeconds * 0.65), padding);
            // Leave a cooperative search slice for cancellation to unwind.
            Attempt("ordinary", budget - TimeSpan.FromMilliseconds(25), null);
            timer.Stop();
            if (owner?.CancellationRequested == true)
                return AccessSearchExecutionCore.CreateCancelled(request, "Hybrid search");
            return best ?? unrestricted
                ?? AccessSearchExecutionCore.CreateHybridFailure(request, timer, visited, failure);

            void Attempt(string name, TimeSpan deadline, int? radius)
            {
                TimeSpan start = timer.Elapsed;
                if (start >= deadline || owner?.CancellationRequested == true)
                {
                    diagnostics?.Invoke(name + "Status=skipped", 0);
                    return;
                }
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
                var outcome = AccessSearchExecutionCore.Execute(bounded,
                    new AccessCorridor.SearchControl(timer, deadline, mask, keepGround: true,
                        planner: planner, owner: owner));
                TimeSpan finish = timer.Elapsed;
                AccessSearchResult result = outcome.SearchResult;
                visited += result.VisitedNodes;
                if (owner?.CancellationRequested == true) return;
                string status = finish >= deadline ? "deadline" : !result.Success ? "noRoute"
                    : !outcome.Plan.IsValid ? "invalid" : !(result.Cost <= ceiling) ? "overLimit" : "feasible";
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
