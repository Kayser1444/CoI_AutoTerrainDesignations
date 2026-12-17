#if ATD_REPLAY_LAB
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using AutoTerrainDesignations.Access.V2;
using AutoTerrainDesignations.Access.Worker;
using Mafi;

namespace AutoTerrainDesignations.Access;

// Replay a single pass or the full hybrid sequence. Use the same embedded model, search
// control and exact solver as the interactive worker. Never load a save here.
internal sealed class GlobalSearchProfile : IAccessSearchExecutionControl
{
    [ThreadStatic] internal static GlobalSearchProfile? Current;
    internal readonly Meter Suffix = new(), Plans = new(), Projection = new();
    private readonly Stopwatch m_timer = new();
    private readonly int m_limit;
    private int m_visited, m_previous, m_ground, m_pending;
    private double m_lastMs;
    private Tile2i m_position;
    private bool m_groundNode;
    private bool m_firstSuffix = true;
    private bool m_firstPlan = true;
    internal bool DisableCache { get; private set; }
    internal bool DisableEarlyRejection { get; private set; }
    private int m_firstCellCount;
    private int m_repeatCount, m_proposals;
    private uint m_checksum;
    private int m_goalPops;
    private int m_suffixRejects;
    private int m_goalRejects;
    private int m_firstGoalAt;
    private bool m_local;
    private readonly Dictionary<Tile2i, (Tile2i Origin, bool Fill)> m_firstSpread = new();
    private readonly Dictionary<(Tile2i Center, Tile2i Tile), int> m_conflicts = new();

    internal void Goal(int visit, Tile2i tile, float cost, float limit, string failure, bool suffix)
    {
        if (m_firstGoalAt == 0) m_firstGoalAt = visit;
        if (suffix)
        {
            if (failure.Length > 0 && ++m_suffixRejects > 1) return;
        }
        else
        {
            m_goalPops++;
            if (failure.Length > 0 && ++m_goalRejects > 1) return;
        }
        Console.WriteLine(FormattableString.Invariant(
            $"goalVisit={visit} tile={tile} suffix={suffix} cost={cost:R} limit={limit:R} decision={(failure.Length == 0 ? "accepted" : failure)}"));
    }

    internal void RecordProjection(bool same, int count)
    {
        m_proposals++;
        if (m_proposals == 1) m_firstCellCount = count;
        if (same) m_repeatCount++;
    }

    internal void Spread(Tile2i tile, Tile2i origin, bool fill)
    {
        if (m_proposals == 1 && !m_firstSpread.ContainsKey(tile))
            m_firstSpread.Add(tile, (origin, fill));
    }

    internal void Blocked(Tile2i center, Tile2i tile)
    {
        var key = (center, tile);
        m_conflicts.TryGetValue(key, out int times);
        m_conflicts[key] = times + 1;
        if (m_proposals == 1 && m_firstSpread.TryGetValue(tile, out var cause))
            Console.WriteLine($"first conflict center={center} tile={tile} source={cause.Origin} fill={cause.Fill} designations={m_firstCellCount}");
    }

    internal sealed class Meter
    {
        internal int Calls;
        internal long Ticks;
        internal Scope Measure() => new Scope(this);
        internal readonly struct Scope : IDisposable
        {
            private readonly Meter m_meter;
            private readonly long m_start;
            internal Scope(Meter meter) { m_meter = meter; m_start = Stopwatch.GetTimestamp(); }
            public void Dispose()
            {
                m_meter.Calls++;
                m_meter.Ticks += Stopwatch.GetTimestamp() - m_start;
            }
        }
        internal string Read()
        {
            var value = FormattableString.Invariant($"{Calls}/{1000d * Ticks / Stopwatch.Frequency:F2}");
            Calls = 0;
            Ticks = 0;
            return value;
        }
    }

    private GlobalSearchProfile(int limit) => m_limit = limit;
    public bool CaptureOverlay => true;
    public bool CaptureExpansionTrace => false;
    public bool CancellationRequested => m_visited >= m_limit;
    public void RecordExpansion(AccessV2ExpansionTrace expansion) { }
    public void RecordGroundExpansionOutcome(AccessV2GroundExpansionOutcomeTrace outcome) { }
    public void RecordNode(Tile2i tile, int height2, bool isGround, int? priority)
    {
        m_position = tile;
        m_groundNode = isGround;
        unchecked
        {
            m_checksum = m_checksum * 31 + (uint)tile.X;
            m_checksum = m_checksum * 31 + (uint)tile.Y;
            m_checksum = m_checksum * 31 + (uint)height2;
            m_checksum = m_checksum * 31 + (isGround ? 1u : 0u);
        }
        if (isGround) m_ground++;
    }

