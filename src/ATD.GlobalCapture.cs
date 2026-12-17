#if ATD_REPLAY_LAB
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AutoTerrainDesignations.Access;
using Mafi.Core.Buildings.Mine;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Console commands can arrive from the simulation thread. Only the ticker
    // may read the live world. A negative ID means a capture is in progress.
    private static int s_globalCapture;

    internal static string QueueGlobalCapture(int towerId)
        => towerId > 0 && Interlocked.CompareExchange(ref s_globalCapture, towerId, 0) == 0
            ? "Global capture queued." : "Invalid tower ID or capture already active.";

    internal static void TickGlobalCapture(bool paused)
    {
        int id = Volatile.Read(ref s_globalCapture);
        if (id <= 0) return;
        Interlocked.Exchange(ref s_globalCapture, -id);
        if (!paused || s_coroutineHost == null || s_entitiesManager == null
            || s_accesswayManager?.TryReadActive(out _, out _) == true)
        {
            s_log.Warning("[ATD Global Capture] Pause the world and finish active searches first.");
            Interlocked.Exchange(ref s_globalCapture, 0);
            return;
        }
        var tower = s_entitiesManager.GetAllEntitiesOfType<MineTower>()
            .FirstOrDefault(t => t.Id.Value == id);
        if (tower == null || !IsGlobalDestination(tower) || !ShouldGenerateAccessways(tower))
        {
            s_log.Warning($"[ATD Global Capture] Ineligible tower {id}.");
            Interlocked.Exchange(ref s_globalCapture, 0);
            return;
        }
        s_coroutineHost.StartCoroutine(CaptureGlobalSearch(tower));
    }

    private static IEnumerator CaptureGlobalSearch(MineTower tower)
    {
        var result = new PlannedTowerAccessResult { CaptureOnly = true };
        var slice = new ExperimentalAccessSliceControl { SliceBudgetMilliseconds = GetManagedAccesswaySliceBudgetMilliseconds() };
        var routine = RunCreateDesignationsAccessRampWithDebugGate(slice,
            RunGlobalPathfinder(tower, tower.Area, slice, result));
        try
        {
            s_log.Info($"[ATD Global Capture] tower={tower.Id} destination={tower.Area.BoundingBoxMin}..{tower.Area.BoundingBoxMax}");
            while (routine.MoveNext()) yield return routine.Current;
            var request = result.CapturedRequest;
            if (request == null)
            {
                s_log.Warning("[ATD Global Capture] No request. " + result.FailureReason);
                yield break;
            }
            string directory = Path.Combine(Path.GetDirectoryName(AccessSearchReplayRecorder.ResolveAssemblyPath(
                typeof(AutoDepthDesignation).Assembly))!, "artifacts", "global-captures");
            string path = Path.Combine(directory, $"tower-{tower.Id}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.atd.gz");
            s_log.Info("[ATD Global Capture] Writing " + path);
            var task = Task.Run(() =>
            {
                Directory.CreateDirectory(directory);
                using (var file = new FileStream(path + ".partial", FileMode.CreateNew, FileAccess.Write))
                using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
                    AccessReplayGraphCodec.WriteSearchInput(gzip, request);
                File.Move(path + ".partial", path);
            });
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) s_log.Exception(task.Exception!, "ATD Global Capture");
            else s_log.Info("[ATD Global Capture] Complete " + path);
        }
        finally
        {
            (routine as IDisposable)?.Dispose();
            slice.ActiveCapture?.Dispose();
            Interlocked.Exchange(ref s_globalCapture, 0);
        }
    }
}
#endif
