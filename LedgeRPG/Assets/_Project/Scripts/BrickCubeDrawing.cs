using System;

namespace Magi.LedgeRPG
{
    /// PRESENTATION of the cube terrain: where each cube is drawn, in world units. This is the one place the
    /// drawing constants live. Pure C#, no UnityEngine: BrickChunkBootstrap converts to Vector3, and
    /// LedgeRPG.BrickChunks.Tests checks the geometry with the Editor closed.
    ///
    /// Round 6 drew each cube 0.82 of a cell wide and kept 0.92 of its offset from its chunk centre. That left
    /// 0.10 grooves inside a chunk (the seam between the two layers included) and 0.26 between chunks.
    /// Round 7, owner: "remove the seams (spaces) between the cubes". Every cube is now drawn exactly over its
    /// own cell of the cube grid (CubeFill 1, ChunkPull 1), so face-sharing cubes touch over the whole shared face:
    ///   - inside a chunk, sideways and between its two layers;
    ///   - between chunks, sideways, including across the boundary between a row and its shifted neighbour row.
    /// With one chunk tier no chunk stands on another, so there is no vertical contact between chunks. Cubes
    /// that share no face meet at most along an edge or a corner; no two cubes overlap.
    ///
    /// No deliberate overlap is used against hairline cracks: every cell corner is a whole or half number,
    /// exact in float and double, so the two cubes on a shared face get bit-identical coordinates.
    public static class BrickCubeDrawing
    {
        /// World size of one cube cell, on every axis.
        public const double Pitch = 1.0;

        /// Cube edge as a fraction of the pitch. Round 6: 0.82.
        public const double CubeFill = 1.0;

        /// Fraction of a cube's offset from its chunk centre that is kept when drawing it. Round 6: 0.92.
        /// 1 means no pull toward the chunk centre.
        public const double ChunkPull = 1.0;

        /// Height of the chunks' centres, halfway up their two layers. Every chunk shares it (one tier).
        public static double ChunkMidY => (BrickChunkLayout.BaseLayer + BrickChunkLayout.LayersPerChunk * 0.5) * Pitch;

        /// Height of the top faces of the top layer: the terrain surface under the hex grid.
        public static double TopY =>
            ChunkMidY + (BrickChunkLayout.LayersPerChunk - 1) * 0.5 * Pitch * ChunkPull + CubeFill * Pitch * 0.5;

        /// Height of the bottom faces of the bottom layer: the base elevation every chunk shares.
        public static double BaseY =>
            ChunkMidY - (BrickChunkLayout.LayersPerChunk - 1) * 0.5 * Pitch * ChunkPull - CubeFill * Pitch * 0.5;

        /// Centre of a chunk: the middle of its footprint, halfway up its two layers.
        public static void ChunkCentre(BrickChunk chunk, out double x, out double y, out double z)
        {
            var origin = BrickChunkLayout.OriginOf(chunk);
            double half = BrickChunkLayout.Size * 0.5;
            x = (origin.X + half) * Pitch;
            y = ChunkMidY;
            z = (origin.Z + half) * Pitch;
        }

        /// Where a cube is drawn: the centre of its cell of the cube grid, moved toward its chunk centre by
        /// (1 - ChunkPull). With ChunkPull 1 that is exactly the cell centre.
        public static void CubeCentre(BrickCube cube, out double x, out double y, out double z)
        {
            ChunkCentre(BrickChunkLayout.ChunkOf(cube), out double cx, out double cy, out double cz);
            double lx = (cube.X + 0.5) * Pitch, ly = (cube.Y + 0.5) * Pitch, lz = (cube.Z + 0.5) * Pitch;
            x = cx + (lx - cx) * ChunkPull;
            y = cy + (ly - cy) * ChunkPull;
            z = cz + (lz - cz) * ChunkPull;
        }

        /// The box a cube is drawn as.
        public static BrickBox CubeExtent(BrickCube cube)
        {
            CubeCentre(cube, out double x, out double y, out double z);
            double half = CubeFill * Pitch * 0.5;
            return new BrickBox(x - half, x + half, y - half, y + half, z - half, z + half);
        }

        /// Round 8: chunks stack in tiers (BrickTerrain.TierOf), so a cube can sit above layer 1, where
        /// CubeCentre's one-tier BrickChunkLayout.ChunkOf(BrickCube) refuses it. The same rule for any tier: the
        /// centre of the cube's cell, moved toward its own chunk's centre in its own tier by (1 - ChunkPull).
        /// Tier 0 gives exactly CubeCentre; with ChunkPull 1 every tier gives the cell centre.
        public static void TieredCubeCentre(BrickCube cube, out double x, out double y, out double z)
        {
            ChunkCentre(BrickChunkLayout.ChunkOf(cube.Cell), out double cx, out _, out double cz);
            double cy = ChunkMidY + BrickTerrain.TierOf(cube.Y) * BrickChunkLayout.LayersPerChunk * Pitch;
            double lx = (cube.X + 0.5) * Pitch, ly = (cube.Y + 0.5) * Pitch, lz = (cube.Z + 0.5) * Pitch;
            x = cx + (lx - cx) * ChunkPull;
            y = cy + (ly - cy) * ChunkPull;
            z = cz + (lz - cz) * ChunkPull;
        }

        /// The box a cube of any tier is drawn as.
        public static BrickBox TieredCubeExtent(BrickCube cube)
        {
            TieredCubeCentre(cube, out double x, out double y, out double z);
            double half = CubeFill * Pitch * 0.5;
            return new BrickBox(x - half, x + half, y - half, y + half, z - half, z + half);
        }
    }

    /// An axis-aligned box in world units.
    public readonly struct BrickBox
    {
        public double MinX { get; }
        public double MaxX { get; }
        public double MinY { get; }
        public double MaxY { get; }
        public double MinZ { get; }
        public double MaxZ { get; }

        public BrickBox(double minX, double maxX, double minY, double maxY, double minZ, double maxZ)
        {
            MinX = minX; MaxX = maxX; MinY = minY; MaxY = maxY; MinZ = minZ; MaxZ = maxZ;
        }

        /// Volume shared with another box; 0 when the two only touch or are apart.
        public double OverlapVolume(BrickBox o)
        {
            double dx = Math.Min(MaxX, o.MaxX) - Math.Max(MinX, o.MinX);
            double dy = Math.Min(MaxY, o.MaxY) - Math.Max(MinY, o.MinY);
            double dz = Math.Min(MaxZ, o.MaxZ) - Math.Max(MinZ, o.MinZ);
            return dx > 0 && dy > 0 && dz > 0 ? dx * dy * dz : 0.0;
        }

        public override string ToString() =>
            "[" + MinX + ".." + MaxX + "] x [" + MinY + ".." + MaxY + "] x [" + MinZ + ".." + MaxZ + "]";
    }
}
