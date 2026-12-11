using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// The hex-like movement grid laid over the cube tops (round 7). Owner: "overlay a hex-like grid over the top
    /// of the cubes, as a way of simulating hex-like movement, even though we know that the actual terrain is
    /// represented by these cubes in the lower logical layer." The cubes stay the terrain; this is a surface layer
    /// with one hexagon per chunk. It is not a new coordinate system: every hex is named by its chunk.
    ///
    /// Three things are kept apart:
    ///   TOPOLOGY      which chunk a move may reach from which: BrickChunkLayout.Neighbours (six inside the
    ///                 board), unchanged. CanStep is exactly that relation, and nothing here alters it.
    ///   PRESENTATION  the drawn hexagons. Their exact vertices are defined here; line widths, colours and the
    ///                 lift above the cube tops are cosmetic constants in BrickChunkBootstrap.
    ///   PICKING       the one rule that turns a point on the overlay plane into a cell: the hexagon that
    ///                 contains it (Pick). That is not "the chunk that owns the cube under the point". Near a
    ///                 chunk border the two differ, because a hexagon reaches over corners of its neighbours'
    ///                 cubes and gives up the corners of its own. The highlight, the HUD and the marker all use Pick.
    ///
    /// Geometry. With Pitch 1, chunk centres sit at (2q + r + 1, 2r + 1) in cube units, where (q, r) are the
    /// chunk's odd-r axial coordinates: horizontal pitch 2, row pitch 2, odd rows offset 1. That is a regular
    /// pointy-top hex lattice stretched along Z by 2 / sqrt(3). The hexagon around each centre has vertices
    /// (0, +4/3), (+1, +2/3), (+1, -2/3), (0, -4/3), (-1, -2/3), (-1, +2/3), with area 4, the same as the 2 x 2
    /// chunk footprint. These hexagons tile the plane exactly, and each of a hexagon's six edges is shared with
    /// exactly one of the six chunks Neighbours returns. A point at offset (u, v) from a centre lies in the
    /// hexagon when |u| <= 1, |2u - 3v| <= 4 and |2u + 3v| <= 4. Exact work uses integers in thirds of a cube.
    public static class BrickHexGrid
    {
        private const int S = BrickChunkLayout.Size;
        private static readonly double Sqrt13 = Math.Sqrt(13.0);

        /// Vertex offsets from a hex centre, in thirds of a cube, in order around the hexagon:
        /// N (top point), NE, SE, S (bottom point), SW, NW. Edge i runs from vertex i to vertex (i + 1) mod 6, so
        /// edge 0 faces NE, 1 E, 2 SE, 3 SW, 4 W, 5 NW. For Size 2: (0,4) (3,2) (3,-2) (0,-4) (-3,-2) (-3,2).
        public static readonly int[] VertexDx3 = { 0, 3 * S / 2, 3 * S / 2, 0, -3 * S / 2, -3 * S / 2 };
        public static readonly int[] VertexDz3 = { 2 * S, S, -S, -2 * S, -S, S };

        /// A hexagon's area in square thirds of a cube: the chunk footprint, Size x Size cubes (36 for Size 2).
        public const int AreaInSquareThirds = 9 * S * S;

        /// Centre of a chunk's hexagon, in thirds of a cube: the chunk centre.
        public static HexPoint3 Centre3(BrickChunk chunk)
        {
            var origin = BrickChunkLayout.OriginOf(chunk);
            return new HexPoint3(3 * origin.X + 3 * S / 2, 3 * origin.Z + 3 * S / 2);
        }

        /// The hexagon's six vertices, in thirds of a cube, N first and then clockwise seen from above.
        public static HexPoint3[] Vertices3(BrickChunk chunk)
        {
            var c = Centre3(chunk);
            var vertices = new HexPoint3[6];
            for (int i = 0; i < 6; i++) vertices[i] = new HexPoint3(c.X3 + VertexDx3[i], c.Z3 + VertexDz3[i]);
            return vertices;
        }

        /// The hexagon's six edges; edge i joins vertex i and vertex i + 1.
        public static HexEdge3[] Edges3(BrickChunk chunk)
        {
            var v = Vertices3(chunk);
            var edges = new HexEdge3[6];
            for (int i = 0; i < 6; i++) edges[i] = new HexEdge3(v[i], v[(i + 1) % 6]);
            return edges;
        }

        /// The chunk on the other side of edge i, found from geometry alone. Neighbouring hexagons mirror each
        /// other through their shared edge, so that chunk's centre is this centre plus twice the offset of the
        /// edge midpoint. The tests check that these six are exactly BrickChunkLayout.Neighbours.
        public static BrickChunk NeighbourAcross(BrickChunk chunk, int edge)
        {
            var c = Centre3(chunk);
            int next = (edge + 1) % 6;
            return ChunkAtCentre3(c.X3 + VertexDx3[edge] + VertexDx3[next], c.Z3 + VertexDz3[edge] + VertexDz3[next]);
        }

        /// Exact test of the point (xn / den, zn / den), in cube units: +1 strictly inside the chunk's hexagon,
        /// 0 on its boundary, -1 outside.
        public static int Classify(BrickChunk chunk, long xn, long zn, long den)
        {
            if (den <= 0) throw new ArgumentOutOfRangeException(nameof(den), den, "denominator must be positive");
            var c = Centre3(chunk);
            long u = 3 * xn - c.X3 * den; // 3 * den * (x - centre x)
            long v = 3 * zn - c.Z3 * den; // 3 * den * (z - centre z)
            long sides = 3 * den * S / 2;  // |u| <= S / 2, scaled
            long slants = 3 * den * 2 * S; // |2u - 3v| <= 2S and |2u + 3v| <= 2S, scaled
            long f1 = Math.Abs(u), f2 = Math.Abs(2 * u - 3 * v), f3 = Math.Abs(2 * u + 3 * v);
            if (f1 > sides || f2 > slants || f3 > slants) return -1;
            if (f1 == sides || f2 == slants || f3 == slants) return 0;
            return 1;
        }

        /// How far inside the chunk's hexagon (x, z) lies, in cube units: positive inside, 0 on an edge,
        /// negative outside. Used to choose between candidate hexagons for floating-point input.
        public static double Margin(BrickChunk chunk, double x, double z)
        {
            var c = Centre3(chunk);
            double u = x - c.X3 / 3.0, v = z - c.Z3 / 3.0;
            double sides = S * 0.5 - Math.Abs(u);
            double slantA = (2.0 * S - Math.Abs(2 * u - 3 * v)) / Sqrt13;
            double slantB = (2.0 * S - Math.Abs(2 * u + 3 * v)) / Sqrt13;
            return Math.Min(sides, Math.Min(slantA, slantB));
        }

        /// PICKING, the one rule: the chunk whose hexagon contains the point (x, z) on the overlay plane, in cube
        /// units (world units, since Pitch is 1). A point on a shared edge or vertex goes to the lowest row, then
        /// the lowest column, among the hexagons touching it. Always returns a chunk; whether that chunk is on
        /// the board is the board's question (PickOnBoard). Agrees with PickExact except within about 1e-12 of
        /// an edge, where floating point cannot tell the sides apart.
        public static BrickChunk Pick(double x, double z)
        {
            var home = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(x), (int)Math.Floor(z)));
            var best = home;
            double bestMargin = Margin(home, x, z);
            foreach (var n in BrickChunkLayout.Neighbours(home))
            {
                double m = Margin(n, x, z);
                if (m > bestMargin || (m == bestMargin && Before(n, best)))
                {
                    best = n;
                    bestMargin = m;
                }
            }
            return best;
        }

        /// PICKING, exact form of Pick for the point (xn / den, zn / den) in cube units: the lowest row, then
        /// column, among the chunks whose closed hexagon contains the point.
        public static BrickChunk PickExact(long xn, long zn, long den)
        {
            var home = BrickChunkLayout.ChunkOf(new BrickCell((int)FloorDiv(xn, den), (int)FloorDiv(zn, den)));
            BrickChunk? best = null;
            if (Classify(home, xn, zn, den) >= 0) best = home;
            foreach (var n in BrickChunkLayout.Neighbours(home))
                if (Classify(n, xn, zn, den) >= 0 && (!best.HasValue || Before(n, best.Value)))
                    best = n;
            if (!best.HasValue)
                throw new InvalidOperationException("no candidate hexagon contains (" + xn + "/" + den + ", " + zn + "/" + den + ")");
            return best.Value;
        }

        /// PICKING on a finite board: the picked hexagon if its chunk is on the board, otherwise nothing. Points
        /// just past the board's edge, and the outer corners of edge cubes that lie in an off-board chunk's
        /// hexagon, pick nothing. So do NaN and points beyond PickLimit (a ray that grazes the overlay plane).
        public static BrickChunk? PickOnBoard(double x, double z, Func<BrickChunk, bool> onBoard)
        {
            if (!(Math.Abs(x) < PickLimit && Math.Abs(z) < PickLimit)) return null;
            var hex = Pick(x, z);
            return onBoard(hex) ? hex : (BrickChunk?)null;
        }

        /// PickOnBoard ignores points this far from the origin or farther; well inside BrickChunkLayout's domain.
        public const double PickLimit = BrickChunkLayout.MaxCoordinate / 2;

        /// TOPOLOGY, used for the movement demo: a marker may step from one chunk to another exactly when they
        /// are neighbours. Staying put is not a step.
        public static bool CanStep(BrickChunk from, BrickChunk to) =>
            from != to && Array.IndexOf(BrickChunkLayout.Neighbours(from), to) >= 0;

        /// PRESENTATION: every edge of the given chunks' hexagons, each exactly once (deduplicated by its two
        /// endpoints). An edge shared by two given chunks is interior; an edge whose other side is not given is
        /// part of the board's outer boundary.
        public static List<GridEdge> GridEdges(IEnumerable<BrickChunk> chunks)
        {
            var ordered = new List<BrickChunk>(new HashSet<BrickChunk>(chunks));
            ordered.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Column.CompareTo(b.Column));
            var byEdge = new Dictionary<HexEdge3, GridEdge>();
            var result = new List<GridEdge>();
            foreach (var chunk in ordered)
                foreach (var edge in Edges3(chunk))
                {
                    if (byEdge.TryGetValue(edge, out var existing))
                    {
                        existing.AddSecond(chunk);
                        continue;
                    }
                    var added = new GridEdge(edge, chunk);
                    byEdge[edge] = added;
                    result.Add(added);
                }
            return result;
        }

        /// A coordinate in thirds of a cube, as world units.
        public static double ToWorld(int thirds) => thirds / 3.0 * BrickCubeDrawing.Pitch;

        private static bool Before(BrickChunk a, BrickChunk b) => a.Row < b.Row || (a.Row == b.Row && a.Column < b.Column);

        private static long FloorDiv(long a, long b)
        {
            long q = a / b;
            if (a % b != 0 && (a < 0) != (b < 0)) q--;
            return q;
        }

        private static BrickChunk ChunkAtCentre3(int x3, int z3)
        {
            if (x3 % 3 != 0 || z3 % 3 != 0)
                throw new InvalidOperationException("(" + x3 + ", " + z3 + ") thirds is not a chunk centre");
            int originX = x3 / 3 - S / 2, originZ = z3 / 3 - S / 2;
            int row = BrickChunkLayout.FloorDiv(originZ, S);
            int column = BrickChunkLayout.FloorDiv(originX - BrickChunkLayout.RowOffset(row), S);
            var chunk = new BrickChunk(column, row);
            if (Centre3(chunk) != new HexPoint3(x3, z3))
                throw new InvalidOperationException("(" + x3 + ", " + z3 + ") thirds is not a chunk centre");
            return chunk;
        }
    }

    /// A point in thirds of a cube on the overlay plane (X3 = 3x, Z3 = 3z).
    public readonly struct HexPoint3 : IEquatable<HexPoint3>
    {
        public int X3 { get; }
        public int Z3 { get; }

        public HexPoint3(int x3, int z3)
        {
            X3 = x3;
            Z3 = z3;
        }

        public bool Equals(HexPoint3 other) => X3 == other.X3 && Z3 == other.Z3;
        public override bool Equals(object obj) => obj is HexPoint3 o && Equals(o);
        public override int GetHashCode() { unchecked { return (X3 * 397) ^ Z3; } }
        public override string ToString() => "(" + X3 + "/3," + Z3 + "/3)";
        public static bool operator ==(HexPoint3 a, HexPoint3 b) => a.Equals(b);
        public static bool operator !=(HexPoint3 a, HexPoint3 b) => !a.Equals(b);
        internal bool Precedes(HexPoint3 o) => X3 < o.X3 || (X3 == o.X3 && Z3 < o.Z3);
    }

    /// An undirected hexagon edge in thirds of a cube, stored with its endpoints in a fixed order so the same
    /// edge seen from either of its two hexagons is equal.
    public readonly struct HexEdge3 : IEquatable<HexEdge3>
    {
        public HexPoint3 A { get; }
        public HexPoint3 B { get; }

        public HexEdge3(HexPoint3 p, HexPoint3 q)
        {
            if (q.Precedes(p)) { A = q; B = p; }
            else { A = p; B = q; }
        }

        public bool Equals(HexEdge3 other) => A == other.A && B == other.B;
        public override bool Equals(object obj) => obj is HexEdge3 o && Equals(o);
        public override int GetHashCode() { unchecked { return (A.GetHashCode() * 7919) ^ B.GetHashCode(); } }
        public override string ToString() => A + "-" + B;
        public static bool operator ==(HexEdge3 a, HexEdge3 b) => a.Equals(b);
        public static bool operator !=(HexEdge3 a, HexEdge3 b) => !a.Equals(b);
    }

    /// One drawn grid edge: the hexagon(s) it belongs to. Interior edges have two; boundary edges one.
    public sealed class GridEdge
    {
        public HexEdge3 Edge { get; }
        public BrickChunk First { get; }
        public BrickChunk? Second { get; private set; }
        public bool IsBoundary => !Second.HasValue;

        public GridEdge(HexEdge3 edge, BrickChunk first)
        {
            Edge = edge;
            First = first;
        }

        internal void AddSecond(BrickChunk chunk)
        {
            if (Second.HasValue)
                throw new InvalidOperationException("edge " + Edge + " already belongs to " + First + " and " + Second.Value);
            Second = chunk;
        }
    }
}
