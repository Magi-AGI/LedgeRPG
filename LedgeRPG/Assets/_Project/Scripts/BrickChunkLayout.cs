using System;

namespace Magi.LedgeRPG
{
    /// A cube world chunked in a bricklayer pattern. Round 5 built the owner's first description, a flat 4x4
    /// chunk; round 6 applies his correction: "When I said 4x4, I meant the minimal 2x2x2 cube composed
    /// of 8 cubes total, sorry." Still in force from round 5: the chunks are "offset in something like a
    /// bricklayer pattern ... [corresponding] to the same arrangement that you'd have for a hex map", and
    /// "keeping them all level in the vertical dimension".
    ///
    /// So a chunk is a true cube of cubes: Size cubes along X, Size along Z and LayersPerChunk (= Size)
    /// along Y, i.e. 2 x 2 x 2 = 8 cubes in two layers of four. There is exactly one tier of chunks: every
    /// chunk's lowest layer is BaseLayer, and cubes exist only in layers BaseLayer .. BaseLayer + 1. The
    /// only verticality in the world is a chunk's own two layers.
    ///
    /// Horizontally, a chunk's footprint is Size x Size cells on one unbroken square grid of integer
    /// (X, Z); each cell is a column of LayersPerChunk cubes. Chunks run in rows along X, and every odd
    /// chunk row is shifted +RowShift cells (half a chunk: one cube) along X, like courses of bricks.
    /// Because the shift is a whole number of cubes:
    ///   - chunks still partition the cube volume exactly: no gaps, no overlaps;
    ///   - each chunk shares a face with exactly six others, all in its own tier: one on either side in
    ///     its own row, and two in each neighbouring row. That is the adjacency of an "odd-r" hex map (odd
    ///     rows shoved right), and no chunk touches another at a corner or edge only.
    ///
    /// What does NOT carry over to a coarser level: in a brick layout, no vertical line runs along chunk
    /// edges in two adjacent chunk rows. Even rows break at multiples of Size (even X), odd rows halfway
    /// between (odd X). So a coarser block with straight sides must cut chunks in half, and a coarser block
    /// made of whole 2 x 2 groups of chunks must have zigzag sides. LedgeRPG.BrickChunks.Tests pins down
    /// both facts, and that 7-chunk "flowers" (a chunk and its six neighbours) do tile exactly.
    ///
    /// Pure C#, no UnityEngine. The Unity demo compiles this file into Magi.LedgeRPG, and
    /// LedgeRPG.BrickChunks.Tests links the same file, so its tests run with the Editor closed.
    ///
    /// Supported domain: cells within +/-MaxCoordinate on each axis, which is far beyond any map and keeps
    /// all arithmetic here clear of overflow. Negative coordinates use floor division, so cell (-1, -1)
    /// belongs to the chunk just below and to the left of the origin. Outside the domain, ChunkOf,
    /// OriginOf, CellsOf, CubesOf, Neighbours, ToAxial and ColourIndex throw ArgumentOutOfRangeException.
    /// Known limitation (round-5 review, deferred): the chunk guard admits the outermost ring of chunks
    /// whose cells straddle +/-MaxCoordinate, so near that edge CellsOf, CubesOf and Neighbours can name a
    /// cell or chunk that the guards then refuse. Nothing near the origin is affected.
    public static class BrickChunkLayout
    {
        /// A chunk is Size cubes along X and along Z: a 2 x 2 footprint.
        public const int Size = 2;

        /// Odd chunk rows are shifted this many cubes along +X: half a chunk, one cube.
        public const int RowShift = Size / 2;

        /// Cube layers in a chunk, along Y. A chunk is a cube of cubes, so this equals Size.
        public const int LayersPerChunk = Size;

        /// The single chunk tier: every chunk's bottom layer is this layer, and no cube exists below it or
        /// above BaseLayer + LayersPerChunk - 1. All chunk bases sit at the same elevation.
        public const int BaseLayer = 0;

        /// Footprint cells in a chunk: Size x Size columns of cubes.
        public const int CellsPerChunk = Size * Size;

        /// Cubes in a chunk: CellsPerChunk columns x LayersPerChunk layers = 2 x 2 x 2 = 8.
        public const int CubesPerChunk = CellsPerChunk * LayersPerChunk;

