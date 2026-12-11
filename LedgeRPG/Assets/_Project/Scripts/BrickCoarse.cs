using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    // Round 9, owner: "let's see a proposal for how to essentially merge, like fuse or split these chunks and the cubes
    // inside so that we don't overwhelm ourselves with too many cubes, but also we have a good approximation for the
    // terrain underneath ... don't overdo it ... just do your best to try to create a rough scaling."
    //
    // SCALING, a rough prototype: the COARSE VIEW of the terrain. The fine cubes (BrickTerrain) stay the only truth;
    // this view is derived from them whenever it is needed and never written back. Cells, links, picking, the walker
    // and every cost keep using the fine terrain at every zoom.
    //
    // My choice, not inherited: fuse the cubes INSIDE each 2 x 2 x 2 chunk; do not group whole chunks. A chunk
    // becomes one block spanning its solid layers when each of its layers is uniform (all four cubes solid, or all
    // four air) and its top solid layer is one terrain kind. The block takes that top kind: the surface you walk on
    // is exact, and a lower layer of another kind (rock under sand) is hidden inside the block, so the block's sides
    // show the top kind. That colour is the one approximation this level makes. A chunk that is not uniform (a step
    // or hole inside its 2 x 2 footprint) is not fused: its cubes are listed one by one, so this view can never invent
    // or erase a surface. Gaps survive because air layers are never fused: the tunnel under the bridge stays open.

    /// What the terrain is drawn as: the fine cubes (the truth), or the coarse view derived from them.
    public enum BrickDetail
    {
        Fine,
        Coarse,
    }

    /// One box of the coarse view, in cube units: x in [MinX, MinX + SizeX), layers [Bottom, Top), z in
    /// [MinZ, MinZ + SizeZ). Fused: a whole chunk's solid layers as one block; otherwise one cube of a chunk that
    /// could not be fused.
    public readonly struct CoarseBlock
    {
        public BrickChunk Column { get; }
        public int Tier { get; }
        public int MinX { get; }
        public int MinZ { get; }
        public int SizeX { get; }
        public int SizeZ { get; }
        public int Bottom { get; }
        public int Top { get; }
        public BrickTerrainKind Kind { get; }
        public bool Fused { get; }

        public CoarseBlock(BrickChunk column, int tier, int minX, int minZ, int sizeX, int sizeZ, int bottom, int top,
                           BrickTerrainKind kind, bool fused)
        {
            Column = column; Tier = tier; MinX = minX; MinZ = minZ; SizeX = sizeX; SizeZ = sizeZ;
            Bottom = bottom; Top = top; Kind = kind; Fused = fused;
        }

        /// The fine cubes this block stands for.
        public IEnumerable<BrickCube> Cubes()
        {
            for (int y = Bottom; y < Top; y++)
                for (int z = MinZ; z < MinZ + SizeZ; z++)
                    for (int x = MinX; x < MinX + SizeX; x++)
                        yield return new BrickCube(x, y, z);
        }

        public override string ToString() =>
            $"{Column} t{Tier} at ({MinX},{Bottom},{MinZ}) size ({SizeX},{Top - Bottom},{SizeZ}) {Kind}{(Fused ? "" : " unfused")}";
    }

    public static class BrickCoarse
    {
        /// The coarse view of the given columns: per column, per chunk tier from the bottom, one fused block per
        /// chunk where possible, otherwise its solid cubes one by one. Layers at hideFromLayer and above (the cutaway)
        /// are left out, exactly as in the fine view.
        public static List<CoarseBlock> Blocks(BrickTerrain terrain, IEnumerable<BrickChunk> columns, int hideFromLayer)
        {
            var blocks = new List<CoarseBlock>();
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));
            if (terrain.Count == 0) return blocks;
            int highestShown = Math.Min(terrain.MaxY, hideFromLayer - 1);
            int lowTier = BrickTerrain.TierOf(terrain.MinY), highTier = BrickTerrain.TierOf(highestShown);
            foreach (var column in columns)
            {
                var footprint = BrickChunkLayout.CellsOf(column);
                var origin = BrickChunkLayout.OriginOf(column);
                for (int tier = lowTier; tier <= highTier; tier++)
                {
                    int first = tier * BrickChunkLayout.LayersPerChunk;
                    int end = Math.Min(first + BrickChunkLayout.LayersPerChunk, highestShown + 1);
                    if (TryFuse(terrain, footprint, first, end, out int bottom, out int top, out var kind))
                    {
                        if (top > bottom)
                            blocks.Add(new CoarseBlock(column, tier, origin.X, origin.Z, BrickChunkLayout.Size, BrickChunkLayout.Size,
                                                       bottom, top, kind, fused: true));
                        continue;
                    }
                    for (int y = first; y < end; y++)
                        foreach (var cell in footprint)
                            if (terrain.TryGetKind(new BrickCube(cell.X, y, cell.Z), out var k))
                                blocks.Add(new CoarseBlock(column, tier, cell.X, cell.Z, 1, 1, y, y + 1, k, fused: false));
                }
            }
            return blocks;
        }

        /// A chunk's shown layers [first, end) fuse when each is uniform, the solid ones form one run, and the top
        /// solid layer is one kind. An all-air chunk fuses to nothing (bottom == top).
        private static bool TryFuse(BrickTerrain terrain, BrickCell[] footprint, int first, int end,
                                    out int bottom, out int top, out BrickTerrainKind kind)
        {
            bottom = top = first;
            kind = default;
            bool inRun = false, runEnded = false;
            for (int y = first; y < end; y++)
            {
                int solid = 0;
                foreach (var cell in footprint)
                    if (terrain.IsSolid(cell.X, y, cell.Z)) solid++;
                if (solid != 0 && solid != footprint.Length) return false; // a step or hole inside the footprint
                if (solid == 0)
                {
                    if (inRun) runEnded = true;
                    continue;
                }
                if (runEnded) return false;                                // solid, air, solid: two runs
                if (!inRun) bottom = y;
                inRun = true;
                top = y + 1;
            }
            if (!inRun) return true;
            bool first1 = true;
            foreach (var cell in footprint)
            {
                terrain.TryGetKind(new BrickCube(cell.X, top - 1, cell.Z), out var k);
                if (first1) kind = k;
                else if (k != kind) return false;                          // a mixed top surface stays as cubes
                first1 = false;
            }
            return true;
        }

        /// The coarse view read back as terrain: every block's cubes, in the block's kind. Used by the tests to show
        /// the view invents and erases nothing walkable.
        public static BrickTerrain AsTerrain(IEnumerable<CoarseBlock> blocks)
        {
            var terrain = new BrickTerrain();
            foreach (var block in blocks)
                foreach (var cube in block.Cubes())
                    terrain.Set(cube, block.Kind);
            return terrain;
        }
    }
}
