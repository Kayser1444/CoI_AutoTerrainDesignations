// Auto Terrain Designations
// Copyright (c) 2026 Kayser
// Licensed under the MIT License.
using System;
using System.Threading;
using AutoTerrainDesignations.Clipboard;
using Mafi;
using Mafi.Core;
using Mafi.Core.Prototypes;
using Mafi.Core.Terrain.Designation;
using Kind = AutoTerrainDesignations.Clipboard.TerrainDesignationKind;

namespace AutoTerrainDesignations;

public static partial class AutoDepthDesignation
{
    // Both the synchronized preview and simulation see the intended final
    // Farmland height, even when there is no native preparation order yet.
    private abstract class TerrainPasteSites : ITerrainPlacementSites
    {
        public abstract bool IsUnlocked(Kind type);

        protected static TerrainDesignationProto? NativeProto(Kind type) => type switch
        {
            Kind.Mining => s_miningProto,
            Kind.Dumping => s_dumpingProto,
            Kind.Leveling => s_levelingProto,
            _ => null
        };

        public bool Allows((int X, int Y) origin, Kind type)
        {
            var tile = new Tile2i(origin.X, origin.Y);
            if (type == Kind.Farmland && !IsFarmlandOriginValid(tile)) return false;
            // Vanilla checks bounds, grid and occupancy independently of the
            // four target heights. The planner validates those after snapping.
            return s_desigManager!.IsDesignationAllowed(new DesignationData(tile, HeightTilesI.Zero), out _);
        }

        public TerrainDesignationSample? Read((int X, int Y) origin)
        {
            var tile = new Tile2i(origin.X, origin.Y);
            var manager = s_desigManager!;
            if (!manager.TerrainManager.IsValidCoord(tile)) return null;
            if (s_farmlandIntent.TryGetValue(tile, out int h))
                return new TerrainDesignationSample(origin.X, origin.Y, Kind.Farmland, (h, h, h, h));
            var live = manager.GetDesignationAt(tile).ValueOrNull;
            return live == null ? null : NativeSample(live);
        }
    }

    // The controller owns the only reference that can consume this result.
    // Leaving placement or recalling a pattern detaches it without undoing
    // an accepted click. No controller, cursor or renderer crosses the queue.
    private sealed class TerrainPasteRequest(int world, TerrainCopyPlan plan)
        : TerrainPasteSites, ITerrainClipboardEdit
    {
        private int m_changed = -1;
        internal int Changed => Volatile.Read(ref m_changed);
        internal bool InCurrentWorld => IsWorldGenerationActive(world);

        public override bool IsUnlocked(Kind type)
        {
            if (s_protosDb == null) return false;
            if (type == Kind.Farmland && !s_farmlandEnabled) return false;
            if (type != Kind.Farmland && NativeProto(type)?.IsUnlockedAndAvailable != true) return false;
            return type switch
            {
                Kind.Mining => s_protosDb.TryGetProto(IdsCore.Buildings.MineTower, out Proto tower)
                    && tower.IsUnlockedAndAvailable,
                Kind.Dumping => true,
                Kind.Leveling or Kind.Farmland => s_protosDb.TryGetProto(IdsCore.Technology.TerrainLeveling, out Proto tech)
                    && tech.IsUnlockedAndAvailable,
                _ => false
            };
        }

        public void Apply()
        {
            int changed = 0;
            bool farmlandChanged = false;
            try
            {
                if (!InCurrentWorld) return;
                try { plan.Apply(this, TryWrite, out changed); }
                finally
                {
                    if (farmlandChanged) FinishFarmlandIntentEdits();
                }
            }
            catch (Exception ex) { s_log.Exception(ex, "TerrainPaste"); }
            finally { Volatile.Write(ref m_changed, changed); }

            bool TryWrite(TerrainDesignationSample cell)
            {
                var manager = s_desigManager!;
                var tile = new Tile2i(cell.Origin.X, cell.Origin.Y);
                if (cell.OriginalType == Kind.Farmland)
                {
                    int height = cell.Targets.NW;
                    if (!IsFarmlandHeightRepresentable(height) || cell.Targets != (height, height, height, height))
                        return false;
                    PaintFarmlandCell(manager, tile, height);
                    farmlandChanged = true;
                    return true;
                }

                if (!manager.AddOrReplaceDesignation(NativeProto(cell.OriginalType)!, cell.ToDesignationData()))
                    return false;
                farmlandChanged |= RetireDisplacedFarmland(tile);
                return true;
            }
        }
    }
}
