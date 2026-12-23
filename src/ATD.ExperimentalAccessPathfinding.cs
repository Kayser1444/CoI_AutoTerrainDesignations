using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Mafi;
using Mafi.Collections;
using Mafi.Core.Buildings.Forestry;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.Towers;
using Mafi.Core.Entities;
using Mafi.Core.PathFinding;
using Mafi.Core.Products;
using Mafi.Core.Terrain;
using Mafi.Core.Terrain.Designation;
using Mafi.Core.Terrain.Props;
using Mafi.Core.Terrain.Trees;
using Mafi.Core.Vehicles.Excavators;
using Mafi.Localization;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.Ui;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Access.Reduction;
using AutoTerrainDesignations.Access.V2;
using AutoTerrainDesignations.Access.Worker;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        private static readonly RelTile2i[] s_experimentalGroundDirections =
        {
            new RelTile2i(1, 0), new RelTile2i(-1, 0), new RelTile2i(0, 1), new RelTile2i(0, -1)
        };

        internal static AccessSearchResult? LastExperimentalAccessSearch { get; private set; }
        internal static AccessDesignationPlan? LastExperimentalAccessPlan { get; private set; }
        private static UiRoot? s_uiRoot;
        // NotificationToast is center-aligned and sizes itself from its children.
        // Keep the progress surface stable while the label contents change.
        private const int TerrainAnalysisToastTextWidthPixels = 760;
        private const double TerrainAnalysisToastMinimumHideSeconds = 10d;
        private static bool s_terrainAnalysisToastHidden;
        private static double s_terrainAnalysisToastHiddenUntilSeconds;
        private static bool s_cancelExperimentalAccessSearch;
        private static readonly List<ATDPropRemovalRequestHandle> s_lastExperimentalPropRemovalRequests =
            new List<ATDPropRemovalRequestHandle>();
        private static readonly List<TreeId> s_lastExperimentalCleanupTreeSelections = new List<TreeId>();

        private readonly struct PlacedExperimentalDesignation
        {
            public Tile2i Origin { get; }
            public TerrainDesignationProto Proto { get; }

            public PlacedExperimentalDesignation(Tile2i origin, TerrainDesignationProto proto)
            {
                Origin = origin;
                Proto = proto;
            }
        }

        private readonly struct PlannedExperimentalDesignation
        {
            public DesignationData Data { get; }
            public TerrainDesignationProto Proto { get; }

            public PlannedExperimentalDesignation(DesignationData data,
                TerrainDesignationProto proto)
            {
                Data = data;
                Proto = proto;
            }
        }

        private sealed class AccessPropCleanupSnapshotDiagnostics
        {
            public int PropSamples;
            public int TreeSamples;
            public int EligibleOrigins;
            public int TreeCleanupOrigins;
            public int DenseDebrisCleanupOrigins;
            public int HardBlockedOrigins;
            public int TerrainRemovalPolicyOrigins;
            public readonly Dictionary<AccessPropBlockerKind, int> BlockedByKind =
                new Dictionary<AccessPropBlockerKind, int>();
            public readonly List<string> SampleDetails = new List<string>();
            public readonly List<string> EligibleOriginDetails = new List<string>();
            public readonly List<string> BlockedOriginDetails = new List<string>();

            public void CountBlocked(AccessPropBlockerKind kind)
            {
                if (BlockedByKind.TryGetValue(kind, out int count))
                    BlockedByKind[kind] = count + 1;
                else
                    BlockedByKind[kind] = 1;
            }

            public void RecordSample(Tile2i tile, Tile2i origin, AccessPropSample sample,
                AccessPropBlockerKind blockerKind)
            {
                if (!AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                    return;
                if (SampleDetails.Count >= 16)
                    return;
                string kind = sample.IsTree ? "tree" : sample.IsDenseDebris ? "debris" : "prop";
                SampleDetails.Add(
                    $"{kind}:tile=({tile.X},{tile.Y}) origin=({origin.X},{origin.Y}) " +
                    $"key={sample.CleanupObjectKey} blocker={blockerKind}");
            }

            public void RecordOrigin(AccessPropCleanupInfo info)
            {
                if (!AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                    return;
                List<string> target = info.IsEligible ? EligibleOriginDetails : BlockedOriginDetails;
                if (target.Count >= 24)
                    return;
                string samples = info.Samples.Count == 0
                    ? "none"
                    : string.Join(",", info.Samples.Take(8).Select(sample =>
                    {
                        string kind = sample.IsTree ? "T" : sample.IsDenseDebris ? "D" : "P";
                        return $"{kind}@({sample.Tile.X},{sample.Tile.Y})#{sample.CleanupObjectKey}";
                    }))
                    + (info.Samples.Count > 8 ? $",...+{info.Samples.Count - 8}" : string.Empty);
                target.Add(
                    $"origin=({info.Origin.X},{info.Origin.Y}) classes={info.Classes} " +
                    $"eligible={info.IsEligible} blocker={info.BlockerKind} samples=[{samples}]");
            }
        }

        private sealed class ExperimentalAccessSnapshotBuildResult
        {
            public AccessSearchSnapshot? Snapshot { get; set; }
            public AccessSearchWorkspace? Workspace { get; set; }
            public AccessCaptureDiagnostics? CaptureDiagnostics { get; set; }
#if ATD_REPLAY_LAB
            public AccessReplayMemoryEvidence? MemoryEvidence { get; set; }
#endif
            public string FailureReason { get; set; } = string.Empty;
        }

        private sealed class ProjectedDesignationBuildResult
        {
            public ProjectedDesignationDisturbance? Disturbance { get; set; }
            public string FailureReason { get; set; } = string.Empty;
        }

        private sealed class ProjectedDesignationDisturbance
        {
            public readonly HashSet<Tile2i> CutTiles = new HashSet<Tile2i>();
            public readonly HashSet<Tile2i> FillTiles = new HashSet<Tile2i>();
            public readonly HashSet<Tile2i> CutSafetyTiles = new HashSet<Tile2i>();
            public readonly HashSet<Tile2i> FillSafetyTiles = new HashSet<Tile2i>();
            public readonly Dictionary<Tile2i, float> CutSupportCeilings =
                new Dictionary<Tile2i, float>();
            public readonly Dictionary<Tile2i, float> FillSurfaceFloors =
                new Dictionary<Tile2i, float>();
            public readonly Dictionary<Tile2i, HashSet<Tile2i>> CutSourcesByTile =
                new Dictionary<Tile2i, HashSet<Tile2i>>();
            public readonly Dictionary<Tile2i, HashSet<Tile2i>> FillSourcesByTile =
                new Dictionary<Tile2i, HashSet<Tile2i>>();
            public readonly Dictionary<Tile2i, HashSet<Tile2i>> CutSafetySourcesByTile =
                new Dictionary<Tile2i, HashSet<Tile2i>>();
            public readonly Dictionary<Tile2i, HashSet<Tile2i>> FillSafetySourcesByTile =
                new Dictionary<Tile2i, HashSet<Tile2i>>();
            public int Count => CutTiles.Union(FillTiles).Count();
            public int CutWorkCount => CutSupportCeilings.Count;
            public int FillWorkCount => FillSurfaceFloors.Count;
            public int CutSafetyCount => CutSafetyTiles.Count;
            public int FillSafetyCount => FillSafetyTiles.Count;
            public bool Contains(Tile2i tile)
                => CutTiles.Contains(tile) || FillTiles.Contains(tile);
            public bool TryGetWorkHeight(
                AccessSideRayOperation operation,
                Tile2i tile,
                out float height)
            {
                if (operation == AccessSideRayOperation.Cut)
                    return CutSupportCeilings.TryGetValue(tile, out height);
                if (operation == AccessSideRayOperation.Fill)
                    return FillSurfaceFloors.TryGetValue(tile, out height);
                height = 0f;
                return false;
            }
            public void Add(
                AccessSideRayOperation operation,
                Tile2i tile,
                Tile2i sourceOrigin,
                bool isSafetyOnly)
            {
                if (operation == AccessSideRayOperation.Cut)
                {
                    CutTiles.Add(tile);
                    AddSource(CutSourcesByTile, tile, sourceOrigin);
                    if (isSafetyOnly)
                    {
                        CutSafetyTiles.Add(tile);
                        AddSource(
                            CutSafetySourcesByTile, tile, sourceOrigin);
                    }
                }
                else if (operation == AccessSideRayOperation.Fill)
                {
                    FillTiles.Add(tile);
                    AddSource(FillSourcesByTile, tile, sourceOrigin);
                    if (isSafetyOnly)
                    {
                        FillSafetyTiles.Add(tile);
                        AddSource(
                            FillSafetySourcesByTile, tile, sourceOrigin);
                    }
                }

                static void AddSource(
                    Dictionary<Tile2i, HashSet<Tile2i>> target,
                    Tile2i disturbedTile,
                    Tile2i origin)
                {
                    if (!target.TryGetValue(
                            disturbedTile, out HashSet<Tile2i> sources))
                    {
                        sources = new HashSet<Tile2i>();
                        target.Add(disturbedTile, sources);
                    }
                    sources.Add(origin);
                }
            }
            public void AddHeight(
                AccessSideRayOperation operation, Tile2i tile, float projectedHeight)
            {
                if (operation == AccessSideRayOperation.Cut)
                {
                    if (!CutSupportCeilings.TryGetValue(tile, out float existing)
                        || projectedHeight < existing)
                        CutSupportCeilings[tile] = projectedHeight;
                }
                else if (operation == AccessSideRayOperation.Fill)
                {
                    if (!FillSurfaceFloors.TryGetValue(tile, out float existing)
                        || projectedHeight > existing)
                        FillSurfaceFloors[tile] = projectedHeight;
                }
            }
        }

        /// <summary>
        /// The conservative footprint used by the capture preflight. Keep
        /// this separate from the retained-memory estimate so an oversized
        /// request can explain which dimensions caused it to be rejected.
        /// </summary>
        internal readonly struct ExperimentalSnapshotPreflightDiagnostics
        {
            public Tile2i BoundsMin { get; }
            public Tile2i BoundsMax { get; }
            public Tile2i TowerCenter { get; }
            public Tile2i GroundCaptureMin { get; }
            public Tile2i GroundCaptureMax { get; }
            public long CaptureWidth { get; }
            public long CaptureHeight { get; }
            public long CaptureTileCount { get; }
            public long OriginWidth { get; }
            public long OriginHeight { get; }
            public long OriginCount { get; }
            public int TileDepthCount { get; }
            public int BuildingOccupiedTileCount { get; }
            public int GeneratedAreaMarginTiles { get; }
            public int RampAccessSearchMarginTiles { get; }
            public int CandidateRayMaxDistance { get; }
            public int RayEndBuffer { get; }
            public long EstimatedBytes { get; }
            public long MemoryCeilingBytes { get; }

            public bool IsTooLarge => EstimatedBytes > MemoryCeilingBytes;

            public ExperimentalSnapshotPreflightDiagnostics(
                Tile2i boundsMin,
                Tile2i boundsMax,
                Tile2i towerCenter,
                Tile2i groundCaptureMin,
                Tile2i groundCaptureMax,
                long captureWidth,
                long captureHeight,
                long captureTileCount,
                long originWidth,
                long originHeight,
                long originCount,
                int tileDepthCount,
                int buildingOccupiedTileCount,
                int generatedAreaMarginTiles,
                int rampAccessSearchMarginTiles,
                int candidateRayMaxDistance,
                int rayEndBuffer,
                long estimatedBytes,
                long memoryCeilingBytes)
            {
                BoundsMin = boundsMin;
                BoundsMax = boundsMax;
                TowerCenter = towerCenter;
                GroundCaptureMin = groundCaptureMin;
                GroundCaptureMax = groundCaptureMax;
                CaptureWidth = captureWidth;
                CaptureHeight = captureHeight;
                CaptureTileCount = captureTileCount;
                OriginWidth = originWidth;
                OriginHeight = originHeight;
                OriginCount = originCount;
                TileDepthCount = tileDepthCount;
                BuildingOccupiedTileCount = buildingOccupiedTileCount;
                GeneratedAreaMarginTiles = generatedAreaMarginTiles;
                RampAccessSearchMarginTiles = rampAccessSearchMarginTiles;
                CandidateRayMaxDistance = candidateRayMaxDistance;
                RayEndBuffer = rayEndBuffer;
                EstimatedBytes = estimatedBytes;
                MemoryCeilingBytes = memoryCeilingBytes;
            }

            public string Format()
                => string.Format(
                    CultureInfo.InvariantCulture,
                    "[ATD Access Capture] preflight={0} "
                        + "estimatedBytes={1} estimatedMiB={2:0.##} "
                        + "ceilingBytes={3} ceilingMiB={4:0.##} "
                        + "towerBounds=({5},{6})..({7},{8}) "
                        + "center=({9},{10}) "
                        + "groundCapture=({11},{12})..({13},{14}) "
                        + "capture={15}x{16} tiles={17} "
                        + "origins={18}x{19} count={20} "
                        + "activeDepths={21} buildingTiles={22} "
                        + "margins=area:{23},ramp:{24},ray:{25},buffer:{26}",
                    IsTooLarge ? "SnapshotTooLarge" : "accepted",
                    EstimatedBytes,
                    EstimatedBytes / (1024d * 1024d),
                    MemoryCeilingBytes,
                    MemoryCeilingBytes / (1024d * 1024d),
                    BoundsMin.X,
                    BoundsMin.Y,
                    BoundsMax.X,
                    BoundsMax.Y,
                    TowerCenter.X,
                    TowerCenter.Y,
                    GroundCaptureMin.X,
                    GroundCaptureMin.Y,
                    GroundCaptureMax.X,
                    GroundCaptureMax.Y,
                    CaptureWidth,
                    CaptureHeight,
                    CaptureTileCount,
                    OriginWidth,
                    OriginHeight,
                    OriginCount,
                    TileDepthCount,
                    BuildingOccupiedTileCount,
                    GeneratedAreaMarginTiles,
                    RampAccessSearchMarginTiles,
                    CandidateRayMaxDistance,
                    RayEndBuffer);
        }

        private static bool TryGetExperimentalOperation(TerrainDesignationProto proto, out bool isMining)
        {
            if (s_miningProto != null && proto == s_miningProto)
            {
                isMining = true;
                return true;
            }
            if (s_dumpingProto != null && proto == s_dumpingProto)
            {
                isMining = false;
                return true;
            }
            isMining = false;
            return false;
        }

        internal static bool TrySelectHandoffOperationForProfile(
            int profileCenter2,
            float groundHeight,
            out AccessHandoffOperation operation)
        {
            int groundHeight2 = ToHeight2(groundHeight);
            if (profileCenter2 == groundHeight2)
            {
                operation = AccessHandoffOperation.None;
                return false;
            }

            operation = profileCenter2 < groundHeight2
                ? AccessHandoffOperation.Mining
                : AccessHandoffOperation.Dumping;
            return true;
        }

        internal static bool TrySelectHandoffOperationForOrigin(
            int predecessorProfileCenter2,
            float predecessorGroundHeight,
            out AccessHandoffOperation operation)
            => TrySelectHandoffOperationForProfile(predecessorProfileCenter2, predecessorGroundHeight, out operation);

        internal static bool IsHandoffOperationCompatibleWithProfileSigns(
            IReadOnlyList<int> profileWorkSigns,
            AccessHandoffOperation operation)
        {
            if (profileWorkSigns.Count == 0)
                return false;
            if (operation == AccessHandoffOperation.Mining)
                return profileWorkSigns.All(sign => sign <= 0);
            if (operation == AccessHandoffOperation.Dumping)
                return profileWorkSigns.All(sign => sign >= 0);
            return false;
        }

        private static bool TryBuildExperimentalAccessSnapshot(
            IAreaManagingTower tower,
            Dict<Tile2i, int> tileDepths,
            Dict<Tile2i, int> cornerHeights,
            TerrainManager terrMgr,
            bool isMining,
            bool allowsMixedWork,
            IReadOnlyCollection<Tile2i>? reachableFixedOrigins,
            IReadOnlyCollection<Tile2i>? groundGoalOverride,
            int generatedAreaMarginTiles,
            out AccessSearchSnapshot snapshot,
            out string failureReason)
        {
            var output = new ExperimentalAccessSnapshotBuildResult();
            IEnumerator routine = BuildExperimentalAccessSnapshot(
                tower,
                tileDepths,
                cornerHeights,
                terrMgr,
                isMining,
                allowsMixedWork,
                reachableFixedOrigins,
                groundGoalOverride,
                generatedAreaMarginTiles,
                output,
                sliceControl: null);
            while (routine.MoveNext()) { }

            snapshot = output.Snapshot!;
            failureReason = output.FailureReason;
            return snapshot != null;
        }

        private static IEnumerator BuildExperimentalAccessSnapshot(
            IAreaManagingTower tower,
            Dict<Tile2i, int> tileDepths,
            Dict<Tile2i, int> cornerHeights,
            TerrainManager terrMgr,
            bool isMining,
            bool allowsMixedWork,
            IReadOnlyCollection<Tile2i>? reachableFixedOrigins,
            IReadOnlyCollection<Tile2i>? groundGoalOverride,
            int generatedAreaMarginTiles,
            ExperimentalAccessSnapshotBuildResult output,
            ExperimentalAccessSliceControl? sliceControl,
            bool createWorkspace = true,
            ReducedAccessDomainPlan? reducedDomain = null)
        {
            // Initialize deterministic fixtures before taking the capture
            // slot; the capture fixture itself verifies that the slot is
            // available and must not observe this production lease.
            if (!AccessSearchFixtureGate.EnsureInitialized(
                    out string fixtureFailure))
            {
                output.FailureReason = "AccessFixtureGate: " + fixtureFailure;
                yield break;
            }
            IDisposable? captureLease = AccessCaptureBackpressure.TryAcquire(sliceControl);
            if (captureLease == null)
            {
                output.FailureReason = "SnapshotBusy";
                yield break;
            }

            try
            {
                IEnumerator capture = BuildExperimentalAccessSnapshotCore(
                    tower,
                    tileDepths,
                    cornerHeights,
                    terrMgr,
                    isMining,
                    allowsMixedWork,
                    reachableFixedOrigins,
                    groundGoalOverride,
                    generatedAreaMarginTiles,
                    output,
                    sliceControl,
                    createWorkspace,
                    reducedDomain);
                while (capture.MoveNext())
                    yield return capture.Current;
            }
            finally
            {
                captureLease.Dispose();
            }
        }

        private static long EstimateExperimentalSnapshotMemory(
            long captureTileCount,
            long originCount,
            int tileDepthCount,
            int buildingOccupiedTileCount)
        {
            long durabilityCornerCount = originCount > long.MaxValue / 4L
                ? long.MaxValue
                : originCount * 4L;
            long effectiveTileDepthCount = Math.Max(
                (long)tileDepthCount, originCount);
            return AccessSnapshotMemoryEstimator.EstimateRetainedBytes(
                captureTileCount,
                originCount,
                originCount,
                effectiveTileDepthCount,
                effectiveTileDepthCount,
                captureTileCount,
                captureTileCount,
                effectiveTileDepthCount,
                captureTileCount,
                originCount,
                captureTileCount,
                durabilityCornerCount,
                buildingOccupiedTileCount);
        }

        internal static bool IsExperimentalSnapshotTooLarge(
            IAreaManagingTower tower,
            TerrainManager terrMgr,
            int tileDepthCount,
            int buildingOccupiedTileCount,
            out long estimatedBytes,
            out long memoryCeilingBytes)
        {
            return IsExperimentalSnapshotTooLarge(
                tower,
                terrMgr,
                tileDepthCount,
                buildingOccupiedTileCount,
                out estimatedBytes,
                out memoryCeilingBytes,
                out _);
        }

        internal static bool IsExperimentalSnapshotTooLarge(
            IAreaManagingTower tower,
            TerrainManager terrMgr,
            int tileDepthCount,
            int buildingOccupiedTileCount,
            out long estimatedBytes,
            out long memoryCeilingBytes,
            out ExperimentalSnapshotPreflightDiagnostics diagnostics)
        {
            AccessSearchPolicySnapshot policy =
                AccessSearchPolicySnapshot.Capture();
            memoryCeilingBytes = policy.SnapshotMemoryCeilingMiB
                * 1024L * 1024L;
            GetExperimentalCaptureBounds(
                tower,
                terrMgr,
                0,
                out Tile2i boundsMin,
                out Tile2i boundsMax,
                out Tile2i towerCenter,
                out Tile2i groundCaptureMin,
                out Tile2i groundCaptureMax);
            long captureWidth = Math.Max(
                0L,
                (long)groundCaptureMax.X - groundCaptureMin.X + 1L);
            long captureHeight = Math.Max(
                0L,
                (long)groundCaptureMax.Y - groundCaptureMin.Y + 1L);
            long captureTileCount = captureWidth > 0
                && captureHeight > 0
                && captureWidth <= long.MaxValue / captureHeight
                    ? captureWidth * captureHeight
                    : long.MaxValue;
            long originWidth = Math.Max(
                0L,
                ((long)boundsMax.X - boundsMin.X) / 4L + 2L);
            long originHeight = Math.Max(
                0L,
                ((long)boundsMax.Y - boundsMin.Y) / 4L + 2L);
            long originCount = originWidth > 0
                && originHeight > 0
                && originWidth <= long.MaxValue / originHeight
                    ? originWidth * originHeight
                    : long.MaxValue;
            estimatedBytes = EstimateExperimentalSnapshotMemory(
                captureTileCount,
                originCount,
                tileDepthCount,
                buildingOccupiedTileCount);
            diagnostics = new ExperimentalSnapshotPreflightDiagnostics(
                boundsMin,
                boundsMax,
                towerCenter,
                groundCaptureMin,
                groundCaptureMax,
                captureWidth,
                captureHeight,
                captureTileCount,
                originWidth,
                originHeight,
                originCount,
                tileDepthCount,
                buildingOccupiedTileCount,
                0,
                RAMP_ACCESS_SEARCH_MARGIN_TILES,
                AutoTerrainDesignationsMod.AccessCandidateRayMaxDistance,
                AutoTerrainDesignationsMod.AccessRayEndBuffer,
                estimatedBytes,
                memoryCeilingBytes);
            return diagnostics.IsTooLarge;
        }

        private static void GetExperimentalCaptureBounds(
            IAreaManagingTower tower,
            TerrainManager terrMgr,
            int generatedAreaMarginTiles,
            out Tile2i boundsMin,
            out Tile2i boundsMax,
            out Tile2i towerCenter,
            out Tile2i groundCaptureMin,
            out Tile2i groundCaptureMax)
        {
            generatedAreaMarginTiles = Math.Max(
                0, generatedAreaMarginTiles);
            Tile2i towerBoundsMin = tower.Area.BoundingBoxMin;
            Tile2i towerBoundsMax = tower.Area.BoundingBoxMax;
            boundsMin = new Tile2i(
                Math.Max(0, towerBoundsMin.X - generatedAreaMarginTiles),
                Math.Max(0, towerBoundsMin.Y - generatedAreaMarginTiles));
            boundsMax = new Tile2i(
                generatedAreaMarginTiles > 0
                    ? Math.Min(terrMgr.TerrainSize.X - 4,
                        towerBoundsMax.X + generatedAreaMarginTiles)
                    : towerBoundsMax.X,
                generatedAreaMarginTiles > 0
                    ? Math.Min(terrMgr.TerrainSize.Y - 4,
                        towerBoundsMax.Y + generatedAreaMarginTiles)
                    : towerBoundsMax.Y);
            towerCenter = tower is IEntityWithPosition positioned
                ? positioned.Position2f.Tile2i
                : new Tile2i(
                    (towerBoundsMin.X + towerBoundsMax.X) / 2,
                    (towerBoundsMin.Y + towerBoundsMax.Y) / 2);
            // The G flood and V side rays are independent consumers of the
            // outer terrain capture. Their margins form a union, not a sum:
            // G needs the fixed outside-area margin, while V needs its ray
            // reach from an in-area origin.
            int outerCaptureMargin = Math.Max(
                RAMP_ACCESS_SEARCH_MARGIN_TILES,
                AutoTerrainDesignationsMod.AccessCandidateRayMaxDistance
                    + AutoTerrainDesignationsMod.AccessRayEndBuffer);
            groundCaptureMin = new Tile2i(
                Math.Min(boundsMin.X, towerCenter.X)
                    - outerCaptureMargin,
                Math.Min(boundsMin.Y, towerCenter.Y)
                    - outerCaptureMargin);
            groundCaptureMax = new Tile2i(
                Math.Max(boundsMax.X, towerCenter.X)
                    + outerCaptureMargin,
                Math.Max(boundsMax.Y, towerCenter.Y)
                    + outerCaptureMargin);
            Tile2i physicalTerrainMin = Tile2i.Zero;
            Tile2i physicalTerrainMax = new Tile2i(
                terrMgr.TerrainSize.X - 1,
                terrMgr.TerrainSize.Y - 1);
            groundCaptureMin = new Tile2i(
                Math.Max(physicalTerrainMin.X, groundCaptureMin.X),
                Math.Max(physicalTerrainMin.Y, groundCaptureMin.Y));
            groundCaptureMax = new Tile2i(
                Math.Min(physicalTerrainMax.X, groundCaptureMax.X),
                Math.Min(physicalTerrainMax.Y, groundCaptureMax.Y));
        }

        private static IEnumerator BuildExperimentalAccessSnapshotCore(
            IAreaManagingTower tower,
            Dict<Tile2i, int> tileDepths,
            Dict<Tile2i, int> cornerHeights,
            TerrainManager terrMgr,
            bool isMining,
            bool allowsMixedWork,
            IReadOnlyCollection<Tile2i>? reachableFixedOrigins,
            IReadOnlyCollection<Tile2i>? groundGoalOverride,
            int generatedAreaMarginTiles,
            ExperimentalAccessSnapshotBuildResult output,
            ExperimentalAccessSliceControl? sliceControl,
            bool createWorkspace,
            ReducedAccessDomainPlan? reducedDomain)
        {
            long capturePreambleStart = AtdDiagnostics.Timestamp();
            bool global = reducedDomain?.IsGlobal == true;
            Stopwatch snapshotTimer = Stopwatch.StartNew();
#if ATD_REPLAY_LAB
            AccessReplayMemoryProbe? memoryProbe =
                AccessSearchReplayRecorder.BeginMemoryProbe();
#endif
            AccessSearchSnapshot snapshot = null!;
            string failureReason = string.Empty;
            AccessSearchPolicySnapshot policy =
                AccessSearchPolicySnapshot.Capture();
            var captureSettingsRevision =
                new AccessRequestSettingsRevision(
                    GetOrCreateTowerSettings(tower).RampWidth,
                    GetTowerVehicleClearance(tower),
                    policy.SemanticFingerprint);
            var captureRevision = new AccessCaptureRevision(
                CurrentWorldGeneration,
                CurrentTerrainDesignationRevision,
                policy.SemanticFingerprint);
            long memoryCeilingBytes = policy.SnapshotMemoryCeilingMiB
                * 1024L * 1024L;
            var captureDiagnostics = new AccessCaptureDiagnostics(
                captureRevision,
                memoryCeilingBytes);
            var captureBudget = new AccessCaptureMemoryBudget(
                memoryCeilingBytes);
            output.CaptureDiagnostics = captureDiagnostics;
            sliceControl?.ReportPhase("Capturing terrain");
            if (!AccessSearchFixtureGate.EnsureInitialized(out failureReason))
            {
                output.FailureReason = "AccessFixtureGate: " + failureReason;
                captureDiagnostics.SetTerminalReason(output.FailureReason);
                yield break;
            }
            if (s_desigManager == null || s_vehiclePathFindingManager == null)
            {
                output.FailureReason = "PathfindingUnavailable";
                captureDiagnostics.SetTerminalReason(output.FailureReason);
                yield break;
            }
            if (!IsWorldGenerationActive(captureRevision.WorldGeneration))
            {
                output.FailureReason = "CaptureInvalidated";
                captureDiagnostics.SetTerminalReason(output.FailureReason);
                yield break;
            }

            long capturePreambleTicks =
                AtdDiagnostics.ElapsedSince(capturePreambleStart);
            long captureStepStart = AtdDiagnostics.Timestamp();
            AccessCapturedBuildingFacts buildingFacts =
                reducedDomain == null
                    ? AccessCapturedBuildingFacts.Capture(
                        s_buildingOccupiedTiles,
                        s_buildingFixedHeights2ByTile,
                        s_layoutEntityOccupanciesByTile)
                    : AccessCapturedBuildingFacts.Capture(
                        s_buildingOccupiedTiles.Where(
                            reducedDomain.CaptureTiles.Contains),
                        s_buildingFixedHeights2ByTile.Where(pair =>
                                reducedDomain.CaptureTiles.Contains(pair.Key))
                            .ToDictionary(pair => pair.Key, pair => pair.Value),
                        s_layoutEntityOccupanciesByTile.Where(pair =>
                                reducedDomain.CaptureTiles.Contains(pair.Key))
                            .ToDictionary(pair => pair.Key, pair => pair.Value));
            long buildingFactsTicks =
                AtdDiagnostics.ElapsedSince(captureStepStart);
            captureStepStart = AtdDiagnostics.Timestamp();

            generatedAreaMarginTiles = Math.Max(0, generatedAreaMarginTiles);
            Tile2i towerBoundsMin = tower.Area.BoundingBoxMin;
            Tile2i towerBoundsMax = tower.Area.BoundingBoxMax;
            Tile2i physicalTerrainMin = Tile2i.Zero;
            Tile2i physicalTerrainMax = new Tile2i(
                terrMgr.TerrainSize.X - 1,
                terrMgr.TerrainSize.Y - 1);
            GetExperimentalCaptureBounds(
                tower,
                terrMgr,
                generatedAreaMarginTiles,
                out Tile2i boundsMin,
                out Tile2i boundsMax,
                out Tile2i towerCenter,
                out Tile2i groundCaptureMin,
                out Tile2i groundCaptureMax);
            if (reducedDomain != null)
            {
                boundsMin = reducedDomain.SearchOrigins.BoundsMin;
                boundsMax = reducedDomain.SearchOrigins.BoundsMax;
                groundCaptureMin = reducedDomain.CaptureTiles.BoundsMin;
                groundCaptureMax = reducedDomain.CaptureTiles.BoundsMax;
            }
            long captureDesignationRevision =
                CurrentTerrainDesignationRevision;

            long captureWidth = Math.Max(
                0L,
                (long)groundCaptureMax.X - groundCaptureMin.X + 1L);
            long captureHeight = Math.Max(
                0L,
                (long)groundCaptureMax.Y - groundCaptureMin.Y + 1L);
            long captureTileCount = reducedDomain != null
                ? reducedDomain.CaptureTiles.Count
                : captureWidth > 0
                    && captureHeight > 0
                    && captureWidth <= long.MaxValue / captureHeight
                        ? captureWidth * captureHeight
                        : long.MaxValue;
            long originWidth = Math.Max(
                0L,
                ((long)boundsMax.X - boundsMin.X) / 4L + 2L);
            long originHeight = Math.Max(
                0L,
                ((long)boundsMax.Y - boundsMin.Y) / 4L + 2L);
            long originCount = reducedDomain != null
                ? reducedDomain.SearchOrigins.Count
                : originWidth > 0
                    && originHeight > 0
                    && originWidth <= long.MaxValue / originHeight
                        ? originWidth * originHeight
                        : long.MaxValue;
            int coveredTileDepthCount = reducedDomain == null
                ? tileDepths.Count
                : (int)Math.Min(
                    Math.Min(originCount, int.MaxValue), tileDepths.Count);
            long initialEstimate =
                EstimateExperimentalSnapshotMemory(
                    captureTileCount,
                    originCount,
                    coveredTileDepthCount,
                    buildingFacts.OccupiedTileCount);
            captureDiagnostics.SetEstimatedRetainedBytes(initialEstimate);
            if (!captureBudget.TryAccept(initialEstimate))
            {
                output.FailureReason = "SnapshotTooLarge";
                captureDiagnostics.SetTerminalReason(output.FailureReason);
                LogExperimentalAccessDebug(
                    "[ATD Access Capture] terminal=SnapshotTooLarge phase=initial "
                    + captureDiagnostics.Format());
                yield break;
            }

            bool CaptureStillValid()
            {
                if (!IsWorldGenerationActive(captureRevision.WorldGeneration))
                {
                    output.FailureReason = "CaptureInvalidated";
                    captureDiagnostics.SetTerminalReason(output.FailureReason);
                    return false;
                }

                AccessCaptureRevision currentRevision = new AccessCaptureRevision(
                    CurrentWorldGeneration,
                    CurrentTerrainDesignationRevision,
                    AccessSearchPolicySnapshot.Capture().SemanticFingerprint);
                var currentSettingsRevision =
                    new AccessRequestSettingsRevision(
                        GetOrCreateTowerSettings(tower).RampWidth,
                        GetTowerVehicleClearance(tower),
                        currentRevision.PolicyFingerprint);
                if (AccessCaptureRevisionPolicy.Classify(
                        captureRevision, currentRevision)
                    != AccessCaptureInvalidationKind.HardInvalidation)
                {
                    if (currentSettingsRevision != captureSettingsRevision)
                    {
                        output.FailureReason = "CaptureInvalidated";
                        captureDiagnostics.SetTerminalReason(
                            "CaptureInvalidated:AccessSettingsChanged");
                        return false;
                    }
                    return true;
                }
                output.FailureReason = "CaptureInvalidated";
                captureDiagnostics.SetTerminalReason(output.FailureReason);
                return false;
            }

            int captureTileCapacity = captureTileCount >= int.MaxValue
                ? int.MaxValue
                : (int)captureTileCount;
            int originCapacity = originCount >= int.MaxValue
                ? int.MaxValue
                : (int)originCount;
            int designationCapacity = s_desigManager.Designations.Count;
            int coveredDesignationCapacity = reducedDomain == null
                ? designationCapacity
                : (int)Math.Min(
                    designationCapacity,
                    Math.Min(captureTileCount, int.MaxValue));
            long fixedProfileCapacityLong = Math.Min(
                originCount,
                (long)designationCapacity + coveredTileDepthCount);
            int fixedProfileCapacity = fixedProfileCapacityLong >= int.MaxValue
                ? int.MaxValue
                : (int)fixedProfileCapacityLong;

            long captureSetupTicks =
                AtdDiagnostics.ElapsedSince(captureStepStart);
            captureStepStart = AtdDiagnostics.Timestamp();
            var groundHeight2 =
                new Dictionary<Tile2i, int>(captureTileCapacity);
            var preciseTerrainHeights =
                new Dictionary<Tile2i, float>(captureTileCapacity);
            var readinessPropPlacedHeights =
                new Dictionary<Tile2i, float>();
            var readinessStumpPlantedHeights =
                new Dictionary<Tile2i, float>();
            var terrainColumns =
                new Dictionary<Tile2i, AccessTerrainColumn>(originCapacity);
            var terrainCenterHeight2 =
                new Dictionary<Tile2i, int>(originCapacity);
            var oceanTiles = new HashSet<Tile2i>();
            var fixedProfiles =
                new Dictionary<Tile2i, AccessHeightProfile>(fixedProfileCapacity);
            var designatedOrigins = new HashSet<Tile2i>();
            var forestryOrigins = new HashSet<Tile2i>();
            var rayDesignationOrigins = new HashSet<Tile2i>();
            var rayDesignations =
                new Dictionary<Tile2i, TerrainDesignation>(
                    coveredDesignationCapacity);
            var projectedRayDesignations =
                new Dictionary<Tile2i, TerrainDesignation>(
                    coveredDesignationCapacity);
            var groundExclusionReasons = new Dictionary<Tile2i, string>();
            long collectionAllocationTicks =
                AtdDiagnostics.ElapsedSince(captureStepStart);

            Stopwatch phaseTimer = Stopwatch.StartNew();
            captureStepStart = AtdDiagnostics.Timestamp();
            TerrainDesignation[] capturedDesignations =
                s_desigManager.Designations.ToArray();
            long designationSnapshotTicks =
                AtdDiagnostics.ElapsedSince(captureStepStart);

            Tile2i fixedDesignationMin = TerrainDesignation.GetOrigin(boundsMin);
            Tile2i fixedDesignationMax = TerrainDesignation.GetOrigin(boundsMax);
            Tile2i rayDesignationMin = TerrainDesignation.GetOrigin(groundCaptureMin);
            Tile2i rayDesignationMax = TerrainDesignation.GetOrigin(groundCaptureMax);
            Tile2i projectedDesignationMin =
                TerrainDesignation.GetOrigin(physicalTerrainMin);
            Tile2i projectedDesignationMax =
                TerrainDesignation.GetOrigin(physicalTerrainMax);
            long designationClassificationTicks = 0L;
            var dumpingRules = new DumpingRulesSnapshot(s_accessDumpingManager, forAccess: true);
            dumpingRules.CaptureCandidateTowers();
            captureStepStart = AtdDiagnostics.Timestamp();
            foreach (TerrainDesignation designation in capturedDesignations)
            {
                Tile2i origin = designation.OriginTileCoord;
                // Planting reserves the cell against construction and cleanup, but
                // contributes no fixed terrain profile or projected slope.
                bool forestry = designation.IsForestry;
                if (origin.X >= fixedDesignationMin.X
                    && origin.X <= fixedDesignationMax.X
                    && origin.Y >= fixedDesignationMin.Y
                    && origin.Y <= fixedDesignationMax.Y
                    && (reducedDomain == null
                        || reducedDomain.SearchOrigins.Contains(origin)))
                {
                    designatedOrigins.Add(origin);
                    if (forestry)
                        forestryOrigins.Add(origin);
                    else
                        fixedProfiles[origin] = ProfileFromDesignation(designation);
                }
                if (!forestry && origin.X >= rayDesignationMin.X
                    && origin.X <= rayDesignationMax.X
                    && origin.Y >= rayDesignationMin.Y
                    && origin.Y <= rayDesignationMax.Y
                    && (reducedDomain == null
                        || CoverageIntersectsDesignation(
                            reducedDomain.CaptureTiles, origin)))
                {
                    rayDesignationOrigins.Add(origin);
                    rayDesignations[origin] = designation;
                }
                // Projected rays have no artificial distance limit. Include every
                // designation on the physical map so a remote but sufficiently deep
                // cut cannot reach the search area without being represented.
                if (!forestry && origin.X >= projectedDesignationMin.X
                    && origin.X <= projectedDesignationMax.X
                    && origin.Y >= projectedDesignationMin.Y
                    && origin.Y <= projectedDesignationMax.Y
                    && (global || reducedDomain == null
                        || CoverageIntersectsDesignation(
                            reducedDomain.CaptureTiles, origin)))
                {
                    projectedRayDesignations[origin] = designation;
                    dumpingRules.Include(designation);
                }
                if (sliceControl != null
                    && phaseTimer.ElapsedMilliseconds
                        >= sliceControl.SliceBudgetMilliseconds)
                {
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    designationClassificationTicks +=
                        AtdDiagnostics.ElapsedSince(captureStepStart);
                    sliceControl.ReportAtomicStep(
                        "capture:designation-classification");
                    phaseTimer.Restart();
                    yield return null;
                    phaseTimer.Restart();
                    captureStepStart = AtdDiagnostics.Timestamp();
                }
            }
            designationClassificationTicks +=
                AtdDiagnostics.ElapsedSince(captureStepStart);
            long designationFinalizeTicks = 0L;
            captureStepStart = AtdDiagnostics.Timestamp();
            if (!CaptureStillValid())
                yield break;

            if (sliceControl != null)
            {
                if (sliceControl.CancellationRequested)
                {
                    output.FailureReason = "SearchCancelled";
                    yield break;
                }
                designationFinalizeTicks +=
                    AtdDiagnostics.ElapsedSince(captureStepStart);
                sliceControl.ReportAtomicStep("capture:designation-boundary");
                phaseTimer.Restart();
                yield return null;
                phaseTimer.Restart();
                captureStepStart = AtdDiagnostics.Timestamp();
            }
            designationFinalizeTicks +=
                AtdDiagnostics.ElapsedSince(captureStepStart);

            long workProfileTicks = 0L;
            captureStepStart = AtdDiagnostics.Timestamp();
            var workOrigins = new HashSet<Tile2i>();
            foreach (var pair in tileDepths)
            {
                Tile2i origin = pair.Key;
                if (reducedDomain != null
                    && !reducedDomain.SearchOrigins.Contains(origin))
                    continue;
                workOrigins.Add(origin);
                int fallback = pair.Value;
                int nw = cornerHeights.TryGetValue(origin, out int value) ? value : fallback;
                int ne = cornerHeights.TryGetValue(origin + new RelTile2i(4, 0), out value) ? value : fallback;
                int se = cornerHeights.TryGetValue(origin + new RelTile2i(4, 4), out value) ? value : fallback;
                int sw = cornerHeights.TryGetValue(origin + new RelTile2i(0, 4), out value) ? value : fallback;
                fixedProfiles[origin] = new AccessHeightProfile(nw * 2, ne * 2, se * 2, sw * 2);
                designatedOrigins.Add(origin);
                rayDesignationOrigins.Add(origin);
                if (sliceControl != null
                    && phaseTimer.ElapsedMilliseconds
                        >= sliceControl.SliceBudgetMilliseconds)
                {
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    workProfileTicks +=
                        AtdDiagnostics.ElapsedSince(captureStepStart);
                    sliceControl.ReportAtomicStep("capture:work-profiles");
                    phaseTimer.Restart();
                    yield return null;
                    phaseTimer.Restart();
                    captureStepStart = AtdDiagnostics.Timestamp();
                }
            }
            workProfileTicks += AtdDiagnostics.ElapsedSince(captureStepStart);

            int minHeight2 = int.MaxValue;
            int maxHeight2 = int.MinValue;
            long terrainTileTicks = 0L;
            captureStepStart = AtdDiagnostics.Timestamp();
            IEnumerable<Tile2i> captureTiles = reducedDomain != null
                ? reducedDomain.CaptureTiles.EnumerateTiles()
                : EnumerateAccessRectangle(groundCaptureMin, groundCaptureMax);
            foreach (Tile2i tile in captureTiles)
            {
                    float preciseHeight = terrMgr.GetHeight(tile).Value.ToFloat();
                    int height2 = ToHeight2(preciseHeight);
                    groundHeight2[tile] = height2;
                    preciseTerrainHeights[tile] = preciseHeight;
                    if (s_terrainPropsManager != null
                        && s_terrainPropsManager.TerrainTileToProp.TryGetValue(
                            tile.AsSlim, out TerrainPropId propId)
                        && s_terrainPropsManager.TerrainProps.TryGetValue(
                            propId, out TerrainPropData prop))
                    {
                        readinessPropPlacedHeights[tile] =
                            prop.PlacedAtHeight.Value.ToFloat();
                    }
                    if (s_treesManager != null
                        && s_treesManager.Stumps.TryGetValue(
                            new TreeId(tile.AsSlim), out TreeStumpData stump))
                    {
                        readinessStumpPlantedHeights[tile] =
                            stump.PlantedAtHeight.Value.ToFloat();
                    }
                    if (terrMgr.IsOcean(tile)) oceanTiles.Add(tile);
                    minHeight2 = Math.Min(minHeight2, height2);
                    maxHeight2 = Math.Max(maxHeight2, height2);

                    if (sliceControl != null
                        && phaseTimer.ElapsedMilliseconds
                            >= sliceControl.SliceBudgetMilliseconds)
                    {
                        if (sliceControl.CancellationRequested)
                        {
                            output.FailureReason = "SearchCancelled";
                            yield break;
                        }
                        terrainTileTicks +=
                            AtdDiagnostics.ElapsedSince(captureStepStart);
                        sliceControl.ReportAtomicStep("capture:terrain-tiles");
                        phaseTimer.Restart();
                        yield return null;
                        phaseTimer.Restart();
                        captureStepStart = AtdDiagnostics.Timestamp();
                    }
                }
            terrainTileTicks += AtdDiagnostics.ElapsedSince(captureStepStart);

            int firstOriginX = boundsMin.X & -4;
            int firstOriginY = boundsMin.Y & -4;
            long terrainCenterTicks = 0L;
            captureStepStart = AtdDiagnostics.Timestamp();
            IEnumerable<Tile2i> searchOrigins = reducedDomain != null
                ? reducedDomain.SearchOrigins.EnumerateTiles()
                : EnumerateAccessOrigins(
                    firstOriginX, firstOriginY, boundsMax, 0);
            foreach (Tile2i origin in searchOrigins)
            {
                    if (!forestryOrigins.Contains(origin)
                        && (global || IsOriginInsideGeneratedArea(
                            tower, origin, generatedAreaMarginTiles)))
                    {
                        Tile2i center = origin + new RelTile2i(2, 2);
                        dumpingRules.IncludeCandidate(center, tower);
                        terrainCenterHeight2[origin] = groundHeight2.TryGetValue(
                                center, out int h2)
                            ? h2
                            : ToHeight2(terrMgr.GetHeight(center).Value.ToFloat());
                    }

                    if (sliceControl != null
                        && phaseTimer.ElapsedMilliseconds
                            >= sliceControl.SliceBudgetMilliseconds)
                    {
                        if (sliceControl.CancellationRequested)
                        {
                            output.FailureReason = "SearchCancelled";
                            yield break;
                        }
                        terrainCenterTicks +=
                            AtdDiagnostics.ElapsedSince(captureStepStart);
                        sliceControl.ReportAtomicStep("capture:terrain-centers");
                        phaseTimer.Restart();
                        yield return null;
                        phaseTimer.Restart();
                        captureStepStart = AtdDiagnostics.Timestamp();
                    }
            }
            terrainCenterTicks += AtdDiagnostics.ElapsedSince(captureStepStart);
            long terrainColumnTicks = 0L;
            captureStepStart = AtdDiagnostics.Timestamp();
            IEnumerable<Tile2i> terrainColumnOrigins = reducedDomain != null
                ? EnumerateRequiredTerrainColumns(reducedDomain.SearchOrigins)
                : EnumerateAccessOrigins(
                    firstOriginX, firstOriginY, boundsMax, 4);
            foreach (Tile2i corner in terrainColumnOrigins)
            {
                    if (terrMgr.IsValidCoord(corner))
                    {
                        terrainColumns[corner] =
                            CaptureAccessTerrainColumn(terrMgr, corner);
                    }

                    if (sliceControl != null
                        && phaseTimer.ElapsedMilliseconds
                            >= sliceControl.SliceBudgetMilliseconds)
                    {
                        if (sliceControl.CancellationRequested)
                        {
                            output.FailureReason = "SearchCancelled";
                            yield break;
                        }
                        terrainColumnTicks +=
                            AtdDiagnostics.ElapsedSince(captureStepStart);
                        sliceControl.ReportAtomicStep("capture:terrain-columns");
                        phaseTimer.Restart();
                        yield return null;
                        phaseTimer.Restart();
                        captureStepStart = AtdDiagnostics.Timestamp();
                    }
            }
            terrainColumnTicks += AtdDiagnostics.ElapsedSince(captureStepStart);
            captureStepStart = AtdDiagnostics.Timestamp();
            if (!CaptureStillValid())
                yield break;
            long captureFinalizeTicks =
                AtdDiagnostics.ElapsedSince(captureStepStart);
            if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
            {
                string FormatCaptureMilliseconds(long ticks)
                    => (ticks * 1000d / Stopwatch.Frequency).ToString(
                        "0.##", CultureInfo.InvariantCulture);

                LogExperimentalAccessDebug(
                    "[DEBUG-capturetiming-a82c] [ATD Access Capture Timing] "
                    + $"preambleMs={FormatCaptureMilliseconds(capturePreambleTicks)} "
                    + $"buildingFactsMs={FormatCaptureMilliseconds(buildingFactsTicks)} "
                    + $"setupMs={FormatCaptureMilliseconds(captureSetupTicks)} "
                    + $"collectionAllocationMs={FormatCaptureMilliseconds(collectionAllocationTicks)} "
                    + $"designationSnapshotMs={FormatCaptureMilliseconds(designationSnapshotTicks)} "
                    + $"designationClassificationMs={FormatCaptureMilliseconds(designationClassificationTicks)} "
                    + $"workProfilesMs={FormatCaptureMilliseconds(workProfileTicks)} "
                    + $"terrainTilesMs={FormatCaptureMilliseconds(terrainTileTicks)} "
                    + $"terrainCentersMs={FormatCaptureMilliseconds(terrainCenterTicks)} "
                    + $"terrainColumnsMs={FormatCaptureMilliseconds(terrainColumnTicks)} "
                    + $"designationFinalizeMs={FormatCaptureMilliseconds(designationFinalizeTicks)} "
                    + $"captureFinalizeMs={FormatCaptureMilliseconds(captureFinalizeTicks)} "
                    + $"counts=[designations:{capturedDesignations.Length},captureTiles:{groundHeight2.Count},"
                    + $"terrainCenters:{terrainCenterHeight2.Count},terrainColumns:{terrainColumns.Count}]");
            }
            sliceControl?.ReportPhase("Projecting designations");
            ResolveAccessMaterialSlopes(
                tower,
                out float dumpingMaterialSlope,
                out float fallbackMiningSlope,
                out bool dumpingSlopeUsedFallback,
                out bool hasDumpingMaterial,
                out string materialSlopeDiagnostic);
            dumpingMaterialSlope = Math.Min(dumpingMaterialSlope, dumpingRules.RouteSlope);
            if (dumpingRules.IncludesGlobal) materialSlopeDiagnostic += "+global";
            if (dumpingRules.IncludesOverlap) materialSlopeDiagnostic += "+overlap";
            VehiclePathFindingParams pathParams =
                GetExcavatorPathFindingParamsForTower(tower, out string pathParamsSource);
            int vehicleClearance = Math.Max(1, ExtractVehicleClearance(pathParams).Value);
            int vehicleDisturbanceRadius =
                AccessPathSearch.GetVehicleDisturbanceRadius(vehicleClearance);
            var projectedDesignationBuild =
                new ProjectedDesignationBuildResult();
            IEnumerator projectedDesignationRoutine =
                BuildProjectedDesignationDisturbedTilesSliced(
                    projectedRayDesignations,
                    terrMgr,
                    preciseTerrainHeights,
                    terrainColumns,
                    groundCaptureMin,
                    groundCaptureMax,
                    physicalTerrainMin,
                    physicalTerrainMax,
                    dumpingMaterialSlope,
                    fallbackMiningSlope,
                    vehicleDisturbanceRadius,
                    projectedDesignationBuild,
                    sliceControl,
                    fillSlopesByOrigin: dumpingRules.Slopes,
                    relevantCoverage: global ? reducedDomain!.CaptureTiles : null);
            while (projectedDesignationRoutine.MoveNext())
                yield return projectedDesignationRoutine.Current;
            if (!CaptureStillValid())
                yield break;
            ProjectedDesignationDisturbance projectedDesignationDisturbance =
                projectedDesignationBuild.Disturbance
                ?? new ProjectedDesignationDisturbance();
            string projectedRayFailure = projectedDesignationBuild.FailureReason;
            if (!string.IsNullOrEmpty(projectedRayFailure))
            {
                Log.Error("[ATD] Existing-work ray projection failed critically: "
                    + projectedRayFailure);
                output.FailureReason = projectedRayFailure;
                yield break;
            }

            if (sliceControl != null)
            {
                if (sliceControl.CancellationRequested)
                {
                    output.FailureReason = "SearchCancelled";
                    yield break;
                }
                phaseTimer.Restart();
                yield return null;
                phaseTimer.Restart();
            }

            if (!CaptureStillValid())
                yield break;
            sliceControl?.ReportPhase("Building navigation");

            long fixedProfileTicks = 0L;
            long navigationStepStart = AtdDiagnostics.Timestamp();
            foreach (AccessHeightProfile profile in fixedProfiles.Values)
            {
                minHeight2 = Math.Min(minHeight2, Math.Min(Math.Min(profile.Nw2, profile.Ne2), Math.Min(profile.Se2, profile.Sw2)));
                maxHeight2 = Math.Max(maxHeight2, Math.Max(Math.Max(profile.Nw2, profile.Ne2), Math.Max(profile.Se2, profile.Sw2)));
                if (sliceControl != null
                    && phaseTimer.ElapsedMilliseconds
                        >= sliceControl.SliceBudgetMilliseconds)
                {
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    fixedProfileTicks +=
                        AtdDiagnostics.ElapsedSince(navigationStepStart);
                    phaseTimer.Restart();
                    yield return null;
                    phaseTimer.Restart();
                    navigationStepStart = AtdDiagnostics.Timestamp();
                }
            }
            fixedProfileTicks += AtdDiagnostics.ElapsedSince(navigationStepStart);

            float landslideRunPerHeight = AutoTerrainDesignationsMod.AccessLandslideRunPerHeight;
            navigationStepStart = AtdDiagnostics.Timestamp();
            var durabilityCorners = BuildDurabilityCorners(
                fixedProfiles,
                buildingFacts.FixedHeights2ByTile,
                rayDesignations,
                preciseTerrainHeights,
                terrainColumns,
                dumpingMaterialSlope,
                fallbackMiningSlope,
                landslideRunPerHeight);
            long durabilityTicks =
                AtdDiagnostics.ElapsedSince(navigationStepStart);
            IPathabilityProvider provider = s_vehiclePathFindingManager.PathabilityProvider;
            navigationStepStart = AtdDiagnostics.Timestamp();
            RefreshPathabilityAndInvalidateReachability();
            long pathabilityRefreshTicks =
                AtdDiagnostics.ElapsedSince(navigationStepStart);
            VehiclePathFindingParams t1PathParams = VehiclePathFindingParams.DEFAULT;
            bool hasT1DiagnosticMask = vehicleClearance > 4
                && TryGetTierExcavatorPathFindingParams(
                    "T1", out t1PathParams);

            var groundNodes = new HashSet<Tile2i>();
            long groundPathabilityTicks = 0L;
            navigationStepStart = AtdDiagnostics.Timestamp();
            foreach (var pair in groundHeight2)
            {
                Tile2i tile = pair.Key;
                if (pair.Value < 2 && oceanTiles.Contains(tile))
                {
                    groundExclusionReasons[tile] = "OceanBelowMinimum";
                    continue;
                }
                Tile2i alignedOrigin = new Tile2i(tile.X & -4, tile.Y & -4);
                // Forestry still goes through the normal vehicle pathability check.
                if (fixedProfiles.ContainsKey(alignedOrigin))
                {
                    groundExclusionReasons[tile] = $"DesignatedOrigin@({alignedOrigin.X},{alignedOrigin.Y})";
                    continue;
                }
                if (projectedDesignationDisturbance.Contains(tile))
                {
                    groundExclusionReasons[tile] = "ProjectedDesignationWork";
                    continue;
                }
                if (provider.IsPathable(tile, pathParams.PathabilityQueryMask))
                    groundNodes.Add(tile);
                else
                    groundExclusionReasons[tile] = hasT1DiagnosticMask
                        && provider.IsPathable(
                            tile, t1PathParams.PathabilityQueryMask)
                                ? "T1Only"
                                : "NotPathable";

                if (sliceControl != null
                    && phaseTimer.ElapsedMilliseconds
                        >= sliceControl.SliceBudgetMilliseconds)
                {
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    groundPathabilityTicks +=
                        AtdDiagnostics.ElapsedSince(navigationStepStart);
                    phaseTimer.Restart();
                    yield return null;
                    phaseTimer.Restart();
                    navigationStepStart = AtdDiagnostics.Timestamp();
                }
            }
            groundPathabilityTicks +=
                AtdDiagnostics.ElapsedSince(navigationStepStart);

            Mafi.Numerics.UInt128 terrainOnlyPathabilityMask =
                pathParams.PathabilityQueryMask;
            RelTile1i terrainOnlyClearance = ExtractVehicleClearance(pathParams);
            for (int x = 0; x < terrainOnlyClearance.Value; x++)
                terrainOnlyPathabilityMask &= ~(
                    Mafi.Numerics.UInt128.One << (x * 10));
            var terrainPathableWithoutProps = new HashSet<Tile2i>();
            long terrainOnlyPathabilityTicks = 0L;
            navigationStepStart = AtdDiagnostics.Timestamp();
            foreach (Tile2i tile in groundHeight2.Keys)
            {
                // Pathability is a live-world read, so capture it once here.
                // Cleanup and evaluator preparation consume only this set.
                if (provider.IsPathable(tile, terrainOnlyPathabilityMask))
                    terrainPathableWithoutProps.Add(tile);
                if (sliceControl != null
                    && phaseTimer.ElapsedMilliseconds
                        >= sliceControl.SliceBudgetMilliseconds)
                {
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    terrainOnlyPathabilityTicks +=
                        AtdDiagnostics.ElapsedSince(navigationStepStart);
                    phaseTimer.Restart();
                    yield return null;
                    phaseTimer.Restart();
                    navigationStepStart = AtdDiagnostics.Timestamp();
                }
            }
            terrainOnlyPathabilityTicks +=
                AtdDiagnostics.ElapsedSince(navigationStepStart);

            navigationStepStart = AtdDiagnostics.Timestamp();
            List<AccessCapturedProp> capturedProps = CaptureAccessPropFacts(
                tower,
                terrMgr,
                boundsMin,
                boundsMax,
                reducedDomain?.CaptureTiles);
            long capturePropsTicks =
                AtdDiagnostics.ElapsedSince(navigationStepStart);
            navigationStepStart = AtdDiagnostics.Timestamp();
            AccessDesignationReadinessFacts readinessFacts =
                AccessDesignationReadinessFacts.Capture(
                    readinessPropPlacedHeights,
                    readinessStumpPlantedHeights,
                    buildingFacts);
            long readinessTicks =
                AtdDiagnostics.ElapsedSince(navigationStepStart);
            navigationStepStart = AtdDiagnostics.Timestamp();
            Dictionary<Tile2i, AccessPropCleanupInfo> propCleanupByOrigin =
                BuildAccessPropCleanupByOrigin(
                    tower,
                    boundsMin,
                    boundsMax,
                    groundHeight2,
                    designatedOrigins,
                    oceanTiles,
                    projectedDesignationDisturbance,
                    ExtractVehicleClearance(pathParams),
                    terrainPathableWithoutProps.Contains,
                    capturedProps,
                    buildingFacts,
                    global ? reducedDomain!.SearchOrigins : null,
                    out Dictionary<Tile2i, AccessPropCleanupInfo> propCleanupByTile,
                    out AccessPropCleanupSnapshotDiagnostics cleanupDiagnostics);
            long cleanupTicks =
                AtdDiagnostics.ElapsedSince(navigationStepStart);
            if (sliceControl != null)
            {
                if (sliceControl.CancellationRequested)
                {
                    output.FailureReason = "SearchCancelled";
                    yield break;
                }
                phaseTimer.Restart();
                yield return null;
                phaseTimer.Restart();
            }
            HashSet<Tile2i> towerReachableGround;
            Tile2i groundStart;
            int fullTowerGoalCount;
            long towerFloodTicks = 0L;
            long goalSelectionTicks;
            navigationStepStart = AtdDiagnostics.Timestamp();
            if (global)
            {
                var destination = tower.Area;
                towerReachableGround = groundNodes.Where(tile => destination.ContainsTile(tile)
                    && (!AccessAvoidOcean || !oceanTiles.Contains(tile))).ToHashSet();
                if (towerReachableGround.Count == 0)
                {
                    output.FailureReason = "NoGlobalDestinationGround";
                    yield break;
                }
                groundStart = towerReachableGround.First();
                fullTowerGoalCount = towerReachableGround.Count;
                goalSelectionTicks = AtdDiagnostics.ElapsedSince(navigationStepStart);
            }
            else if (groundGoalOverride != null && groundGoalOverride.Count > 0)
            {
                towerReachableGround = groundGoalOverride
                    .Where(groundNodes.Contains)
                    .ToHashSet();
                if (towerReachableGround.Count == 0)
                {
                    output.FailureReason = "NoOverrideGroundGoalsInSnapshot";
                    yield break;
                }
                groundStart = towerReachableGround.First();
                fullTowerGoalCount = towerReachableGround.Count;
                LogExperimentalAccessDebug(
                    $"[ATD Access Ground Goal Override] " +
                    $"selected={towerReachableGround.Count} " +
                    $"goals=[{string.Join(",", towerReachableGround)}]");
                goalSelectionTicks =
                    AtdDiagnostics.ElapsedSince(navigationStepStart);
            }
            else
            {
                long towerFloodStart = AtdDiagnostics.Timestamp();
                if (!TryBuildTowerReachableGround(tower, towerBoundsMin, towerBoundsMax,
                    groundNodes, provider, pathParams,
                    out towerReachableGround, out groundStart,
                    reducedDomain?.CaptureTiles))
                {
                    output.FailureReason = "NoTowerGround";
                    yield break;
                }
                towerFloodTicks =
                    AtdDiagnostics.ElapsedSince(towerFloodStart);
                if (towerReachableGround.Count == 0)
                {
                    output.FailureReason = "NoTowerReachableGround";
                    yield break;
                }
                navigationStepStart = AtdDiagnostics.Timestamp();
                fullTowerGoalCount = towerReachableGround.Count;
                if (fullTowerGoalCount <= 16)
                    LogTowerGroundFrontierDiagnostics(
                        groundStart,
                        towerReachableGround,
                        groundNodes,
                        groundExclusionReasons,
                        provider,
                        pathParams);
                towerReachableGround = SelectTowerRadialGroundGoals(
                    towerCenter,
                    towerReachableGround,
                    maxSteps: 12,
                    out string radialGoalDiagnostic);
                LogExperimentalAccessDebug(
                    $"[ATD Access Tower Radial Goals] center={towerCenter} " +
                    $"selected={towerReachableGround.Count} maxSteps=12 {radialGoalDiagnostic}");
                if (towerReachableGround.Count == 0)
                {
                    output.FailureReason = "NoTowerRadialGroundGoals";
                    yield break;
                }
                goalSelectionTicks =
                    AtdDiagnostics.ElapsedSince(navigationStepStart);
            }
            navigationStepStart = AtdDiagnostics.Timestamp();
            if (vehicleClearance > 4)
                LogV2GroundGraphDiagnostics(
                    vehicleClearance,
                    groundNodes,
                    fullTowerGoalCount,
                    towerReachableGround,
                    propCleanupByTile,
                    groundExclusionReasons);
            long graphDiagnosticsTicks =
                AtdDiagnostics.ElapsedSince(navigationStepStart);
            if (minHeight2 == int.MaxValue) { minHeight2 = 0; maxHeight2 = 0; }

            if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
            {
                string FormatNavigationMilliseconds(long ticks)
                    => (ticks * 1000d / Stopwatch.Frequency).ToString(
                        "0.##", CultureInfo.InvariantCulture);

                LogExperimentalAccessDebug(
                    "[DEBUG-navtiming-7d2a] [ATD Access Navigation Timing] "
                    + $"fixedProfilesMs={FormatNavigationMilliseconds(fixedProfileTicks)} "
                    + $"durabilityMs={FormatNavigationMilliseconds(durabilityTicks)} "
                    + $"pathabilityRefreshMs={FormatNavigationMilliseconds(pathabilityRefreshTicks)} "
                    + $"groundPathabilityMs={FormatNavigationMilliseconds(groundPathabilityTicks)} "
                    + $"terrainOnlyPathabilityMs={FormatNavigationMilliseconds(terrainOnlyPathabilityTicks)} "
                    + $"capturePropsMs={FormatNavigationMilliseconds(capturePropsTicks)} "
                    + $"readinessMs={FormatNavigationMilliseconds(readinessTicks)} "
                    + $"cleanupMs={FormatNavigationMilliseconds(cleanupTicks)} "
                    + $"towerFloodMs={FormatNavigationMilliseconds(towerFloodTicks)} "
                    + $"goalSelectionMs={FormatNavigationMilliseconds(goalSelectionTicks)} "
                    + $"graphDiagnosticsMs={FormatNavigationMilliseconds(graphDiagnosticsTicks)} "
                    + $"counts=[captureTiles:{groundHeight2.Count},fixedProfiles:{fixedProfiles.Count},"
                    + $"durabilityCorners:{durabilityCorners.Count},groundNodes:{groundNodes.Count},"
                    + $"terrainOnlyNodes:{terrainPathableWithoutProps.Count},capturedProps:{capturedProps.Count},"
                    + $"cleanupOrigins:{propCleanupByOrigin.Count},cleanupTiles:{propCleanupByTile.Count},"
                    + $"fullTowerGround:{fullTowerGoalCount},selectedGoals:{towerReachableGround.Count}]");
            }

            if (sliceControl != null)
            {
                if (sliceControl.CancellationRequested)
                {
                    output.FailureReason = "SearchCancelled";
                    yield break;
                }
                phaseTimer.Restart();
                yield return null;
                phaseTimer.Restart();
            }

            if (!CaptureStillValid())
                yield break;
            sliceControl?.ReportPhase("Finalizing snapshot");

            if (CurrentTerrainDesignationRevision != captureDesignationRevision
                && HasTerrainDesignationMutationSince(
                    captureDesignationRevision,
                    physicalTerrainMin,
                    physicalTerrainMax))
            {
                captureDiagnostics.MarkEnvironmentallyDirty(
                    new AccessCaptureRevision(
                        captureRevision.WorldGeneration,
                        CurrentTerrainDesignationRevision,
                        policy.SemanticFingerprint),
                    "TerrainDesignationRevisionChanged");
            }
            if (sliceControl?.CancellationRequested == true)
            {
                output.FailureReason = "SearchCancelled";
                yield break;
            }

            AccessUsefulHeightEnvelope? usefulHeightEnvelope = null;
            if (reducedDomain == null
                && AutoTerrainDesignationsMod.ExperimentalAccessUsefulHeightEnvelope)
            {
                if (!AccessUsefulHeightEnvelope.ValidateSelfTest(
                        out string envelopeSelfTestFailure))
                {
                    s_log.Warning(
                        "[ATD Access Height Envelope] build=skipped v1Pruning=off v2Pruning=off "
                        + "reason=SelfTestFailed:" + envelopeSelfTestFailure);
                }
                else
                {
                    Stopwatch envelopeTimer = Stopwatch.StartNew();
                    bool envelopeBuilt = AccessUsefulHeightEnvelope.TryCreate(
                        preciseTerrainHeights,
                        oceanTiles,
                        fixedProfiles,
                        out usefulHeightEnvelope,
                        out string envelopeFailure,
                        v1LowerAllowance32: AutoTerrainDesignationsMod
                            .ExperimentalAccessV1HeightEnvelopeLowerAllowance32,
                        v2LowerAllowance32: AutoTerrainDesignationsMod
                            .ExperimentalAccessV2HeightEnvelopeLowerAllowance32,
                        v1UpperAllowance32: AutoTerrainDesignationsMod
                            .ExperimentalAccessV1HeightEnvelopeUpperAllowance32,
                        v2UpperAllowance32: AutoTerrainDesignationsMod
                            .ExperimentalAccessV2HeightEnvelopeUpperAllowance32);
                    if (!envelopeBuilt || usefulHeightEnvelope == null)
                    {
                        envelopeTimer.Stop();
                        s_log.Warning(
                            "[ATD Access Height Envelope] build=failed "
                            + "v1Pruning=off v2Pruning=off reason="
                            + (string.IsNullOrEmpty(envelopeFailure)
                                ? "NoEnvelopeReturned"
                                : envelopeFailure)
                            + " elapsedMs="
                            + envelopeTimer.Elapsed.TotalMilliseconds.ToString(
                                "0.##", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        envelopeTimer.Stop();
                        AccessUsefulHeightEnvelope completedEnvelope = usefulHeightEnvelope;
                        AccessUsefulHeightEnvelopeDiagnostics diagnostics =
                            completedEnvelope.Diagnostics;
                        LogExperimentalAccessDebug(
                            "[ATD Access Height Envelope] build=complete v1Pruning=on v2Pruning=on "
                            + "sourcePolicy=allFixedSnapshot+requestEndpointExtension "
                            + "endpointExtension=[v1Upper:"
                            + (completedEnvelope.V1UpperAllowance32 / 32d).ToString(
                                "0.#####", CultureInfo.InvariantCulture)
                            + ",v1Lower:"
                            + (completedEnvelope.V1LowerAllowance32 / 32d).ToString(
                                "0.#####", CultureInfo.InvariantCulture)
                            + ",v2Upper:"
                            + (completedEnvelope.V2UpperAllowance32 / 32d).ToString(
                                "0.#####", CultureInfo.InvariantCulture)
                            + ",v2Lower:"
                            + (completedEnvelope.V2LowerAllowance32 / 32d).ToString(
                                "0.#####", CultureInfo.InvariantCulture)
                            + "] "
                            + "elapsedMs="
                            + envelopeTimer.Elapsed.TotalMilliseconds.ToString(
                                "0.##", CultureInfo.InvariantCulture)
                            + " bounds=(" + completedEnvelope.Min.X.ToString(CultureInfo.InvariantCulture)
                            + "," + completedEnvelope.Min.Y.ToString(CultureInfo.InvariantCulture)
                            + ") size=" + diagnostics.Width.ToString(CultureInfo.InvariantCulture)
                            + "x" + diagnostics.Height.ToString(CultureInfo.InvariantCulture)
                            + " tiles=" + diagnostics.TileCount.ToString(CultureInfo.InvariantCulture)
                            + " memoryMiB="
                            + (diagnostics.ArrayBytes / (1024d * 1024d)).ToString(
                                "0.##", CultureInfo.InvariantCulture)
                            + " sources=[terrain:" + diagnostics.TerrainSourceCount.ToString(CultureInfo.InvariantCulture)
                            + ",oceanUpper:" + diagnostics.OceanUpperSourceCount.ToString(CultureInfo.InvariantCulture)
                            + ",fixedProfiles:" + diagnostics.FixedProfileCount.ToString(CultureInfo.InvariantCulture)
                            + ",fixedSamples:" + diagnostics.FixedProfileSampleCount.ToString(CultureInfo.InvariantCulture)
                            + "] band32=[min:" + diagnostics.MinimumBandWidth32.ToString(CultureInfo.InvariantCulture)
                            + ",avg:" + diagnostics.AverageBandWidth32.ToString("0.##", CultureInfo.InvariantCulture)
                            + ",max:" + diagnostics.MaximumBandWidth32.ToString(CultureInfo.InvariantCulture)
                            + "] missing=" + diagnostics.MissingBandCount.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }

            if (sliceControl != null)
            {
                if (sliceControl.CancellationRequested)
                {
                    output.FailureReason = "SearchCancelled";
                    yield break;
                }
                phaseTimer.Restart();
                yield return null;
                phaseTimer.Restart();
            }

            // Global corridors use sparse ground distances and per-height
            // goal bounds. Never allocate their enclosing rectangle.
            bool useAStar = policy.UseAStar && (reducedDomain == null || global);
            AccessV1GroundGoalDistance? prebuiltV1GroundGoalDistance = null;
            float[]? prebuiltAnyGoalDistance = null;
            if (sliceControl != null && useAStar)
            {
                sliceControl.ReportPhase("Building V1 ground routes");
                var groundGoalBuild =
                    new AccessV1GroundGoalDistance.BuildSession(
                        groundNodes,
                        propCleanupByTile,
                        towerReachableGround,
                        takeOwnership: true);
                while (!groundGoalBuild.IsComplete)
                {
                    Stopwatch buildSlice = Stopwatch.StartNew();
                    do
                    {
                        groundGoalBuild.Advance(maxWorkItems: 64);
                    }
                    while (!groundGoalBuild.IsComplete
                        && !sliceControl.CancellationRequested
                        && buildSlice.ElapsedMilliseconds
                            < sliceControl.SliceBudgetMilliseconds);
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    yield return null;
                }
                prebuiltV1GroundGoalDistance = groundGoalBuild.Result;
            }

            if (sliceControl != null && useAStar && !global)
            {
                Tile2i goalDistanceMin = boundsMin;
                Tile2i goalDistanceMax = boundsMax;
                foreach (Tile2i tile in groundNodes)
                    ExpandGoalDistanceBounds(tile);
                foreach (KeyValuePair<Tile2i, AccessPropCleanupInfo> pair
                    in propCleanupByTile)
                {
                    if (pair.Value.IsEligible)
                        ExpandGoalDistanceBounds(pair.Key);
                }

                sliceControl.ReportPhase("Building V1 goal potential");
                var anyGoalBuild = new AccessGoalDistanceBuildSession(
                    goalDistanceMin,
                    goalDistanceMax,
                    towerReachableGround);
                while (!anyGoalBuild.IsComplete)
                {
                    Stopwatch buildSlice = Stopwatch.StartNew();
                    do
                    {
                        anyGoalBuild.Advance(maxWorkItems: 64);
                    }
                    while (!anyGoalBuild.IsComplete
                        && !sliceControl.CancellationRequested
                        && buildSlice.ElapsedMilliseconds
                            < sliceControl.SliceBudgetMilliseconds);
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    yield return null;
                }
                prebuiltAnyGoalDistance = anyGoalBuild.Result;

                void ExpandGoalDistanceBounds(Tile2i tile)
                {
                    goalDistanceMin = new Tile2i(
                        Math.Min(goalDistanceMin.X, tile.X),
                        Math.Min(goalDistanceMin.Y, tile.Y));
                    goalDistanceMax = new Tile2i(
                        Math.Max(goalDistanceMax.X, tile.X),
                        Math.Max(goalDistanceMax.Y, tile.Y));
                }
            }

            HashSet<Tile2i>? ownedOccupiedTiles = null;
            HashSet<Tile2i>? prebuiltProjectedFixedGroundNodes = null;
            Access.V2.AccessV2GroundGraph? prebuiltV2GroundGraph = null;
            Access.V2.AccessV2FixedNavigationGraph?
                prebuiltV2FixedNavigationGraph = null;
            if (sliceControl != null)
            {
                sliceControl.ReportPhase("Indexing occupied terrain");
                ownedOccupiedTiles = new HashSet<Tile2i>();
                Stopwatch occupiedSlice = Stopwatch.StartNew();
                foreach (Tile2i occupied in buildingFacts.EnumerateOccupiedTiles())
                {
                    if (reducedDomain != null
                        && !reducedDomain.CaptureTiles.Contains(occupied))
                        continue;
                    ownedOccupiedTiles.Add(occupied);
                    if (occupiedSlice.ElapsedMilliseconds
                        < sliceControl.SliceBudgetMilliseconds)
                        continue;
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    yield return null;
                    occupiedSlice.Restart();
                }

                if (vehicleClearance > 4)
                {
                    sliceControl.ReportPhase("Projecting fixed V2 ground");
                    sliceControl.ReportAtomicStep(
                        "BuildProjectedFixedGroundNodes");
                    HashSet<Tile2i> projectedGround =
                        AccessSearchSnapshot.BuildProjectedFixedGroundNodes(
                            boundsMin,
                            boundsMax,
                            physicalTerrainMin,
                            physicalTerrainMax,
                            vehicleClearance,
                            0.5f,
                            AccessAvoidBuildings,
                            AccessAvoidOcean,
                            groundNodes,
                            fixedProfiles,
                            terrainPathableWithoutProps,
                            groundExclusionReasons,
                            ownedOccupiedTiles,
                            oceanTiles,
                            preciseTerrainHeights,
                            out prebuiltProjectedFixedGroundNodes);
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    yield return null;

                    var v2GroundBuild =
                        new Access.V2.AccessV2GroundGraph.BuildSession(
                            projectedGround,
                            towerReachableGround,
                            propCleanupByTile,
                            prebuiltProjectedFixedGroundNodes,
                            policy.PropCleanupLandscapingCost);
                    while (!v2GroundBuild.IsComplete)
                    {
                        sliceControl.ReportPhase(v2GroundBuild.Phase);
                        Stopwatch buildSlice = Stopwatch.StartNew();
                        do
                        {
                            v2GroundBuild.Advance(maxWorkItems: 64);
                        }
                        while (!v2GroundBuild.IsComplete
                            && !sliceControl.CancellationRequested
                            && buildSlice.ElapsedMilliseconds
                                < sliceControl.SliceBudgetMilliseconds);
                        if (sliceControl.CancellationRequested)
                        {
                            output.FailureReason = "SearchCancelled";
                            yield break;
                        }
                        if (!v2GroundBuild.IsComplete)
                            yield return null;
                    }
                    prebuiltV2GroundGraph = v2GroundBuild.Result;
                    yield return null;

                    sliceControl.ReportPhase("Building V2 fixed navigation");
                    sliceControl.ReportAtomicStep(
                        "AccessV2FixedNavigationGraph.ctor");
                    prebuiltV2FixedNavigationGraph =
                        new Access.V2.AccessV2FixedNavigationGraph(
                            fixedProfiles, prebuiltV2GroundGraph);
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        yield break;
                    }
                    yield return null;
                }
            }

            AccessSearchPolicySnapshot completionPolicy =
                AccessSearchPolicySnapshot.Capture();
            if (completionPolicy.SemanticFingerprint
                != policy.SemanticFingerprint)
            {
                output.FailureReason = "CaptureInvalidated";
                captureDiagnostics.SetTerminalReason(
                    "CaptureInvalidated:AccessPolicyChanged");
                yield break;
            }

            long finalEstimate =
                AccessSnapshotMemoryEstimator.EstimateRetainedBytes(
                    groundHeight2.Count,
                    terrainCenterHeight2.Count,
                    terrainColumns.Count,
                    fixedProfiles.Count,
                    workOrigins.Count,
                    groundNodes.Count,
                    towerReachableGround.Count,
                    rayDesignations.Count,
                    projectedDesignationDisturbance.Count,
                    propCleanupByOrigin.Count,
                    propCleanupByTile.Count,
                    durabilityCorners.Count,
                    buildingFacts.OccupiedTileCount,
                    readinessFacts.FactCount);
            captureDiagnostics.SetEstimatedRetainedBytes(finalEstimate);
            if (!captureBudget.TryAccept(finalEstimate))
            {
                output.FailureReason = "SnapshotTooLarge";
                captureDiagnostics.SetTerminalReason(output.FailureReason);
                LogExperimentalAccessDebug(
                    "[ATD Access Capture] terminal=SnapshotTooLarge phase=final "
                    + captureDiagnostics.Format());
                yield break;
            }
            captureDiagnostics.ObserveCompletion(
                new AccessCaptureRevision(
                    captureRevision.WorldGeneration,
                    CurrentTerrainDesignationRevision,
                    completionPolicy.SemanticFingerprint));

            sliceControl?.ReportPhase("Constructing snapshot");
            sliceControl?.ReportAtomicStep("AccessSearchSnapshot.ctor");
            snapshot = new AccessSearchSnapshot(
                boundsMin,
                boundsMax,
                towerCenter,
                minHeight2 - 2,
                maxHeight2 + 2,
                isMining,
                allowsMixedWork,
                useAStar,
                AutoTerrainDesignationsMod.AccessLandscapingCostDistanceScale,
                landslideRunPerHeight,
                groundHeight2,
                terrainCenterHeight2,
                fixedProfiles,
                workOrigins,
                groundNodes,
                towerReachableGround,
                ownedOccupiedTiles
                    ?? (reducedDomain == null
                        ? buildingFacts.EnumerateOccupiedTiles()
                        : buildingFacts.EnumerateOccupiedTiles().Where(
                            reducedDomain.CaptureTiles.Contains)),
                oceanTiles,
                sliceControl != null
                    ? durabilityCorners.ToArray()
                    : durabilityCorners,
                propCleanupByOrigin: propCleanupByOrigin,
                preciseTerrainHeights: preciseTerrainHeights,
                terrainColumns: terrainColumns,
                physicalTerrainMin: physicalTerrainMin,
                physicalTerrainMax: physicalTerrainMax,
                dumpingMaterialSlope: dumpingMaterialSlope,
                fallbackMiningSlope: fallbackMiningSlope,
                dumpingSlopeUsedFallback: dumpingSlopeUsedFallback,
                hasDumpingMaterial: hasDumpingMaterial,
                groundExclusionReasons: groundExclusionReasons,
                rayMiningDesignationOrigins: rayDesignations.Values
                    .Where(item => s_miningProto != null && item.Prototype == s_miningProto)
                    .Select(item => item.OriginTileCoord),
                rayDumpingDesignationOrigins: rayDesignations.Values
                    .Where(item => s_dumpingProto != null && item.Prototype == s_dumpingProto)
                    .Select(item => item.OriginTileCoord),
                rayLevelingDesignationOrigins: rayDesignations.Values
                    .Where(item => s_levelingProto != null && item.Prototype == s_levelingProto)
                    .Select(item => item.OriginTileCoord),
                projectedCutDisturbedTiles: projectedDesignationDisturbance.CutTiles,
                projectedFillDisturbedTiles: projectedDesignationDisturbance.FillTiles,
                projectedCutSupportCeilings: projectedDesignationDisturbance.CutSupportCeilings,
                projectedFillSurfaceFloors: projectedDesignationDisturbance.FillSurfaceFloors,
                projectedCutSourcesByTile: projectedDesignationDisturbance.CutSourcesByTile,
                projectedFillSourcesByTile: projectedDesignationDisturbance.FillSourcesByTile,
                projectedCutSafetyTiles: projectedDesignationDisturbance.CutSafetyTiles,
                projectedFillSafetyTiles: projectedDesignationDisturbance.FillSafetyTiles,
                projectedCutSafetySourcesByTile: projectedDesignationDisturbance.CutSafetySourcesByTile,
                projectedFillSafetySourcesByTile: projectedDesignationDisturbance.FillSafetySourcesByTile,
                vehicleClearanceRadius: vehicleDisturbanceRadius,
                avoidOcean: AccessAvoidOcean,
                avoidBuildings: AccessAvoidBuildings,
                vehicleWidth: vehicleClearance,
                 propCleanupByTile: propCleanupByTile,
                usefulHeightEnvelope: usefulHeightEnvelope,
                terrainPathableWithoutBlockers:
                    terrainPathableWithoutProps,
                takeOwnership: sliceControl != null,
                prebuiltV1GroundGoalDistance:
                    prebuiltV1GroundGoalDistance,
                prebuiltAnyGoalDistance: prebuiltAnyGoalDistance,
                policy: policy,
                captureDiagnostics: captureDiagnostics,
                requestSettingsRevision: captureSettingsRevision,
                designationReadinessFacts: readinessFacts,
                prebuiltProjectedFixedGroundNodes:
                    prebuiltProjectedFixedGroundNodes,
                prebuiltV2GroundGraph: prebuiltV2GroundGraph,
                prebuiltV2FixedNavigationGraph:
                    prebuiltV2FixedNavigationGraph,
                captureCoverage: reducedDomain?.CaptureTiles,
                globalOrigins: global ? reducedDomain!.SearchOrigins : null);
            snapshotTimer.Stop();
            output.Snapshot = snapshot;
#if ATD_REPLAY_LAB
            output.MemoryEvidence = memoryProbe?.Complete(
                snapshot.EstimatedRetainedMemoryBytes,
                snapshot.CaptureMemoryCeilingBytes);
#endif
            output.Workspace = createWorkspace
                ? new AccessSearchWorkspace(snapshot)
                : null;
            output.FailureReason = string.Empty;
            LogExperimentalAccessDebug(
                $"[ATD Access Timing] phase=snapshot algorithm={(snapshot.UseAStar ? "A*" : "Dijkstra")} " +
                $"elapsedMs={snapshotTimer.Elapsed.TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture)} " +
                captureDiagnostics.Format() + " " +
                $"goals={snapshot.GoalCount} fullTowerGoals={fullTowerGoalCount} towerGroundStart={groundStart} " +
                $"v1GroundPotentialNodes={snapshot.V1GroundGoalDistance?.ReachableNodeCount ?? 0} " +
                $"rayHeightSamples={preciseTerrainHeights.Count} rayMaterialColumns={terrainColumns.Count} " +
                $"dumpingSlope={dumpingMaterialSlope.ToString("0.##", CultureInfo.InvariantCulture)} " +
                $"fallbackMiningSlope={fallbackMiningSlope.ToString("0.##", CultureInfo.InvariantCulture)} " +
                $"hasDumpingMaterial={hasDumpingMaterial} " +
                $"maxHandoffSpan={AccessPathSearch.GetMaxHandoffSpanLength(vehicleClearance)} " +
                $"rayConservatism={snapshot.Policy.RaySlopeConservatism.ToString("0.##", CultureInfo.InvariantCulture)} " +
                $"rayBuffer={snapshot.Policy.RayEndBuffer} " +
                $"candidateRayMaxDistance={snapshot.Policy.CandidateRayMaxDistance} " +
                $"avoidOcean={snapshot.AvoidOcean} avoidBuildings={snapshot.AvoidBuildings} " +
                $"materialSlopeSource={materialSlopeDiagnostic} " +
                $"landslideSources={snapshot.LandslideSourceCount} " +
                $"projectedDesignation=[blocked:{projectedDesignationDisturbance.Count}," +
                $"cutWork:{projectedDesignationDisturbance.CutWorkCount}," +
                $"fillWork:{projectedDesignationDisturbance.FillWorkCount}," +
                $"cutSafety:{projectedDesignationDisturbance.CutSafetyCount}," +
                $"fillSafety:{projectedDesignationDisturbance.FillSafetyCount}] " +
                $"pathParams={pathParamsSource} " +
                (sliceControl == null
                    ? "sliceStats=sync"
                    : sliceControl.FormatDiagnostics()));
            LogAccessPropCleanupDiagnostics(cleanupDiagnostics);
            if (sliceControl != null)
                yield return null;
            yield break;
        }

        private static AccessTerrainColumn CaptureAccessTerrainColumn(
            TerrainManager terrainManager,
            Tile2i tile)
        {
            return CapturePlanningTerrainColumn(terrainManager, tile).ToAccessColumn();
        }

        private static void ResolveAccessMaterialSlopes(
            IAreaManagingTower tower,
            out float dumpingMaterialSlope,
            out float fallbackMiningSlope,
            out bool dumpingSlopeUsedFallback,
            out bool hasDumpingMaterial,
            out string diagnostic)
        {
            float fallbackDumpingSlope = float.MaxValue;
            fallbackMiningSlope = float.MaxValue;
            if (s_protosDb != null)
            {
                foreach (TerrainMaterialProto material in s_protosDb.All<TerrainMaterialProto>())
                {
                    fallbackDumpingSlope = Math.Min(
                        fallbackDumpingSlope,
                        GetDumpMaterialSlope(material));
                    fallbackMiningSlope = Math.Min(
                        fallbackMiningSlope,
                        GetCutMaterialSlope(material));
                }
            }
            if (fallbackDumpingSlope == float.MaxValue)
                fallbackDumpingSlope = 0.5f;
            if (fallbackMiningSlope == float.MaxValue)
                fallbackMiningSlope = 0.5f;

            dumpingMaterialSlope = float.MaxValue;
            int resolvedProducts = 0;
            if (TryGetTowerDumpableProducts(
                    tower,
                    out List<LooseProductProto> dumpableProducts,
                    out string error))
            {
                foreach (LooseProductProto product in dumpableProducts)
                {
                    if (!product.TerrainMaterial.HasValue)
                        continue;
                    dumpingMaterialSlope = Math.Min(
                        dumpingMaterialSlope,
                        GetDumpMaterialSlope(product.TerrainMaterial.Value));
                    resolvedProducts++;
                }
                diagnostic = resolvedProducts > 0
                    ? $"tower-rules:{resolvedProducts}"
                    : "blocked:no-terrain-products";
                hasDumpingMaterial = resolvedProducts > 0;
            }
            else
            {
                diagnostic = "fallback:" + error.Replace(' ', '-');
                hasDumpingMaterial = true;
            }

            dumpingSlopeUsedFallback = dumpingMaterialSlope == float.MaxValue;
            if (dumpingSlopeUsedFallback)
                dumpingMaterialSlope = fallbackDumpingSlope;
        }

        private static float GetCutMaterialSlope(TerrainMaterialProto material)
            // A cut ray predicts failure of the still-intact bank. Preserve the
            // empirical 2/3 conversion used by vanilla's approximate slope, but
            // expose the intact material's full collapse range as a shared
            // conservatism setting instead of forcing its disrupted resting slope.
            => InterpolateRaySlope(material);

        private static float GetDumpMaterialSlope(TerrainMaterialProto material)
            // Dumped terrain is loose, so use the disrupted variant when one exists.
            => InterpolateRaySlope(material.DisruptedMaterialProto.ValueOr(material));

        private static float InterpolateRaySlope(TerrainMaterialProto material)
        {
            return InterpolateRaySlopeBounds(
                material.MinCollapseHeightDiff.Value.ToFloat(),
                material.MaxCollapseHeightDiff.Value.ToFloat(),
                AutoTerrainDesignationsMod.AccessRaySlopeConservatism);
        }

        internal static float InterpolateRaySlopeBounds(
            float minCollapseHeightDiff,
            float maxCollapseHeightDiff,
            float conservatism)
        {
            float conservative = minCollapseHeightDiff * (2f / 3f);
            float aggressive = maxCollapseHeightDiff * (2f / 3f);
            conservatism = Math.Max(0f, Math.Min(1.5f, conservatism));
            return aggressive + (conservative - aggressive) * conservatism;
        }

        private static List<AccessCapturedProp> CaptureAccessPropFacts(
            IAreaManagingTower tower,
            TerrainManager terrMgr,
            Tile2i boundsMin,
            Tile2i boundsMax,
            AccessTileCoverage? captureCoverage = null)
        {
            var captured = new List<AccessCapturedProp>();
            if (s_terrainPropsManager != null)
            {
                var area = new RectangleTerrainArea2i(
                    boundsMin,
                    new RelTile2i(
                        boundsMax.X - boundsMin.X + 1,
                        boundsMax.Y - boundsMin.Y + 1));
                var occupiedTiles = new Lyst<Tile2i>();
                IEnumerable<TerrainPropData> props = captureCoverage == null
                    ? s_terrainPropsManager.EnumeratePropsInArea(area)
                    : s_terrainPropsManager.TerrainProps.Values;
                foreach (TerrainPropData prop in props)
                {
                    if (prop.Proto.DoesNotBlocksVehicles)
                        continue;
                    occupiedTiles.Clear();
                    prop.CalculateOccupiedTiles(terrMgr, occupiedTiles);
                    if (captureCoverage != null)
                    {
                        bool intersectsCoverage = false;
                        for (int tileIndex = 0;
                            tileIndex < occupiedTiles.Count;
                            tileIndex++)
                        {
                            if (!captureCoverage.Contains(
                                    occupiedTiles[tileIndex]))
                                continue;
                            intersectsCoverage = true;
                            break;
                        }
                        if (!intersectsCoverage)
                            continue;
                    }
                    captured.Add(new AccessCapturedProp(
                        isTree: false,
                        isDenseDebris: true,
                        cleanupObjectKey: BuildPropCleanupKey(prop.Id),
                        occupiedTiles: occupiedTiles.ToArray(),
                        denseDebrisPropId: prop.Id,
                        dumpBurialProbeTile: prop.Position.Tile2i,
                        dumpBurialProbeOffsetX:
                            prop.PositionWithinTile.X.ToFloat(),
                        dumpBurialProbeOffsetY:
                            prop.PositionWithinTile.Y.ToFloat(),
                        placedHeight: prop.PlacedAtHeight.Value.ToFloat(),
                        dumpBurialThreshold:
                            prop.Proto.DespawnBuriedThreshold
                                .ScaledBy(prop.Scale).Value.ToFloat()));
                }
            }

            if (s_treesManager != null)
            {
                IEnumerable<TreeId> treeIds = captureCoverage == null
                    ? s_treesManager.EnumerateTreesInArea(tower.Area)
                    : s_treesManager.Trees.Keys;
                foreach (TreeId treeId in treeIds)
                {
                    if (!s_treesManager.TryGetTree(treeId, out TreeData tree))
                        continue;
                    if (captureCoverage != null
                        && !captureCoverage.Contains(tree.Id.Position.AsFull))
                        continue;
                    captured.Add(new AccessCapturedProp(
                        isTree: true,
                        isDenseDebris: false,
                        cleanupObjectKey: BuildTreeCleanupKey(treeId),
                        occupiedTiles: new[] { tree.Id.Position.AsFull }));
                }
            }
            return captured;
        }

        private static Dictionary<Tile2i, AccessPropCleanupInfo> BuildAccessPropCleanupByOrigin(
            IAreaManagingTower tower,
            Tile2i boundsMin,
            Tile2i boundsMax,
            IReadOnlyDictionary<Tile2i, int> groundHeight2,
            ISet<Tile2i> designatedOrigins,
            ISet<Tile2i> oceanTiles,
            ProjectedDesignationDisturbance projectedDesignationDisturbance,
            RelTile1i requiredClearance,
            Func<Tile2i, bool> isTerrainPathableWithoutBlockers,
            IReadOnlyList<AccessCapturedProp> capturedProps,
            AccessCapturedBuildingFacts buildingFacts,
            AccessTileCoverage? globalOrigins,
            out Dictionary<Tile2i, AccessPropCleanupInfo> cleanupByTile,
            out AccessPropCleanupSnapshotDiagnostics diagnostics)
        {
            diagnostics = new AccessPropCleanupSnapshotDiagnostics();
            var cleanupBuildersByOrigin =
                new Dictionary<Tile2i, AccessCapturedPropCleanupAccumulator>();
            var cleanupBuildersByTile =
                new Dictionary<Tile2i, AccessCapturedPropCleanupAccumulator>();
            var blockerByOrigin =
                new Dictionary<Tile2i, AccessPropBlockerKind>();
            var buildingBlockedGroundTiles = new HashSet<Tile2i>();
            foreach (Tile2i occupiedTile in buildingFacts.EnumerateOccupiedTiles())
                foreach (Tile2i blockedCenter in EnumerateBlockedCenterTilesForOccupiedTile(
                    occupiedTile, requiredClearance, boundsMin, boundsMax))
                    buildingBlockedGroundTiles.Add(blockedCenter);

            var affectedCenterSet = new HashSet<Tile2i>();
            var affectedCenters = new List<Tile2i>();
            foreach (AccessCapturedProp capturedProp in capturedProps)
            {
                Tile2i[] orderedCleanupOrigins = capturedProp.IsDenseDebris
                    ? capturedProp.OccupiedTiles
                        .Select(occupiedTile => TerrainDesignation.GetOrigin(occupiedTile))
                        .Distinct()
                        .Where(candidate => IsDenseDebrisCleanupOriginStaticallyFree(
                            tower, candidate, designatedOrigins, buildingFacts, globalOrigins))
                        .OrderBy(item => item.X)
                        .ThenBy(item => item.Y)
                        .ToArray()
                    : Array.Empty<Tile2i>();
                affectedCenterSet.Clear();
                affectedCenters.Clear();
                foreach (Tile2i occupiedTile in capturedProp.OccupiedTiles)
                {
                    foreach (Tile2i tile in EnumerateBlockedCenterTilesForOccupiedTile(
                        occupiedTile, requiredClearance, boundsMin, boundsMax))
                    {
                        if (capturedProp.IsTree)
                            diagnostics.TreeSamples++;
                        else
                            diagnostics.PropSamples++;
                        if (affectedCenterSet.Add(tile))
                            affectedCenters.Add(tile);
                    }
                }

                foreach (Tile2i tile in affectedCenters)
                {
                    Tile2i origin = TerrainDesignation.GetOrigin(tile);
                    AccessPropSample sample = new AccessPropSample(
                        tile,
                        capturedProp.IsTree,
                        capturedProp.IsDenseDebris,
                        capturedProp.IsRemovable,
                        cleanupObjectKey: capturedProp.CleanupObjectKey,
                        eligibleCleanupOrigins: orderedCleanupOrigins,
                        dumpBurialProbeTile: capturedProp.HasDumpBurialProbe
                            ? capturedProp.DumpBurialProbeTile
                            : (Tile2i?)null,
                        dumpBurialProbeOffsetX: capturedProp.DumpBurialProbeOffsetX,
                        dumpBurialProbeOffsetY: capturedProp.DumpBurialProbeOffsetY,
                        placedHeight: capturedProp.PlacedHeight,
                        dumpBurialThreshold: capturedProp.DumpBurialThreshold,
                        denseDebrisPropId: capturedProp.DenseDebrisPropId);
                    if (!blockerByOrigin.TryGetValue(
                            origin, out AccessPropBlockerKind originBlocker))
                    {
                        originBlocker = GetCleanupOriginBlockerKind(
                            tower, origin, designatedOrigins, globalOrigins);
                        blockerByOrigin[origin] = originBlocker;
                    }
                    AccessPropBlockerKind blocker = GetCleanupBlockerKind(
                        tower,
                        globalOrigins,
                        originBlocker,
                        tile,
                        groundHeight2,
                        oceanTiles,
                        buildingBlockedGroundTiles,
                        projectedDesignationDisturbance,
                        isTerrainPathableWithoutBlockers);
                    AddCleanupSample(
                        origin,
                        tile,
                        sample,
                        blocker,
                        cleanupBuildersByOrigin,
                        cleanupBuildersByTile);
                    diagnostics.RecordSample(tile, origin, sample, blocker);
                }
            }

            var cleanupByOrigin =
                new Dictionary<Tile2i, AccessPropCleanupInfo>(
                    cleanupBuildersByOrigin.Count);
            foreach (KeyValuePair<Tile2i, AccessCapturedPropCleanupAccumulator>
                pair in cleanupBuildersByOrigin)
            {
                AccessPropCleanupInfo info = pair.Value.BuildInfo();
                cleanupByOrigin[pair.Key] = info;
                diagnostics.RecordOrigin(info);

                if (info.IsEligible)
                {
                    diagnostics.EligibleOrigins++;
                    if (info.HasTreeCleanup) diagnostics.TreeCleanupOrigins++;
                    if (info.HasDenseDebrisCleanup) diagnostics.DenseDebrisCleanupOrigins++;
                    if (info.UsesTerrainRemovalPolicy) diagnostics.TerrainRemovalPolicyOrigins++;
                }
                else if (info.BlockerKind != AccessPropBlockerKind.None)
                {
                    diagnostics.HardBlockedOrigins++;
                    diagnostics.CountBlocked(info.BlockerKind);
                }
            }

            cleanupByTile = new Dictionary<Tile2i, AccessPropCleanupInfo>(
                cleanupBuildersByTile.Count);
            foreach (KeyValuePair<Tile2i, AccessCapturedPropCleanupAccumulator>
                pair in cleanupBuildersByTile)
            {
                cleanupByTile[pair.Key] = pair.Value.BuildInfo();
            }

            return cleanupByOrigin;
        }

        private static bool IsDenseDebrisCleanupOriginStaticallyFree(
            IAreaManagingTower tower,
            Tile2i origin,
            ISet<Tile2i> designatedOrigins,
            AccessCapturedBuildingFacts buildingFacts,
            AccessTileCoverage? globalOrigins)
        {
            if (!(globalOrigins?.Contains(origin) ?? (IsOriginInsideTower(tower, origin)
                    && IsDesignatableTileFullyInsideArea(tower.Area, origin)))
                || designatedOrigins.Contains(origin)
                || buildingFacts.DoesOriginOverlap(origin))
                return false;
            return true;
        }

        private static bool DoesOriginOverlapBuilding(Tile2i origin)
        {
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    if (s_buildingOccupiedTiles.Contains(
                            origin + new RelTile2i(x, y)))
                        return true;
            return false;
        }

        private static void LogV2GroundGraphDiagnostics(
            int vehicleClearance,
            IReadOnlyCollection<Tile2i> groundNodes,
            int towerReachableGroundCount,
            IReadOnlyCollection<Tile2i> towerGoals,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> cleanupByTile,
            IReadOnlyDictionary<Tile2i, string> exclusionReasons)
        {
            int eligibleCleanupTiles = 0;
            int blockedCleanupTiles = 0;
            var cleanupKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (AccessPropCleanupInfo info in cleanupByTile.Values)
            {
                if (info.IsEligible)
                {
                    eligibleCleanupTiles++;
                    for (int index = 0; index < info.Samples.Count; index++)
                        cleanupKeys.Add(info.Samples[index].CleanupObjectKey);
                }
                else if (info.BlockerKind != AccessPropBlockerKind.None)
                    blockedCleanupTiles++;
            }

            string exclusions = string.Join(",", exclusionReasons.Values
                .GroupBy(reason => reason.StartsWith(
                    "DesignatedOrigin@", StringComparison.Ordinal)
                        ? "DesignatedOrigin" : reason)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => $"{group.Key}:{group.Count()}"));
            LogExperimentalAccessDebug(
                $"[ATD V2 Ground Graph] vehicleWidth={vehicleClearance} " +
                $"pathableCenters={groundNodes.Count} " +
                $"towerReachableCenters={towerReachableGroundCount} " +
                $"sparseTowerGoals={towerGoals.Count} " +
                $"cleanupEligibleCenters={eligibleCleanupTiles} " +
                $"cleanupBlockedCenters={blockedCleanupTiles} " +
                $"distinctCleanupObjects={cleanupKeys.Count} " +
                $"exclusions=[{exclusions}]");
        }

        private static bool TryGetTierExcavatorPathFindingParams(
            string tierToken,
            out VehiclePathFindingParams pathFindingParams)
        {
            if (s_protosDb != null)
            {
                foreach (ExcavatorProto proto in s_protosDb.All<ExcavatorProto>()
                    .OrderBy(candidate => candidate.Id.Value, StringComparer.Ordinal))
                {
                    if (proto.Id.Value.IndexOf(
                            tierToken, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    pathFindingParams = proto.PathFindingParams;
                    return true;
                }
            }
            pathFindingParams = VehiclePathFindingParams.DEFAULT;
            return false;
        }

        private static void AddCleanupSample(
            Tile2i origin,
            Tile2i tile,
            AccessPropSample sample,
            AccessPropBlockerKind blocker,
            Dictionary<Tile2i, AccessCapturedPropCleanupAccumulator>
                cleanupBuildersByOrigin,
            Dictionary<Tile2i, AccessCapturedPropCleanupAccumulator>
                cleanupBuildersByTile)
        {
            if (!cleanupBuildersByOrigin.TryGetValue(
                    origin,
                    out AccessCapturedPropCleanupAccumulator originBuilder))
            {
                originBuilder = new AccessCapturedPropCleanupAccumulator(origin);
                cleanupBuildersByOrigin[origin] = originBuilder;
            }
            originBuilder.Add(sample, blocker);
            if (!cleanupBuildersByTile.TryGetValue(
                    tile,
                    out AccessCapturedPropCleanupAccumulator tileBuilder))
            {
                tileBuilder = new AccessCapturedPropCleanupAccumulator(origin);
                cleanupBuildersByTile[tile] = tileBuilder;
            }
            tileBuilder.Add(sample, blocker);
        }

        private static IEnumerable<Tile2i> EnumerateBlockedCenterTilesForOccupiedTile(
            Tile2i occupiedTile,
            RelTile1i requiredClearance,
            Tile2i boundsMin,
            Tile2i boundsMax)
        {
            return AccessPropCleanupFootprint.EnumerateBlockedCenters(
                occupiedTile,
                requiredClearance.Value,
                boundsMin,
                boundsMax);
        }

        private static string BuildTreeCleanupKey(TreeId treeId)
            => $"tree:{treeId.Position.X},{treeId.Position.Y}";

        private static string BuildPropCleanupKey(TerrainPropId propId)
            => $"prop:{propId.Position.X},{propId.Position.Y}";

        private static RelTile1i ExtractVehicleClearance(VehiclePathFindingParams pathParams)
        {
            var mask = pathParams.PathabilityQueryMask;
            return ClearancePathabilityProvider.ExtractClearanceFromMask(ref mask);
        }

        private static AccessPropBlockerKind GetCleanupOriginBlockerKind(
            IAreaManagingTower tower,
            Tile2i origin,
            ISet<Tile2i> designatedOrigins,
            AccessTileCoverage? globalOrigins)
        {
            if (!(globalOrigins?.Contains(origin) ?? IsOriginInsideTower(tower, origin)))
                return AccessPropBlockerKind.OutOfArea;
            return designatedOrigins.Contains(origin)
                ? AccessPropBlockerKind.ActiveTerrainDesignation
                : AccessPropBlockerKind.None;
        }

        private static AccessPropBlockerKind GetCleanupBlockerKind(
            IAreaManagingTower tower,
            AccessTileCoverage? globalOrigins,
            AccessPropBlockerKind originBlocker,
            Tile2i tile,
            IReadOnlyDictionary<Tile2i, int> groundHeight2,
            ISet<Tile2i> oceanTiles,
            ISet<Tile2i> buildingBlockedGroundTiles,
            ProjectedDesignationDisturbance projectedDesignationDisturbance,
            Func<Tile2i, bool> isTerrainPathableWithoutBlockers)
        {
            if (originBlocker == AccessPropBlockerKind.OutOfArea
                || (globalOrigins == null && !tower.Area.ContainsTile(tile)))
                return AccessPropBlockerKind.OutOfArea;
            if (originBlocker == AccessPropBlockerKind.ActiveTerrainDesignation)
                return AccessPropBlockerKind.ActiveTerrainDesignation;
            if (buildingBlockedGroundTiles.Contains(tile))
                return AccessPropBlockerKind.Building;
            if (!groundHeight2.TryGetValue(tile, out int height2))
                return AccessPropBlockerKind.OutOfArea;
            if (height2 < 2 && oceanTiles.Contains(tile))
                return AccessPropBlockerKind.Ocean;
            if (projectedDesignationDisturbance.Contains(tile))
                return AccessPropBlockerKind.Durability;
            if (!isTerrainPathableWithoutBlockers(tile))
                return AccessPropBlockerKind.UnderlyingTerrain;
            return AccessPropBlockerKind.None;
        }

        private static void LogAccessPropCleanupDiagnostics(
            AccessPropCleanupSnapshotDiagnostics diagnostics)
        {
            if (diagnostics.PropSamples == 0
                && diagnostics.TreeSamples == 0
                && diagnostics.EligibleOrigins == 0
                && diagnostics.HardBlockedOrigins == 0)
                return;

            string blockers = diagnostics.BlockedByKind.Count == 0
                ? "none"
                : string.Join(",", diagnostics.BlockedByKind
                    .OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}:{pair.Value}"));
            LogExperimentalAccessDebug(
                $"[ATD Access Cleanup] propSamples={diagnostics.PropSamples} " +
                $"treeSamples={diagnostics.TreeSamples} eligibleOrigins={diagnostics.EligibleOrigins} " +
                $"treeOrigins={diagnostics.TreeCleanupOrigins} denseDebrisOrigins={diagnostics.DenseDebrisCleanupOrigins} " +
                $"hardBlockedOrigins={diagnostics.HardBlockedOrigins} blockers=[{blockers}] " +
                $"terrainRemovalPolicyOrigins={diagnostics.TerrainRemovalPolicyOrigins}");
            if (diagnostics.PropSamples + diagnostics.TreeSamples > 2000
                || diagnostics.EligibleOrigins > 64
                || diagnostics.HardBlockedOrigins > 64)
            {
                LogExperimentalAccessDebug(
                    "[ATD Access Cleanup Details] suppressed for large snapshot");
                return;
            }
            if (diagnostics.SampleDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD Access Cleanup Samples] {string.Join("; ", diagnostics.SampleDetails)}");
            if (diagnostics.EligibleOriginDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD Access Cleanup Eligible Origins] {string.Join("; ", diagnostics.EligibleOriginDetails)}");
            if (diagnostics.BlockedOriginDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD Access Cleanup Blocked Origins] {string.Join("; ", diagnostics.BlockedOriginDetails)}");
        }

        private static AccessPathRequest BuildMergedGoalAccessRequest(
            AccessSearchSnapshot snapshot,
            AccessOriginCluster cluster,
            IEnumerable<Tile2i> fixedGoalOrigins,
            float maxCostLimit = float.MaxValue,
            IEnumerable<Tile2i>? groundGoalOverride = null,
            IEnumerable<Tile2i>? sourceOriginsOverride = null)
        {
            int requiredWidth = AccessLanesForVehicle(snapshot.VehicleWidth);
            List<Tile2i> sourceOrigins = (sourceOriginsOverride
                    ?? cluster.Origins.Select(origin => origin.Origin))
                .Distinct()
                .ToList();
            List<Tile2i> fixedGoals = fixedGoalOrigins.Distinct().ToList();
            List<Tile2i> groundGoals = (groundGoalOverride
                    ?? snapshot.GoalGroundNodes)
                .Distinct()
                .ToList();
            AccessV2EndpointSet? v2Endpoints = requiredWidth == 2
                ? AccessV2FrontageDiscovery.Build(
                    snapshot,
                    sourceOrigins)
                : null;
            if (v2Endpoints != null)
            {
                AccessV2FrontageDiagnostics diagnostics = v2Endpoints.Diagnostics;
                string rejections = diagnostics.Rejections.Count == 0
                    ? "none"
                    : string.Join(",", diagnostics.Rejections
                        .OrderByDescending(pair => pair.Value)
                        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                        .Take(12)
                        .Select(pair => $"{pair.Key}:{pair.Value}"));
                string startSamples = string.Join(";", v2Endpoints.Starts.Take(8)
                    .Select(start =>
                        $"{start.State.Anchor}/{start.State.Axis}/{start.State.EntryDirection}" +
                        (start.IsSourceLaunch
                            ? $"/launch={start.LaunchSuccessor!.Next.Anchor}" +
                                $"/initialGenerated={start.InitialTransition?.Delta.Count ?? 0}" +
                                $"/successorGenerated={start.LaunchSuccessor.Delta.Count}"
                            : "/direct-fixture-start")));
                LogExperimentalAccessDebug(
                    $"[ATD V2 Frontages] seeds={diagnostics.SeedCount} " +
                    $"startTiers={v2Endpoints.StartTiers.Count} " +
                    $"starts={v2Endpoints.Starts.Count} " +
                    $"sourceLaunches={diagnostics.SourceLaunchCount} " +
                    $"directFixtureStarts={diagnostics.DirectFixtureStartCount} " +
                    $"rejections=[{rejections}] startSamples=[{startSamples}] " +
                    $"projectedGoals={fixedGoals.Count}");
            }
            return new AccessPathRequest(
                $"merged-goals-cluster-{cluster.ClusterId}",
                snapshot,
                new AccessPathEndpoint(
                    AccessPathEndpointKind.FixedProfiles,
                    sourceOrigins),
                new AccessPathEndpoint(
                    fixedGoals,
                    groundGoals),
                requiredWidth,
                AccessPathIntent.ConstructAccessway,
                maxCostLimit,
                v2Endpoints);
        }

        internal static void SetUiRoot(UiRoot uiRoot, UiContext uiContext)
        {
            if (!ReferenceEquals(s_uiRoot, uiRoot))
                s_routePanel = null;
            s_uiRoot = uiRoot;
            s_uiContext = uiContext;
        }

        private static AccessSearchResult RunExperimentalAccessDryRun(
            AccessPathRequest request,
            AccessSearchWorkspace workspace,
            AccessOriginCluster cluster)
        {
            AccessSearchSnapshot snapshot = request.Snapshot;
            Stopwatch searchTimer = Stopwatch.StartNew();
            AccessSearchResult result = AccessPathSearch.FindPath(request, workspace);
            searchTimer.Stop();
            RecordExperimentalAccessDryRun(
                request,
                cluster,
                snapshot,
                result,
                searchTimer.Elapsed,
                1,
                searchTimer.Elapsed,
                workspace,
                preparationMilliseconds: 0d,
                out _);
            return result;
        }

        private static IEnumerator RunExperimentalAccessDryRunConfigured(
            AccessPathRequest request,
            AccessSearchWorkspace? workspace,
            AccessOriginCluster cluster,
            int clusterIndex,
            int clusterCount,
            ExperimentalAccessDryRunResult output,
            ExperimentalAccessSliceControl? sliceControl,
            bool useWorkerThread)
        {
            if (!useWorkerThread)
            {
                int world = CurrentWorldGeneration;
                IEnumerator wait = WaitForAccessSearchWorkerToStop(sliceControl, world);
                while (wait.MoveNext())
                    yield return wait.Current;
                if ((sliceControl?.CancellationRequested ?? s_cancelExperimentalAccessSearch)
                    || !IsWorldGenerationActive(world))
                {
                    CompleteWorkerFailure(request, output, "SearchCancelled");
                    yield break;
                }
            }

            IEnumerator search = useWorkerThread
                ? RunExperimentalAccessDryRunWorker(
                    request, cluster, output, sliceControl)
                : RunExperimentalAccessDryRunSliced(
                    request,
                    workspace ?? new AccessSearchWorkspace(request.Snapshot),
                    cluster,
                    clusterIndex,
                    clusterCount,
                    output,
                    sliceControl);
            try
            {
                while (search.MoveNext())
                    yield return search.Current;
            }
            finally
            {
                (search as IDisposable)?.Dispose();
            }
        }

        private static IEnumerator WaitForAccessSearchWorkerToStop(
            ExperimentalAccessSliceControl? control, int world)
        {
            // Only the game-thread manager submits jobs. Once the pending and
            // active slots are empty, it can safely start cooperative work.
            while (AccessSearchWorker.Shared.HasRunningJob
                && !(control?.CancellationRequested ?? s_cancelExperimentalAccessSearch)
                && IsWorldGenerationActive(world))
            {
                control?.ReportPhase("Waiting for previous worker job to stop");
                yield return null;
            }
        }

        private static IEnumerator RunExperimentalAccessDryRunWorker(
            AccessPathRequest request,
            AccessOriginCluster cluster,
            ExperimentalAccessDryRunResult output,
            ExperimentalAccessSliceControl? sliceControl)
        {
            int worldGeneration = CurrentWorldGeneration;
            long jobId = System.Threading.Interlocked.Increment(
                ref s_nextAccessSearchWorkerJobId);
            bool captureOverlay = ShowExperimentalAccessSearchOverlay;
            if (captureOverlay)
                BeginExperimentalAccessSearchOverlay();
            AccessRouteReview? review = sliceControl?.HybridRequested == true
                && request.RequiredWidth is 1 or 2 ? new AccessRouteReview() : null;
            if (review != null && s_uiRoot == null)
            {
                CompleteWorkerFailure(request, output, "RouteReviewUnavailable");
                yield break;
            }
            var job = new AccessSearchWorkerJob(
                jobId, worldGeneration, request, captureOverlay, review);
            AccessSearchWorker worker = AccessSearchWorker.Shared;
            worker.SetCurrentWorld(worldGeneration);
            var overlaySamples =
                new List<AccessSearchWorkerOverlaySample>(512);

            void DrainOverlay(int maxSamples)
            {
                if (!captureOverlay) return;
                overlaySamples.Clear();
                worker.DrainOverlay(jobId, overlaySamples, maxSamples);
                foreach (AccessSearchWorkerOverlaySample sample
                    in overlaySamples)
                {
                    RecordExperimentalAccessSearchNode(
                        sample.Tile,
                        sample.Height2,
                        sample.IsGround,
                        sample.Priority);
                }
            }

            sliceControl?.RegisterDisposalCancellation(
                reason => worker.Abandon(jobId, reason));
            try
            {
                string submitFailure;
                while (!worker.TrySubmit(job, out submitFailure))
                {
                    if (!string.Equals(
                            submitFailure, "WorkerBusy",
                            StringComparison.Ordinal))
                    {
                        CompleteWorkerFailure(
                            request, output,
                            "WorkerUnavailable:" + submitFailure);
                        yield break;
                    }
                    if (sliceControl?.CancellationRequested == true
                        || !IsWorldGenerationActive(worldGeneration))
                    {
                        CompleteWorkerFailure(
                            request, output, "SearchCancelled");
                        yield break;
                    }
                    sliceControl?.ReportWorkerProgress(
                        "Waiting for access search worker",
                        0, 0, 0d);
                    yield return null;
                }

                LogExperimentalAccessDebug(
                    $"[ATD Access Worker] job={jobId} request={request.RequestId} "
                    + $"world={worldGeneration} state=submitted");
                bool cancellationSent = false;
                AccessSearchWorkerTerminal? terminal = null;
                if (review != null) sliceControl!.RouteReview = review;
                while (true)
                {
                    if (review != null && HasTerrainDesignationMutationSince(
                            request.Snapshot.CaptureRevision.TerrainDesignationRevision,
                            request.BoundsMin, request.BoundsMax))
                    {
                        // Never apply a plan over designations edited during refinement.
                        sliceControl!.RequestCancellation("AccessDesignationsChanged");
                    }
                    bool cancelled = sliceControl?.CancellationRequested == true
                        || !IsWorldGenerationActive(worldGeneration);
                    if (cancelled && !cancellationSent)
                    {
                        cancellationSent = true;
                        worker.Cancel(
                            jobId,
                            IsWorldGenerationActive(worldGeneration)
                                ? "ManagerCancelled"
                                : "WorldGenerationChanged");
                    }

                    DrainOverlay(512);

                    if (terminal == null)
                        worker.TryConsumeTerminal(jobId, worldGeneration, out terminal);
                    if (review != null && !cancelled)
                    {
                        review.Poll(terminal);
                        if (review.Accepted != null && terminal == null && !cancellationSent)
                        {
                            // Stop only refinement. Keep the manager request
                            // alive and let the worker release its workspace.
                            cancellationSent = true;
                            worker.Cancel(jobId, "RouteAccepted");
                        }
                    }
                    if (terminal != null)
                    {
                        if (review != null && AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
                        {
                            var first = review.FirstOffer;
                            LogExperimentalAccessDebug(FormattableString.Invariant(
                                $"[ATD Access Hybrid] job={jobId} request={request.RequestId} width={request.RequiredWidth} budgetSeconds={request.Snapshot.Policy.SearchTimeoutSeconds} firstSource={first?.Source ?? "none"} firstMs={first?.ReadyMs:0.##} firstCost={first?.Cost:0.##} {review.LocalSummary}"));
                        }
                        if (cancelled)
                        {
                            CompleteWorkerFailure(request, output, "SearchCancelled");
                            yield break;
                        }
                        if (terminal.IsFaulted || terminal.Outcome == null)
                        {
                            LogInfo(
                                $"[ATD Access Worker Fault] job={jobId} "
                                + $"request={request.RequestId} "
                                + $"fault={terminal.Fault} stack={terminal.Stack}");
                            if (review?.Accepted == null)
                            {
                                CompleteWorkerFailure(request, output, "WorkerJobFaulted");
                                yield break;
                            }
                        }

                        AccessSearchExecutionOutcome outcome = review?.Accepted ?? terminal.Outcome!;
                        DrainOverlay(int.MaxValue);
                        AccessDesignationPlan? plan =
                            RecordExperimentalAccessDryRun(
                                request,
                                cluster,
                                request.Snapshot,
                                outcome.SearchResult,
                                outcome.ProcessingTime,
                                frames: 1,
                                maxSlice: TimeSpan.Zero,
                                workspace: null,
                                preparationMilliseconds:
                                    outcome.Timing.PreparationMilliseconds,
                                out AccessSearchPhaseTiming replayTiming,
                                materializedPlan: outcome.Plan,
                                completedTiming: outcome.Timing);
                        output.Complete(
                            outcome.SearchResult, plan, replayTiming);
                        LogExperimentalAccessDebug(
                            $"[ATD Access Worker] job={jobId} "
                            + $"request={request.RequestId} state=acknowledged "
                            + $"phase={outcome.TerminalPhase} "
                            + $"success={outcome.SearchResult.Success} "
                            + $"reason={outcome.SearchResult.FailureReason} "
                            + $"droppedOverlaySamples={terminal.DroppedOverlaySamples} "
                            + $"processingMs={outcome.ProcessingTime.TotalMilliseconds.ToString(
                                "0.##", CultureInfo.InvariantCulture)}");
                        yield break;
                    }

                    if (worker.TryReadProgress(
                            jobId, out AccessSearchWorkerProgress? progress)
                        && progress != null)
                    {
                        sliceControl?.ReportWorkerProgress(
                            review == null ? progress.Phase : AccessStageTitle(review.Stage),
                            progress.VisitedNodes,
                            progress.PendingNodes,
                            progress.ProcessingMilliseconds);
                    }
                    yield return null;
                }
            }
            finally
            {
                if (sliceControl != null)
                {
                    sliceControl.RouteReview = null;
                    sliceControl.ClearDisposalCancellation();
                }
            }
        }

        private static void CompleteWorkerFailure(
            AccessPathRequest request,
            ExperimentalAccessDryRunResult output,
            string reason)
        {
            var result = new AccessSearchResult(
                false,
                reason,
                request.Start.Nodes.Count > 0
                    ? request.Start.Nodes[0]
                    : default,
                Array.Empty<AccessSearchNode>(),
                0f,
                0,
                new Dictionary<string, int>(StringComparer.Ordinal));
            output.Complete(
                result,
                AccessDesignationPlan.Invalid(reason, result.StartOrigin));
        }

        private static IEnumerator RunExperimentalAccessDryRunSliced(
            AccessPathRequest request,
            AccessOriginCluster cluster,
            int clusterIndex,
            int clusterCount,
            ExperimentalAccessDryRunResult output,
            ExperimentalAccessSliceControl? sliceControl = null)
            => RunExperimentalAccessDryRunSliced(
                request,
                new AccessSearchWorkspace(request.Snapshot),
                cluster,
                clusterIndex,
                clusterCount,
                output,
                sliceControl);

        private static IEnumerator RunExperimentalAccessDryRunSliced(
            AccessPathRequest request,
            AccessSearchWorkspace workspace,
            AccessOriginCluster cluster,
            int clusterIndex,
            int clusterCount,
            ExperimentalAccessDryRunResult output,
            ExperimentalAccessSliceControl? sliceControl = null)
        {
            AccessSearchSnapshot snapshot = request.Snapshot;
            sliceControl?.ReportPhase("Preparing search request");
            if (sliceControl != null)
                yield return null;
            Stopwatch searchTimer = Stopwatch.StartNew();
            LogExperimentalAccessDebug(
                $"[ATD Access Search Start] request={request.RequestId} cluster={cluster.ClusterId} " +
                $"{FormatAccessPathRequest(request)} cleanupOrigins={snapshot.EligibleCleanupOriginCount}");
            sliceControl?.ReportPhase("Preparing search session");
            AccessPathSearch.AccessPathSearchSessionBuilder sessionBuilder =
                AccessPathSearch.CreateSessionBuilder(request, workspace);
            TimeSpan managedProcessingElapsed = TimeSpan.Zero;
            int frames = 0;
            TimeSpan maxSlice = TimeSpan.Zero;
            int lastToastSecond = -1;
            int slowStepLogCount = 0;
            int slowSliceLogCount = 0;

            bool IsCancellationRequested()
                => sliceControl?.CancellationRequested
                    ?? s_cancelExperimentalAccessSearch;

            while (!sessionBuilder.IsComplete
                && !IsCancellationRequested())
            {
                sliceControl?.ReportPhase(sessionBuilder.Phase);
                Stopwatch preparationSliceTimer = Stopwatch.StartNew();
                do
                {
                    sessionBuilder.Advance(maxWorkItems: 64);
                }
                while (!sessionBuilder.IsComplete
                    && !IsCancellationRequested()
                    && preparationSliceTimer.ElapsedMilliseconds
                        < (sliceControl?.SliceBudgetMilliseconds
                            ?? snapshot.Policy.SearchFrameBudgetMs)
                    && (sliceControl == null
                        ? searchTimer.Elapsed.TotalSeconds
                        : (managedProcessingElapsed
                            + preparationSliceTimer.Elapsed).TotalSeconds)
                        < snapshot.Policy.SearchTimeoutSeconds);
                preparationSliceTimer.Stop();
                if (sliceControl != null)
                    managedProcessingElapsed +=
                        preparationSliceTimer.Elapsed;
                if (preparationSliceTimer.Elapsed > maxSlice)
                    maxSlice = preparationSliceTimer.Elapsed;
                frames++;
                sliceControl?.ReportProgress(0, 0);
                if (!sessionBuilder.IsComplete
                    && !IsCancellationRequested()
                    && (sliceControl == null
                        ? searchTimer.Elapsed.TotalSeconds
                        : managedProcessingElapsed.TotalSeconds)
                        < snapshot.Policy.SearchTimeoutSeconds)
                    yield return null;
                if ((sliceControl == null
                        ? searchTimer.Elapsed.TotalSeconds
                        : managedProcessingElapsed.TotalSeconds)
                    >= snapshot.Policy.SearchTimeoutSeconds)
                    break;
            }
            AccessSearchSessionBuildDiagnostics sessionDiagnostics =
                sessionBuilder.Diagnostics;
            LogExperimentalAccessTrace(
                $"[ATD Access Search Preparation] "
                + $"request={request.RequestId} cluster={cluster.ClusterId} "
                + $"totalMs={sessionDiagnostics.TotalMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"requestEnvelopeMs={sessionDiagnostics.RequestHeightEnvelopeMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"requestGroundGraphMs={sessionDiagnostics.RequestGroundGraphMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"potentialFieldMs={sessionDiagnostics.PotentialFieldMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"v2SessionMs={sessionDiagnostics.V2SessionMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"v1GoalCollectionMs={sessionDiagnostics.V1GoalCollectionMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"v1GoalIndexMs={sessionDiagnostics.V1GoalIndexMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)} "
                + $"v1InitialExpansionMs={sessionDiagnostics.V1InitialExpansionMilliseconds.ToString(
                    "0.##", CultureInfo.InvariantCulture)}");
            if (!sessionBuilder.IsComplete)
            {
                searchTimer.Stop();
                bool cancelledDuringPreparation =
                    IsCancellationRequested();
                AccessSearchResult preparationFailure =
                    new AccessSearchResult(
                        false,
                        cancelledDuringPreparation
                            ? "SearchCancelled"
                            : "SearchTimeLimit",
                        request.Start.Nodes.Count > 0
                            ? request.Start.Nodes[0]
                            : default,
                        Array.Empty<AccessSearchNode>(),
                        0f,
                        0,
                        new Dictionary<string, int>(
                            StringComparer.Ordinal));
                if (sliceControl == null)
                    HideTerrainAnalysisProgressToast();
                TimeSpan preparationElapsed = sliceControl == null
                    ? searchTimer.Elapsed
                    : managedProcessingElapsed;
                AccessDesignationPlan? preparationPlan =
                    RecordExperimentalAccessDryRun(
                        request,
                        cluster,
                        snapshot,
                        preparationFailure,
                        preparationElapsed,
                        frames,
                        maxSlice,
                        workspace,
                        sessionDiagnostics.TotalMilliseconds,
                        out AccessSearchPhaseTiming preparationTiming);
                if (sliceControl != null)
                {
                    LogExperimentalAccessDebug(
                        $"[ATD Access Slice Summary] "
                        + $"request={request.RequestId} "
                        + $"cluster={cluster.ClusterId} "
                        + sliceControl.FormatDiagnostics());
                }
                output.Complete(
                    preparationFailure, preparationPlan, preparationTiming);
                yield break;
            }
            AccessPathSearch.AccessPathSearchSession session =
                sessionBuilder.Session;
            if (sliceControl != null)
                yield return null;
            sliceControl?.ReportPhase("Searching");
            if (ShowExperimentalAccessSearchOverlay
                || ShowExperimentalAccessPotentialOverlay)
            {
                BeginExperimentalAccessSearchOverlay();
                if (ShowExperimentalAccessPotentialOverlay)
                    RecordExperimentalAccessPotential(
                        session.V2PotentialSamples);
                if (ShowExperimentalAccessSearchOverlay)
                    session.NodeExplored =
                        RecordExperimentalAccessSearchNode;
            }
            LogExperimentalAccessDebug(
                $"[ATD Access Search Session] request={request.RequestId} cluster={cluster.ClusterId} " +
                $"createMs={sessionDiagnostics.TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture)} " +
                $"complete={session.IsComplete} pending={session.PendingNodes} visited={session.VisitedNodes}");

            while (!session.IsComplete && !IsCancellationRequested())
            {
                sliceControl?.ReportPhase(session.Phase);
                Stopwatch sliceTimer = Stopwatch.StartNew();
                var sliceBudget = new AccessSearchSliceBudget(
                    sliceControl?.SliceBudgetMilliseconds
                        ?? snapshot.Policy.SearchFrameBudgetMs,
                    IsCancellationRequested());
                do
                {
                    sliceBudget.CancellationRequested =
                        IsCancellationRequested();
                    Stopwatch stepTimer = Stopwatch.StartNew();
                    session.Step(1, sliceBudget);
                    stepTimer.Stop();
                    if (stepTimer.ElapsedMilliseconds >= 250 && slowStepLogCount < 8)
                    {
                        slowStepLogCount++;
                        LogExperimentalAccessDebug(
                            $"[ATD Access Search SlowStep] request={request.RequestId} " +
                            $"cluster={cluster.ClusterId} stepMs={stepTimer.Elapsed.TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture)} " +
                            $"phase={(sliceControl?.Phase ?? session.Phase)} " +
                            $"visited={session.VisitedNodes} pending={session.PendingNodes} " +
                            $"elapsedMs={(sliceControl == null
                                ? searchTimer.Elapsed
                                : managedProcessingElapsed + sliceTimer.Elapsed).TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture)}");
                    }
                }
                while (!session.IsComplete
                    && !IsCancellationRequested()
                    && sliceTimer.ElapsedMilliseconds < (sliceControl?.SliceBudgetMilliseconds
                        ?? snapshot.Policy.SearchFrameBudgetMs)
                    && (sliceControl == null
                        ? searchTimer.Elapsed.TotalSeconds
                        : (managedProcessingElapsed + sliceTimer.Elapsed).TotalSeconds)
                        < snapshot.Policy.SearchTimeoutSeconds);
                sliceTimer.Stop();
                if (sliceControl != null)
                    managedProcessingElapsed += sliceTimer.Elapsed;
                if (sliceTimer.Elapsed > maxSlice) maxSlice = sliceTimer.Elapsed;
                frames++;
                if (sliceControl != null
                    && sliceTimer.Elapsed.TotalMilliseconds
                        >= Math.Max(
                            25d,
                            sliceControl.SliceBudgetMilliseconds * 2d)
                    && slowSliceLogCount < 8)
                {
                    slowSliceLogCount++;
                    LogExperimentalAccessDebug(
                        $"[ATD Access SlowSlice] "
                        + $"request={request.RequestId} "
                        + $"cluster={cluster.ClusterId} "
                        + $"phase={sliceControl.Phase} "
                        + $"frame={frames} "
                        + $"budgetMs={sliceControl.SliceBudgetMilliseconds} "
                        + $"sliceMs={sliceTimer.Elapsed.TotalMilliseconds.ToString(
                            "0.##", CultureInfo.InvariantCulture)} "
                        + $"visited={session.VisitedNodes} "
                        + $"pending={session.PendingNodes}");
                }
                TimeSpan elapsed = sliceControl == null
                    ? searchTimer.Elapsed
                    : managedProcessingElapsed;
                int elapsedSeconds = Math.Min(
                    snapshot.Policy.SearchTimeoutSeconds,
                    (int)Math.Floor(elapsed.TotalSeconds));
                sliceControl?.ReportProgress(
                    session.VisitedNodes,
                    session.PendingNodes);
                if (elapsedSeconds != lastToastSecond)
                {
                    if (sliceControl == null)
                        ShowTerrainAnalysisProgressToast(
                            clusterIndex,
                            clusterCount,
                            elapsedSeconds,
                            session.VisitedNodes,
                            session.PendingNodes,
                            snapshot.Policy);
                    lastToastSecond = elapsedSeconds;
                }
                if (!session.IsComplete)
                    yield return null;
                if (elapsed.TotalSeconds
                        >= snapshot.Policy.SearchTimeoutSeconds
                    && !session.IsComplete)
                {
                    break;
                }
            }

            searchTimer.Stop();
            AccessSearchResult result = IsCancellationRequested()
                ? new AccessSearchResult(
                    false,
                    "SearchCancelled",
                    request.Start.Nodes.Count > 0 ? request.Start.Nodes[0] : default,
                    Array.Empty<AccessSearchNode>(),
                    0f,
                    session.VisitedNodes,
                    session.Rejections,
                    session.Diagnostics)
                : session.IsComplete
                ? session.Result
                : new AccessSearchResult(
                    false,
                    "SearchTimeLimit",
                    request.Start.Nodes.Count > 0 ? request.Start.Nodes[0] : default,
                    Array.Empty<AccessSearchNode>(),
                    0f,
                    session.VisitedNodes,
                    session.Rejections,
                    session.Diagnostics);
            if (sliceControl == null)
                HideTerrainAnalysisProgressToast();
            TimeSpan recordedElapsed = sliceControl == null
                ? searchTimer.Elapsed
                : managedProcessingElapsed;
            AccessDesignationPlan? plan = RecordExperimentalAccessDryRun(
                request, cluster, snapshot, result, recordedElapsed,
                frames, maxSlice, workspace,
                sessionDiagnostics.TotalMilliseconds,
                out AccessSearchPhaseTiming replayTiming,
                materializedPlan: session.MaterializedPlan,
                completedTiming: session.MaterializedPlan == null ? null : new AccessSearchPhaseTiming(
                    sessionDiagnostics.TotalMilliseconds,
                    recordedElapsed.TotalMilliseconds - sessionDiagnostics.TotalMilliseconds
                        - session.MaterializationMilliseconds,
                    session.MaterializationMilliseconds));
            if (sliceControl != null)
            {
                LogExperimentalAccessDebug(
                    $"[ATD Access Slice Summary] "
                    + $"request={request.RequestId} cluster={cluster.ClusterId} "
                    + sliceControl.FormatDiagnostics());
            }
            output.Complete(result, plan, replayTiming);
        }

        private static void ReportAccessClusterFocus(
            ExperimentalAccessSliceControl? sliceControl,
            AccessOriginCluster cluster)
        {
            if (sliceControl == null || cluster.Origins.Count == 0)
                return;
            long x = 0;
            long y = 0;
            foreach (AccessWorkOrigin origin in cluster.Origins)
            {
                x += origin.Origin.X + 2;
                y += origin.Origin.Y + 2;
            }
            sliceControl.ReportFocusTile(new Tile2i(
                (int)(x / cluster.Origins.Count),
                (int)(y / cluster.Origins.Count)));
        }

        private static void ShowTerrainAnalysisProgressToast(
            int clusterIndex,
            int clusterCount,
            int elapsedSeconds,
            int visitedNodes,
            int pendingNodes,
            AccessSearchPolicySnapshot? policy = null)
        {
            if (s_uiRoot == null || s_terrainAnalysisToastHidden) return;
            try
            {
                AccessSearchPolicySnapshot currentPolicy =
                    policy ?? AccessSearchPolicySnapshot.Capture();
                int nodeLimit = currentPolicy.MaxVisitedNodes;
                int timeLimit = currentPolicy.SearchTimeoutSeconds;
                var notification = s_uiRoot.ToastNotifProvider.m_notification;
                notification.ShowGeneral(
                    new LocStrFormatted("[ATD] Terrain analysis in progress"),
                    showForever: true);
                var progressColumn = new Column()
                    .Width(TerrainAnalysisToastTextWidthPixels.px());
                progressColumn.Add(
                    new Label(new LocStrFormatted(
                        $"[ATD] Finding path {clusterIndex}/{clusterCount}"))
                        .FontSize(16)
                        .NoTextWrap()
                        .Width(TerrainAnalysisToastTextWidthPixels.px()),
                    new Label(new LocStrFormatted(
                        $"visited {visitedNodes:N0}/{nodeLimit:N0} · "
                        + $"queue {pendingNodes:N0} · "
                        + $"{elapsedSeconds}/{timeLimit}s"))
                        .FontSize(14)
                        .NoTextWrap()
                        .Width(TerrainAnalysisToastTextWidthPixels.px()));
                notification.Body.SetChildren(
                    progressColumn,
                    new ButtonText(
                        Button.General,
                        new LocStrFormatted("Cancel"),
                        () => s_cancelExperimentalAccessSearch = true)
                        .MarginLeft(8.pt()),
                    new ButtonText(
                        Button.General,
                        new LocStrFormatted("Hide"),
                        HideTerrainAnalysisProgressToastUntilComplete)
                        .MarginLeft(8.pt()));
            }
            catch
            {
            }
        }

        private static void HideTerrainAnalysisProgressToast()
        {
            TryResetTerrainAnalysisToastHidden();
            try
            {
                s_uiRoot?.ToastNotifProvider.m_notification.Hide();
            }
            catch
            {
            }
        }

        private static void HideTerrainAnalysisProgressToastUntilComplete()
        {
            HideTerrainAnalysisToastForCurrentSearch();
            try
            {
                s_uiRoot?.ToastNotifProvider.m_notification.Hide();
            }
            catch
            {
            }
        }

        private static void HideTerrainAnalysisToastForCurrentSearch()
        {
            s_terrainAnalysisToastHidden = true;
            s_terrainAnalysisToastHiddenUntilSeconds =
                GetTerrainAnalysisToastRealtimeSeconds()
                + TerrainAnalysisToastMinimumHideSeconds;
        }

        private static void TryResetTerrainAnalysisToastHidden()
        {
            if (GetTerrainAnalysisToastRealtimeSeconds()
                < s_terrainAnalysisToastHiddenUntilSeconds)
                return;

            s_terrainAnalysisToastHidden = false;
            s_terrainAnalysisToastHiddenUntilSeconds = 0d;
        }

        private static double GetTerrainAnalysisToastRealtimeSeconds()
            => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        private static AccessDesignationPlan? RecordExperimentalAccessDryRun(
            AccessPathRequest request,
            AccessOriginCluster cluster,
            AccessSearchSnapshot snapshot,
            AccessSearchResult result,
            TimeSpan elapsed,
            int frames,
            TimeSpan maxSlice,
            AccessSearchWorkspace? workspace,
            double preparationMilliseconds,
            out AccessSearchPhaseTiming replayTiming,
            AccessDesignationPlan? materializedPlan = null,
            AccessSearchPhaseTiming? completedTiming = null)
        {
            double materializationMilliseconds =
                completedTiming?.MaterializationMilliseconds ?? 0d;
            LastExperimentalAccessSearch = result;
            RecordV2PathabilityOverlay(snapshot, result);
            AccessSearchDiagnostics diag = result.Diagnostics;
            if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Info)
                && !AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
            {
                string conciseReason = string.IsNullOrEmpty(result.FailureReason)
                    ? "none"
                    : result.FailureReason;
                LogInfo(
                    $"[ATD Access] request={request.RequestId} cluster={cluster.ClusterId} " +
                    $"width={request.RequiredWidth} success={result.Success} reason={conciseReason} " +
                    $"visited={result.VisitedNodes} pathNodes={result.Path.Count} " +
                    $"searchMs={elapsed.TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture)}");
            }
            if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
            {
                string rejections = result.Rejections.Count == 0
                ? "none"
                : string.Join(",", result.Rejections
                    .OrderByDescending(pair => pair.Value)
                    .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}:{pair.Value}"));
            string reason = string.IsNullOrEmpty(result.FailureReason) ? "none" : result.FailureReason;
            string cost = result.Cost.ToString("0.##", CultureInfo.InvariantCulture);
            string searchMs = elapsed.TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture);
            string maxSliceMs = maxSlice.TotalMilliseconds.ToString("0.##", CultureInfo.InvariantCulture);
            string landslideRun = snapshot.LandslideRunPerHeight.ToString("0.##", CultureInfo.InvariantCulture);
                double ticksToMs = 1000d / Stopwatch.Frequency;
                string diagnostics =
                $"expansions=[G:{diag.GroundExpansions},V:{diag.OriginExpansions}] " +
                $"ground=[checks:{diag.GroundSuccessorChecks},relax:{diag.GroundRelaxations},cleanupChecks:{diag.CleanupGroundSuccessorChecks},cleanupRelax:{diag.CleanupGroundRelaxations},suffix:{diag.V1GroundSuffixSuccesses}/{diag.V1GroundSuffixAttempts},suffixFallback:{diag.V1GroundSuffixFallbacks},suffixSteps:{diag.V1GroundSuffixSteps},blockedFinishes:{diag.V1BlockedGroundFinishes},repairs:{diag.V1GroundRepairSuccesses}/{diag.V1GroundRepairAttempts}] " +
                $"generated=[neighbors:{diag.OriginNeighborChecks},modes:{diag.GeneratedModeAttempts},g2vOrigins:{diag.GroundToGeneratedOriginChecks},g2vProfiles:{diag.GroundToGeneratedProfileAttempts},g2vNoHandoff:{diag.GroundToGeneratedHandoffFailures},g2vDirectLevel:{diag.V1GroundToVDirectLevelingAccepts},relax:{diag.GeneratedRelaxations}] " +
                $"profile=[checks:{diag.GeneratedProfileFeasibleChecks},fail:{diag.GeneratedProfileFeasibleFailures},historyFail:{diag.GeneratedPathHistoryFailures}] " +
                $"hull=[checks:{diag.HeightEnvelopeChecks},above:{diag.HeightEnvelopeAboveRejections},below:{diag.HeightEnvelopeBelowRejections},missing:{diag.HeightEnvelopeMissingSamples}] " +
                $"sideRay=[checks:{diag.SideRayCostChecks},reject:{diag.SideRayCostRejections},samples:{diag.SideRayCostSamples},cacheHit:{diag.SideRayCacheHits},cacheMiss:{diag.SideRayCacheMisses},historyReuse:{diag.GeneratedHistoryCostReuses},historyRecalc:{diag.GeneratedHistoryCostRecalculations}] " +
                $"history=[created:{diag.GeneratedHistoryNodesCreated},maxDepth:{diag.GeneratedHistoryMaxDepth}] " +
                $"prop=[checks:{diag.PropCleanupChecks},hits:{diag.PropCleanupHits},reject:{diag.PropCleanupRejections}] " +
                $"fixed=[checks:{diag.FixedProfileSuccessorChecks},relax:{diag.FixedProfileRelaxations}] " +
                $"goals=[pops:{diag.GoalPops},rejected:{diag.GoalRejected},acceptedAt:{diag.GoalAcceptedAtVisited}] " +
                $"queue=[relax:{diag.QueueRelaxations},stale:{diag.QueueStalePops}] " +
                $"v1HandoffDominance=[success:{diag.V1HandoffDominanceSuccesses},prune:{diag.V1HandoffDominancePrunes}] " +
                $"timingMs=[ground:{(diag.GroundExpansionTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                $"origin:{(diag.OriginExpansionTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                $"profile:{(diag.ProfileFeasibilityTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                $"handoff:{(diag.HandoffValidationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                $"history:{(diag.PathHistoryTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                $"sideRay:{(diag.SideRayCostTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                $"prop:{(diag.PropCleanupTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}]";
                if (request.RequiredWidth == 2)
                {
                    diagnostics +=
                    $" v2Expand=[G:{diag.V2GroundExpansions},V:{diag.V2BandExpansions}] " +
                    $"v2Potential=[generated:{diag.V2PotentialGeneratedNodes},fixed:{diag.V2PotentialFixedNodes}," +
                    $"escapeComponents:{diag.V2PotentialGroundComponents},buildMs:{(diag.V2PotentialBuildTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}] " +
                    $"v2StartTiers=[attempted:{diag.V2StartTiersAttempted},redundantSkipped:{diag.V2RedundantStartTiersSkipped},seedsSkipped:{diag.V2RedundantStartSeedsSkipped}] " +
                    $"v2LabelDominance=[early:{diag.V2EarlyLabelDominancePrunes},exact:{diag.V2ExactLabelDominancePrunes}] " +
                    $"v2HandoffGroundDominance=[checks:{diag.V2HandoffGroundDominanceChecks},prunes:{diag.V2HandoffGroundDominancePrunes}] " +
                    $"v2HandoffGroundEntryDominance=[checks:{diag.V2HandoffGroundEntryDominanceChecks},prunes:{diag.V2HandoffGroundEntryDominancePrunes}] " +
                    $"v2HandoffGroundToVDominance=[checks:{diag.V2HandoffGroundToVDominanceChecks},prunes:{diag.V2HandoffGroundToVDominancePrunes}] " +
                    $"v2GroundReplacement=[checks:{diag.V2OrdinaryGroundReplacementChecks},candidates:{diag.V2OrdinaryGroundReplacementCandidates},prunes:{diag.V2OrdinaryGroundReplacementPrunes}] " +
                    $"v2RayOverlay=[hit:{diag.V2RayOverlayCacheHits},miss:{diag.V2RayOverlayCacheMisses}," +
                    $"parentSteps:{diag.V2RayOverlayParentSteps},cacheEntries:{diag.V2RayOverlayCacheEntries}," +
                    $"maxRaw:{diag.V2RayOverlayMaxRawConstraints},maxCollapsed:{diag.V2RayOverlayMaxCollapsedEntries}] " +
                    $"v2Suffix=[attempts:{diag.V2GroundSuffixAttempts},success:{diag.V2GroundSuffixSuccesses}," +
                    $"fallback:{diag.V2GroundSuffixFallbacks},steps:{diag.V2GroundSuffixSteps}] " +
                    $"v2G2V=[calls:{diag.V2GroundToVCalls},areaReject:{diag.V2GroundToVTowerAreaRejects},seeds:{diag.V2GroundToVSeedCalls}," +
                    $"firstEnqueueVisited:{diag.V2GroundToVFirstEnqueueVisited}," +
                    $"extensions:{diag.V2GroundToVSeedExtensions},anchors:{diag.V2GroundToVAnchorCandidates}," +
                    $"profiles:{diag.V2GroundToVProfileCandidates}," +
                    $"directLevel:{diag.V2GroundToVDirectLevelingAccepts}," +
                    $"rough:{diag.V2GroundToVRoughAccepts},cacheHit:{diag.V2GroundToVCacheHits}," +
                    $"cacheAdd:{diag.V2GroundToVCacheInsertions},face:{diag.V2GroundToVFaceChecks}," +
                    $"faceReject:{diag.V2GroundToVFaceRejects},steps:{diag.V2GroundToVBridgeSteps}," +
                    $"stepReject:{diag.V2GroundToVBridgeRejects},propReject:{diag.V2GroundToVPropRejects}] " +
                    $"v2Handoff=[evaluations:{diag.V2HandoffEvaluations},quick:{diag.V2QuickHandoffAccepts}," +
                    $"dominanceSuccess:{diag.V2HandoffDominanceSuccesses},dominancePrune:{diag.V2HandoffDominancePrunes}," +
                    $"pairs:{diag.V2HandoffPairChecks},mixedRejected:{diag.V2MixedLanePairRejects}," +
                    $"leveling:{diag.V2LevelingBridgeAccepts}," +
                    $"corridors:{diag.V2CorridorAttempts},centerChecks:{diag.V2CorridorCenterChecks}," +
                    $"bfsPops:{diag.V2CorridorBfsPops}] " +
                    $"v2TimingMs=[G:{(diag.V2GroundExpansionTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"V:{(diag.V2BandExpansionTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"suffix:{(diag.V2GroundSuffixTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"g2v:{(diag.V2GroundToVTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"transition:{(diag.V2TransitionEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"handoff:{(diag.V2HandoffEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"lane:{(diag.V2HandoffLaneEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"terminal:{(diag.V2TerminalEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"corridor:{(diag.V2CorridorTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"localEscape:{(diag.V2LocalEscapeTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}] " +
                    $"v2Terminal=[attempts:{diag.V2TerminalAttempts},applicable:{diag.V2TerminalApplicableAttempts}," +
                    $"successes:{diag.V2TerminalSuccesses},branches:{diag.V2TerminalBranches}," +
                    $"frontages:{diag.V2TerminalFrontages},maxRank:{diag.V2TerminalMaxRank}," +
                    $"maxShapes:{diag.V2TerminalMaxShapes}] " +
                    $"[DEBUG-v2-slow] v2MaxAtomic=[transitionMs:{(diag.V2MaxTransitionEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"transition:{diag.V2MaxTransitionEvaluationDetail}," +
                    $"handoffMs:{(diag.V2MaxHandoffEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"handoff:{diag.V2MaxHandoffEvaluationDetail}," +
                    $"handoffContinuationMs:{(diag.V2MaxHandoffContinuationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"handoffContinuation:{diag.V2MaxHandoffContinuationDetail}," +
                    $"frontierContinuationMs:{(diag.V2MaxFrontierContinuationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"frontierContinuation:{diag.V2MaxFrontierContinuationDetail}," +
                    $"nodeCallbackMs:{(diag.V2MaxNodeCallbackTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"nodeCallback:{diag.V2MaxNodeCallbackDetail}," +
                    $"bandSetupMs:{(diag.V2MaxBandSetupTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"bandSetup:{diag.V2MaxBandSetupDetail}," +
                    $"terminalExtensionMs:{(diag.V2MaxTerminalExtensionTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"terminalExtension:{diag.V2MaxTerminalExtensionDetail}," +
                    $"terminalBreakdown=[operation:{diag.V2TerminalOperationEvaluationCount}/" +
                    $"{(diag.V2TerminalOperationEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}/" +
                    $"{(diag.V2MaxTerminalOperationEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"transition:{diag.V2TerminalTransitionEvaluationCount}/" +
                    $"{(diag.V2TerminalTransitionEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}/" +
                    $"{(diag.V2MaxTerminalTransitionEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"staggered:{diag.V2TerminalStaggeredEvaluationCount}/" +
                    $"{(diag.V2TerminalStaggeredEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}/" +
                    $"{(diag.V2MaxTerminalStaggeredEvaluationTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}]," +
                    $"completionMs:{(diag.V2CompletionTicks * ticksToMs).ToString("0.##", CultureInfo.InvariantCulture)}," +
                    $"completion:{diag.V2CompletionDetail}]";
                }
                LogExperimentalAccessDebug(
                $"[ATD Access] request={request.RequestId} " +
                $"{FormatAccessPathRequest(request)} cluster={cluster.ClusterId} " +
                $"algorithm={(request.RequiredWidth == 2
                    ? (workspace != null
                        ? AccessPathSearch.ShouldUseV2AStar(
                            request, workspace)
                        : snapshot.UseAStar)
                        ? "A*"
                        : "Dijkstra"
                    : snapshot.UseAStar ? "A*" : "Dijkstra")} " +
                $"success={result.Success} reason={reason} start=({result.StartOrigin.X},{result.StartOrigin.Y}) " +
                $"goals={request.Goal.Nodes.Count} reachedGoal={result.ReachedGoalKind} landslideRun={landslideRun} " +
                $"landslideSources={snapshot.LandslideSourceCount} cost={cost} " +
                $"visited={result.VisitedNodes} pathNodes={result.Path.Count} frames={frames} " +
                $"searchMs={searchMs} maxSliceMs={maxSliceMs} " +
                $"{diagnostics} " +
                    $"rejections=[{rejections}]");
            }
            if (diag.StartSuccessorDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD Access Start Successors] cluster={cluster.ClusterId} " +
                    string.Join("; ", diag.StartSuccessorDetails));
            if (diag.FirstGeneratedHandoffDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD Access First Handoffs] cluster={cluster.ClusterId} " +
                    string.Join("; ", diag.FirstGeneratedHandoffDetails));
            if (diag.V2RouteHandoffDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD V2 Route Handoffs] cluster={cluster.ClusterId} " +
                    string.Join("; ", diag.V2RouteHandoffDetails));
            if (diag.V2GroundSuffixDetails.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD V2 Ground Suffix] cluster={cluster.ClusterId} " +
                    string.Join("; ", diag.V2GroundSuffixDetails));
            if (diag.V2VPrimeAdapterDetails.Count > 0)
                LogExperimentalAccessDebug(
                    $"[ATD V2 VPrime Adapter] cluster={cluster.ClusterId} " +
                    string.Join("; ", diag.V2VPrimeAdapterDetails));
            if (!string.IsNullOrEmpty(diag.V2DryRunSummary))
                LogExperimentalAccessDebug(
                    $"[ATD V2 Search] cluster={cluster.ClusterId} " +
                    diag.V2DryRunSummary);
            if (!string.IsNullOrEmpty(diag.V2DryRunPath))
                LogExperimentalAccessTrace(
                    $"[ATD V2 Search Path] cluster={cluster.ClusterId} " +
                    diag.V2DryRunPath);
            AccessDesignationPlan? completedPlan = null;
            if (result.Success)
            {
                if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                    LogExperimentalAccessTrace($"[ATD Access Path] cluster={cluster.ClusterId} {FormatExperimentalPath(result)}");
                LogExperimentalNonGoalGroundDiagnostics(snapshot, result, cluster.ClusterId);
                LogExperimentalSelectedVToGHandoffDiagnostics(
                    snapshot, result, cluster.ClusterId, workspace);
                long materializeStart = AtdDiagnostics.Timestamp();
                AccessDesignationPlan plan = materializedPlan
                    ?? AccessPathMaterializer.Materialize(
                        workspace ?? new AccessSearchWorkspace(snapshot), result);
                if (materializedPlan == null)
                {
                    materializationMilliseconds = AtdDiagnostics.ElapsedSince(
                        materializeStart) * 1000d / Stopwatch.Frequency;
                }
                completedPlan = plan;
                LastExperimentalAccessPlan = plan;
                if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Debug))
                {
                    string materializeMs = materializationMilliseconds.ToString(
                        "0.##", CultureInfo.InvariantCulture);
                    float selectedSideRayCost = result.LeftSideRayCost
                        + result.RightSideRayCost
                        + result.SideRayUnresolvedPenalty;
                    float selectedCenterOnlyCost = result.Cost
                        - snapshot.Policy.SideRayWeight * selectedSideRayCost;
                    LogExperimentalAccessDebug(
                    $"[ATD Access Plan] cluster={cluster.ClusterId} valid={plan.IsValid} " +
                    $"reason={(string.IsNullOrEmpty(plan.FailureReason) ? "none" : plan.FailureReason)} " +
                    $"designations={plan.Designations.Count} reused={plan.ReusedNodeCount} " +
                    $"groundNodes={plan.GroundNodeCount} cleanupOrigins={plan.CleanupOrigins.Count} " +
                    $"traversalCost={result.TraversalCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"generatedWorkCost={result.GeneratedWorkCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"generatedDirectCost={result.GeneratedDirectWorkCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"leftRayCost={result.LeftSideRayCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"rightRayCost={result.RightSideRayCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"unresolvedRayPenalty={result.SideRayUnresolvedPenalty.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"raySamples={result.SideRaySampleCount} " +
                    $"selectedCenterOnlyCost={selectedCenterOnlyCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"directWeight={snapshot.Policy.DirectWorkWeight.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"sideRayWeight={snapshot.Policy.SideRayWeight.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"maxRayCost={snapshot.Policy.RayMaxCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"unresolvedRayCap={snapshot.Policy.RayUnresolvedPenalty.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"generatedFixedCost={result.GeneratedFixedCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"treeCleanupCost={result.TreeCleanupCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"denseDebrisCleanupCost={result.DenseDebrisCleanupCost.ToString("0.##", CultureInfo.InvariantCulture)} " +
                    $"handoff=({plan.HandoffGround.X},{plan.HandoffGround.Y}) " +
                        $"handoffOperation={plan.HandoffOperation} materializeMs={materializeMs}");
                }
                if (plan.IsValid)
                {
                    if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                        LogExperimentalAccessTrace($"[ATD Access Plan Tiles] cluster={cluster.ClusterId} {FormatExperimentalPlan(plan)}");
                    LogExperimentalCleanupRouteDiagnostics(snapshot, result, plan, cluster.ClusterId);
                }
            }
            else
            {
                LastExperimentalAccessPlan = null;
                if (result.Path.Count > 0)
                    if (AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                        LogExperimentalAccessTrace($"[ATD Access Rejected Path] cluster={cluster.ClusterId} {FormatExperimentalPath(result)}");
            }
            replayTiming = completedTiming ?? new AccessSearchPhaseTiming(
                preparationMilliseconds,
                Math.Max(0d, elapsed.TotalMilliseconds
                    - preparationMilliseconds),
                materializationMilliseconds);
            return completedPlan;
        }

        private static void LogExperimentalNonGoalGroundDiagnostics(
            AccessSearchSnapshot snapshot,
            AccessSearchResult result,
            int clusterId)
        {
            if (!AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                return;
            var firstDetails = new List<string>();
            var tailDetails = new Queue<string>();
            int nonGoalGroundCount = 0;
            foreach (AccessSearchNode node in result.Path)
            {
                if (!node.IsGround || snapshot.IsGoalGroundNode(node.Position))
                    continue;
                nonGoalGroundCount++;
                Tile2i alignedOrigin = new Tile2i(node.Position.X & -4, node.Position.Y & -4);
                string detail =
                    $"G@({node.Position.X},{node.Position.Y},h={(node.Height2 / 2f).ToString("0.##", CultureInfo.InvariantCulture)})" +
                    $":origin=({alignedOrigin.X},{alignedOrigin.Y}) status={snapshot.DescribeGroundGoalStatus(node.Position)}";
                if (firstDetails.Count < 24)
                    firstDetails.Add(detail);
                tailDetails.Enqueue(detail);
                while (tailDetails.Count > 48)
                    tailDetails.Dequeue();
            }
            if (nonGoalGroundCount == 0)
                return;
            LogExperimentalAccessTrace(
                $"[ATD Access NonGoalGround] cluster={clusterId} " +
                $"count={nonGoalGroundCount} first=[{string.Join("; ", firstDetails)}] " +
                $"tail=[{string.Join("; ", tailDetails)}]");
        }

        // This runs only after a route has been selected.  In particular it does
        // not add any work to the very hot handoff-candidate loop.  It gives us
        // enough information to distinguish a missing V->G transition because
        // the outward lanes are unavailable from one because the profile itself
        // cannot make a usable working-edge handoff.
        private static void LogExperimentalSelectedVToGHandoffDiagnostics(
            AccessSearchSnapshot snapshot,
            AccessSearchResult result,
            int clusterId,
            AccessSearchWorkspace? workspace = null)
        {
            if (!AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                return;
            TerrainManager? terrainManager = s_desigManager?.TerrainManager;
            if (terrainManager == null)
                return;
            var details = new List<string>();
            for (int index = 1; index < result.Path.Count; index++)
            {
                AccessSearchNode node = result.Path[index];
                AccessSearchNode predecessor = result.Path[index - 1];
                if (node.IsGround || node.Mode == AccessSearchMode.Existing
                    || !AccessHeightProfile.TryForMode(node.Mode, node.Height2,
                        out AccessHeightProfile profile))
                    continue;

                AccessHeightProfile predecessorProfile = predecessor.IsGround
                    || !AccessHeightProfile.TryForMode(predecessor.Mode,
                        predecessor.Height2, out AccessHeightProfile foundPredecessorProfile)
                    ? profile
                    : foundPredecessorProfile;
                IReadOnlyList<AccessGroundHandoff> handoffs =
                    (workspace?.Evaluator ?? EmptyAccessSearchEvaluator.Instance)
                        .GetWorkableHandoffs(
                    node.Position, profile, predecessor.Position, predecessorProfile);
                if (handoffs.Count > 0)
                {
                    details.Add(
                        $"V@({node.Position.X},{node.Position.Y}) exits=[" +
                        string.Join(",", handoffs.Select(handoff =>
                            $"({handoff.Tile.X},{handoff.Tile.Y}):{handoff.Operation}")) + "]");
                    continue;
                }

                if (!AccessHandoffEvaluator.TryGetDirectionalHandoff(
                    node.Position, profile,
                    predecessor.Position, snapshot.PreciseTerrainHeights,
                    snapshot.DesignationReadinessFacts, 1, out int edge,
                    out AccessHandoffOperation operation, out _, out _))
                    continue;
                RelTile2i outward =
                    AccessHandoffEvaluator.GetHandoffOutwardDirection(edge);
                var lanes = new List<string>();
                for (int offset = 1; offset < 4; offset++)
                {
                    int x = edge == 0 ? 0 : edge == 1 ? 4 : offset;
                    int y = edge == 2 ? 0 : edge == 3 ? 4 : offset;
                    if (outward.X > 0) x--;
                    if (outward.Y > 0) y--;
                    Tile2i outside = node.Position + new RelTile2i(x + outward.X, y + outward.Y);
                    Tile2i nextOutside = outside + outward;
                    lanes.Add(
                        $"({outside.X},{outside.Y})={snapshot.DescribeGroundGoalStatus(outside)}" +
                        $"/next={snapshot.DescribeGroundGoalStatus(nextOutside)}");
                }
                details.Add(
                    $"V@({node.Position.X},{node.Position.Y}) noExit op={operation} edge={edge} " +
                    $"lanes=[{string.Join(",", lanes)}]");
            }

            foreach (AccessSearchNode node in result.Path)
                if (node.IsGround && node.HandoffSpanLength > 1)
                    details.Add(
                        $"multiCellHandoff=({node.Position.X},{node.Position.Y})" +
                        $":{node.HandoffOperation}:span={node.HandoffSpanLength}");

            if (details.Count > 0)
                LogExperimentalAccessTrace(
                    $"[ATD Access Selected VToG] cluster={clusterId} " +
                    $"count={details.Count} details=[{string.Join("; ", details)}]");
        }

        private static string FormatAccessPathRequest(AccessPathRequest request)
        {
            return
                $"intent={request.Intent} width={request.RequiredWidth} " +
                $"start={request.Start.Kind}:{request.Start.Nodes.Count} " +
                $"goal={request.Goal.Kind}:{request.Goal.Nodes.Count}" +
                $"[fixed={request.Goal.FixedProfileNodes.Count},ground={request.Goal.GroundTileNodes.Count}] " +
                $"bounds=({request.BoundsMin.X},{request.BoundsMin.Y})..({request.BoundsMax.X},{request.BoundsMax.Y})";
        }

    }

}

namespace AutoTerrainDesignations.Access
{
    /// <summary>
    /// Pure, snapshot-owned handoff evaluation shared by cooperative and
    /// future worker execution. The interface accepts captured facts and
    /// request-local caches only; live runtime state stays with the caller.
    /// </summary>
    internal static class AccessHandoffEvaluator
    {
        private const uint AllDesignationTilesMask = 0x1FFFFFF;
        private const uint ReadyPerimeterMask = 0x1F8C63F;

        internal static IReadOnlyList<AccessGroundHandoff> BuildProspectiveWorkableHandoffs(
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i predecessorOrigin,
            AccessHeightProfile predecessorProfile,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            AccessDesignationReadinessFacts readinessFacts,
            HashSet<Tile2i> groundNodes,
            HashSet<Tile2i> goalGroundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByTile,
            HashSet<Tile2i> terrainPathableWithoutProps,
            int vehicleClearance,
            Dictionary<string, IReadOnlyList<AccessGroundHandoff>> handoffCache,
            bool useV2CornerCrestRule = false,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo>?
                propCleanupByOrigin = null)
        {
            if (((profile.Nw2 | profile.Ne2 | profile.Se2 | profile.Sw2) & 1) != 0)
                return Array.Empty<AccessGroundHandoff>();

            int handoffEdge;
            AccessHandoffOperation operation;
            uint fulfilledBitmap;
            string directionalDiagnostic;
            bool selected = useV2CornerCrestRule
                ? TryGetV2DirectionalCornerCrestHandoff(
                    origin, profile, predecessorOrigin, terrainHeights,
                    terrainPathableWithoutProps.Contains,
                    out handoffEdge, out operation, out fulfilledBitmap,
                    out directionalDiagnostic)
                : TryGetDirectionalHandoff(
                    origin, profile, predecessorOrigin, terrainHeights,
                    readinessFacts,
                    vehicleClearance,
                    out handoffEdge, out operation, out fulfilledBitmap,
                    out directionalDiagnostic);
            if (!selected)
                return Array.Empty<AccessGroundHandoff>();
            string cacheKey =
                origin.X.ToString(CultureInfo.InvariantCulture) + "," +
                origin.Y.ToString(CultureInfo.InvariantCulture) + "|" +
                profile.Nw2.ToString(CultureInfo.InvariantCulture) + "," +
                profile.Ne2.ToString(CultureInfo.InvariantCulture) + "," +
                profile.Se2.ToString(CultureInfo.InvariantCulture) + "," +
                profile.Sw2.ToString(CultureInfo.InvariantCulture) + "|" +
                predecessorOrigin.X.ToString(CultureInfo.InvariantCulture) + "," +
                predecessorOrigin.Y.ToString(CultureInfo.InvariantCulture) + "|" +
                operation;
            if (handoffCache.TryGetValue(cacheKey, out IReadOnlyList<AccessGroundHandoff> cached))
                return cached;

            var result = new List<AccessGroundHandoff>();
            var emitted = new HashSet<Tile2i>();

            for (int offset = 0; offset <= 4; offset++)
            {
                if (!IsClearanceValidHandoffLane(offset, vehicleClearance))
                    continue;

                GetHandoffLaneCoordinates(
                    handoffEdge, offset,
                    out int edgeX, out int edgeY,
                    out int firstRankX, out int firstRankY);
                Tile2i perimeterTile = origin + new RelTile2i(edgeX, edgeY);
                bool perimeterFulfilled =
                    (fulfilledBitmap & GetDesignationMask(edgeX, edgeY)) != 0;
                if (useV2CornerCrestRule)
                {
                    // The V2 crest proves rank one.  Operation-specific
                    // post-work pathability begins at rank two and is checked
                    // across the complete paired corridor by AccessV2Handoffs;
                    // pre-work G admission at this boundary sample would
                    // incorrectly reject a cell that its handoff operation
                    // makes usable.
                    TryAddHandoff(
                        perimeterTile,
                        perimeterFulfilled,
                        "v2-seam",
                        new[] { perimeterTile });
                    continue;
                }
                if (vehicleClearance > 0)
                {
                    // The seam establishes the first outward rank.  V1 may
                    // enter G only from either middle tile of rank two, so the
                    // normal ground search proves that the handoff actually
                    // has somewhere to go instead of accepting a lone seam
                    // contact.
                    if (!IsSecondRankMiddleLane(offset))
                        continue;
                    RelTile2i outward = GetHandoffOutwardDirection(handoffEdge);
                    Tile2i firstRankTile = origin + new RelTile2i(
                        firstRankX, firstRankY);
                    Tile2i secondRankTile = firstRankTile - outward;
                    Tile2i exteriorTile = perimeterTile + outward;
                    bool secondRankPathable = IsV1PostWorkHandoffTilePathable(
                        origin, profile, terrainHeights, operation, secondRankTile,
                        groundNodes, propCleanupByTile,
                        terrainPathableWithoutProps);
                    bool exteriorGround = IsExperimentalAccessGroundOrCleanupCenter(
                        groundNodes, propCleanupByTile, exteriorTile);
                    TryAddHandoff(
                        exteriorTile,
                        perimeterFulfilled && secondRankPathable && exteriorGround,
                        "rank2",
                        new[] { secondRankTile, firstRankTile, exteriorTile });
                    continue;
                }

                bool perimeterGround = IsPostWorkHandoffGroundCenter(
                    groundNodes, propCleanupByTile,
                    perimeterTile, operation);
                TryAddHandoff(
                    perimeterTile,
                    perimeterGround && perimeterFulfilled,
                    "perimeter",
                    new[] { perimeterTile });

                void TryAddHandoff(
                    Tile2i tile,
                    bool connected,
                    string location,
                    IReadOnlyList<Tile2i>? escapeTiles)
                {
                    if (!connected || !emitted.Add(tile))
                        return;
                    result.Add(new AccessGroundHandoff(tile, operation, escapeTiles));
                }

            }
            handoffCache[cacheKey] = result.ToArray();
            return handoffCache[cacheKey];
        }

        internal static IReadOnlyList<AccessGroundHandoff> BuildProspectiveWorkableHandoffSpan(
            IReadOnlyList<AccessHandoffSpanCell> cells,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            AccessDesignationReadinessFacts readinessFacts,
            HashSet<Tile2i> groundNodes,
            HashSet<Tile2i> goalGroundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByTile,
            HashSet<Tile2i> terrainPathableWithoutProps,
            int vehicleClearance,
            bool validateEverySpanCell,
            Dictionary<string, IReadOnlyList<AccessGroundHandoff>> handoffCache,
            bool useV2CornerCrestRule = false,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo>?
                propCleanupByOrigin = null)
        {
            if (cells.Count < 2)
                return Array.Empty<AccessGroundHandoff>();

            Tile2i direction = cells[0].EntryDirection;
            if (!IsCardinalDesignationStep(direction))
                return Array.Empty<AccessGroundHandoff>();
            for (int index = 1; index < cells.Count; index++)
                if (cells[index].EntryDirection != direction
                    || cells[index].Origin != new Tile2i(
                        cells[index - 1].Origin.X + direction.X,
                        cells[index - 1].Origin.Y + direction.Y))
                    return Array.Empty<AccessGroundHandoff>();

            string cacheKey = string.Join("|", cells.Select(cell =>
                $"{cell.Origin.X},{cell.Origin.Y}:" +
                $"{cell.Profile.Nw2},{cell.Profile.Ne2},{cell.Profile.Se2},{cell.Profile.Sw2}"));
            if (handoffCache.TryGetValue(cacheKey, out IReadOnlyList<AccessGroundHandoff> cached))
                return cached;

            AccessHandoffSpanCell last = cells[cells.Count - 1];
            Tile2i lastPredecessor = new Tile2i(
                last.Origin.X - direction.X,
                last.Origin.Y - direction.Y);
            if (!TryGetConnectedAndHandoffCorners(
                    last.Origin, lastPredecessor,
                    out _, out _, out _, out _, out int handoffEdge))
                return Array.Empty<AccessGroundHandoff>();
            bool useCornerSeamRule = vehicleClearance > 0;
            AccessHandoffOperation operation;
            uint fulfilledBitmap = 0;
            bool selected;
            if (useV2CornerCrestRule)
            {
                AccessHandoffSpanCell first = cells[0];
                selected = TrySelectV2CornerCrestHandoff(
                    first.Origin, first.Profile,
                    last.Origin, last.Profile,
                    handoffEdge, terrainHeights,
                    terrainPathableWithoutProps.Contains,
                    out operation, out fulfilledBitmap, out _);
            }
            else if (useCornerSeamRule)
                selected = TrySelectCornerSeamHandoff(
                    last.Origin, last.Profile, handoffEdge, terrainHeights,
                    out operation, out fulfilledBitmap);
            else
                selected = TrySelectHandoffOperationFromEdge(
                    GetEdgeHeightSigns(last.Origin, last.Profile, handoffEdge,
                        terrainHeights, collectDeltas: false, out _), out operation);
            if (!selected
                || (operation != AccessHandoffOperation.Mining
                    && operation != AccessHandoffOperation.Dumping
                    && operation != AccessHandoffOperation.Leveling))
                return Array.Empty<AccessGroundHandoff>();
            // V1 materializes every cell in a terminal span with the same
            // mining/dumping proto. Validating only the outermost cell let the
            // placement fallback assign that proto to an earlier, incompatible
            // cell (or one with no work at all). V2 carries per-lane terminal
            // ownership and retains its existing span semantics.
            int validationStart = validateEverySpanCell ? 0 : cells.Count - 1;
            for (int index = validationStart; index < cells.Count; index++)
            {
                if (!useCornerSeamRule && !useV2CornerCrestRule)
                {
                    if (!HasCapturedWorkableDesignation(
                            cells[index].Origin, cells[index].Profile,
                            operation, terrainHeights, readinessFacts,
                            out uint cellFulfilledBitmap))
                        return Array.Empty<AccessGroundHandoff>();
                    if (index == cells.Count - 1)
                        fulfilledBitmap = cellFulfilledBitmap;
                }
            }

            var result = new List<AccessGroundHandoff>();
            var emitted = new HashSet<Tile2i>();
            for (int offset = 0; offset <= 4; offset++)
            {
                if (!IsClearanceValidHandoffLane(offset, vehicleClearance))
                    continue;
                GetHandoffLaneCoordinates(
                    handoffEdge, offset,
                    out int edgeX, out int edgeY,
                    out int firstRankX, out int firstRankY);
                Tile2i perimeter = last.Origin + new RelTile2i(edgeX, edgeY);
                bool fulfilled =
                    (fulfilledBitmap & GetDesignationMask(edgeX, edgeY)) != 0;
                if (useV2CornerCrestRule)
                {
                    TryAdd(perimeter,
                        fulfilled ? new[] { perimeter } : null);
                    continue;
                }
                if (vehicleClearance > 0)
                {
                    if (!IsSecondRankMiddleLane(offset))
                        continue;
                    RelTile2i outward = GetHandoffOutwardDirection(handoffEdge);
                    Tile2i firstRankTile = last.Origin + new RelTile2i(
                        firstRankX, firstRankY);
                    Tile2i secondRankTile = firstRankTile - outward;
                    Tile2i exteriorTile = perimeter + outward;
                    bool secondRankPathable = IsV1PostWorkHandoffTilePathable(
                        last.Origin, last.Profile, terrainHeights, operation,
                        secondRankTile, groundNodes, propCleanupByTile,
                        terrainPathableWithoutProps);
                    TryAdd(exteriorTile,
                        fulfilled && secondRankPathable
                            && IsExperimentalAccessGroundOrCleanupCenter(
                                groundNodes, propCleanupByTile, exteriorTile)
                            ? new[] { secondRankTile, firstRankTile, exteriorTile }
                            : null);
                    continue;
                }
                TryAdd(perimeter,
                    fulfilled && IsPostWorkHandoffGroundCenter(
                        groundNodes, propCleanupByTile,
                        perimeter, operation)
                        ? new[] { perimeter }
                        : null);
            }

            handoffCache[cacheKey] = result.ToArray();
            return handoffCache[cacheKey];

            void TryAdd(Tile2i tile, IReadOnlyList<Tile2i>? escape)
            {
                if (escape == null || !emitted.Add(tile))
                    return;
                result.Add(new AccessGroundHandoff(
                    tile, operation, escape, cells.Count));
            }

        }

        private static bool IsCardinalDesignationStep(Tile2i direction)
            => (Math.Abs(direction.X) == 4 && direction.Y == 0)
                || (Math.Abs(direction.Y) == 4 && direction.X == 0);

        private static bool HasCapturedWorkableDesignation(
            Tile2i origin,
            AccessHeightProfile profile,
            AccessHandoffOperation operation,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            AccessDesignationReadinessFacts readinessFacts,
            out uint fulfilledBitmap)
        {
            fulfilledBitmap = 0;
            if (operation != AccessHandoffOperation.Mining
                && operation != AccessHandoffOperation.Dumping)
                return false;
            var data = new DesignationData(origin,
                new HeightTilesI(profile.Nw2 / 2),
                new HeightTilesI(profile.Ne2 / 2),
                new HeightTilesI(profile.Se2 / 2),
                new HeightTilesI(profile.Sw2 / 2));
            for (int y = 0; y <= 4; y++)
            {
                for (int x = 0; x <= 4; x++)
                {
                    Tile2i tile = origin + new RelTile2i(x, y);
                    if (!terrainHeights.TryGetValue(tile, out float terrainHeight))
                        return false;
                    float targetHeight = GetDesignationTargetHeightAt(data, x, y)
                        .Value.ToFloat();
                    bool fulfilled = operation == AccessHandoffOperation.Mining
                        ? readinessFacts.IsMiningFulfilled(
                            tile, terrainHeight, targetHeight,
                            x == 4 || y == 4)
                        : readinessFacts.IsDumpingFulfilled(
                            tile, terrainHeight, targetHeight);
                    if (fulfilled)
                        fulfilledBitmap |= GetDesignationMask(x, y);
                }
            }
            return fulfilledBitmap != AllDesignationTilesMask
                && (fulfilledBitmap & ReadyPerimeterMask) != 0;
        }

        private static IReadOnlyList<Tile2i>? FindPostWorkGroundPathOutOfHandoffSpan(
            IReadOnlyList<AccessHandoffSpanCell> cells,
            Tile2i adjacentVOrigin,
            Tile2i start,
            HashSet<Tile2i> groundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByOrigin)
        {
            if (!IsExperimentalAccessGroundOrCleanupNode(
                    groundNodes, propCleanupByOrigin, start))
                return null;

            // This is a post-work route.  A sample inside the terminal span may
            // currently require the very mining/dumping operation that creates
            // the handoff surface; rejecting it here made an interior crest
            // impossible to use.  It still has to be a captured G node, so
            // projected main-body work and all ordinary pathability exclusions
            // remain blocked.

            var queue = new Queue<Tile2i>();
            var visited = new HashSet<Tile2i> { start };
            var parent = new Dictionary<Tile2i, Tile2i>();
            queue.Enqueue(start);
            RelTile2i[] directions =
            {
                new RelTile2i(-1, 0), new RelTile2i(1, 0),
                new RelTile2i(0, -1), new RelTile2i(0, 1),
            };
            while (queue.Count > 0)
            {
                Tile2i current = queue.Dequeue();
                for (int index = 0; index < directions.Length; index++)
                {
                    Tile2i next = current + directions[index];
                    bool insideSpan = cells.Any(cell => IsInsideVFootprint(next, cell.Origin));
                    bool insideAdjacent = IsInsideVFootprint(next, adjacentVOrigin);
                    if (!IsExperimentalAccessGroundOrCleanupNode(
                            groundNodes, propCleanupByOrigin, next))
                        continue;
                    if (!insideSpan && !insideAdjacent)
                    {
                        parent[next] = current;
                        var path = new List<Tile2i> { next };
                        Tile2i pathTile = next;
                        while (pathTile != start)
                        {
                            pathTile = parent[pathTile];
                            path.Add(pathTile);
                        }
                        path.Reverse();
                        return path;
                    }
                    if (insideAdjacent || !visited.Add(next))
                        continue;
                    parent[next] = current;
                    queue.Enqueue(next);
                }
            }
            return null;
        }

        internal static bool IsInteriorHandoffEdgeTile(
            int x,
            int y,
            int handoffEdge)
        {
            int offset = handoffEdge == 0 || handoffEdge == 1 ? y : x;
            return offset > 0 && offset < 4;
        }

        internal static bool IsClearanceValidHandoffLane(int offset, int vehicleClearance)
        {
            // V2 passes zero because its vehicle clearance is proved by the G
            // graph. Vanilla workability accepts every perimeter sample there;
            // excluding corners can hide the only continuous contact between
            // two adjacent V2 lanes. V1 retains its one-cell clearance rule.
            if (vehicleClearance <= 0)
                return offset >= 0 && offset <= 4;
            if (vehicleClearance > 4)
                return false;
            int sideMargin = Math.Min(2, Math.Max(0, (vehicleClearance - 1) / 2));
            return offset > 0 && offset < 4
                && offset >= sideMargin && offset < 4 - sideMargin;
        }

        private static bool IsSecondRankMiddleLane(int offset)
            => offset == 1 || offset == 2;

        private static bool IsV1PostWorkHandoffTilePathable(
            Tile2i origin,
            AccessHeightProfile profile,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            AccessHandoffOperation operation,
            Tile2i tile,
            HashSet<Tile2i> groundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByTile,
            HashSet<Tile2i> terrainPathableWithoutProps)
        {
            // The rank-two tile is within the terminal designation. Side-ray
            // fills never enter this overlay. Leveling produces a drivable
            // surface; mining may ignore props or use a genuine cut; dumping
            // needs normal (including removable-prop cleanup) pathability or
            // a genuine fill in this exact designation tile.
            if (operation == AccessHandoffOperation.Leveling)
                return true;
            if (operation == AccessHandoffOperation.Mining)
                return terrainPathableWithoutProps.Contains(tile)
                    || IsHandoffWorkTile(origin,
                        CreateDesignationData(origin, profile), terrainHeights,
                        operation, tile);
            if (operation == AccessHandoffOperation.Dumping)
            {
                if (IsExperimentalAccessGroundOrCleanupCenter(
                        groundNodes, propCleanupByTile, tile))
                    return true;
                if (!IsHandoffWorkTile(origin,
                        CreateDesignationData(origin, profile), terrainHeights,
                        operation, tile))
                    return false;
                if (!propCleanupByTile.TryGetValue(
                        tile, out AccessPropCleanupInfo cleanup))
                    return true;
                var checkedProps = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < cleanup.Samples.Count; index++)
                {
                    AccessPropSample sample = cleanup.Samples[index];
                    if (sample.IsDenseDebris
                        && checkedProps.Add(sample.CleanupObjectKey)
                        && !AccessSearchSnapshot.DoesDumpingBuryProp(
                            origin, profile, sample))
                        return false;
                }
                return true;
            }
            return false;
        }

        private static DesignationData CreateDesignationData(
            Tile2i origin,
            AccessHeightProfile profile)
            => new DesignationData(origin,
                new HeightTilesI(profile.Nw2 / 2),
                new HeightTilesI(profile.Ne2 / 2),
                new HeightTilesI(profile.Se2 / 2),
                new HeightTilesI(profile.Sw2 / 2));

        internal static void GetHandoffLaneCoordinates(
            int handoffEdge,
            int offset,
            out int edgeX,
            out int edgeY,
            out int insideX,
            out int insideY)
        {
            edgeX = handoffEdge == 0 ? 0 : handoffEdge == 1 ? 4 : offset;
            edgeY = handoffEdge == 2 ? 0 : handoffEdge == 3 ? 4 : offset;
            RelTile2i outward = GetHandoffOutwardDirection(handoffEdge);
            insideX = edgeX - (outward.X > 0 ? 1 : 0);
            insideY = edgeY - (outward.Y > 0 ? 1 : 0);
        }

        private static bool IsInsideVFootprint(Tile2i tile, Tile2i origin)
            => tile.X >= origin.X && tile.X < origin.X + 4
                && tile.Y >= origin.Y && tile.Y < origin.Y + 4;

        private static bool IsHandoffWorkTile(
            Tile2i origin,
            DesignationData data,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            AccessHandoffOperation operation,
            Tile2i tile)
        {
            int x = tile.X - origin.X;
            int y = tile.Y - origin.Y;
            if (x < 0 || x >= 4 || y < 0 || y >= 4)
                return false;
            float targetHeight = GetDesignationTargetHeightAt(data, x, y).Value.ToFloat();
            if (!terrainHeights.TryGetValue(tile, out float groundHeight))
                return false;
            const float epsilon = 0.0001f;
            return operation == AccessHandoffOperation.Mining
                ? targetHeight < groundHeight - epsilon
                : operation == AccessHandoffOperation.Dumping
                    ? targetHeight > groundHeight + epsilon
                    : Math.Abs(targetHeight - groundHeight) > epsilon;
        }

        internal static RelTile2i GetHandoffOutwardDirection(int handoffEdge)
            => handoffEdge == 0
                ? new RelTile2i(-1, 0)
                : handoffEdge == 1
                    ? new RelTile2i(1, 0)
                    : handoffEdge == 2
                        ? new RelTile2i(0, -1)
                        : new RelTile2i(0, 1);

        private static bool HasDenseDebrisAtHandoffOrigin(
            Tile2i origin,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo>?
                propCleanupByOrigin)
            => propCleanupByOrigin != null
                && propCleanupByOrigin.TryGetValue(
                    origin, out AccessPropCleanupInfo info)
                && info.HasDenseDebrisCleanup;

        private static bool TryGetV2DirectionalCornerCrestHandoff(
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i predecessorPosition,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            Func<Tile2i, bool> bridgeTilePathable,
            out int handoffEdge,
            out AccessHandoffOperation operation,
            out uint fulfilledBitmap,
            out string diagnostic)
        {
            fulfilledBitmap = 0;
            if (!TryGetConnectedAndHandoffCorners(
                    origin, predecessorPosition,
                    out _, out _, out _, out _, out handoffEdge))
            {
                operation = AccessHandoffOperation.None;
                diagnostic = "orientation=invalid";
                return false;
            }

            return TrySelectV2CornerCrestHandoff(
                origin, profile, origin, profile,
                handoffEdge, terrainHeights, bridgeTilePathable,
                out operation, out fulfilledBitmap, out diagnostic);
        }

        // V2 does not use vanilla's operation-specific fulfilled bitmap. A
        // leveling handoff requires a smooth, target-compatible G-facing edge
        // with at least one mask-pathable bridge tile. Mining and dumping use
        // the corner-crest crossing rule. The G graph and width-two pairing
        // subsequently prove the usable exit for non-leveling operations.
        internal static bool TrySelectV2CornerCrestHandoff(
            Tile2i incomingOrigin,
            AccessHeightProfile incomingProfile,
            Tile2i outgoingOrigin,
            AccessHeightProfile outgoingProfile,
            int handoffEdge,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            Func<Tile2i, bool> bridgeTilePathable,
            out AccessHandoffOperation operation,
            out uint fulfilledBitmap,
            out string diagnostic)
        {
            int[] incomingEdgeSigns = GetEdgeHeightSigns(
                incomingOrigin, incomingProfile, OppositeEdge(handoffEdge),
                terrainHeights, collectDeltas: false, out _);
            int[] outgoingEdgeSigns = GetEdgeHeightSigns(
                outgoingOrigin, outgoingProfile, handoffEdge,
                terrainHeights, collectDeltas: false, out _);
            int[] incomingCorners =
            {
                incomingEdgeSigns[0],
                incomingEdgeSigns[incomingEdgeSigns.Length - 1],
            };
            int[] outgoingCorners =
            {
                outgoingEdgeSigns[0],
                outgoingEdgeSigns[outgoingEdgeSigns.Length - 1],
            };
            diagnostic =
                "v2CornerCrest incoming=["
                + string.Join(",", incomingCorners)
                + "] outgoing=["
                + string.Join(",", outgoingCorners) + "]";

            uint smoothFaceMask = 0;
            bool smoothLeveling = IsLevelingHandoffFaceCompatible(
                outgoingOrigin, outgoingProfile,
                handoffEdge, terrainHeights);
            if (smoothLeveling)
            {
                for (int offset = 0;
                    offset < outgoingEdgeSigns.Length;
                    offset++)
                {
                    GetHandoffLaneCoordinates(
                        handoffEdge, offset,
                        out int x, out int y, out _, out _);
                    Tile2i bridge = outgoingOrigin + new RelTile2i(x, y);
                    if (bridgeTilePathable(bridge))
                        smoothFaceMask |= GetDesignationMask(x, y);
                }
            }

            if (!TrySelectV2CornerCrestOperation(
                    incomingCorners, outgoingCorners,
                    smoothFaceMask != 0, out operation))
            {
                fulfilledBitmap = 0;
                return false;
            }

            if (operation == AccessHandoffOperation.Leveling)
            {
                fulfilledBitmap = smoothFaceMask;
                diagnostic += " smoothLeveling=true";
            }
            else
                fulfilledBitmap = BuildHandoffEdgeMask(handoffEdge);
            return true;
        }

        // Leveling is preferred only when the complete G-facing terrain edge
        // is smooth, target-compatible, and contains a pathable bridge sample.
        // An isolated level sample on rough ground is merely the crossing
        // point of a mining or dumping crest; it must not turn the entire
        // terminal into a leveling handoff.
        internal static bool TrySelectV2CornerCrestOperation(
            IReadOnlyList<int> incomingCorners,
            IReadOnlyList<int> outgoingCorners,
            bool smoothLevelingAvailable,
            out AccessHandoffOperation operation)
        {
            if (smoothLevelingAvailable)
            {
                operation = AccessHandoffOperation.Leveling;
                return true;
            }

            bool mining = incomingCorners.All(sign => sign <= 0)
                && incomingCorners.Any(sign => sign < 0)
                && outgoingCorners.All(sign => sign >= 0);
            if (mining)
            {
                operation = AccessHandoffOperation.Mining;
                return true;
            }

            bool dumping = incomingCorners.All(sign => sign >= 0)
                && incomingCorners.Any(sign => sign > 0)
                && outgoingCorners.All(sign => sign <= 0);
            if (dumping)
            {
                operation = AccessHandoffOperation.Dumping;
                return true;
            }

            operation = AccessHandoffOperation.None;
            return false;
        }

        internal static bool TryGetDirectionalHandoff(
            Tile2i origin,
            AccessHeightProfile profile,
            Tile2i predecessorPosition,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            AccessDesignationReadinessFacts readinessFacts,
            int vehicleClearance,
            out int handoffEdge,
            out AccessHandoffOperation operation,
            out uint fulfilledBitmap,
            out string diagnostic)
        {
            fulfilledBitmap = 0;
            if (!TryGetConnectedAndHandoffCorners(
                    origin, predecessorPosition,
                    out int connectedA, out int connectedB,
                    out int handoffA, out int handoffB,
                    out handoffEdge))
            {
                operation = AccessHandoffOperation.None;
                diagnostic = "orientation=invalid";
                return false;
            }

            diagnostic = string.Empty;

            if (vehicleClearance > 0)
                return TrySelectCornerSeamHandoff(
                    origin, profile, handoffEdge, terrainHeights,
                    out operation, out fulfilledBitmap);

            int[] handoffSigns = GetEdgeHeightSigns(
                origin, profile, handoffEdge, terrainHeights,
                false, out _);
            if (handoffSigns.All(sign => sign == 0)
                && IsProfileExactTerrain(origin, profile, terrainHeights))
            {
                operation = AccessHandoffOperation.None;
                fulfilledBitmap = AllDesignationTilesMask;
                return true;
            }

            if (TrySelectHandoffOperationFromEdge(handoffSigns, out operation))
            {
                if (operation == AccessHandoffOperation.Mining)
                    return HasCapturedWorkableDesignation(
                        origin, profile, operation, terrainHeights, readinessFacts,
                        out fulfilledBitmap);
                if (operation == AccessHandoffOperation.Dumping)
                    return HasCapturedWorkableDesignation(
                        origin, profile, operation, terrainHeights, readinessFacts,
                        out fulfilledBitmap);
            }

            operation = AccessHandoffOperation.None;
            return false;
        }

        // Temporary V1 experiment: use the former seam invariant in place of
        // vanilla's prospective fulfilled bitmap. The incoming and outgoing
        // profile edges must be level, or lie on opposite sides of terrain.
        private static bool TrySelectCornerSeamHandoff(
            Tile2i origin,
            AccessHeightProfile profile,
            int handoffEdge,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            out AccessHandoffOperation operation,
            out uint fulfilledBitmap)
        {
            int[] incomingSigns = GetEdgeHeightSigns(
                origin, profile, OppositeEdge(handoffEdge), terrainHeights,
                collectDeltas: false, out _);
            int[] outgoingSigns = GetEdgeHeightSigns(
                origin, profile, handoffEdge, terrainHeights,
                collectDeltas: false, out _);

            // A level G-facing terrain edge has a legitimate leveling handoff
            // even when it is vertically offset from the candidate V face.
            // Leveling is also the appropriate prop-clearing operation.
            if (IsLevelingHandoffFaceCompatible(
                origin, profile, handoffEdge, terrainHeights))
            {
                operation = AccessHandoffOperation.Leveling;
                fulfilledBitmap = BuildHandoffEdgeMask(handoffEdge);
                return true;
            }

            bool mining = incomingSigns.All(sign => sign <= 0)
                && incomingSigns.Any(sign => sign < 0)
                && outgoingSigns.All(sign => sign >= 0);
            if (mining)
            {
                operation = AccessHandoffOperation.Mining;
                fulfilledBitmap = BuildHandoffEdgeMask(handoffEdge);
                return true;
            }

            bool dumping = incomingSigns.All(sign => sign >= 0)
                && incomingSigns.Any(sign => sign > 0)
                && outgoingSigns.All(sign => sign <= 0);
            if (dumping)
            {
                operation = AccessHandoffOperation.Dumping;
                fulfilledBitmap = BuildHandoffEdgeMask(handoffEdge);
                return true;
            }

            operation = AccessHandoffOperation.None;
            fulfilledBitmap = 0;
            return false;
        }

        private static uint BuildHandoffEdgeMask(int handoffEdge)
        {
            uint mask = 0;
            for (int offset = 0; offset <= 4; offset++)
            {
                GetHandoffLaneCoordinates(
                    handoffEdge, offset,
                    out int x, out int y, out _, out _);
                mask |= GetDesignationMask(x, y);
            }
            return mask;
        }

        private static bool IsProfileExactTerrain(
            Tile2i origin,
            AccessHeightProfile profile,
            IReadOnlyDictionary<Tile2i, float> terrainHeights)
        {
            for (int y = 0; y <= 4; y++)
                for (int x = 0; x <= 4; x++)
                {
                    Tile2i tile = origin + new RelTile2i(x, y);
                    if (!terrainHeights.TryGetValue(tile, out float groundHeight))
                        return false;
                    int groundHeight2 = ToHeight2(groundHeight);
                    if (profile.GetHeight2NumeratorAt(x, y)
                        != groundHeight2 * 16)
                        return false;
                }
            return true;
        }

        private static int[] GetEdgeHeightSigns(
            Tile2i origin,
            AccessHeightProfile profile,
            int edge,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            bool collectDeltas,
            out float[] deltas)
        {
            var data = new DesignationData(origin,
                new HeightTilesI(profile.Nw2 / 2),
                new HeightTilesI(profile.Ne2 / 2),
                new HeightTilesI(profile.Se2 / 2),
                new HeightTilesI(profile.Sw2 / 2));
            var signs = new int[5];
            deltas = collectDeltas ? new float[5] : Array.Empty<float>();
            for (int offset = 0; offset <= 4; offset++)
            {
                int x = edge == 0 ? 0 : edge == 1 ? 4 : offset;
                int y = edge == 2 ? 0 : edge == 3 ? 4 : offset;
                Tile2i tile = origin + new RelTile2i(x, y);
                float targetHeight = GetDesignationTargetHeightAt(data, x, y).Value.ToFloat();
                if (!terrainHeights.TryGetValue(tile, out float groundHeight))
                    continue;
                float delta = targetHeight - groundHeight;
                if (collectDeltas)
                    deltas[offset] = delta;
                signs[offset] = CompareHeightDeltaToGround(delta);
            }
            return signs;
        }

        private static float[] GetEdgeTerrainHeights(
            Tile2i origin,
            int edge,
            IReadOnlyDictionary<Tile2i, float> terrainHeights)
        {
            var heights = new float[5];
            for (int offset = 0; offset <= 4; offset++)
            {
                int x = edge == 0 ? 0 : edge == 1 ? 4 : offset;
                int y = edge == 2 ? 0 : edge == 3 ? 4 : offset;
                Tile2i tile = origin + new RelTile2i(x, y);
                heights[offset] = terrainHeights.TryGetValue(
                    tile, out float groundHeight)
                    ? groundHeight : 0f;
            }
            return heights;
        }

        private static bool IsLevelingHandoffFaceCompatible(
            Tile2i origin,
            AccessHeightProfile profile,
            int edge,
            IReadOnlyDictionary<Tile2i, float> terrainHeights)
        {
            float[] groundHeights = GetEdgeTerrainHeights(
                origin, edge, terrainHeights);
            if (!AccessPathSearch.IsSmoothLevelHandoffFace(groundHeights))
                return false;

            float groundLevel = groundHeights[0];
            var data = CreateDesignationData(origin, profile);
            for (int offset = 0; offset <= 4; offset++)
            {
                GetHandoffLaneCoordinates(
                    edge, offset,
                    out int x, out int y, out _, out _);
                float targetHeight = GetDesignationTargetHeightAt(
                    data, x, y).Value.ToFloat();
                if (!AccessPathSearch.IsLevelingHandoffHeightCompatible(
                        targetHeight, groundLevel))
                    return false;
            }
            return true;
        }

        private static int OppositeEdge(int edge)
            => edge == 0 ? 1 : edge == 1 ? 0 : edge == 2 ? 3 : 2;

        private static string FormatHeightDeltas(IEnumerable<float> deltas)
            => string.Join(",", deltas.Select(
                delta => delta.ToString("0.##", CultureInfo.InvariantCulture)));

        private static int CompareProfileHeightToGround(int profileHeight2, float groundHeight)
            => CompareHeightDeltaToGround(profileHeight2 * 0.5f - groundHeight);

        private static int CompareHeightDeltaToGround(float delta)
        {
            const float exactLevelEpsilon = 0.0001f;
            return Math.Abs(delta) <= exactLevelEpsilon ? 0 : Math.Sign(delta);
        }

        internal static bool TryGetConnectedAndHandoffCorners(
            Tile2i origin,
            Tile2i predecessorPosition,
            out int connectedA,
            out int connectedB,
            out int handoffA,
            out int handoffB,
            out int handoffEdge)
        {
            int dx = predecessorPosition.X - origin.X;
            int dy = predecessorPosition.Y - origin.Y;
            if (dx < 0 && predecessorPosition.X <= origin.X - 4
                && predecessorPosition.Y >= origin.Y && predecessorPosition.Y <= origin.Y + 4)
            {
                connectedA = 0; connectedB = 3; handoffA = 1; handoffB = 2; handoffEdge = 1;
                return true;
            }
            if (dx > 0 && predecessorPosition.X >= origin.X + 4
                && predecessorPosition.Y >= origin.Y && predecessorPosition.Y <= origin.Y + 4)
            {
                connectedA = 1; connectedB = 2; handoffA = 0; handoffB = 3; handoffEdge = 0;
                return true;
            }
            if (dy < 0 && predecessorPosition.Y <= origin.Y - 4
                && predecessorPosition.X >= origin.X && predecessorPosition.X <= origin.X + 4)
            {
                connectedA = 0; connectedB = 1; handoffA = 3; handoffB = 2; handoffEdge = 3;
                return true;
            }
            if (dy > 0 && predecessorPosition.Y >= origin.Y + 4
                && predecessorPosition.X >= origin.X && predecessorPosition.X <= origin.X + 4)
            {
                connectedA = 3; connectedB = 2; handoffA = 0; handoffB = 1; handoffEdge = 2;
                return true;
            }

            connectedA = connectedB = handoffA = handoffB = handoffEdge = -1;
            return false;
        }

        private static bool IsTileOnHandoffEdge(int x, int y, int handoffEdge)
        {
            return handoffEdge == 0 ? x == 0
                : handoffEdge == 1 ? x == 4
                : handoffEdge == 2 ? y == 0
                : handoffEdge == 3 && y == 4;
        }

        private static bool IsExperimentalAccessGroundOrCleanupNode(
            HashSet<Tile2i> groundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByOrigin,
            Tile2i tile)
        {
            if (groundNodes.Contains(tile))
                return true;
            return propCleanupByOrigin.TryGetValue(
                    GetDesignationOrigin(tile), out AccessPropCleanupInfo info)
                && info.IsEligible
                && (info.Samples.Count == 0 || info.Samples.Any(sample => sample.Tile == tile));
        }

        internal static bool IsExperimentalAccessGroundOrCleanupCenter(
            HashSet<Tile2i> groundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByTile,
            Tile2i center)
        {
            if (groundNodes.Contains(center))
                return true;
            return propCleanupByTile.TryGetValue(
                    center, out AccessPropCleanupInfo info)
                && info.IsEligible;
        }

        // A mining or leveling handoff may provisionally enter a removable
        // non-tree prop tile when generated-V cleanup can service it. Vanilla
        // terrain work does not remove that prop; materialization must submit
        // it to the prop-removal manager before the route is considered live.
        private static bool IsPostWorkHandoffGroundCenter(
            HashSet<Tile2i> groundNodes,
            IReadOnlyDictionary<Tile2i, AccessPropCleanupInfo> propCleanupByTile,
            Tile2i center,
            AccessHandoffOperation operation)
        {
            if (IsExperimentalAccessGroundOrCleanupCenter(
                    groundNodes, propCleanupByTile, center))
                return true;
            if (operation != AccessHandoffOperation.Mining
                && operation != AccessHandoffOperation.Leveling)
                return false;
            return propCleanupByTile.TryGetValue(
                    center, out AccessPropCleanupInfo info)
                && info.IsEligibleWithinGeneratedV;
        }

        internal static bool TrySelectHandoffOperationFromEdge(
            IReadOnlyList<int> handoffEdgeSigns,
            out AccessHandoffOperation operation)
        {
            if (handoffEdgeSigns.Count == 0)
            {
                operation = AccessHandoffOperation.None;
                return false;
            }

            bool allAtOrBelow = handoffEdgeSigns.All(sign => sign <= 0);
            bool anyBelow = handoffEdgeSigns.Any(sign => sign < 0);
            if (allAtOrBelow && anyBelow)
            {
                operation = AccessHandoffOperation.Mining;
                return true;
            }

            if (handoffEdgeSigns.All(sign => sign >= 0))
            {
                operation = AccessHandoffOperation.Dumping;
                return true;
            }

            operation = AccessHandoffOperation.None;
            return false;
        }

        private static uint GetDesignationMask(int x, int y)
            => (uint)(1 << (x + y * 5));

        private static HeightTilesF GetDesignationTargetHeightAt(
            DesignationData data,
            int x,
            int y)
        {
            HeightTilesF west = data.OriginTargetHeight.HeightTilesF.Lerp(
                data.PlusYTargetHeight.HeightTilesF, y, 4);
            HeightTilesF east = data.PlusXTargetHeight.HeightTilesF.Lerp(
                data.PlusXyTargetHeight.HeightTilesF, y, 4);
            return west.Lerp(east, x, 4);
        }

        private static int ToHeight2(float height)
            => (int)Math.Round(height * 2f);

        private static Tile2i GetDesignationOrigin(Tile2i tile)
            => new Tile2i(
                (int)Math.Floor(tile.X / 4.0) * 4,
                (int)Math.Floor(tile.Y / 4.0) * 4);

    }

}

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        private static long s_nextAccessSearchWorkerJobId;

        private static IReadOnlyDictionary<Tile2i, float>
            CaptureAccessHandoffTerrainHeights(
                TerrainManager terrMgr,
                params Tile2i[] origins)
        {
            var heights = new Dictionary<Tile2i, float>();
            foreach (Tile2i origin in origins)
                for (int y = 0; y <= 4; y++)
                    for (int x = 0; x <= 4; x++)
                    {
                        Tile2i tile = origin + new RelTile2i(x, y);
                        if (!heights.ContainsKey(tile))
                            heights[tile] = terrMgr.GetHeight(tile)
                                .Value.ToFloat();
                    }
            return heights;
        }

        private static EvaluatedAccessCandidate? EvaluateExperimentalAccessCandidate(
            AccessSearchResult result,
            AccessDesignationPlan? plan,
            Tile2i towerPosition,
            TerrainManager terrMgr)
        {
            if (!result.Success || plan == null || !plan.IsValid
                || (plan.Designations.Count == 0
                    && plan.CleanupOrigins.Count == 0))
                return null;

            var rampTiles = new List<RampTilePlan>(plan.Designations.Count);
            foreach (AccessPlannedDesignation item in plan.Designations)
            {
                if (((item.Profile.Nw2 | item.Profile.Ne2 | item.Profile.Se2 | item.Profile.Sw2) & 1) != 0)
                    return null;
                rampTiles.Add(new RampTilePlan(item.Origin,
                    item.Profile.Nw2 / 2,
                    item.Profile.Ne2 / 2,
                    item.Profile.Se2 / 2,
                    item.Profile.Sw2 / 2));
            }

            Tile2i terminal = plan.GroundNodeCount > 0
                ? plan.HandoffGround
                : result.V2Route != null
                    ? AccessPathSearch.GetV2CanonicalCenter(
                        result.V2Route.States[
                            result.V2Route.States.Count - 1])
                    : result.Path[result.Path.Count - 1].Position;
            int dx = towerPosition.X - terminal.X;
            int dy = towerPosition.Y - terminal.Y;
            return new EvaluatedAccessCandidate(
                terminal,
                isValid: true,
                isReachableNow: true,
                mouthDistance: dx * dx + dy * dy,
                materialMoved: CalculateUselessMaterialMoved(rampTiles, terrMgr),
                designationCount: plan.Designations.Count
                    + plan.CleanupOrigins.Count,
                stableOrder: int.MaxValue,
                sourceCandidate: new ExperimentalAccessCandidate(result, plan));
        }

        private static bool TryPlaceExperimentalAccessCandidate(
            AccessSearchSnapshot snapshot,
            TerrainDesignationProto rampProto,
            ExperimentalAccessCandidate candidate,
            IAreaManagingTower tower,
            List<Tile2i>? placedRampOrigins,
            HashSet<Tile2i>? reservedRampTiles,
            out Tile2i topRowTile,
            out string failureReason,
            HashSet<Tile2i>? excludedPlacementOrigins = null)
        {
            topRowTile = default;
            failureReason = string.Empty;
            ClearLastExperimentalCleanupMaterialization();
            if (s_desigManager == null)
            {
                failureReason = "DesignationManagerUnavailable";
                return false;
            }

            AccessDesignationPlan placementPlan = candidate.Plan;
            if (!placementPlan.IsValid
                || (placementPlan.Designations.Count == 0
                    && placementPlan.CleanupOrigins.Count == 0))
            {
                failureReason = placementPlan.IsValid
                    ? "EmptyPlan" : placementPlan.FailureReason;
                return false;
            }
            if (excludedPlacementOrigins != null && placementPlan.Designations.Any(item => excludedPlacementOrigins.Contains(item.Origin)))
            {
                failureReason = "PlayerClearedSupportOrigin";
                return false;
            }

            Tile2i terminalOrigin = default;
            bool hasGeneratedTerminal = TryGetGeneratedTerminal(
                candidate.SearchResult, out terminalOrigin);
            Dictionary<Tile2i, AccessHandoffOperation> generatedHandoffOperations =
                placementPlan.HandoffOperationsByOrigin.ToDictionary(
                    pair => pair.Key, pair => pair.Value);
            var plannedPlacements = new Dictionary<Tile2i, PlannedExperimentalDesignation>();
            foreach (AccessPlannedDesignation item in placementPlan.Designations)
            {
                if (((item.Profile.Nw2 | item.Profile.Ne2 | item.Profile.Se2
                        | item.Profile.Sw2) & 1) != 0)
                {
                    failureReason = "HalfLevelCorner";
                    return false;
                }
                TerrainDesignationProto itemProto = rampProto;
                AccessHandoffOperation operation = AccessHandoffOperation.None;
                if (generatedHandoffOperations.TryGetValue(item.Origin,
                        out AccessHandoffOperation mappedOperation))
                    operation = mappedOperation;
                else if (hasGeneratedTerminal && item.Origin == terminalOrigin)
                    operation = placementPlan.HandoffOperation;
                if (operation != AccessHandoffOperation.None)
                {
                    TerrainDesignationProto? terminalProto = operation == AccessHandoffOperation.Mining
                        ? s_miningProto
                        : operation == AccessHandoffOperation.Dumping
                            ? s_dumpingProto
                            : operation == AccessHandoffOperation.Leveling
                                ? s_levelingProto
                                : null;
                    if (terminalProto == null)
                    {
                        failureReason = "MissingHandoffOperationProto";
                        return false;
                    }
                    itemProto = terminalProto;
                }
                var data = new DesignationData(item.Origin,
                    new HeightTilesI(item.Profile.Nw2 / 2),
                    new HeightTilesI(item.Profile.Ne2 / 2),
                    new HeightTilesI(item.Profile.Se2 / 2),
                    new HeightTilesI(item.Profile.Sw2 / 2));
                plannedPlacements[item.Origin] =
                    new PlannedExperimentalDesignation(data, itemProto);
            }

            var placedCleanupRequests = new List<ATDPropRemovalRequestHandle>();
            var placedNow = new List<PlacedExperimentalDesignation>(
                placementPlan.Designations.Count);
            var preplacedCleanupOrigins = new HashSet<Tile2i>();
            if (!TryPlaceDenseDebrisCleanupDesignations(
                    placementPlan.CleanupOrigins,
                    plannedPlacements,
                    snapshot,
                    candidate.SearchResult,
                    tower,
                    reservedRampTiles,
                    placedCleanupRequests,
                    placedNow,
                    preplacedCleanupOrigins,
                    out failureReason))
            {
                RollBackPropRemovalRequests(placedCleanupRequests, reservedRampTiles);
                RollBackExperimentalDesignations(placedNow, tower, reservedRampTiles);
                return false;
            }

            var selectedCleanupTrees = new List<TreeId>();
            if (!TryMaterializeTreeCleanup(placementPlan.CleanupOrigins, selectedCleanupTrees, out failureReason))
            {
                RollBackTreeCleanupSelections(selectedCleanupTrees);
                RollBackPropRemovalRequests(placedCleanupRequests, reservedRampTiles);
                RollBackExperimentalDesignations(placedNow, tower, reservedRampTiles);
                return false;
            }
            if (AccessHarvestDisruptedTrees
                && !TryMaterializeDisruptedTreeHarvests(
                    snapshot, candidate.SearchResult, selectedCleanupTrees, out failureReason))
            {
                RollBackTreeCleanupSelections(selectedCleanupTrees);
                RollBackPropRemovalRequests(placedCleanupRequests, reservedRampTiles);
                RollBackExperimentalDesignations(placedNow, tower, reservedRampTiles);
                return false;
            }
            int placementIndex = -1;
            foreach (AccessPlannedDesignation item in placementPlan.Designations)
            {
                placementIndex++;
                if (preplacedCleanupOrigins.Contains(item.Origin))
                    continue;
                Option<TerrainDesignation> existingDesignation =
                    s_desigManager.GetDesignationAt(item.Origin);
                if (existingDesignation.HasValue)
                {
                    failureReason = "DesignationAppeared";
                    TerrainDesignation existing = existingDesignation.Value;
                    LogExperimentalAccessDebug(
                        $"[ATD Access Placement Collision] " +
                        $"index={placementIndex}/{placementPlan.Designations.Count} " +
                        $"origin=({item.Origin.X},{item.Origin.Y}) mode={item.Mode} " +
                        $"profile=[{item.Profile.Nw2},{item.Profile.Ne2},{item.Profile.Se2},{item.Profile.Sw2}] " +
                        $"existingProto={existing.Prototype.Id.Value} fulfilled={existing.IsFulfilled} " +
                        $"snapshotFixed={snapshot.TryGetFixedProfile(item.Origin, out _)} " +
                        $"registeredAccessway={IsRegisteredGeneratedAccesswayOrigin(tower, item.Origin)} " +
                        $"reserved={reservedRampTiles?.Contains(item.Origin) == true} " +
                        $"cleanupOrigin={placementPlan.CleanupOrigins.Any(cleanup => cleanup.Origin == item.Origin)}");
                    RollBackTreeCleanupSelections(selectedCleanupTrees);
                    RollBackPropRemovalRequests(placedCleanupRequests, reservedRampTiles);
                    RollBackExperimentalDesignations(placedNow, tower, reservedRampTiles);
                    return false;
                }

                PlannedExperimentalDesignation planned = plannedPlacements[item.Origin];
                if (!s_desigManager.AddOrReplaceDesignation(planned.Proto, planned.Data))
                {
                    failureReason = "PlacementFailed";
                    RollBackTreeCleanupSelections(selectedCleanupTrees);
                    RollBackPropRemovalRequests(placedCleanupRequests, reservedRampTiles);
                    RollBackExperimentalDesignations(placedNow, tower, reservedRampTiles);
                    return false;
                }

                RegisterGeneratedDesignationOrigin(tower, item.Origin);
                placedNow.Add(new PlacedExperimentalDesignation(item.Origin, planned.Proto));
                s_designationOriginsInArea.Add(item.Origin);
                reservedRampTiles?.Add(item.Origin);
                if (planned.Proto != rampProto)
                    LogExperimentalAccessDebug(
                        $"[ATD Access Terminal] origin={item.Origin} proto={planned.Proto.Id.Value}");
            }

            placedRampOrigins?.AddRange(placedNow.Select(item => item.Origin));
            topRowTile = placementPlan.Designations.Count > 0
                ? placementPlan.Designations[placementPlan.Designations.Count - 1].Origin
                : placementPlan.HandoffGround;
            LastExperimentalAccessPlan = placementPlan;
            s_lastExperimentalPropRemovalRequests.AddRange(placedCleanupRequests);
            foreach (ATDPropRemovalRequestHandle request in placedCleanupRequests)
                TrackAccesswayPropRemovalRequest(tower, request);
            s_lastExperimentalCleanupTreeSelections.AddRange(selectedCleanupTrees);
            RegisterGeneratedHarvestTreePositions(tower, selectedCleanupTrees);
            return true;
        }

        private static bool ValidatePlacedV2Provider(
            AccessSearchResult result,
            AccessDesignationPlan plan,
            TerrainDesignationProto accesswayProto,
            TerrainManager terrMgr,
            out string reason)
        {
            reason = string.Empty;
            if (result.V2Route == null
                || result.V2Route.States.Count == 0
                || s_desigManager == null)
            {
                reason = "MissingRouteOrManager";
                return false;
            }
            if (result.V2Route.Handoff != null
                && plan.GroundNodeCount == 0)
            {
                reason = "MissingGroundHandoff";
                return false;
            }

            foreach (AccessPlannedDesignation item in plan.Designations)
            {
                Option<TerrainDesignation> placed =
                    s_desigManager.GetDesignationAt(item.Origin);
                if (!placed.HasValue)
                {
                    reason = $"MissingDesignation@{item.Origin}";
                    return false;
                }
                TerrainDesignationProto expected = accesswayProto;
                if (plan.HandoffOperationsByOrigin.TryGetValue(
                        item.Origin, out AccessHandoffOperation operation))
                {
                    expected = operation == AccessHandoffOperation.Mining
                        ? s_miningProto ?? accesswayProto
                        : operation == AccessHandoffOperation.Dumping
                            ? s_dumpingProto ?? accesswayProto
                            : operation == AccessHandoffOperation.Leveling
                                ? s_levelingProto ?? accesswayProto
                                : accesswayProto;
                }
                if (placed.Value.Prototype != expected)
                {
                    reason = $"ProtoMismatch@{item.Origin}";
                    return false;
                }
                int nw = GetDesignationTargetHeightRounded(
                    placed.Value, 0, 0) * 2;
                int ne = GetDesignationTargetHeightRounded(
                    placed.Value, 4, 0) * 2;
                int se = GetDesignationTargetHeightRounded(
                    placed.Value, 4, 4) * 2;
                int sw = GetDesignationTargetHeightRounded(
                    placed.Value, 0, 4) * 2;
                if (nw != item.Profile.Nw2
                    || ne != item.Profile.Ne2
                    || se != item.Profile.Se2
                    || sw != item.Profile.Sw2)
                {
                    reason = $"ProfileMismatch@{item.Origin}";
                    return false;
                }
            }

            var placedHandoffs = new List<(
                AccessV2HandoffCandidate Handoff,
                bool IsGroundToV,
                AccessV2BandState State)>();
            if (result.V2Route.RouteSteps.Count > 0)
            {
                for (int stepIndex = 0;
                    stepIndex < result.V2Route.RouteSteps.Count;
                    stepIndex++)
                {
                    AccessV2RouteStep step =
                        result.V2Route.RouteSteps[stepIndex];
                    if (step.Handoff == null)
                        continue;
                    bool isGroundToV = stepIndex > 0
                        && result.V2Route.RouteSteps[stepIndex - 1].IsGround
                        && !step.IsGround;
                    placedHandoffs.Add(
                        (step.Handoff, isGroundToV, step.State));
                }
            }
            else if (result.V2Route.Handoff != null)
            {
                placedHandoffs.Add((
                    result.V2Route.Handoff,
                    false,
                    result.V2Route.States[
                        result.V2Route.States.Count - 1]));
            }
            for (int index = 0; index < placedHandoffs.Count; index++)
            {
                AccessV2HandoffCandidate handoff =
                    placedHandoffs[index].Handoff;
                if (placedHandoffs[index].IsGroundToV)
                {
                    if (!AccessV2Handoffs.TryValidatePlacedGroundToVBridge(
                        placedHandoffs[index].State,
                        handoff,
                        result.V2Route.VehicleWidth,
                        (Tile2i tile, out float height) =>
                            TryGetLiveGroundToVPostWorkHeight(
                                placedHandoffs[index].State,
                                handoff.Lane0Operation,
                                tile,
                                out height),
                        _ => false,
                        out string bridgeReason))
                    {
                        reason = "LiveGroundToVBridgeMismatch:"
                            + bridgeReason;
                        return false;
                    }
                    continue;
                }
                if (handoff.IsQuickPath
                    && handoff.SpanLength == 1
                    && handoff.Lane0Operation
                        == AccessHandoffOperation.Leveling
                    && handoff.Lane1Operation
                        == AccessHandoffOperation.Leveling
                    && handoff.CleanupKeys.Count == 0)
                    continue;
                if (handoff.IsBoundedTerminal
                    && (handoff.Lane0Operation
                            != handoff.Lane1Operation
                        || (handoff.Lane0Operation
                                != AccessHandoffOperation.Mining
                            && handoff.Lane0Operation
                                != AccessHandoffOperation.Dumping)))
                {
                    reason = "LiveBoundedTerminalOperationMismatch:"
                        + handoff.Lane0Operation + "/"
                        + handoff.Lane1Operation;
                    return false;
                }
                if (!ValidateLiveLane(
                        handoff.Lane0TerminalOrigins,
                        handoff.Lane0Operation,
                        handoff.Lane0Contact,
                        handoff.GroundEntryCenters,
                        handoff.ExitDirection,
                        lane: 0,
                        requiresCrest: AccessPlacementAcceptancePolicy
                            .RequiresIndependentLaneCornerCrest(
                                handoff.IsBoundedTerminal,
                                placedHandoffs[index].IsGroundToV,
                                handoff.Lane0RequiresCrest),
                        out string laneReason)
                    || !ValidateLiveLane(
                        handoff.Lane1TerminalOrigins,
                        handoff.Lane1Operation,
                        handoff.Lane1Contact,
                        handoff.GroundEntryCenters,
                        handoff.ExitDirection,
                        lane: 1,
                        requiresCrest: AccessPlacementAcceptancePolicy
                            .RequiresIndependentLaneCornerCrest(
                                handoff.IsBoundedTerminal,
                                placedHandoffs[index].IsGroundToV,
                                handoff.Lane1RequiresCrest),
                        out laneReason))
                {
                    reason = laneReason;
                    return false;
                }
            }

            reason = "ValidatedProfilesAndMegaSeam";
            return true;

            bool ValidateLiveLane(
                IReadOnlyList<Tile2i> terminalOrigins,
                AccessHandoffOperation operation,
                Tile2i contact,
                IReadOnlyList<Tile2i> groundEntries,
                Tile2i exitDirection,
                int lane,
                bool requiresCrest,
                out string laneReason)
            {
                laneReason = string.Empty;
                if (terminalOrigins.Count == 0)
                {
                    laneReason = $"MissingHandoffLaneOrigin:{lane}";
                    return false;
                }

                Tile2i terminalOrigin = terminalOrigins[terminalOrigins.Count - 1];
                Tile2i incomingOrigin = terminalOrigins[0];
                if (!TryGetV2RouteProfile(
                        result.V2Route!, incomingOrigin,
                        out AccessHeightProfile incomingProfile)
                    || !TryGetV2RouteProfile(
                        result.V2Route, terminalOrigin,
                        out AccessHeightProfile terminalProfile)
                    || !AccessHandoffEvaluator.TryGetConnectedAndHandoffCorners(
                        terminalOrigin,
                        new Tile2i(
                            terminalOrigin.X - exitDirection.X,
                            terminalOrigin.Y - exitDirection.Y),
                        out _, out _, out _, out _, out int handoffEdge))
                {
                    laneReason =
                        $"LiveHandoffCornerCrestMismatch:{operation}:lane={lane}" +
                        $"@{incomingOrigin}..{terminalOrigin}";
                    return false;
                }

                bool levelingCompanion =
                    operation == AccessHandoffOperation.Leveling
                    && !groundEntries.Contains(contact);
                if (requiresCrest && !levelingCompanion)
                {
                    bool selected =
                        AccessHandoffEvaluator.TrySelectV2CornerCrestHandoff(
                            incomingOrigin, incomingProfile,
                            terminalOrigin, terminalProfile,
                            handoffEdge,
                            CaptureAccessHandoffTerrainHeights(
                                terrMgr, incomingOrigin, terminalOrigin),
                            tile => AccessPlacementAcceptancePolicy
                                .AllowsSmoothLevelingReclassification(operation)
                                && tile == contact,
                            out AccessHandoffOperation selectedOperation,
                            out _, out string crestDiagnostic);
                    if (!selected || selectedOperation != operation)
                    {
                        laneReason =
                            $"LiveHandoffCornerCrestMismatch:{operation}:lane={lane}" +
                            $"@{incomingOrigin}..{terminalOrigin}" +
                            $":selected={(selected ? selectedOperation.ToString() : "none")}" +
                            $":{crestDiagnostic}";
                        return false;
                    }
                }

                var plannedTerrainOrigins = new HashSet<Tile2i>(
                    plan.Designations.Select(item => item.Origin));
                for (int originIndex = 0;
                    originIndex < terminalOrigins.Count;
                    originIndex++)
                {
                    Tile2i origin = terminalOrigins[originIndex];
                    if (!plannedTerrainOrigins.Contains(origin))
                        continue;
                    Option<TerrainDesignation> placed =
                        s_desigManager!.GetDesignationAt(origin);
                    if (!placed.HasValue)
                    {
                        laneReason =
                            $"MissingHandoffLaneDesignation:{lane}@{origin}";
                        return false;
                    }

                    bool ready = operation == AccessHandoffOperation.Mining
                        ? placed.Value.IsReadyToMineNonAmphibious()
                        : operation == AccessHandoffOperation.Dumping
                            ? placed.Value.IsReadyToDumpNonAmphibious()
                            : operation == AccessHandoffOperation.Leveling
                                && (placed.Value.IsReadyToMineNonAmphibious()
                                    || placed.Value.IsReadyToDumpNonAmphibious());
                    if (!ready)
                    {
                        laneReason =
                            $"LiveHandoffNotReady:{operation}:lane={lane}@{origin}";
                        return false;
                    }
                }

                int relativeX = contact.X - terminalOrigin.X;
                int relativeY = contact.Y - terminalOrigin.Y;
                bool onSelectedEdge = relativeX >= 0 && relativeX <= 4
                    && relativeY >= 0 && relativeY <= 4
                    && (exitDirection.X < 0 ? relativeX == 0
                        : exitDirection.X > 0 ? relativeX == 4
                        : exitDirection.Y < 0 ? relativeY == 0
                        : exitDirection.Y > 0 && relativeY == 4);
                if (!onSelectedEdge)
                {
                    laneReason =
                        $"LiveHandoffContactWrongEdge:{operation}:lane={lane}" +
                        $"@{terminalOrigin}:contact={contact}" +
                        $":exit={exitDirection}";
                    return false;
                }
                return true;
            }

            bool TryGetLiveGroundToVPostWorkHeight(
                AccessV2BandState state,
                AccessHandoffOperation operation,
                Tile2i tile,
                out float height)
            {
                float natural =
                    terrMgr.GetHeight(tile).Value.ToFloat();
                return AccessV2Handoffs
                    .TryResolvePlacedGroundToVPostWorkHeight(
                        state,
                        operation,
                        tile,
                        natural,
                        TryGetProjectedDesignationHeight,
                        out height);
            }

            float? TryGetProjectedDesignationHeight(Tile2i tile)
            {
                int baseX = (int)Math.Floor(tile.X / 4.0) * 4;
                int baseY = (int)Math.Floor(tile.Y / 4.0) * 4;
                int minX = tile.X == baseX ? baseX - 4 : baseX;
                int minY = tile.Y == baseY ? baseY - 4 : baseY;
                float? resolved = null;
                for (int originX = minX;
                    originX <= baseX;
                    originX += 4)
                {
                    for (int originY = minY;
                        originY <= baseY;
                        originY += 4)
                    {
                        var origin = new Tile2i(originX, originY);
                        Option<TerrainDesignation> designation =
                            s_desigManager!.GetDesignationAt(origin);
                        if (!designation.HasValue
                            || !IsTerrainWorkDesignationProto(
                                designation.Value.Prototype))
                            continue;
                        float candidate = GetDesignationTargetHeightAt(
                                designation.Value.Data,
                                tile.X - originX,
                                tile.Y - originY)
                            .Value.ToFloat();
                        if (resolved.HasValue
                            && Math.Abs(resolved.Value - candidate) > 0.0001f)
                            return null;
                        resolved = candidate;
                    }
                }
                return resolved;
            }
        }

        private static bool TryGetV2RouteProfile(
            AccessV2RouteData route,
            Tile2i origin,
            out AccessHeightProfile profile)
        {
            if (route.GeneratedProfiles.TryGetValue(origin, out profile))
                return true;
            for (int stateIndex = 0;
                stateIndex < route.States.Count;
                stateIndex++)
            {
                AccessV2BandState state = route.States[stateIndex];
                for (int lane = 0; lane < 2; lane++)
                    if (state.GetLaneOrigin(lane) == origin)
                    {
                        profile = state.GetLane(lane).Profile;
                        return true;
                    }
            }
            profile = default;
            return false;
        }

        private static bool TryPlaceDenseDebrisCleanupDesignations(
            IReadOnlyList<AccessPropCleanupInfo> cleanupOrigins,
            IReadOnlyDictionary<Tile2i, PlannedExperimentalDesignation> plannedPlacements,
            AccessSearchSnapshot snapshot,
            AccessSearchResult searchResult,
            IAreaManagingTower tower,
            HashSet<Tile2i>? reservedRampTiles,
            List<ATDPropRemovalRequestHandle> placedCleanupRequests,
            List<PlacedExperimentalDesignation> placedTerrainDesignations,
            ISet<Tile2i> preplacedCleanupOrigins,
            out string failureReason)
        {
            failureReason = string.Empty;
            if (cleanupOrigins.Count == 0)
                return true;

            int denseCleanupOrigins = cleanupOrigins.Count(info => info.HasDenseDebrisCleanup);
            if (denseCleanupOrigins == 0)
                return true;
            if (s_desigManager == null || PropRemovalManager == null)
            {
                LogExperimentalAccessDebug(
                    "[ATD Access Cleanup] automatic debris removal unavailable " +
                    "accesswayRetained=true manualRemovalRequired=true");
                return true;
            }
            var cleanupOriginsByProp =
                new Dictionary<TerrainPropId, HashSet<Tile2i>>();
            var cleanupSampleByProp =
                new Dictionary<TerrainPropId, AccessPropSample>();
            foreach (AccessPropCleanupInfo cleanup in cleanupOrigins)
            {
                if (!cleanup.HasDenseDebrisCleanup)
                    continue;
                foreach (AccessPropSample sample in cleanup.Samples)
                {
                    if (!sample.IsDenseDebris)
                        continue;
                    if (!sample.DenseDebrisPropId.HasValue)
                    {
                        LogExperimentalAccessDebug(
                            "[ATD Access Cleanup] debris identity unavailable " +
                            "accesswayRetained=true manualRemovalRequired=true");
                        continue;
                    }
                    TerrainPropId propId = sample.DenseDebrisPropId.Value;
                    cleanupSampleByProp[propId] = sample;
                    if (!cleanupOriginsByProp.TryGetValue(
                            propId,
                            out HashSet<Tile2i> approvedOrigins))
                    {
                        approvedOrigins = new HashSet<Tile2i>();
                        cleanupOriginsByProp.Add(propId, approvedOrigins);
                    }
                    approvedOrigins.UnionWith(
                        sample.EligibleCleanupOrigins);
                }
            }

            var placedCleanupOrigins = new HashSet<Tile2i>();
            var plannedTerrainWorkOrigins = new HashSet<Tile2i>(
                plannedPlacements.Keys);
            var terrainWork = plannedPlacements.Values.Select(planned =>
                new AccessPropPlannedTerrainWork(planned.Data,
                    planned.Proto == s_miningProto ? AccessHandoffOperation.Mining
                        : planned.Proto == s_dumpingProto ? AccessHandoffOperation.Dumping
                        : planned.Proto == s_levelingProto ? AccessHandoffOperation.Leveling
                        : AccessHandoffOperation.None)).ToArray();
            var projectedWork = new Dictionary<Tile2i, AccessProjectedTerrainEffect>();
            AccessPathSearch.BuildFinalGeneratedDisturbedTiles(
                snapshot, searchResult, projectedWork: projectedWork);
            int preplacedTerrainWork = 0;
            int buriedProps = 0;
            int handledByDefaultOperation = 0;
            foreach (KeyValuePair<TerrainPropId, HashSet<Tile2i>> pair
                in cleanupOriginsByProp)
            {
                if (!cleanupSampleByProp.TryGetValue(
                        pair.Key, out AccessPropSample sample)
                    || s_terrainPropsManager == null
                    || !s_terrainPropsManager.TerrainProps.TryGetValue(
                        pair.Key, out TerrainPropData liveProp))
                    continue;
                float currentCover = s_desigManager.TerrainManager
                    .GetHeight(liveProp.Position).Value.ToFloat()
                    - liveProp.PlacedAtHeight.Value.ToFloat();
                float burialThreshold = liveProp.Proto.DespawnBuriedThreshold
                    .ScaledBy(liveProp.Scale).Value.ToFloat();
                if (currentCover > burialThreshold + 0.0001f)
                {
                    buriedProps++;
                    continue;
                }
                Tile2i propOrigin = TerrainDesignation.GetOrigin(
                    liveProp.Position.Tile2i);
                var liveSample = new AccessPropSample(sample.Tile, false, true, true,
                    dumpBurialProbeTile: liveProp.Position.Tile2i,
                    dumpBurialProbeOffsetX: liveProp.PositionWithinTile.X.ToFloat(),
                    dumpBurialProbeOffsetY: liveProp.PositionWithinTile.Y.ToFloat(),
                    placedHeight: liveProp.PlacedAtHeight.Value.ToFloat(),
                    dumpBurialThreshold: burialThreshold);

                QuickRemoveDebrisPolicy policy =
                    AccessQuickRemoveDebrisPolicy;
                if (!AccessPropTerrainRemoval.TryGetRemovalStrategy(
                        policy, liveSample,
                        liveProp.PlacementHeightOffset.Value.ToFloat(),
                        terrainWork,
                        tile => projectedWork.TryGetValue(tile, out AccessProjectedTerrainEffect effect)
                            ? effect : default,
                        out bool quickRemove))
                {
                    handledByDefaultOperation++;
                    continue;
                }
                Tile2i origin;
                if (quickRemove)
                {
                    // Quick remove operates on the prop itself. It does not
                    // require a free terrain-designation origin; the origin is
                    // only a stable request/preview anchor.
                    origin = propOrigin;
                }
                else if (!TrySelectDenseDebrisCleanupOrigin(
                        tower,
                        snapshot.GlobalOrigins,
                        pair.Value,
                        plannedTerrainWorkOrigins,
                        placedCleanupOrigins,
                        reservedRampTiles,
                        propOrigin,
                        out origin))
                {
                    // Cleanup assistance is not route feasibility. With Quick
                    // remove disabled, retain the accessway and let the player
                    // remove this intrinsically removable prop.
                    LogExperimentalAccessDebug(
                        $"[ATD Access Cleanup] prop={pair.Key} " +
                        "automaticOrigin=none accesswayRetained=true " +
                        "manualRemovalRequired=true");
                    continue;
                }
                bool firstRequestAtOrigin = placedCleanupOrigins.Add(origin);
                bool hasPlannedWork = plannedPlacements.TryGetValue(
                    origin, out PlannedExperimentalDesignation planned);
                if (ATDPropRemovalLifecyclePolicy.ShouldPreplacePlannedWork(
                        quickRemove, firstRequestAtOrigin, hasPlannedWork))
                {
                    if (s_desigManager.GetDesignationAt(origin).HasValue
                        || !s_desigManager.AddOrReplaceDesignation(
                            planned.Proto, planned.Data))
                    {
                        failureReason = "CleanupOriginalPlacementFailed";
                        return false;
                    }
                    RegisterGeneratedDesignationOrigin(tower, origin);
                    placedTerrainDesignations.Add(
                        new PlacedExperimentalDesignation(origin, planned.Proto));
                    preplacedCleanupOrigins.Add(origin);
                    s_designationOriginsInArea.Add(origin);
                    reservedRampTiles?.Add(origin);
                    preplacedTerrainWork++;
                }
                ATDPropRemovalRequestHandle request = PropRemovalManager.RequestRemoval(
                    pair.Key, origin,
                    $"accessway:{origin.X},{origin.Y}",
                    quickRemove, tower.Id);
                if (request.IsCompleted
                    && request.Result.Outcome != ATDPropRemovalOutcome.Removed
                    && request.Result.Outcome != ATDPropRemovalOutcome.AlreadyAbsent)
                {
                    // Prop cleanup is assistance, not a placement prerequisite.
                    // If the manager cannot perform the requested quick removal
                    // or landscaping, retain the accessway so the player can
                    // remove the prop manually.
                    LogExperimentalAccessDebug(
                        $"[ATD Access Cleanup] request={request.RequestId} " +
                        $"origin={request.Origin} outcome={request.Result.Outcome} " +
                        "accesswayRetained=true manualRemovalRequired=true");
                }
                if (request.IsCompleted
                    && request.Result.Outcome == ATDPropRemovalOutcome.AlreadyAbsent)
                    continue;

                request.OnCompleted(result =>
                {
                    if (result.Outcome == ATDPropRemovalOutcome.Removed
                        && !result.OriginalDesignationRestored)
                        return;
                    if (plannedPlacements.ContainsKey(request.Origin))
                    {
                        if (result.Outcome != ATDPropRemovalOutcome.Removed
                            && result.Outcome != ATDPropRemovalOutcome.AlreadyAbsent)
                            LogExperimentalAccessDebug(
                                $"[ATD Access Cleanup] request={result.RequestId} " +
                                $"origin={result.Origin} outcome={result.Outcome} " +
                                "accesswayRetained=true manualRemovalRequired=true");
                        return;
                    }
                    s_designationOriginsInArea.Remove(request.Origin);
                    reservedRampTiles?.Remove(request.Origin);
                });
                placedCleanupRequests.Add(request);
                s_designationOriginsInArea.Add(origin);
                reservedRampTiles?.Add(origin);
            }

            LogExperimentalAccessDebug(
                $"[ATD Access Cleanup] dense debris materialization origins={denseCleanupOrigins} " +
                $"props={cleanupOriginsByProp.Count} " +
                $"requests={placedCleanupRequests.Count} " +
                $"buried={buriedProps} defaultHandled={handledByDefaultOperation} " +
                $"preplacedTerrainWork={preplacedTerrainWork}");
            return true;
        }

        private static bool TrySelectDenseDebrisCleanupOrigin(
            IAreaManagingTower tower,
            AccessTileCoverage? globalOrigins,
            IEnumerable<Tile2i> approvedOrigins,
            ISet<Tile2i> plannedTerrainWorkOrigins,
            ISet<Tile2i> placedCleanupOrigins,
            ISet<Tile2i>? reservedRampTiles,
            Tile2i preferredPropOrigin,
            out Tile2i origin)
        {
            origin = default;
            foreach (Tile2i candidate in approvedOrigins
                .OrderBy(item => plannedTerrainWorkOrigins.Contains(item)
                    && item == preferredPropOrigin ? 0
                    : plannedTerrainWorkOrigins.Contains(item) ? 1
                    : item == preferredPropOrigin ? 2 : 3)
                .ThenBy(item => item.X)
                .ThenBy(item => item.Y))
            {
                if (!(globalOrigins?.Contains(candidate) ?? (IsOriginInsideTower(tower, candidate)
                        && IsDesignatableTileFullyInsideArea(tower.Area, candidate)))
                    || DoesOriginOverlapBuilding(candidate))
                    continue;
                if (placedCleanupOrigins.Contains(candidate))
                {
                    origin = candidate;
                    return true;
                }
                if (plannedTerrainWorkOrigins.Contains(candidate))
                {
                    origin = candidate;
                    return true;
                }
                if (reservedRampTiles?.Contains(candidate) == true
                    || s_desigManager?.GetDesignationAt(candidate).HasValue == true)
                    continue;
                origin = candidate;
                return true;
            }
            return false;
        }

        private static bool TryMaterializeTreeCleanup(
            IReadOnlyList<AccessPropCleanupInfo> cleanupOrigins,
            List<TreeId> selectedTrees,
            out string failureReason)
        {
            failureReason = string.Empty;
            if (cleanupOrigins.Count == 0)
                return true;

            int treeCleanupOrigins = cleanupOrigins.Count(info => info.HasTreeCleanup);
            if (treeCleanupOrigins == 0)
                return true;
            if (s_treesManager == null)
            {
                failureReason = "TreesManagerUnavailable";
                return false;
            }

            var treeCleanupKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (AccessPropCleanupInfo cleanup in cleanupOrigins)
            {
                if (!cleanup.HasTreeCleanup)
                    continue;
                foreach (AccessPropSample sample in cleanup.Samples)
                    if (sample.IsTree)
                        treeCleanupKeys.Add(sample.CleanupObjectKey);
            }

            foreach (KeyValuePair<TreeId, TreeData> pair in s_treesManager.Trees)
            {
                TreeId treeId = pair.Key;
                if (!treeCleanupKeys.Contains(BuildTreeCleanupKey(treeId)))
                    continue;
                if (s_treesManager.IsTreeSelected(treeId))
                    continue;

                s_treesManager.AddToHarvest(treeId);
                selectedTrees.Add(treeId);
            }

            LogExperimentalAccessDebug(
                $"[ATD Access Cleanup] tree materialization origins={treeCleanupOrigins} " +
                $"newHarvestSelections={selectedTrees.Count}");
            return true;
        }

        private static bool TryMaterializeDisruptedTreeHarvests(
            AccessSearchSnapshot snapshot,
            AccessSearchResult result,
            List<TreeId> selectedTrees,
            out string failureReason)
        {
            failureReason = string.Empty;
            if (s_treesManager == null)
            {
                failureReason = "TreesManagerUnavailable";
                return false;
            }

            IReadOnlyCollection<Tile2i> disturbedTiles =
                AccessPathSearch.BuildFinalGeneratedDisturbedTiles(snapshot, result);
            if (disturbedTiles.Count == 0)
                return true;
            var disturbed = disturbedTiles as HashSet<Tile2i>
                ?? new HashSet<Tile2i>(disturbedTiles);
            var alreadySelectedNow = new HashSet<TreeId>(selectedTrees);
            int added = 0;
            foreach (KeyValuePair<TreeId, TreeData> pair in s_treesManager.Trees)
            {
                TreeId treeId = pair.Key;
                if (!disturbed.Contains(treeId.Position.AsFull)
                    || alreadySelectedNow.Contains(treeId)
                    || s_treesManager.IsTreeSelected(treeId))
                    continue;
                s_treesManager.AddToHarvest(treeId);
                selectedTrees.Add(treeId);
                alreadySelectedNow.Add(treeId);
                added++;
            }
            LogExperimentalAccessDebug(
                $"[ATD Access Cleanup] disruptedTiles={disturbed.Count} " +
                $"additionalTreeHarvestSelections={added}");
            return true;
        }

        private static void RollBackTreeCleanupSelections(IReadOnlyList<TreeId> selectedTrees)
        {
            if (s_treesManager == null || selectedTrees.Count == 0)
                return;

            for (int i = selectedTrees.Count - 1; i >= 0; i--)
            {
                TreeId treeId = selectedTrees[i];
                if (s_treesManager.IsTreeSelected(treeId))
                    s_treesManager.RemoveFromHarvest(treeId);
            }
            LogExperimentalAccessDebug(
                $"[ATD Access Cleanup] rolled back tree harvest selections={selectedTrees.Count}");
        }

        private static void RollBackLastExperimentalCleanupMaterialization(
            IAreaManagingTower tower,
            HashSet<Tile2i>? reservedRampTiles)
        {
            RollBackTreeCleanupSelections(s_lastExperimentalCleanupTreeSelections);
            RollBackPropRemovalRequests(s_lastExperimentalPropRemovalRequests, reservedRampTiles);
            ClearLastExperimentalCleanupMaterialization();
        }

        private static void ClearLastExperimentalCleanupMaterialization()
        {
            s_lastExperimentalCleanupTreeSelections.Clear();
            s_lastExperimentalPropRemovalRequests.Clear();
        }

#if ATD_REPLAY_LAB
        private enum ExperimentalCleanupCompletionState
        {
            Accepted,
            Pending,
            Rejected,
        }

        private delegate bool ReplayLiveValidator(out string reason);
#endif

        private static ATDPropRemovalRequestHandle[]
            SnapshotLastExperimentalPropRemovalRequests()
            => s_lastExperimentalPropRemovalRequests.ToArray();

#if ATD_REPLAY_LAB
        private static ExperimentalCleanupCompletionState
            GetExperimentalCleanupCompletion(
                IReadOnlyList<ATDPropRemovalRequestHandle> requests,
                out string reason)
        {
            ATDPropRemovalRequestHandle? pending = requests
                .FirstOrDefault(request => !request.IsCompleted);
            if (pending != null)
            {
                reason = "cleanup request " + pending.RequestId
                    + " is still pending";
                return ExperimentalCleanupCompletionState.Pending;
            }

            ATDPropRemovalRequestHandle? rejected = requests
                .FirstOrDefault(request =>
                    request.Result.Outcome != ATDPropRemovalOutcome.Removed
                    && request.Result.Outcome
                        != ATDPropRemovalOutcome.AlreadyAbsent);
            if (rejected != null)
            {
                reason = "cleanup request " + rejected.RequestId
                    + " completed as " + rejected.Result.Outcome;
                return ExperimentalCleanupCompletionState.Rejected;
            }

            ATDPropRemovalRequestHandle? unrestored = requests
                .FirstOrDefault(request =>
                    !request.Result.OriginalDesignationRestored);
            if (unrestored != null)
            {
                reason = "cleanup request " + unrestored.RequestId
                    + " did not restore its original designation";
                return ExperimentalCleanupCompletionState.Rejected;
            }

            reason = requests.Count == 0
                ? "no cleanup requests"
                : requests.Count + " cleanup request(s) accepted";
            return ExperimentalCleanupCompletionState.Accepted;
        }

        private static IEnumerator CompleteReplayCaptureAfterLiveAcceptance(
            AccessReplayCaptureOperation replayCapture,
            IReadOnlyList<ATDPropRemovalRequestHandle> cleanupRequests,
            ReplayLiveValidator validateLive,
            ExperimentalAccessSliceControl? sliceControl)
        {
            sliceControl?.BeginPostCommitCancellation(replayCapture.Cancel);
            bool authoritativeAcceptance = false;
            string acceptanceReason = "Replay capture did not reach live acceptance.";
            try
            {
                while (!replayCapture.IsComplete)
                {
                    if (sliceControl == null
                        && s_cancelExperimentalAccessSearch)
                    {
                        replayCapture.Cancel();
                        s_cancelExperimentalAccessSearch = false;
                    }
                    sliceControl?.ReportPhase(
                        replayCapture.Stage + " ("
                        + replayCapture.Percent.ToString(
                            CultureInfo.InvariantCulture)
                        + "%)");
                    yield return null;
                }

                if (!replayCapture.IsFaulted
                    && !replayCapture.IsCanceled
                    && !replayCapture.IsAbortRequested)
                {
                    ExperimentalCleanupCompletionState cleanupState;
                    do
                    {
                        cleanupState = GetExperimentalCleanupCompletion(
                            cleanupRequests, out acceptanceReason);
                        if (cleanupState
                            != ExperimentalCleanupCompletionState.Pending)
                            break;
                        if (sliceControl == null
                            && s_cancelExperimentalAccessSearch)
                        {
                            replayCapture.Cancel();
                            s_cancelExperimentalAccessSearch = false;
                            break;
                        }
                        sliceControl?.ReportPhase(
                            "Recording access replay: Waiting for authoritative cleanup acceptance (99%)");
                        yield return null;
                    }
                    while (!replayCapture.IsAbortRequested);

                    if (!replayCapture.IsAbortRequested
                        && cleanupState
                            == ExperimentalCleanupCompletionState.Accepted)
                    {
                        authoritativeAcceptance = validateLive(
                            out acceptanceReason);
                    }
                }
            }
            finally
            {
                sliceControl?.EndPostCommitCancellation();
            }
            replayCapture.CompleteOnMainThread(
                authoritativeAcceptance, acceptanceReason);
        }
#endif

        private static bool HasPendingExperimentalPropRemovalRequests()
            => s_lastExperimentalPropRemovalRequests.Any(request => !request.IsCompleted);

        private static void RollBackPropRemovalRequests(
            IReadOnlyList<ATDPropRemovalRequestHandle> requests,
            HashSet<Tile2i>? reservedRampTiles)
        {
            if (PropRemovalManager == null)
                return;
            foreach (ATDPropRemovalRequestHandle request in requests)
            {
                PropRemovalManager.Cancel(request);
                s_designationOriginsInArea.Remove(request.Origin);
                reservedRampTiles?.Remove(request.Origin);
            }
        }

        private static void RollBackExperimentalDesignations(
            IReadOnlyList<PlacedExperimentalDesignation> designations,
            IAreaManagingTower tower,
            HashSet<Tile2i>? reservedRampTiles)
        {
            if (s_desigManager == null) return;
            foreach (PlacedExperimentalDesignation placed in designations)
            {
                Option<TerrainDesignation> designation = s_desigManager.GetDesignationAt(placed.Origin);
                if (designation.HasValue && designation.Value.Prototype == placed.Proto)
                    s_desigManager.RemoveDesignation(placed.Origin);
                s_designationOriginsInArea.Remove(placed.Origin);
                UnregisterGeneratedDesignationOrigin(tower, placed.Origin);
                reservedRampTiles?.Remove(placed.Origin);
            }
        }

        private static void RollBackExperimentalDesignations(
            IReadOnlyList<Tile2i> origins,
            IAreaManagingTower tower,
            TerrainDesignationProto rampProto,
            HashSet<Tile2i>? reservedRampTiles)
        {
            if (s_desigManager == null) return;
            foreach (Tile2i origin in origins)
            {
                Option<TerrainDesignation> designation = s_desigManager.GetDesignationAt(origin);
                if (designation.HasValue && IsAccesswayDesignationProto(designation.Value.Prototype, rampProto))
                    s_desigManager.RemoveDesignation(origin);
                s_designationOriginsInArea.Remove(origin);
                UnregisterGeneratedDesignationOrigin(tower, origin);
                reservedRampTiles?.Remove(origin);
            }
        }

        private static bool TryGetGeneratedTerminal(
            AccessSearchResult result,
            out Tile2i terminalOrigin)
        {
            terminalOrigin = default;
            if (result.Path.Count < 2) return false;

            // The path may continue through additional G nodes after the first handoff,
            // so walk backward from the end and use the last generated V node before
            // the terminal ground/existing suffix as the handoff target.
            for (int index = result.Path.Count - 1; index >= 0; index--)
            {
                AccessSearchNode node = result.Path[index];
                if (node.IsGround || node.Mode == AccessSearchMode.Existing)
                    continue;

                terminalOrigin = node.Position;
                return true;
            }

            return false;
        }

        private static string FormatExperimentalPath(AccessSearchResult result)
        {
            if (result.V2Route != null)
                return string.Join(" -> ",
                    result.V2Route.States.Select(state => state.ToString()));
            var parts = new List<string>(result.Path.Count + 1)
            {
                $"S@({result.StartOrigin.X},{result.StartOrigin.Y})"
            };
            foreach (AccessSearchNode node in result.Path)
            {
                string height = (node.Height2 / 2f).ToString("0.#", CultureInfo.InvariantCulture);
                string handoff = node.HandoffOperation != AccessHandoffOperation.None
                    ? $",op={node.HandoffOperation},span={Math.Max(1, node.HandoffSpanLength)}"
                    : string.Empty;
                parts.Add($"{FormatSearchMode(node.Mode)}@({node.Position.X},{node.Position.Y},h={height}{handoff})");
            }
            return string.Join(" -> ", parts);
        }

        private static void LogExperimentalCleanupRouteDiagnostics(
            AccessSearchSnapshot snapshot,
            AccessSearchResult result,
            AccessDesignationPlan plan,
            int clusterId)
        {
            if (!AtdDiagnostics.IsEnabled(AtdDiagnosticLevel.Trace))
                return;
            var cleanupOrigins = snapshot.PropCleanupOrigins
                .Where(info => info.IsEligible)
                .OrderBy(info => info.Origin.X)
                .ThenBy(info => info.Origin.Y)
                .Take(16)
                .ToList();
            if (cleanupOrigins.Count == 0)
                return;

            var details = new List<string>(cleanupOrigins.Count);
            foreach (AccessPropCleanupInfo info in cleanupOrigins)
            {
                bool exactGround = result.Path.Any(node =>
                    node.IsGround && TerrainDesignation.GetOrigin(node.Position) == info.Origin);
                bool exactGenerated = plan.Designations.Any(item => item.Origin == info.Origin);
                bool sampleCoveredByGenerated = info.Samples.Any(sample =>
                    plan.Designations.Any(item => IsTileInDesignationOrigin(sample.Tile, item.Origin)));

                string samples = info.Samples.Count == 0
                    ? "none"
                    : string.Join(",", info.Samples.Select(sample =>
                    {
                        string kind = sample.IsTree ? "T" : sample.IsDenseDebris ? "D" : "P";
                        return $"{kind}@({sample.Tile.X},{sample.Tile.Y})";
                    }));
                string nearPath = string.Join(",", result.Path
                    .Where(node => IsNearOrigin(node.Position, info.Origin, 8))
                    .Take(8)
                    .Select(node => $"{FormatSearchMode(node.Mode)}@({node.Position.X},{node.Position.Y})"));
                string nearPlan = string.Join(",", plan.Designations
                    .Where(item => IsNearOrigin(item.Origin, info.Origin, 8))
                    .Take(8)
                    .Select(item => $"{FormatSearchMode(item.Mode)}@({item.Origin.X},{item.Origin.Y})"));

                details.Add(
                    $"origin=({info.Origin.X},{info.Origin.Y}) classes={info.Classes} samples=[{samples}] " +
                    $"exactGround={exactGround} exactV={exactGenerated} sampleCoveredByV={sampleCoveredByGenerated} " +
                    $"nearPath=[{nearPath}] nearPlan=[{nearPlan}]");
            }

            LogExperimentalAccessTrace(
                $"[ATD Access Cleanup Route] cluster={clusterId} {string.Join("; ", details)}");
        }

        private static bool IsTileInDesignationOrigin(Tile2i tile, Tile2i origin)
            => tile.X >= origin.X && tile.X <= origin.X + 3
                && tile.Y >= origin.Y && tile.Y <= origin.Y + 3;

        private static bool IsNearOrigin(Tile2i position, Tile2i origin, int distance)
            => Math.Abs(position.X - origin.X) <= distance
                && Math.Abs(position.Y - origin.Y) <= distance;

        private static string FormatSearchMode(AccessSearchMode mode)
        {
            switch (mode)
            {
                case AccessSearchMode.Ground: return "G";
                case AccessSearchMode.Flat: return "F";
                case AccessSearchMode.XPositive: return "X+";
                case AccessSearchMode.XNegative: return "X-";
                case AccessSearchMode.YPositive: return "Y+";
                case AccessSearchMode.YNegative: return "Y-";
                case AccessSearchMode.VPrime: return "V'";
                case AccessSearchMode.Existing: return "Existing";
                default: return mode.ToString();
            }
        }

        private static string FormatExperimentalPlan(AccessDesignationPlan plan)
        {
            return string.Join(" -> ", plan.Designations.Select(item =>
                $"{FormatSearchMode(item.Mode)}@({item.Origin.X},{item.Origin.Y})" +
                $"[{item.Profile.Nw2 / 2},{item.Profile.Ne2 / 2},{item.Profile.Se2 / 2},{item.Profile.Sw2 / 2}]"));
        }

        private static AccessHeightProfile ProfileFromDesignation(TerrainDesignation designation)
        {
            DesignationData data = designation.Data;
            return new AccessHeightProfile(
                data.OriginTargetHeight.Value * 2,
                data.PlusXTargetHeight.Value * 2,
                data.PlusXyTargetHeight.Value * 2,
                data.PlusYTargetHeight.Value * 2);
        }

        private static ProjectedDesignationDisturbance BuildProjectedDesignationDisturbedTiles(
            IReadOnlyDictionary<Tile2i, TerrainDesignation> designations,
            TerrainManager terrMgr,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            IReadOnlyDictionary<Tile2i, AccessTerrainColumn> terrainColumns,
            Tile2i relevantTerrainMin,
            Tile2i relevantTerrainMax,
            Tile2i physicalTerrainMin,
            Tile2i physicalTerrainMax,
            float dumpingMaterialSlope,
            float fallbackMiningSlope,
            int vehicleDisturbanceRadius,
            out string failureReason)
        {
            var output = new ProjectedDesignationBuildResult();
            IEnumerator routine = BuildProjectedDesignationDisturbedTilesSliced(
                designations,
                terrMgr,
                terrainHeights,
                terrainColumns,
                relevantTerrainMin,
                relevantTerrainMax,
                physicalTerrainMin,
                physicalTerrainMax,
                dumpingMaterialSlope,
                fallbackMiningSlope,
                vehicleDisturbanceRadius,
                output,
                sliceControl: null);
            while (routine.MoveNext()) { }
            failureReason = output.FailureReason;
            return output.Disturbance
                ?? new ProjectedDesignationDisturbance();
        }

        private static IEnumerator BuildProjectedDesignationDisturbedTilesSliced(
            IReadOnlyDictionary<Tile2i, TerrainDesignation> designations,
            TerrainManager terrMgr,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            IReadOnlyDictionary<Tile2i, AccessTerrainColumn> terrainColumns,
            Tile2i relevantTerrainMin,
            Tile2i relevantTerrainMax,
            Tile2i physicalTerrainMin,
            Tile2i physicalTerrainMax,
            float dumpingMaterialSlope,
            float fallbackMiningSlope,
            int vehicleDisturbanceRadius,
            ProjectedDesignationBuildResult output,
            ExperimentalAccessSliceControl? sliceControl,
            IReadOnlyDictionary<Tile2i, float>? fillSlopesByOrigin = null,
            bool worldHazards = false,
            DisturbanceTiming? timing = null,
            ProjectionPass? projectionPass = null,
            AccessTileCoverage? relevantCoverage = null,
            bool oreForecast = false)
        {
            if (timing != null)
            {
                timing.Width = relevantTerrainMax.X - relevantTerrainMin.X + 1;
                timing.Height = relevantTerrainMax.Y - relevantTerrainMin.Y + 1;
            }
            string criticalFailure = string.Empty;
            var result = new ProjectedDesignationDisturbance();
            var rayTerrainHeightCache = new Dictionary<Tile2i, float>();
            // Access searches keep their conservative safety envelopes. World
            // hazards and ore forecasts follow the simulator's active barriers.
            var retainingVertices = worldHazards ? RetainingVertices(terrMgr) : null;
            bool Retained(Tile2i tile) => retainingVertices != null && retainingVertices.IsSet(terrMgr.GetTileIndex(tile));
            var markerHeights = worldHazards && terrainHeights.Count == 0
                ? new DisturbanceHeights(terrMgr.TerrainSize, terrMgr.HeightsData, timing) : null;
            int[]? rowWidths = null;
            // A tile can be crossed at different heights by several rays.
            // Cache the layers, since one slope per tile loses that distinction.
            var rayColumns = new Dictionary<Tile2i, AccessTerrainColumn>();
            var markerColumns = oreForecast ? new DisturbanceColumns()
                : worldHazards && terrainColumns.Count == 0 ? projectionPass?.Columns : null;
            markerColumns?.Clear();
            var miningCut = markerColumns == null
                ? new MiningCutProjection(ColumnAtCut, fallbackMiningSlope, integrateLayers: worldHazards)
                : new MiningCutProjection(fallbackMiningSlope, MarkerLayers);
            float? highestRelevantTerrain = null;
            DisturbanceCutBounds? cutBounds = null;

            ArraySegment<AccessTerrainLayer> MarkerLayers(Tile2i tile, float height)
                => height > GetRayTerrainHeight(tile) + 0.0001f
                    ? default : markerColumns!.Get(terrMgr, tile, timing);

            AccessTerrainColumn? ColumnAtCut(Tile2i tile, float height)
            {
                if (terrainColumns.Count != 0 && terrainColumns.TryGetValue(tile, out AccessTerrainColumn captured))
                    return captured;
                if (height > GetRayTerrainHeight(tile) + 0.0001f)
                    return null;
                if (!rayColumns.TryGetValue(tile, out AccessTerrainColumn column))
                {
                    column = ReadColumn(tile);
                    rayColumns.Add(tile, column);
                }
                return column;
            }

            AccessTerrainColumn ReadColumn(Tile2i tile)
            {
                if (timing == null)
                    return CaptureAccessTerrainColumn(terrMgr, tile);
                long start = Stopwatch.GetTimestamp();
                var column = CaptureAccessTerrainColumn(terrMgr, tile);
                timing.SamplingTicks += Stopwatch.GetTimestamp() - start;
                timing.Columns++;
                return column;
            }

            float GetRayTerrainHeight(Tile2i tile)
            {
                if (markerHeights != null) return markerHeights.Get(tile);
                if (terrainHeights.TryGetValue(tile, out float capturedHeight))
                    return capturedHeight;
                if (!rayTerrainHeightCache.TryGetValue(tile, out float height))
                {
                    long start = timing == null ? 0 : Stopwatch.GetTimestamp();
                    height = terrMgr.GetHeight(tile).Value.ToFloat();
                    if (timing != null)
                    {
                        timing.SamplingTicks += Stopwatch.GetTimestamp() - start;
                        timing.Heights++;
                    }
                    rayTerrainHeightCache[tile] = height;
                }
                return height;
            }

            Stopwatch phaseTimer = Stopwatch.StartNew();
            if (projectionPass?.TerrainChanged == true)
            {
                cutBounds = projectionPass.Bounds!;
                timing?.Enter(DisturbanceTiming.Phase.Bounds);
                foreach (int row in cutBounds.Capture(terrMgr.HeightsData))
                {
                    if (sliceControl == null || phaseTimer.ElapsedMilliseconds < sliceControl.SliceBudgetMilliseconds)
                        continue;
                    if (sliceControl.CancellationRequested) yield break;
                    yield return null;
                    phaseTimer.Restart();
                }
                timing?.Enter(DisturbanceTiming.Phase.Setup);
            }
            int replayed = 0;
            foreach (KeyValuePair<Tile2i, TerrainDesignation> pair in projectionPass?.Origins ?? designations)
            {
                Tile2i origin = pair.Key;
                TerrainDesignation designation = pair.Value;
                // Existing work can have different permissions at every origin.
                float originFillSlope = fillSlopesByOrigin != null
                    && fillSlopesByOrigin.TryGetValue(origin, out float localSlope)
                    ? localSlope : dumpingMaterialSlope;
                // A completed footprint still closes its neighbors' shared edges.
                // Capture its zero exposed sides in the replay key as well.
                bool active = !worldHazards || !(projectionPass?.Next.Fulfilled?.Contains(origin) ?? designation.IsFulfilled);
                bool westExposed = active && IsBoundaryExposed(new Tile2i(-4, 0));
                bool eastExposed = active && IsBoundaryExposed(new Tile2i(4, 0));
                bool northExposed = active && IsBoundaryExposed(new Tile2i(0, -4));
                bool southExposed = active && IsBoundaryExposed(new Tile2i(0, 4));
                bool needsTrace = projectionPass?.Begin(pair, originFillSlope,
                    (westExposed ? 1 : 0) | (eastExposed ? 2 : 0) | (northExposed ? 4 : 0) | (southExposed ? 8 : 0), result, miningCut) ?? true;
                if (!active || !needsTrace || (oreForecast && !westExposed && !eastExposed && !northExposed && !southExposed))
                {
                    // A long run of cached origins skips all ray checkpoints.
                    if (sliceControl != null && ++replayed % 128 == 0
                        && phaseTimer.ElapsedMilliseconds >= sliceControl.SliceBudgetMilliseconds)
                    {
                        if (sliceControl.CancellationRequested) yield break;
                        sliceControl.ReportAtomicStep("projection:marker-replay");
                        yield return null;
                        phaseTimer.Restart();
                    }
                    continue;
                }
                AccessHeightProfile profile = ProfileFromDesignation(designation);
                AccessHandoffOperation workOperation =
                    s_miningProto != null && designation.Prototype == s_miningProto
                        ? AccessHandoffOperation.Mining
                        : s_dumpingProto != null && designation.Prototype == s_dumpingProto
                            ? AccessHandoffOperation.Dumping
                            : AccessHandoffOperation.Leveling;

                timing?.Enter(DisturbanceTiming.Phase.Edge);
                IEnumerator boundaryRoutine = TraceExposedBoundaries();
                while (boundaryRoutine.MoveNext())
                    yield return boundaryRoutine.Current;
                timing?.Enter(DisturbanceTiming.Phase.Setup);
                if (!string.IsNullOrEmpty(criticalFailure))
                {
                    output.FailureReason = criticalFailure;
                    output.Disturbance = result;
                    yield break;
                }

                if (sliceControl != null
                    && phaseTimer.ElapsedMilliseconds
                        >= sliceControl.SliceBudgetMilliseconds)
                {
                    if (sliceControl.CancellationRequested)
                    {
                        output.FailureReason = "SearchCancelled";
                        output.Disturbance = result;
                        yield break;
                    }
                    sliceControl.ReportAtomicStep(
                        "projection:designation-boundary");
                    phaseTimer.Restart();
                    yield return null;
                    phaseTimer.Restart();
                }

                if (westExposed && northExposed)
                {
                    IEnumerator cornerRoutine = TraceOutsideCorner(
                        origin, profile.Nw2 / 2f, -1, -1);
                    while (cornerRoutine.MoveNext())
                        yield return cornerRoutine.Current;
                }
                if (eastExposed && northExposed)
                {
                    IEnumerator cornerRoutine = TraceOutsideCorner(
                        origin + new RelTile2i(4, 0),
                        profile.Ne2 / 2f, 1, -1);
                    while (cornerRoutine.MoveNext())
                        yield return cornerRoutine.Current;
                }
                if (eastExposed && southExposed)
                {
                    IEnumerator cornerRoutine = TraceOutsideCorner(
                        origin + new RelTile2i(4, 4),
                        profile.Se2 / 2f, 1, 1);
                    while (cornerRoutine.MoveNext())
                        yield return cornerRoutine.Current;
                }
                if (westExposed && southExposed)
                {
                    IEnumerator cornerRoutine = TraceOutsideCorner(
                        origin + new RelTile2i(0, 4),
                        profile.Sw2 / 2f, -1, 1);
                    while (cornerRoutine.MoveNext())
                        yield return cornerRoutine.Current;
                }
                if (sliceControl?.CancellationRequested == true)
                {
                    output.FailureReason = "SearchCancelled";
                    output.Disturbance = result;
                    yield break;
                }

                timing?.Enter(DisturbanceTiming.Phase.Setup);

                bool IsBoundaryExposed(Tile2i neighborOffset)
                    => !designations.ContainsKey(new Tile2i(
                        origin.X + neighborOffset.X,
                        origin.Y + neighborOffset.Y));

                IEnumerator TraceExposedBoundaries()
                {
                    IEnumerator boundary = TraceBoundary(
                        westExposed,
                        origin, profile.Nw2 / 2f,
                        origin + new RelTile2i(0, 4), profile.Sw2 / 2f,
                        new Tile2i(-1, 0));
                    while (boundary.MoveNext())
                        yield return boundary.Current;
                    if (!string.IsNullOrEmpty(criticalFailure))
                        yield break;

                    boundary = TraceBoundary(
                        eastExposed,
                        origin + new RelTile2i(4, 0), profile.Ne2 / 2f,
                        origin + new RelTile2i(4, 4), profile.Se2 / 2f,
                        new Tile2i(1, 0));
                    while (boundary.MoveNext())
                        yield return boundary.Current;
                    if (!string.IsNullOrEmpty(criticalFailure))
                        yield break;

                    boundary = TraceBoundary(
                        northExposed,
                        origin, profile.Nw2 / 2f,
                        origin + new RelTile2i(4, 0), profile.Ne2 / 2f,
                        new Tile2i(0, -1));
                    while (boundary.MoveNext())
                        yield return boundary.Current;
                    if (!string.IsNullOrEmpty(criticalFailure))
                        yield break;

                    boundary = TraceBoundary(
                        southExposed,
                        origin + new RelTile2i(0, 4), profile.Sw2 / 2f,
                        origin + new RelTile2i(4, 4), profile.Se2 / 2f,
                        new Tile2i(0, 1));
                    while (boundary.MoveNext())
                        yield return boundary.Current;
                }

                IEnumerator TraceBoundary(
                    bool isExposed,
                    Tile2i firstCorner,
                    float firstHeight,
                    Tile2i secondCorner,
                    float secondHeight,
                    Tile2i direction)
                {
                    if (!isExposed)
                        yield break;
                    // A 4x4 designation has four tile lanes along each edge.
                    // The fifth profile sample is the far corner vertex, not
                    // another terrain tile to project as a full-width lane.
                    for (int sample = 0; sample < 4; sample++)
                    {
                        float t = sample / 4f;
                        var boundaryTile = new Tile2i(
                            firstCorner.X
                                + (secondCorner.X - firstCorner.X) * sample / 4,
                            firstCorner.Y
                                + (secondCorner.Y - firstCorner.Y) * sample / 4);
                        float plannedHeight = firstHeight
                            + (secondHeight - firstHeight) * t;
                        IEnumerator rayRoutine = TraceEdgeRay(
                            boundaryTile, plannedHeight, direction);
                        while (rayRoutine.MoveNext())
                            yield return rayRoutine.Current;
                        if (!string.IsNullOrEmpty(criticalFailure))
                            yield break;
                    }
                }

                IEnumerator TraceEdgeRay(
                    Tile2i corner,
                    float plannedHeight,
                    Tile2i direction)
                {
                    int relevantMinX = relevantTerrainMin.X - vehicleDisturbanceRadius;
                    int relevantMaxX = relevantTerrainMax.X + vehicleDisturbanceRadius;
                    int relevantMinY = relevantTerrainMin.Y - vehicleDisturbanceRadius;
                    int relevantMaxY = relevantTerrainMax.Y + vehicleDisturbanceRadius;
                    bool canReachRelevant = direction.X != 0
                        ? corner.Y >= relevantMinY && corner.Y <= relevantMaxY
                            && (direction.X > 0
                                ? corner.X <= relevantMaxX
                                : corner.X >= relevantMinX)
                        : corner.X >= relevantMinX && corner.X <= relevantMaxX
                            && (direction.Y > 0
                                ? corner.Y <= relevantMaxY
                                : corner.Y >= relevantMinY);
                    if (!canReachRelevant)
                        yield break;
                    if (!TryResolveCornerRay(
                        corner, plannedHeight,
                        out AccessSideRayOperation operation,
                        out float materialSlope))
                        yield break;

                    int postTerminationSafetyMargin =
                        AutoTerrainDesignationsMod.AccessRayEndBuffer;
                    int physicalDistance = direction.X < 0
                        ? corner.X - physicalTerrainMin.X
                        : direction.X > 0
                            ? physicalTerrainMax.X - corner.X
                            : direction.Y < 0
                                ? corner.Y - physicalTerrainMin.Y
                                : physicalTerrainMax.Y - corner.Y;
                    int positiveDirectionOffset =
                        direction.X > 0 || direction.Y > 0 ? 1 : 0;
                    // East and south start on the boundary coordinate itself.
                    // The overlay includes the final tile of the inclusive map.
                    if (worldHazards)
                        physicalDistance += positiveDirectionOffset;
                    float rayHeight = plannedHeight;
                    var pendingTiles = worldHazards ? null : new List<(
                        Tile2i Tile, float Height, bool IsSafety)>();
                    bool resolved = false;
                    for (int distance = 1;
                        distance <= physicalDistance;
                        distance++)
                    {
                        if (sliceControl?.CancellationRequested == true)
                        {
                            criticalFailure = "SearchCancelled";
                            yield break;
                        }

                        int tileDistance = distance - positiveDirectionOffset;
                        if (timing != null)
                            timing.EdgeSteps++;
                        Tile2i tile = new Tile2i(
                            corner.X + direction.X * tileDistance,
                            corner.Y + direction.Y * tileDistance);
                        float groundHeight = GetRayTerrainHeight(tile);
                        float sampledHeight = groundHeight;
                        // Immutable FV rays share the same projected-ground
                        // semantics as generated rays. An equal or stronger
                        // same-sort surface resolves this ray; a deeper cut or
                        // higher fill continues from that projected surface.
                        bool hasWork = result.TryGetWorkHeight(operation, tile, out float projectedGroundHeight);
                        projectionPass?.Sample(operation, tile, hasWork ? projectedGroundHeight : null);
                        // Keep the blocked sample in the replay dependencies so
                        // opening a gap can extend this lane on the next refresh.
                        if (Retained(tile)) yield break;
                        if (hasWork)
                            sampledHeight = operation
                                == AccessSideRayOperation.Cut
                                    ? Math.Min(
                                        sampledHeight,
                                        projectedGroundHeight)
                                    : Math.Max(
                                        sampledHeight,
                                        projectedGroundHeight);
                        if (UsesMaterialAwareMiningCut(operation))
                            rayHeight = miningCut.Advance(tile, rayHeight);
                        else
                            rayHeight = operation == AccessSideRayOperation.Fill
                                ? plannedHeight - distance * materialSlope
                                : plannedHeight + distance * materialSlope;
                        float gap = operation == AccessSideRayOperation.Fill
                            ? rayHeight - sampledHeight
                            : sampledHeight - rayHeight;
                        bool hasPassedTerrain = gap <= 0f;
                        bool hasReachedDryCutHeight =
                            operation != AccessSideRayOperation.Cut
                            || rayHeight >= 1f;
                        // A marker can commit immediately. Each lane visits
                        // a tile once and can end at the physical map edge.
                        if (worldHazards)
                        {
                            if (gap > 0f) AddProjected(operation, tile, rayHeight);
                            if (hasPassedTerrain && (hasReachedDryCutHeight || groundHeight <= rayHeight)) yield break;
                        }
                        else if (gap > 0f)
                            pendingTiles!.Add((tile, rayHeight, false));
                        else if (!hasReachedDryCutHeight)
                            pendingTiles!.Add((tile, 0f, true));
                        if (pendingTiles != null && hasPassedTerrain && hasReachedDryCutHeight)
                        {
                            resolved = true;
                            int safetyEnd = Math.Min(
                                physicalDistance,
                                distance + postTerminationSafetyMargin);
                            for (int safetyDistance = distance;
                                safetyDistance <= safetyEnd;
                                safetyDistance++)
                                pendingTiles.Add((
                                    new Tile2i(
                                        corner.X + direction.X
                                            * (safetyDistance - positiveDirectionOffset),
                                        corner.Y + direction.Y
                                            * (safetyDistance - positiveDirectionOffset)),
                                    0f,
                                    true));
                            break;
                        }

                        if (sliceControl != null
                            && distance % 16 == 0
                            && phaseTimer.ElapsedMilliseconds
                                >= sliceControl.SliceBudgetMilliseconds)
                        {
                            sliceControl.ReportAtomicStep(
                                "projection:edge-ray");
                            phaseTimer.Restart();
                            yield return null;
                            phaseTimer.Restart();
                        }
                    }

                    // A route needs a resolved slope. A marking only needs
                    // the work surface that exists on this side of the border.
                    if (pendingTiles == null) yield break;
                    if (!resolved)
                    {
                        criticalFailure =
                            "ProjectedRayUnresolvedAtMapEdge:" + operation
                            + "@(" + corner.X.ToString(CultureInfo.InvariantCulture)
                            + "," + corner.Y.ToString(CultureInfo.InvariantCulture) + ")"
                            + " dir=(" + direction.X.ToString(CultureInfo.InvariantCulture)
                            + "," + direction.Y.ToString(CultureInfo.InvariantCulture) + ")";
                        yield break;
                    }

                    int committed = 0;
                    foreach (var pending in pendingTiles)
                    {
                        if (pending.IsSafety)
                            AddSafety(operation, pending.Tile);
                        else
                            AddProjected(
                                operation, pending.Tile, pending.Height);
                        committed++;
                        if (sliceControl != null
                            && committed % 64 == 0
                            && phaseTimer.ElapsedMilliseconds
                                >= sliceControl.SliceBudgetMilliseconds)
                        {
                            sliceControl.ReportAtomicStep(
                                "projection:edge-ray-commit");
                            phaseTimer.Restart();
                            yield return null;
                            phaseTimer.Restart();
                        }
                    }
                }

                IEnumerator TraceOutsideCorner(
                    Tile2i corner,
                    float plannedHeight,
                    int outwardX,
                    int outwardY)
                {
                    if (!TryResolveCornerRay(
                        corner, plannedHeight,
                        out AccessSideRayOperation operation,
                        out float materialSlope))
                        yield break;

                    int scanMinX = Math.Max(
                        physicalTerrainMin.X,
                        relevantTerrainMin.X - vehicleDisturbanceRadius);
                    int scanMaxX = Math.Min(
                        physicalTerrainMax.X,
                        relevantTerrainMax.X + vehicleDisturbanceRadius);
                    int scanMinY = Math.Max(
                        physicalTerrainMin.Y,
                        relevantTerrainMin.Y - vehicleDisturbanceRadius);
                    int scanMaxY = Math.Min(
                        physicalTerrainMax.Y,
                        relevantTerrainMax.Y + vehicleDisturbanceRadius);
                    int firstX = outwardX > 0
                        ? Math.Max(scanMinX, corner.X)
                        : scanMinX;
                    int lastX = outwardX > 0
                        ? scanMaxX
                        : Math.Min(scanMaxX, corner.X - 1);
                    int firstY = outwardY > 0
                        ? Math.Max(scanMinY, corner.Y)
                        : scanMinY;
                    int lastY = outwardY > 0
                        ? scanMaxY
                        : Math.Min(scanMaxY, corner.Y - 1);
                    if (firstX > lastX || firstY > lastY)
                        yield break;

                    if (oreForecast)
                    {
                        timing?.Enter(DisturbanceTiming.Phase.Cut);
                        foreach (var sample in miningCut.ConnectedCorner(
                            corner, outwardX, outwardY, physicalTerrainMax, plannedHeight, GetRayTerrainHeight, Retained))
                        {
                            if (timing != null) timing.CutCells++;
                            AddProjected(operation, sample.Tile, sample.Height);
                            if (sliceControl == null || phaseTimer.ElapsedMilliseconds < sliceControl.SliceBudgetMilliseconds)
                                continue;
                            if (sliceControl.CancellationRequested) yield break;
                            yield return null;
                            phaseTimer.Restart();
                        }
                        yield break;
                    }

                    if (worldHazards && operation == AccessSideRayOperation.Fill)
                    {
                        timing?.Enter(DisturbanceTiming.Phase.Fill);
                        // The material comes from this origin. Follow the same
                        // octile paths as the cut grid, stopping at first contact.
                        foreach (var sample in DisturbanceFillCorner(
                            corner, outwardX, outwardY, physicalTerrainMax,
                            plannedHeight, materialSlope, GetRayTerrainHeight, result.FillSurfaceFloors, timing, projectionPass, Retained))
                        {
                            AddProjected(operation, sample.Tile, sample.Height);
                            if (sliceControl != null && phaseTimer.ElapsedMilliseconds >= sliceControl.SliceBudgetMilliseconds)
                            {
                                if (sliceControl.CancellationRequested)
                                    yield break;
                                sliceControl.ReportAtomicStep("projection:fill-corner");
                                yield return null;
                                phaseTimer.Restart();
                            }
                        }
                        yield break;
                    }

                    var cornerPhase = UsesMaterialAwareMiningCut(operation)
                        ? DisturbanceTiming.Phase.Cut : DisturbanceTiming.Phase.LevelCut;
                    timing?.Enter(cornerPhase);
                    if (worldHazards)
                    {
                        if (cutBounds == null)
                        {
                            timing?.Enter(DisturbanceTiming.Phase.Bounds);
                            cutBounds = projectionPass?.Bounds ?? new DisturbanceCutBounds(terrMgr.TerrainSize);
                            foreach (int row in cutBounds.Capture(terrMgr.HeightsData))
                            {
                                if (sliceControl != null && phaseTimer.ElapsedMilliseconds >= sliceControl.SliceBudgetMilliseconds)
                                {
                                    if (sliceControl.CancellationRequested)
                                        yield break;
                                    sliceControl.ReportAtomicStep("projection:cut-bounds");
                                    yield return null;
                                    phaseTimer.Restart();
                                }
                            }
                        }
                        timing?.Enter(cornerPhase);
                        rowWidths ??= new int[Math.Max(terrMgr.TerrainSize.X, terrMgr.TerrainSize.Y) + 1];
                        int limit = cutBounds.Reach(corner, outwardX, outwardY, plannedHeight, miningCut, rowWidths);
                        projectionPass?.CutCorner(corner, outwardX, outwardY, plannedHeight, limit);
                        if (limit == 0)
                            yield break;
                        firstX = Math.Max(firstX, corner.X - limit);
                        firstY = Math.Max(firstY, corner.Y - limit);
                        lastX = Math.Min(lastX, corner.X + limit - 1);
                        lastY = Math.Min(lastY, corner.Y + limit - 1);
                    }

                    if (UsesMaterialAwareMiningCut(operation))
                    {
                        int firstDx = (firstX - corner.X) * outwardX
                            + (outwardX > 0 ? 1 : 0);
                        int lastDx = (lastX - corner.X) * outwardX
                            + (outwardX > 0 ? 1 : 0);
                        int firstDy = (firstY - corner.Y) * outwardY
                            + (outwardY > 0 ? 1 : 0);
                        int lastDy = (lastY - corner.Y) * outwardY
                            + (outwardY > 0 ? 1 : 0);
                        int minDx = Math.Min(firstDx, lastDx);
                        int maxDx = Math.Max(firstDx, lastDx);
                        int minDy = Math.Min(firstDy, lastDy);
                        int maxDy = Math.Max(firstDy, lastDy);
                        // Include the clearance halo. Scan once per projection, without
                        // retaining full columns or heights for a sparse/overlay domain.
                        if (!worldHazards && !highestRelevantTerrain.HasValue)
                        {
                            timing?.Enter(DisturbanceTiming.Phase.Bounds);
                            float highest = float.MinValue;
                            for (int y = scanMinY; y <= scanMaxY; y++)
                            {
                                for (int x = scanMinX; x <= scanMaxX; x++)
                                {
                                    var sample = new Tile2i(x, y);
                                    if (!terrainHeights.TryGetValue(sample, out float elevation))
                                        elevation = terrMgr.GetHeight(sample).Value.ToFloat();
                                    highest = Math.Max(highest, elevation);
                                }
                                if (sliceControl != null && phaseTimer.ElapsedMilliseconds
                                        >= sliceControl.SliceBudgetMilliseconds)
                                {
                                    if (sliceControl.CancellationRequested)
                                        yield break;
                                    sliceControl.ReportAtomicStep("projection:height-limit");
                                    yield return null;
                                    phaseTimer.Restart();
                                }
                            }
                            highestRelevantTerrain = highest;
                            timing?.Enter(cornerPhase);
                        }
                        int reach = highestRelevantTerrain.HasValue
                            ? miningCut.MaximumReach(plannedHeight, highestRelevantTerrain.Value)
                            : int.MaxValue;
                        if (minDx > reach || minDy > reach)
                            yield break;
                        maxDx = Math.Min(maxDx, reach);
                        maxDy = Math.Min(maxDy, reach);
                        var previousHeights = new float[maxDx + 1];
                        var currentHeights = new float[maxDx + 1];
                        for (int dy = 1; dy <= maxDy; dy++)
                        {
                            int rowEnd = rowWidths == null ? maxDx : Math.Min(maxDx, rowWidths[dy]);
                            if (rowEnd == 0) break;
                            if (timing != null) timing.CutCells += rowEnd;
                            for (int dx = 1; dx <= rowEnd; dx++)
                            {
                                Tile2i tile = new Tile2i(
                                    corner.X + outwardX
                                        * (dx - (outwardX > 0 ? 1 : 0)),
                                    corner.Y + outwardY
                                        * (dy - (outwardY > 0 ? 1 : 0)));
                                float projectedHeight = miningCut.AdvanceCorner(
                                    tile, dx, dy, plannedHeight,
                                    previousHeights, currentHeights);
                                // Each corner path needs continuous ground. A gap
                                // blocks its descendants even if the far bank rises.
                                bool inWindow = dx >= minDx && dy >= minDy;
                                bool inGround = (worldHazards || inWindow) && !float.IsPositiveInfinity(projectedHeight)
                                    && !Retained(tile) && GetRayTerrainHeight(tile) > projectedHeight;
                                currentHeights[dx] = worldHazards && !inGround ? float.PositiveInfinity : projectedHeight;
                                if (inWindow && inGround)
                                    AddProjected(operation, tile, projectedHeight);

                                if (sliceControl != null && (!worldHazards || (dx & 31) == 0 || dx == rowEnd)
                                    && phaseTimer.ElapsedMilliseconds
                                        >= sliceControl.SliceBudgetMilliseconds)
                                {
                                    if (sliceControl.CancellationRequested)
                                        yield break;
                                    sliceControl.ReportAtomicStep(
                                        "projection:outside-corner-material-grid");
                                    phaseTimer.Restart();
                                    yield return null;
                                    phaseTimer.Restart();
                                }
                            }
                            float[] previous = previousHeights;
                            previousHeights = currentHeights;
                            currentHeights = previous;
                        }
                        yield break;
                    }

                    for (int y = firstY; y <= lastY; y++)
                    {
                        int dy = (y - corner.Y) * outwardY
                            + (outwardY > 0 ? 1 : 0);
                        int startX = firstX, endX = lastX;
                        if (rowWidths != null)
                        {
                            if (outwardX > 0) endX = Math.Min(endX, corner.X + rowWidths[dy] - 1);
                            else startX = Math.Max(startX, corner.X - rowWidths[dy]);
                        }
                        if (timing != null) timing.LevelCells += Math.Max(0, endX - startX + 1);
                        for (int x = startX; x <= endX; x++)
                        {
                            int dx = (x - corner.X) * outwardX
                                + (outwardX > 0 ? 1 : 0);
                            // Octile distance keeps cardinal rays at one tile per step
                            // while linearly blending diagonal travel toward sqrt(2).
                            float slopeDistance = Math.Max(dx, dy)
                                + Math.Min(dx, dy) * 0.41421356f;
                            Tile2i tile = new Tile2i(x, y);
                            float sampledHeight = GetRayTerrainHeight(tile);
                            float projectedHeight = operation == AccessSideRayOperation.Fill
                                ? plannedHeight - slopeDistance * materialSlope
                                : plannedHeight + slopeDistance * materialSlope;
                            float gap = operation == AccessSideRayOperation.Fill
                                ? projectedHeight - sampledHeight
                                : sampledHeight - projectedHeight;
                            if (gap > 0f)
                                AddProjected(operation, tile, projectedHeight);
                            if (sliceControl != null
                                && phaseTimer.ElapsedMilliseconds
                                    >= sliceControl.SliceBudgetMilliseconds)
                            {
                                if (sliceControl.CancellationRequested)
                                    yield break;
                                sliceControl.ReportAtomicStep(
                                    "projection:outside-corner-row-chunk");
                                phaseTimer.Restart();
                                yield return null;
                                phaseTimer.Restart();
                            }
                        }
                        if (sliceControl != null
                            && phaseTimer.ElapsedMilliseconds
                                >= sliceControl.SliceBudgetMilliseconds)
                        {
                            if (sliceControl.CancellationRequested)
                                yield break;
                            phaseTimer.Restart();
                            yield return null;
                            phaseTimer.Restart();
                        }
                    }
                }

                bool UsesMaterialAwareMiningCut(
                    AccessSideRayOperation operation)
                    => (worldHazards || workOperation == AccessHandoffOperation.Mining)
                        && operation == AccessSideRayOperation.Cut;

                bool TryResolveCornerRay(
                    Tile2i corner,
                    float plannedHeight,
                    out AccessSideRayOperation operation,
                    out float materialSlope)
                {
                    operation = AccessSideRayOperation.None;
                    materialSlope = originFillSlope;
                    // Negative lanes start one sample beyond their source.
                    // A wall flush with the designation must stop those too.
                    if (!terrMgr.IsValidCoord(corner) || Retained(corner))
                        return false;
                    float terrainHeight = terrainHeights.TryGetValue(corner, out float capturedHeight)
                        ? capturedHeight
                        : terrMgr.GetHeight(corner).Value.ToFloat();
                    const float epsilon = 0.0001f;
                    operation = plannedHeight > terrainHeight + epsilon
                        ? AccessSideRayOperation.Fill
                        : plannedHeight < terrainHeight - epsilon
                            ? AccessSideRayOperation.Cut
                            : AccessSideRayOperation.None;
                    if ((operation == AccessSideRayOperation.Fill
                            && workOperation == AccessHandoffOperation.Mining)
                        || (operation == AccessSideRayOperation.Cut
                            && workOperation == AccessHandoffOperation.Dumping)
                        || operation == AccessSideRayOperation.None)
                        return false;
                    // The forecast follows only cuts. If even the minimum
                    // slope is positive, every possible origin passes the
                    // gate below. The ray samples each crossed layer itself.
                    if (oreForecast && (operation != AccessSideRayOperation.Cut || fallbackMiningSlope > 0f))
                        return operation == AccessSideRayOperation.Cut;
                    if (operation == AccessSideRayOperation.Cut)
                    {
                        if (projectionPass?.RulesOnly == true)
                            return false;
                        AccessTerrainColumn column =
                            terrainColumns.TryGetValue(corner, out AccessTerrainColumn capturedColumn)
                                ? capturedColumn
                                : ReadColumn(corner);
                        if (!column.TryGetNormalSlopeAt(
                                plannedHeight, out materialSlope, out _))
                            materialSlope = fallbackMiningSlope;
                    }
                    return materialSlope > 0f;
                }

                void AddProjected(
                    AccessSideRayOperation operation, Tile2i tile, float projectedHeight)
                {
                    if (tile.X < relevantTerrainMin.X - vehicleDisturbanceRadius
                        || tile.X > relevantTerrainMax.X + vehicleDisturbanceRadius
                        || tile.Y < relevantTerrainMin.Y - vehicleDisturbanceRadius
                        || tile.Y > relevantTerrainMax.Y + vehicleDisturbanceRadius)
                        return;
                    projectionPass?.Record(operation, tile, projectedHeight);
                    if (worldHazards)
                    {
                        long start = timing == null ? 0 : Stopwatch.GetTimestamp();
                        result.AddHeight(operation, tile, projectedHeight);
                        if (timing != null) timing.CommitTicks += Stopwatch.GetTimestamp() - start;
                        return;
                    }
                    AddDisturbance(
                        operation, tile,
                        isSafetyOnly: false,
                        projectedHeight);
                }

                void AddSafety(
                    AccessSideRayOperation operation, Tile2i tile)
                {
                    if (tile.X < relevantTerrainMin.X - vehicleDisturbanceRadius
                        || tile.X > relevantTerrainMax.X + vehicleDisturbanceRadius
                        || tile.Y < relevantTerrainMin.Y - vehicleDisturbanceRadius
                        || tile.Y > relevantTerrainMax.Y + vehicleDisturbanceRadius)
                        return;
                    AddDisturbance(
                        operation, tile,
                        isSafetyOnly: true,
                        projectedHeight: 0f);
                }

                void AddDisturbance(
                    AccessSideRayOperation operation, Tile2i tile,
                    bool isSafetyOnly,
                    float projectedHeight)
                {
                    long start = timing == null ? 0 : Stopwatch.GetTimestamp();
                    for (int dy = -vehicleDisturbanceRadius; dy <= vehicleDisturbanceRadius; dy++)
                    {
                        for (int dx = -vehicleDisturbanceRadius; dx <= vehicleDisturbanceRadius; dx++)
                        {
                            Tile2i blocked = new Tile2i(tile.X + dx, tile.Y + dy);
                            if (blocked.X >= relevantTerrainMin.X
                                && blocked.X <= relevantTerrainMax.X
                                && blocked.Y >= relevantTerrainMin.Y
                                && blocked.Y <= relevantTerrainMax.Y
                                && (relevantCoverage == null || relevantCoverage.Contains(blocked)))
                            {
                                if (!isSafetyOnly)
                                    result.AddHeight(
                                        operation, blocked,
                                        projectedHeight);
                                result.Add(
                                    operation, blocked, origin,
                                    isSafetyOnly);
                            }
                        }
                    }
                    if (timing != null)
                        timing.CommitTicks += Stopwatch.GetTimestamp() - start;
                }
            }
            output.Disturbance = result;
            output.FailureReason = string.Empty;
            yield break;

        }

        private static List<AccessDurabilityCorner> BuildDurabilityCorners(
            Dictionary<Tile2i, AccessHeightProfile> profiles,
            IReadOnlyDictionary<Tile2i, HashSet<int>> buildingFixedHeights2ByTile,
            IReadOnlyDictionary<Tile2i, TerrainDesignation> designations,
            IReadOnlyDictionary<Tile2i, float> terrainHeights,
            IReadOnlyDictionary<Tile2i, AccessTerrainColumn> terrainColumns,
            float dumpingMaterialSlope,
            float fallbackMiningSlope,
            float fallbackRunPerHeight)
        {
            var designationHeightsByPosition = new Dictionary<Tile2i, HashSet<int>>();
            var runByPositionAndHeight = new Dictionary<(Tile2i Position, int Height2), float>();
            foreach (KeyValuePair<Tile2i, AccessHeightProfile> pair in profiles)
            {
                pair.Value.AddWorldCorners(pair.Key, (position, height2) =>
                {
                    if (!designationHeightsByPosition.TryGetValue(position, out HashSet<int> heights))
                    {
                        heights = new HashSet<int>();
                        designationHeightsByPosition[position] = heights;
                    }
                    heights.Add(height2);
                    float run = GetMaterialRunPerHeight(pair.Key, position, height2);
                    var key = (position, height2);
                    if (!runByPositionAndHeight.TryGetValue(key, out float existingRun)
                        || run > existingRun)
                        runByPositionAndHeight[key] = run;
                });
            }

            var heightsByPosition = new Dictionary<Tile2i, HashSet<int>>();
            foreach (KeyValuePair<Tile2i, HashSet<int>> pair in designationHeightsByPosition)
            {
                // Four surrounding compatible origins make this a strictly interior
                // corner. Their stable profiles contain its exclusion envelope.
                if (pair.Value.Count == 1 && IsStrictlyInteriorDesignationCorner(pair.Key, profiles)) continue;
                heightsByPosition[pair.Key] = new HashSet<int>(pair.Value);
            }

            foreach (KeyValuePair<Tile2i, HashSet<int>> pair in buildingFixedHeights2ByTile)
            {
                if (!heightsByPosition.TryGetValue(pair.Key, out HashSet<int> heights))
                {
                    heights = new HashSet<int>();
                    heightsByPosition[pair.Key] = heights;
                }
                foreach (int height2 in pair.Value)
                {
                    heights.Add(height2);
                    var key = (pair.Key, height2);
                    if (!runByPositionAndHeight.TryGetValue(key, out float existingRun)
                        || fallbackRunPerHeight > existingRun)
                        runByPositionAndHeight[key] = fallbackRunPerHeight;
                }
            }

            return heightsByPosition
                .SelectMany(pair => pair.Value.Select(height2 => new AccessDurabilityCorner(
                    pair.Key,
                    height2,
                    runByPositionAndHeight.TryGetValue((pair.Key, height2), out float run)
                        ? run
                        : fallbackRunPerHeight)))
                .ToList();

            float GetMaterialRunPerHeight(
                Tile2i designationOrigin,
                Tile2i corner,
                int plannedHeight2)
            {
                if (!designations.TryGetValue(designationOrigin, out TerrainDesignation designation))
                    return fallbackRunPerHeight;
                float plannedHeight = plannedHeight2 / 2f;
                float materialSlope;
                if (s_dumpingProto != null && designation.Prototype == s_dumpingProto)
                {
                    materialSlope = dumpingMaterialSlope;
                }
                else if (s_levelingProto != null && designation.Prototype == s_levelingProto
                    && terrainHeights.TryGetValue(corner, out float terrainHeight)
                    && plannedHeight > terrainHeight + 0.0001f)
                {
                    materialSlope = dumpingMaterialSlope;
                }
                else if (!terrainColumns.TryGetValue(corner, out AccessTerrainColumn column)
                    || !column.TryGetNormalSlopeAt(
                        plannedHeight, out materialSlope, out _))
                {
                    materialSlope = fallbackMiningSlope;
                }
                return materialSlope > 0f
                    ? 1f / materialSlope
                    : fallbackRunPerHeight;
            }
        }

        private static bool IsStrictlyInteriorDesignationCorner(Tile2i corner,
            IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles)
        {
            bool hasNw = profiles.TryGetValue(corner + new RelTile2i(-4, -4), out AccessHeightProfile nw);
            bool hasNe = profiles.TryGetValue(corner + new RelTile2i(0, -4), out AccessHeightProfile ne);
            bool hasSw = profiles.TryGetValue(corner + new RelTile2i(-4, 0), out AccessHeightProfile sw);
            bool hasSe = profiles.TryGetValue(corner, out AccessHeightProfile se);

            int count = (hasNw ? 1 : 0) + (hasNe ? 1 : 0) + (hasSw ? 1 : 0) + (hasSe ? 1 : 0);
            if (count < 3) return false;

            if (count == 4)
            {
                return ProfilesShareEdge(nw, ne, new Tile2i(1, 0))
                    && ProfilesShareEdge(nw, sw, new Tile2i(0, 1))
                    && ProfilesShareEdge(ne, se, new Tile2i(0, 1))
                    && ProfilesShareEdge(sw, se, new Tile2i(1, 0));
            }

            if (!hasNw) // NE, SW, SE
            {
                return ProfilesShareEdge(ne, se, new Tile2i(0, 1))
                    && ProfilesShareEdge(sw, se, new Tile2i(1, 0));
            }
            if (!hasNe) // NW, SW, SE
            {
                return ProfilesShareEdge(nw, sw, new Tile2i(0, 1))
                    && ProfilesShareEdge(sw, se, new Tile2i(1, 0));
            }
            if (!hasSw) // NW, NE, SE
            {
                return ProfilesShareEdge(nw, ne, new Tile2i(1, 0))
                    && ProfilesShareEdge(ne, se, new Tile2i(0, 1));
            }
            // !hasSe // NW, NE, SW
            return ProfilesShareEdge(nw, ne, new Tile2i(1, 0))
                && ProfilesShareEdge(nw, sw, new Tile2i(0, 1));
        }

        private static bool ProfilesShareEdge(AccessHeightProfile first,
            AccessHeightProfile second, Tile2i direction)
        {
            first.GetEdge(direction, out int firstA, out int firstB);
            second.GetEdge(new Tile2i(-direction.X, -direction.Y), out int secondA, out int secondB);
            return firstA == secondA && firstB == secondB;
        }

        private static bool IsDurabilityBlocked(Tile2i position, int height2,
            IReadOnlyList<AccessDurabilityCorner> durabilityCorners,
            float landslideRunPerHeight,
            int vehicleClearanceRadius = 0)
        {
            foreach (AccessDurabilityCorner corner in durabilityCorners)
            {
                if (corner.BlocksVehicleFootprint(
                    position, height2, landslideRunPerHeight, vehicleClearanceRadius))
                    return true;
            }
            return false;
        }

        private static bool IsOriginInsideTower(IAreaManagingTower tower, Tile2i origin)
            => tower.Area.ContainsTile(origin)
                && tower.Area.ContainsTile(origin + new RelTile2i(3, 0))
                && tower.Area.ContainsTile(origin + new RelTile2i(0, 3))
                && tower.Area.ContainsTile(origin + new RelTile2i(3, 3));

        private static bool IsOriginInsideGeneratedArea(
            IAreaManagingTower tower,
            Tile2i origin,
            int marginTiles)
        {
            if (marginTiles <= 0)
                return IsOriginInsideTower(tower, origin);
            return IsTileWithinTowerAreaMargin(tower, origin, marginTiles)
                && IsTileWithinTowerAreaMargin(
                    tower, origin + new RelTile2i(3, 0), marginTiles)
                && IsTileWithinTowerAreaMargin(
                    tower, origin + new RelTile2i(0, 3), marginTiles)
                && IsTileWithinTowerAreaMargin(
                    tower, origin + new RelTile2i(3, 3), marginTiles);
        }

        private static bool IsTileWithinTowerAreaMargin(
            IAreaManagingTower tower,
            Tile2i tile,
            int marginTiles)
        {
            if (tower.Area.ContainsTile(tile))
                return true;
            for (int dx = -marginTiles; dx <= marginTiles; dx++)
            {
                int remaining = marginTiles - Math.Abs(dx);
                for (int dy = -remaining; dy <= remaining; dy++)
                    if (tower.Area.ContainsTile(
                            tile + new RelTile2i(dx, dy)))
                        return true;
            }
            return false;
        }

        private static bool TryBuildTowerReachableGround(
            IAreaManagingTower tower,
            Tile2i boundsMin,
            Tile2i boundsMax,
            HashSet<Tile2i> groundNodes,
            IPathabilityProvider provider,
            VehiclePathFindingParams pathParams,
            out HashSet<Tile2i> reachedGround,
            out Tile2i start,
            AccessTileCoverage? captureCoverage = null)
        {
            reachedGround = new HashSet<Tile2i>();
            Tile2i towerAccessPosition = GetTowerAccessPosition(tower, boundsMin, boundsMax);
            if (!TryFindNearestTowerGroundSeed(
                    tower, groundNodes, provider, pathParams,
                    towerAccessPosition, out start, captureCoverage))
                return false;

            int minX = Math.Min(boundsMin.X, towerAccessPosition.X) - RAMP_ACCESS_SEARCH_MARGIN_TILES;
            int minY = Math.Min(boundsMin.Y, towerAccessPosition.Y) - RAMP_ACCESS_SEARCH_MARGIN_TILES;
            int maxX = Math.Max(boundsMax.X, towerAccessPosition.X) + RAMP_ACCESS_SEARCH_MARGIN_TILES;
            int maxY = Math.Max(boundsMax.Y, towerAccessPosition.Y) + RAMP_ACCESS_SEARCH_MARGIN_TILES;

            var visited = new HashSet<Tile2i> { start };
            var queue = new Queue<Tile2i>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                Tile2i current = queue.Dequeue();
                if (groundNodes.Contains(current)) reachedGround.Add(current);
                foreach (RelTile2i direction in s_experimentalGroundDirections)
                {
                    Tile2i next = current + direction;
                    if (next.X < minX || next.X > maxX || next.Y < minY || next.Y > maxY
                        || visited.Contains(next)
                        || (captureCoverage != null
                            && !captureCoverage.Contains(next)))
                        continue;

                    bool insideManagedArea = tower.Area.ContainsTile(next);
                    if (insideManagedArea)
                    {
                        if (!groundNodes.Contains(next)) continue;
                    }
                    else if (!provider.IsPathable(next, pathParams.PathabilityQueryMask))
                    {
                        continue;
                    }

                    visited.Add(next);
                    queue.Enqueue(next);
                }
            }
            return true;
        }

        private static void LogTowerGroundFrontierDiagnostics(
            Tile2i start,
            HashSet<Tile2i> reachedGround,
            HashSet<Tile2i> groundNodes,
            Dictionary<Tile2i, string> groundExclusionReasons,
            IPathabilityProvider provider,
            VehiclePathFindingParams pathParams)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var samples = new List<string>();
            foreach (Tile2i current in reachedGround)
            {
                foreach (RelTile2i direction in s_experimentalGroundDirections)
                {
                    Tile2i next = current + direction;
                    if (reachedGround.Contains(next)) continue;

                    string reason;
                    if (groundNodes.Contains(next))
                        reason = "GroundNodeNotReached";
                    else if (groundExclusionReasons.TryGetValue(next, out string excluded))
                        reason = excluded.StartsWith("DesignatedOrigin@", StringComparison.Ordinal)
                            ? "DesignatedOrigin" : excluded;
                    else if (!provider.IsPathable(next, pathParams.PathabilityQueryMask))
                        reason = "NotPathableOutsideSnapshot";
                    else
                        reason = "OutsideSnapshotGroundCandidate";

                    counts.TryGetValue(reason, out int count);
                    counts[reason] = count + 1;
                    if (samples.Count < 16)
                        samples.Add($"({next.X},{next.Y}):{reason}");
                }
            }

            string summary = string.Join(",", counts
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}:{pair.Value}"));
            LogExperimentalAccessDebug(
                $"[ATD Access Tower Ground Frontier] start={start} reached={reachedGround.Count} " +
                $"frontier=[{summary}] samples=[{string.Join(";", samples)}]");
        }

        private static HashSet<Tile2i> SelectTowerRadialGroundGoals(
            Tile2i towerCenter,
            HashSet<Tile2i> towerReachableGround,
            int maxSteps,
            out string diagnostic)
        {
            var result = new HashSet<Tile2i>();
            var details = new List<string>();
            var directions = new[]
            {
                (Name: "E", Delta: new RelTile2i(1, 0)),
                (Name: "NE", Delta: new RelTile2i(1, 1)),
                (Name: "N", Delta: new RelTile2i(0, 1)),
                (Name: "NW", Delta: new RelTile2i(-1, 1)),
                (Name: "W", Delta: new RelTile2i(-1, 0)),
                (Name: "SW", Delta: new RelTile2i(-1, -1)),
                (Name: "S", Delta: new RelTile2i(0, -1)),
                (Name: "SE", Delta: new RelTile2i(1, -1)),
            };

            foreach (var direction in directions)
            {
                Tile2i? selected = null;
                int selectedStep = 0;
                for (int step = 1; step <= maxSteps; step++)
                {
                    Tile2i candidate = towerCenter + new RelTile2i(
                        direction.Delta.X * step,
                        direction.Delta.Y * step);
                    if (!towerReachableGround.Contains(candidate)) continue;
                    selected = candidate;
                    selectedStep = step;
                    result.Add(candidate);
                    break;
                }

                details.Add(selected.HasValue
                    ? $"{direction.Name}=({selected.Value.X},{selected.Value.Y})@{selectedStep}"
                    : $"{direction.Name}=none");
            }

            diagnostic = "directions=[" + string.Join(";", details) + "]";
            return result;
        }

        private static Tile2i GetTowerAccessPosition(
            IAreaManagingTower tower,
            Tile2i boundsMin,
            Tile2i boundsMax)
        {
            if (tower is MineTower mineTower)
                return mineTower.Prototype.Layout.Transform(
                    mineTower.Prototype.Area.Origin, mineTower.Transform);
            if (tower is ForestryTower forestryTower)
                return forestryTower.Prototype.Layout.Transform(
                    forestryTower.Prototype.Area.Origin, forestryTower.Transform);
            return GetTowerPosition(tower, boundsMin, boundsMax);
        }

        private static bool TryFindNearestTowerGroundSeed(
            IAreaManagingTower tower,
            HashSet<Tile2i> groundNodes,
            IPathabilityProvider provider,
            VehiclePathFindingParams pathParams,
            Tile2i origin,
            out Tile2i seed,
            AccessTileCoverage? captureCoverage = null)
        {
            if ((captureCoverage == null || captureCoverage.Contains(origin))
                && IsTowerGroundSeed(
                    tower, groundNodes, provider, pathParams, origin))
            {
                seed = origin;
                return true;
            }

            for (int radius = 1; radius <= RAMP_ACCESS_SEARCH_MARGIN_TILES; radius++)
            {
                for (int y = -radius; y <= radius; y++)
                {
                    if (TryUseTowerGroundSeed(tower, groundNodes, provider, pathParams, origin + new RelTile2i(-radius, y), out seed, captureCoverage)
                        || TryUseTowerGroundSeed(tower, groundNodes, provider, pathParams, origin + new RelTile2i(radius, y), out seed, captureCoverage))
                        return true;
                }

                for (int x = -radius + 1; x < radius; x++)
                {
                    if (TryUseTowerGroundSeed(tower, groundNodes, provider, pathParams, origin + new RelTile2i(x, -radius), out seed, captureCoverage)
                        || TryUseTowerGroundSeed(tower, groundNodes, provider, pathParams, origin + new RelTile2i(x, radius), out seed, captureCoverage))
                        return true;
                }
            }

            seed = origin;
            return false;
        }

        private static bool TryUseTowerGroundSeed(
            IAreaManagingTower tower,
            HashSet<Tile2i> groundNodes,
            IPathabilityProvider provider,
            VehiclePathFindingParams pathParams,
            Tile2i candidate,
            out Tile2i seed,
            AccessTileCoverage? captureCoverage = null)
        {
            if ((captureCoverage == null || captureCoverage.Contains(candidate))
                && IsTowerGroundSeed(
                    tower, groundNodes, provider, pathParams, candidate))
            {
                seed = candidate;
                return true;
            }

            seed = candidate;
            return false;
        }

        private static bool IsTowerGroundSeed(
            IAreaManagingTower tower,
            HashSet<Tile2i> groundNodes,
            IPathabilityProvider provider,
            VehiclePathFindingParams pathParams,
            Tile2i candidate)
        {
            if (!provider.IsPathable(candidate, pathParams.PathabilityQueryMask))
                return false;

            if (tower.Area.ContainsTile(candidate) && !groundNodes.Contains(candidate))
                return false;

            // Static-entity access positions can contain an isolated pathable pocket that
            // vanilla goals use as a docking point. It is not a usable ground component
            // for an accessway: require at least one cardinal exit and otherwise continue
            // the seed search outward to the surrounding vehicle-reachable terrain.
            foreach (RelTile2i direction in s_experimentalGroundDirections)
            {
                Tile2i neighbour = candidate + direction;
                if (tower.Area.ContainsTile(neighbour))
                {
                    if (groundNodes.Contains(neighbour)) return true;
                }
                else if (provider.IsPathable(neighbour, pathParams.PathabilityQueryMask))
                {
                    return true;
                }
            }
            return false;
        }

        private static IEnumerable<Tile2i> EnumerateAccessRectangle(
            Tile2i min, Tile2i max)
        {
            for (int x = min.X; x <= max.X; x++)
                for (int y = min.Y; y <= max.Y; y++)
                    yield return new Tile2i(x, y);
        }

        private static bool CoverageIntersectsDesignation(
            AccessTileCoverage coverage, Tile2i origin)
        {
            for (int y = 0; y <= 4; y++)
                for (int x = 0; x <= 4; x++)
                    if (coverage.Contains(origin + new RelTile2i(x, y)))
                        return true;
            return false;
        }

        private static IEnumerable<Tile2i> EnumerateAccessOrigins(
            int firstX, int firstY, Tile2i max, int extra)
        {
            for (int x = firstX; x <= max.X + extra; x += 4)
                for (int y = firstY; y <= max.Y + extra; y += 4)
                    yield return new Tile2i(x, y);
        }

        private static IEnumerable<Tile2i> EnumerateRequiredTerrainColumns(
            AccessTileCoverage searchOrigins)
        {
            var columns = new HashSet<Tile2i>();
            foreach (Tile2i origin in searchOrigins.EnumerateTiles())
            {
                columns.Add(origin);
                columns.Add(origin + new RelTile2i(4, 0));
                columns.Add(origin + new RelTile2i(0, 4));
                columns.Add(origin + new RelTile2i(4, 4));
            }
            foreach (Tile2i column in columns
                .OrderBy(tile => tile.Y).ThenBy(tile => tile.X))
                yield return column;
        }

        private static int ToHeight2(float height)
            => (int)Math.Round(height * 2f, MidpointRounding.AwayFromZero);
    }
}