        /// Largest supported |X| or |Z| for a cell.
        public const int MaxCoordinate = 1 << 28;

        /// Largest supported |Column| or |Row| for a chunk; covers every chunk that holds a supported cell.
        public const int MaxChunkCoordinate = MaxCoordinate / Size + 1;

        public static bool IsShiftedRow(int chunkRow) => (chunkRow & 1) != 0;

        /// Cells by which a chunk row is shifted along +X: 0 for even rows, RowShift for odd rows.
        public static int RowOffset(int chunkRow) => IsShiftedRow(chunkRow) ? RowShift : 0;

        /// The one chunk that contains a cell.
        public static BrickChunk ChunkOf(BrickCell cell)
        {
            GuardCell(cell);
            int row = FloorDiv(cell.Z, Size);
            int column = FloorDiv(cell.X - RowOffset(row), Size);
            return new BrickChunk(column, row);
        }

        /// The chunk's lowest-X, lowest-Z cell.
        public static BrickCell OriginOf(BrickChunk chunk)
        {
            GuardChunk(chunk);
            return new BrickCell(chunk.Column * Size + RowOffset(chunk.Row), chunk.Row * Size);
        }

        /// The chunk's Size x Size footprint cells, row by row from its origin.
        public static BrickCell[] CellsOf(BrickChunk chunk)
        {
            var origin = OriginOf(chunk);
            var cells = new BrickCell[CellsPerChunk];
            int i = 0;
            for (int dz = 0; dz < Size; dz++)
                for (int dx = 0; dx < Size; dx++)
                    cells[i++] = new BrickCell(origin.X + dx, origin.Z + dz);
            return cells;
        }

        /// The one chunk that contains a cube. Cubes exist only in the single chunk tier, so a cube below
        /// BaseLayer or above the chunks' top layer belongs to no chunk and is refused.
        public static BrickChunk ChunkOf(BrickCube cube)
        {
            GuardCube(cube);
            return ChunkOf(cube.Cell);
        }

        /// The chunk's CubesPerChunk cubes: layer by layer from BaseLayer, each layer row by row from the
        /// chunk's origin.
        public static BrickCube[] CubesOf(BrickChunk chunk)
        {
            var cells = CellsOf(chunk);
            var cubes = new BrickCube[CubesPerChunk];
            int i = 0;
            for (int layer = 0; layer < LayersPerChunk; layer++)
                foreach (var cell in cells)
                    cubes[i++] = new BrickCube(cell.X, BaseLayer + layer, cell.Z);
            return cubes;
        }

        /// The six chunks that share a face with this one, all in the same tier (their footprints share an
        /// edge): west, east, then two in the row below and two in the row above. Even rows reach one column
        /// left into those rows; shifted rows reach one right.
        public static BrickChunk[] Neighbours(BrickChunk chunk)
        {
            GuardChunk(chunk);
            int c = chunk.Column;
            int r = chunk.Row;
            int lean = IsShiftedRow(r) ? 0 : -1;
            return new[]
            {
                new BrickChunk(c - 1, r),
                new BrickChunk(c + 1, r),
                new BrickChunk(c + lean, r - 1),
                new BrickChunk(c + lean + 1, r - 1),
                new BrickChunk(c + lean, r + 1),
                new BrickChunk(c + lean + 1, r + 1),
            };
        }

        /// Axial hex coordinates (q, r) of a chunk, in the "odd-r" convention, so hex-map maths applies
        /// to chunks directly.
        public static void ToAxial(BrickChunk chunk, out int q, out int r)
        {
            GuardChunk(chunk);
            r = chunk.Row;
            q = chunk.Column - (chunk.Row - (chunk.Row & 1)) / 2;
        }

        /// 0, 1 or 2, chosen so that no two edge-sharing chunks get the same value: the three-colouring
        /// every hex map has. The demo tints chunks with it, so every chunk differs from all six neighbours.
        public static int ColourIndex(BrickChunk chunk)
        {
            ToAxial(chunk, out int q, out int r);
            return Mod(q - r, 3);
        }

        /// Integer division rounding toward negative infinity: FloorDiv(-1, 2) == -1. The divisor must be
        /// positive; that also rules out the int.MinValue / -1 overflow.
        public static int FloorDiv(int a, int b)
        {
            if (b <= 0) throw new ArgumentOutOfRangeException(nameof(b), b, "FloorDiv needs a positive divisor");
            int q = a / b;
            if (a % b != 0 && (a < 0) != (b < 0)) q--;
            return q;
        }

