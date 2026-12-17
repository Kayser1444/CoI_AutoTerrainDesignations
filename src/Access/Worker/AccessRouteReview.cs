using System.Collections.Generic;
using System.Threading;
using Mafi;

namespace AutoTerrainDesignations.Access.Worker
{
    internal enum AccessSearchStage { Guided, Wider, Local, FullAStar, FullDijkstra }

    /// <summary>
    /// One review per worker job. Only the immutable outcome crosses threads.
    /// The game thread owns display and selection, so a cheaper publication
    /// cannot silently change the route behind an existing Accept button.
    /// </summary>
    internal sealed class AccessRouteReview
    {
        private AccessSearchExecutionOutcome? m_latest;
        // The active pass can change without replacing the displayed route.
        internal volatile AccessSearchStage Stage;
        internal AccessSearchExecutionOutcome? Displayed { get; private set; }
        internal AccessSearchExecutionOutcome? Accepted { get; private set; }

        // Written by the worker and inspected only after the game thread
        // consumes its terminal. ProcessingTime covers just the winning pass.
        internal (string Source, double ReadyMs, float Cost)? FirstOffer { get; private set; }
        internal string? LocalSummary { get; private set; }

        internal void RecordDiagnostics(string text, int visited)
        {
            if (Stage == AccessSearchStage.Local) LocalSummary = text;
        }

        internal void Publish(AccessSearchExecutionOutcome outcome, string source, double readyMs)
        {
            FirstOffer ??= (source, readyMs, outcome.SearchResult.Cost);
            Volatile.Write(ref m_latest, outcome);
        }

        // The caller checks world, designation and manager cancellation before
        // polling. On completion use the worker's best valid outcome, even if
        // it improved between frames. A click always wins over a later offer.
        internal void Poll(AccessSearchWorkerTerminal? terminal)
        {
            if (Accepted != null) return;
            if (terminal != null)
            {
                Displayed = null;
                if (terminal.Outcome is AccessSearchExecutionOutcome best
                    && best.SearchResult.Success && best.Plan.IsValid)
                    Accepted = best;
                return;
            }

            Displayed = Volatile.Read(ref m_latest);
            if (Displayed != null && Displayed.Plan.Designations.Count == 0
                && Displayed.Plan.CleanupOrigins.Count == 0)
                Accepted = Displayed; // Already connected.
        }

        internal static IEnumerable<(Tile2i Tile, float Offset)> PreviewPoints(AccessSearchResult result)
        {
            if (result.V2Route != null)
            {
                foreach (var step in result.V2Route.RouteSteps)
                    yield return (step.GroundCenter ?? AccessPathSearch.GetV2CanonicalCenter(step.State),
                        step.IsGround ? 0.5f : 0f);
            }
            else
            {
                // V1 reconstruction omits the fixed starting designation.
                yield return (result.StartOrigin + new RelTile2i(2, 2), 0f);
                foreach (AccessSearchNode node in result.Path)
                    yield return (node.CostPosition, node.IsGround ? 0.5f : 0f);
            }
        }

        internal bool TryAccept(AccessSearchExecutionOutcome shown)
        {
            if (Accepted != null || !ReferenceEquals(shown, Displayed)) return false;
            Accepted = shown;
            return true;
        }
    }
}