    public void Publish(string phase, string subphase, int visited, int pending)
    {
        if (m_local) return;
        m_visited = visited;
        m_pending = pending;
        if (visited <= m_previous) return;
        if (m_firstSuffix && Suffix.Calls > 0 || m_firstPlan && Plans.Calls > 0)
        {
            Console.WriteLine($"first visit={visited} position={m_position} ground={m_groundNode} suffix={Suffix.Calls} plans={Plans.Calls}");
            if (Suffix.Calls > 0) m_firstSuffix = false;
            if (Plans.Calls > 0) m_firstPlan = false;
            Report();
        }
        else if (visited % 10000 == 0 || m_timer.Elapsed.TotalMilliseconds - m_lastMs >= 1500)
            Report();
    }

    private void Report()
    {
        double now = m_timer.Elapsed.TotalMilliseconds;
        double ms = now - m_lastMs;
        int nodes = m_visited - m_previous;
        if (nodes == 0) return;
        Console.WriteLine(FormattableString.Invariant(
            $"visits={m_previous + 1}..{m_visited} pending={m_pending} tile={m_position} ground={m_ground}/{nodes} ms={ms:F2} rate={nodes * 1000 / ms:F1} suffix={Suffix.Read()} plans={Plans.Read()} projection={Projection.Read()}"));
        m_previous = m_visited;
        m_lastMs = now;
        m_ground = 0;
    }

    internal static void Run(string path, string pass, int visits)
    {
        var parts = pass.Split('-');
        if (parts.Length > 2 || parts.Length == 2 && parts[1] != "reuse" && parts[1] != "baseline")
            throw new ArgumentException("Expected an optional -reuse or -baseline comparison.");
        int padding = parts[0] switch { "narrow" => 1, "neural" => 3, "ordinary" => 0, "hybrid" => 3,
            _ => throw new ArgumentException("Expected narrow, neural, ordinary or hybrid.") };
        if (visits < 1) throw new ArgumentOutOfRangeException(nameof(visits));
        using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var data = new BufferedStream(gzip, 65536);
        var request = (AccessPathRequest)AccessReplayGraphCodec.Deserialize(data, typeof(AccessPathRequest));
        if (request.Snapshot.GlobalOrigins == null) throw new InvalidDataException("Expected global request.");
        if (request.RequiredWidth == 2) AtdDiagnostics.TrySetSessionLevel("Debug", out _);
        var profile = new GlobalSearchProfile(visits)
        {
            DisableCache = parts.Length == 2 && parts[1] == "baseline",
            DisableEarlyRejection = parts.Length == 2,
        };
        Console.WriteLine($"pass={pass} width={request.RequiredWidth} starts={string.Join(",", request.Start.Nodes)} goals={request.Goal.Nodes.Count} origins={request.Snapshot.GlobalOrigins.Count} limit={visits} meters=calls/ms projectionIncludedInPlans=true");
        var timer = Stopwatch.StartNew();
        if (parts[0] == "hybrid")
        {
            try
            {
                Current = profile;
                var outcome = AccessHybridSearch.Execute(request, request.Snapshot.Policy.SearchTimeoutSeconds,
                    padding, () => AccessBandCostNetwork.LoadEmbedded(request.RequiredWidth == 1), profile,
                    (offer, name, ms) =>
                    {
                        var d = offer.SearchResult.Diagnostics;
                        Console.WriteLine(FormattableString.Invariant(
                            $"offer={name} readyMs={ms:F2} cost={offer.SearchResult.Cost:R} valid={offer.Plan.IsValid} repairs={d.V1GroundRepairSuccesses}/{d.V1GroundRepairAttempts}"));
                    }, (detail, _) => Console.WriteLine(detail), timer,
                    stage => profile.BeginStage(stage, timer.ElapsedMilliseconds));
                profile.ReportStage();
                Current = null;
                Console.WriteLine(FormattableString.Invariant(
                    $"totalMs={timer.ElapsedMilliseconds} success={outcome.SearchResult.Success} cost={outcome.SearchResult.Cost:R} stop={(profile.CancellationRequested ? "visit limit" : outcome.SearchResult.FailureReason)}"));
                Validate(request, outcome);
                return;
            }
            finally { Current = null; }
        }
        var planner = padding == 0 ? null : new AccessNeuralCorridor(timer, TimeSpan.FromSeconds(5), padding, profile);
        var mask = planner?.Build(request, request.RequiredWidth == 1 || padding == 3
            ? AccessBandCostNetwork.LoadEmbedded(request.RequiredWidth == 1) : null);
        if (planner != null && mask == null) throw new InvalidOperationException("No corridor proposed.");
        Console.WriteLine(FormattableString.Invariant($"proposalMs={timer.Elapsed.TotalMilliseconds:F2} mask={mask?.Count}"));
        var control = new AccessCorridor.SearchControl(timer, TimeSpan.FromSeconds(request.Snapshot.Policy.SearchTimeoutSeconds),
            mask, keepGround: true, planner: planner, owner: profile);
        Current = profile;
        try
        {
            profile.m_timer.Start();
            var outcome = AccessSearchExecutionCore.Execute(request, control);
            profile.Report();
            profile.m_timer.Stop();
            Current = null;
            var result = outcome.SearchResult;
            var d = result.Diagnostics;
            if (request.RequiredWidth == 2)
            {
                double Ms(long ticks) => Math.Round(ticks * 1000d / Stopwatch.Frequency, 1);
                Console.WriteLine(FormattableString.Invariant(
                    $"v2Ms potential={Ms(d.V2PotentialBuildTicks)} ground={Ms(d.V2GroundExpansionTicks)} groundToV={Ms(d.V2GroundToVTicks)} band={Ms(d.V2BandExpansionTicks)} transition={Ms(d.V2TransitionEvaluationTicks)} handoff={Ms(d.V2HandoffEvaluationTicks)} lanes={Ms(d.V2HandoffLaneEvaluationTicks)} terminal={Ms(d.V2TerminalEvaluationTicks)} suffix={Ms(d.V2GroundSuffixTicks)} escape={Ms(d.V2LocalEscapeTicks)}"));
                Console.WriteLine($"v2 labels={d.V2LabelFirstExpansions} reopened={d.V2LabelReexpansions} centers={d.V2UniqueExpansionCenters} handoffs={d.V2HandoffEvaluations} suffix={d.V2GroundSuffixAttempts} terminal={d.V2TerminalAttempts} g2v={d.V2GroundToVCalls} seeds={d.V2GroundToVSeedCalls} anchors={d.V2GroundToVAnchorCandidates} profiles={d.V2GroundToVProfileCandidates} hits={d.V2GroundToVCacheHits} raySteps={d.V2RayOverlayParentSteps}");
            }
            Console.WriteLine($"visited={result.VisitedNodes} pending={outcome.PendingNodes} success={result.Success} plan={outcome.Plan.IsValid} cost={result.Cost} stop={(profile.CancellationRequested ? "visit limit" : result.FailureReason)} suffix={d.V1GroundSuffixAttempts} fallback={d.V1GroundSuffixFallbacks} rejected={d.GoalRejected}");
            foreach (var pair in result.Rejections.Where(p => p.Key.StartsWith("Goal", StringComparison.Ordinal)))
                Console.WriteLine($"{pair.Key}={pair.Value}");
            Console.WriteLine($"proposals={profile.m_proposals} repeated={profile.m_repeatCount} earlyRejected={d.V1BlockedGroundFinishes} visitChecksum={profile.m_checksum:x8} conflictPairs={profile.m_conflicts.Count}");
            foreach (var conflict in profile.m_conflicts.OrderByDescending(c => c.Value).Take(5))
                Console.WriteLine($"blocked center={conflict.Key.Center} tile={conflict.Key.Tile} count={conflict.Value}");
            Console.WriteLine(FormattableString.Invariant($"searchMs={profile.m_timer.Elapsed.TotalMilliseconds:F2}"));
            Validate(request, outcome);
        }
        finally { Current = null; }
    }

