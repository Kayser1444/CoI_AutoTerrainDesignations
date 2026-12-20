// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using AutoTerrainDesignations.Clipboard;
using Mafi;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    private interface ITerrainClipboardEdit
    {
        void Apply();
    }

    private sealed class TerrainCutRequest(int world, TerrainCut cut) : ITerrainClipboardEdit
    {
        private volatile bool m_complete;
        internal bool Complete => m_complete;

        public void Apply()
        {
            bool farmlandChanged = false;
            try
            {
                if (!IsWorldGenerationActive(world)) return;
                foreach (var source in cut.MatchingSources(Read))
                {
                    var tile = new Tile2i(source.Origin.X, source.Origin.Y);
                    if (source.OriginalType == TerrainDesignationKind.Farmland)
                    {
                        // The job may have moved from preparation to filling.
                        // Only remove work the current ownership record matches.
                        RemoveOwnedFarmlandWork(tile, source.Targets.NW);
                        farmlandChanged |= RetireDisplacedFarmland(tile);
                    }
                    else
                        s_desigManager!.RemoveDesignation(tile);
                }
            }
            catch (Exception ex) { s_log.Exception(ex, "TerrainCut"); }
            finally
            {
                try { if (farmlandChanged) FinishFarmlandIntentEdits(); }
                finally { m_complete = true; }
            }
        }

        private static TerrainDesignationSample? Read((int X, int Y) origin) =>
            TerrainSelection.ReadSource(new Tile2i(origin.X, origin.Y), s_farmlandIntent, ReadOrdinaryDesignation);
    }
}
