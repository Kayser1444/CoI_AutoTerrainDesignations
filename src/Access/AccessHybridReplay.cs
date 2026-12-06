#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using AutoTerrainDesignations.Access.Worker;

namespace AutoTerrainDesignations.Access
{
    internal static class AccessHybridReplay
    {
        internal static string Run(AccessPathRequest request, int budgetSeconds,
            string modelPath, int padding, byte[]? expected, Action<string>? progress)
        {
            var phases = new List<string>();
            AccessSearchExecutionOutcome? first = null, best = null;
            string firstSource = "none", bestSource = "none";
            double? firstMs = null, bestMs = null;
            int visited = 0;
            var timer = Stopwatch.StartNew();
            AccessHybridSearch.Execute(request, budgetSeconds, padding,
                () => new AccessBandCostNetwork(modelPath, request.RequiredWidth == 1), null,
                (outcome, source, readyMs) =>
                {
                    best = outcome;
                    bestSource = source;
                    bestMs = readyMs;
                    if (first == null)
                    {
                        first = outcome;
                        firstSource = source;
                        firstMs = readyMs;
                    }
                    AccessSearchResult result = outcome.SearchResult;
                    progress?.Invoke(FormattableString.Invariant(
                        $"candidate={source} readyMs={readyMs:0.000} cost={result.Cost:R} travel={result.TraversalCost:R} work={result.GeneratedWorkCost:R}"));
                },
                (phase, count) => { phases.Add(phase); visited += count; }, timer);
            double elapsedMs = timer.Elapsed.TotalMilliseconds;

            // Only post-search diagnostics have access to the recorded answer.
            byte[]? actual = best == null ? null : AccessSearchReplayCanonical.Serialize(best.SearchResult, best.Plan);
            string exact = expected == null ? "na" : (actual != null && expected.SequenceEqual(actual)).ToString();
            string hash = actual == null ? "none" : AccessSearchReplayRecorder.Sha256(actual);
            string firstHash = first == null ? "none" : ReferenceEquals(best, first) ? hash
                : AccessSearchReplayRecorder.Sha256(AccessSearchReplayCanonical.Serialize(first.SearchResult, first.Plan));
            AccessSearchResult? a = first?.SearchResult, b = best?.SearchResult;
            return FormattableString.Invariant(
                    $"mode=hybrid budgetSeconds={budgetSeconds} width={request.RequiredWidth} padding={padding} scale={request.Snapshot.LandscapingCostDistanceScale:R} success={best != null} exact={exact} ")
                + FormattableString.Invariant(
                    $"firstSource={firstSource} firstMs={firstMs:0.000} firstCost={a?.Cost:R} firstTravel={a?.TraversalCost:R} firstWork={a?.GeneratedWorkCost:R} firstHash={firstHash} ")
                + FormattableString.Invariant(
                    $"source={bestSource} bestMs={bestMs:0.000} cost={b?.Cost:R} travel={b?.TraversalCost:R} work={b?.GeneratedWorkCost:R} hash={hash} elapsedMs={elapsedMs:0.000} visited={visited} ")
                + string.Join(" ", phases);
        }
    }
}
#endif
