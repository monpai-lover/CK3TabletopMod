using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public partial class PaperMapRenderer
    {
        // Main thread snapshots only tiles the game has changed. The full
        // coastline / elevation filter still runs on the existing worker.
        struct TileInput
        {
            internal Color32 Ground, Terrain;
            internal byte Biome, Tree, Water;
        }
        TileInput[] _sourceTiles;
        bool[] _inQueue;
        readonly Queue<WorldTile> _tileChanges = new Queue<WorldTile>();
        readonly HashSet<int> _terrainChunks = new HashSet<int>();
        int _lastDrain = -1;
        bool _wholeMapChanged, _forceTerrainSnapshot;

        void ResetTileCache()
        {
            _sourceTiles = null;
            _inQueue = null;
            _tileChanges.Clear();
            _terrainChunks.Clear();
            _lastDrain = -1;
            _wholeMapChanged = _forceTerrainSnapshot = false;
        }

        internal void QueueChange(WorldTile tile)
        {
            if (_inQueue == null || tile == null || Config.worldLoading ||
                _texWidth != MapBox.width || _texHeight != MapBox.height) return;
            int i = tile.y * _texWidth + tile.x;
            if ((uint)i >= _inQueue.Length || _inQueue[i]) return;
            _inQueue[i] = true;
            _tileChanges.Enqueue(tile);
        }

        void DrainTileChanges()
        {
            if (_terrainWorkerTask != null || _lastDrain == Time.frameCount) return;
            _lastDrain = Time.frameCount;
            int budget = Math.Min(2048, _tileChanges.Count);
            for (int j = 0; j < budget; j++)
            {
                WorldTile tile = _tileChanges.Dequeue();
                int idx = tile.y * _texWidth + tile.x;
                _inQueue[idx] = false;
                TileTypeBase type = tile.Type;
                if (type == null) continue;
                bool water = (type.ocean || type.liquid) && !type.lava;
                byte height = ComputeEffectiveRawElevation(tile, type);
                byte biome = ClassifyStructuralBiome(tile, type, water);
                TileInput prior = _sourceTiles[idx];
                byte waterFlag = water ? (byte)1 : (byte)0;
                bool shape = prior.Water != waterFlag || prior.Biome != biome ||
                    Math.Abs(height - prior.Terrain.r) >= 3;

                // Preserve the raw colour, trees and surface material for the
                // next terrain pass, even on non-structural changes.
                byte code = ClassifyBiome(tile, type, water);
                Color32 color = water
                    ? (code == 0 ? new Color32(138,124,96,255) : new Color32(174,150,110,255))
                    : type.color.a > 0 ? type.color
                    : tile.main_type != null && tile.main_type.color.a > 0 ? tile.main_type.color
                    : new Color32(126,152,92,255);
                color.a = 255;
                var b = tile.building;
                _sourceTiles[idx] = new TileInput
                {
                    Ground = color, Terrain = new Color32(height,code,128,0), Biome = biome, Water = waterFlag,
                    Tree = !water && b != null && b.asset != null &&
                        b.asset.building_type == BuildingType.Building_Tree && !b.chopped ? (byte)1 : (byte)0
                };
                if (!shape) continue;
                _terrainDirtyFlag = true;
                // Include adjacent chunks within the smoothing radius.
                int cols = (_texWidth + 63) >> 6;
                int y1 = Math.Min(_texHeight - 1, tile.y + 8) >> 6;
                int x1 = Math.Min(_texWidth - 1, tile.x + 8) >> 6;
                for (int y = Math.Max(0,tile.y - 8) >> 6; y <= y1; y++)
                    for (int x = Math.Max(0,tile.x - 8) >> 6; x <= x1; x++)
                        _terrainChunks.Add(y * cols + x);
            }
        }

        void NotifyChangedChunks()
        {
            var props = CK3Props3DRenderer.Instance;
            if (_sourceTiles != null && !_wholeMapChanged && props != null)
            {
                int cols = (_texWidth + 63) >> 6;
                foreach (int chunk in _terrainChunks)
                    props.MarkChunkDirtyAt((chunk % cols) << 6, (chunk / cols) << 6);
                props.AcceptTerrainChanges(_terrainVersion);
            }
            _wholeMapChanged = false;
            _terrainChunks.Clear();
        }
    }

    [HarmonyPatch(typeof(MapBox), nameof(MapBox.setTileDirty))]
    internal static class ResidentTerrainChanges
    {
        static void Postfix(WorldTile pTile)
        {
            if (ResidentWorld.Enabled && !Config.worldLoading)
                PaperMapRenderer.Instance?.QueueChange(pTile);
        }
    }
}
