// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AutoTerrainDesignations.Clipboard;

/// <summary>One frozen selection. Only the relative pattern enters clipboard history.</summary>
internal sealed class TerrainCut
{
    private readonly TerrainDesignationSample[] m_sources;
    internal readonly TerrainDesignationPattern Pattern;

    private TerrainCut(TerrainDesignationSample[] sources, TerrainDesignationPattern pattern)
        => (m_sources, Pattern) = (sources, pattern);

    internal static TerrainCut? Capture(IEnumerable<TerrainDesignationSample> selection)
    {
        var sources = selection.ToArray();
        var pattern = TerrainDesignationPattern.Capture(sources, out _);
        return pattern == null ? null : new TerrainCut(sources, pattern);
    }

    // Read each source immediately before yielding it to the simulation.
    // The selection and its filters can already have been discarded.
    internal IEnumerable<TerrainDesignationSample> MatchingSources(
        Func<(int X, int Y), TerrainDesignationSample?> read)
    {
        foreach (var source in m_sources)
            if (TerrainCopyPlan.Compare(read(source.Origin), source) == TerrainCellStatus.Identical)
                yield return source;
    }
}
