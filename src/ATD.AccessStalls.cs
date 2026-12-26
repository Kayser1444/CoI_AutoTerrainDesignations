using System;
using System.Collections.Generic;
using System.Linq;
using AutoTerrainDesignations.Access;
using Mafi;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // A negative route search starts observation. Require a second sample
    // after a full simulated minute, regardless of pauses or game speed.
    private static readonly Duration AccessStallDelay = Duration.FromSec(60);

    private static void ClassifyStalls(AccessWatch watch,
        IReadOnlyDictionary<Tile2i, AccessHeightProfile> profiles, SimStep now)
    {
        var current = new HashSet<Tile2i>();
        watch.Uncertain = 0;
        var terrain = s_desigManager!.TerrainManager;
        watch.Blocked.RemoveAll(cluster =>
        {
            bool stalled = true;
            foreach (var t in cluster)
            {
                var order = s_desigManager.GetDesignationAt(t).ValueOrNull;
                if (order == null || order.IsFulfilled) { stalled = false; continue; }
                var target = profiles[t];
                float remaining = 0;
                for (int y = 0; y <= 4; y++)
                for (int x = 0; x <= 4; x++)
                {
                    var offset = new RelTile2i(x, y);
                    remaining += Math.Abs(terrain.GetHeight(t + offset).Value.ToFloat()
                        - order.GetTargetHeightAt(offset).Value.ToFloat());
                }
                current.Add(t);
                var since = now;
                if (watch.Stalls.TryGetValue(t, out var last) && last.Target.Equals(target)
                    && remaining >= last.Remaining) since = last.Since;
                watch.Stalls[t] = (target, remaining, since);
                if (now - since < AccessStallDelay) stalled = false;
            }
            if (!stalled) watch.Uncertain++;
            return !stalled;
        });
        foreach (var old in watch.Stalls.Keys.Where(t => !current.Contains(t)).ToArray())
            watch.Stalls.Remove(old);
    }
}