        private static int Mod(int a, int m)
        {
            int x = a % m;
            return x < 0 ? x + m : x;
        }

        private static void GuardCell(BrickCell cell)
        {
            if (cell.X > MaxCoordinate || cell.X < -MaxCoordinate || cell.Z > MaxCoordinate || cell.Z < -MaxCoordinate)
                throw new ArgumentOutOfRangeException(nameof(cell), cell,
                    "brick-chunk cell coordinates must lie within +/-" + MaxCoordinate);
        }

        private static void GuardChunk(BrickChunk chunk)
        {
            if (chunk.Column > MaxChunkCoordinate || chunk.Column < -MaxChunkCoordinate ||
                chunk.Row > MaxChunkCoordinate || chunk.Row < -MaxChunkCoordinate)
                throw new ArgumentOutOfRangeException(nameof(chunk), chunk,
                    "brick-chunk chunk coordinates must lie within +/-" + MaxChunkCoordinate);
        }

        private static void GuardCube(BrickCube cube)
        {
            if (cube.Y < BaseLayer || cube.Y >= BaseLayer + LayersPerChunk)
                throw new ArgumentOutOfRangeException(nameof(cube), cube,
                    "the world has one chunk tier: cube layers run " + BaseLayer + " to " + (BaseLayer + LayersPerChunk - 1));
            GuardCell(cube.Cell);
        }
    }

    /// One footprint cell: integer (X, Z) on the horizontal square grid. Inside the chunk tier each cell
    /// is a column of LayersPerChunk cubes.
    public readonly struct BrickCell : IEquatable<BrickCell>
    {
        public int X { get; }
        public int Z { get; }

        public BrickCell(int x, int z)
        {
            X = x;
            Z = z;
        }

        public bool Equals(BrickCell other) => X == other.X && Z == other.Z;
        public override bool Equals(object obj) => obj is BrickCell o && Equals(o);
        public override int GetHashCode() { unchecked { return (X * 397) ^ Z; } }
        public override string ToString() => "(" + X + "," + Z + ")";
        public static bool operator ==(BrickCell a, BrickCell b) => a.Equals(b);
        public static bool operator !=(BrickCell a, BrickCell b) => !a.Equals(b);
    }

    /// One cube of the world: footprint cell (X, Z) and layer Y, counted up from BrickChunkLayout.BaseLayer
    /// (0 = bottom layer, 1 = top layer).
    public readonly struct BrickCube : IEquatable<BrickCube>
    {
        public int X { get; }
        public int Y { get; }
        public int Z { get; }

        public BrickCube(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// The footprint cell this cube stands on.
        public BrickCell Cell => new BrickCell(X, Z);

        public bool Equals(BrickCube other) => X == other.X && Y == other.Y && Z == other.Z;
        public override bool Equals(object obj) => obj is BrickCube o && Equals(o);
        public override int GetHashCode() { unchecked { return (X * 397) ^ (Y * 7919) ^ Z; } }
        public override string ToString() => "(" + X + "," + Y + "," + Z + ")";
        public static bool operator ==(BrickCube a, BrickCube b) => a.Equals(b);
        public static bool operator !=(BrickCube a, BrickCube b) => !a.Equals(b);
    }

    /// One 2 x 2 x 2 chunk: Column counts along X within its chunk Row, and Row counts along Z. There is
    /// one chunk tier, so a chunk needs no vertical coordinate.
    public readonly struct BrickChunk : IEquatable<BrickChunk>
    {
        public int Column { get; }
        public int Row { get; }

        public BrickChunk(int column, int row)
        {
            Column = column;
            Row = row;
        }

        public bool Equals(BrickChunk other) => Column == other.Column && Row == other.Row;
        public override bool Equals(object obj) => obj is BrickChunk o && Equals(o);
        public override int GetHashCode() { unchecked { return (Column * 397) ^ Row; } }
        public override string ToString() => "[" + Column + "," + Row + "]";
        public static bool operator ==(BrickChunk a, BrickChunk b) => a.Equals(b);
        public static bool operator !=(BrickChunk a, BrickChunk b) => !a.Equals(b);
    }
}