    private static void Validate(AccessPathRequest request, AccessSearchExecutionOutcome outcome)
    {
        var result = outcome.SearchResult;
        if (!result.Success || !outcome.Plan.IsValid) return;
        var check = AccessPathMaterializer.Materialize(new AccessSearchWorkspace(request.Snapshot), result);
        var canonical = AccessSearchReplayCanonical.Serialize(result, outcome.Plan);
        if (!check.IsValid || !canonical.SequenceEqual(AccessSearchReplayCanonical.Serialize(result, check)))
            throw new InvalidDataException("Fresh validation disagreed with the measured plan.");
        var goal = result.V2Route?.GroundPath.LastOrDefault() ?? result.Path.Last().Position;
        Console.WriteLine($"freshValidation=passed goal={goal} designations={check.Designations.Count} cleanup={check.CleanupOrigins.Count} canonical={AccessSearchReplayRecorder.Sha256(canonical)}");
    }

    private void BeginStage(AccessSearchStage stage, long elapsed)
    {
        ReportStage();
        Console.WriteLine($"stage={stage} atMs={elapsed}");
        m_local = stage == AccessSearchStage.Local;
        m_visited = m_pending = m_previous = m_ground = 0;
        m_goalPops = m_goalRejects = m_firstGoalAt = m_suffixRejects = 0;
        m_firstSuffix = m_firstPlan = true;
        m_proposals = m_repeatCount = 0;
        m_firstSpread.Clear();
        m_conflicts.Clear();
        Suffix.Read();
        Projection.Read();
        Plans.Read();
        m_lastMs = 0;
        m_timer.Restart();
    }

    private void ReportStage()
    {
        if (!m_timer.IsRunning || m_local) return;
        int afterGoal = m_firstGoalAt > 0 ? m_visited - m_firstGoalAt : 0;
        Console.WriteLine($"visited={m_visited} pending={m_pending} goalPops={m_goalPops} goalRejected={m_goalRejects} suffixRejected={m_suffixRejects} afterFirstGoal={afterGoal}");
    }
}
#endif
