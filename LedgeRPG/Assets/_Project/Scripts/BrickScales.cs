using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    // Round 10, owner: "remember that at the different scales, we want the definition of each space or chunk to be
    // redefined as well, so that means that we would want the hexagons redrawn at the higher scales such that they
    // represent the new chunks with their offsets ... Is the hexagonal grid just a projection from the above onto the
    // terrain? and how do we handle that for like the different variations and elevation like the over and under the
    // bridge". Amendment 1, owner: "if at the default scale that you showed there are eight cubes to a chunk, then at
    // the next highest scale there would be eight chunks to a super chunk, basically, right? Assuming that you do it as
    // like a power two for each scale ... powers of 2 cubed, since we're in 3D."
    //
    // So each level doubles the extent on every axis: a cube; a chunk = 2 x 2 x 2 cubes; a super-chunk = 2 x 2 x 2
    // chunks; a super-super-chunk = 2 x 2 x 2 super-chunks. Eight child VOLUME slots per parent, air slots included.
    // The cells (spaces) of the three scales are the columns of levels 1, 2 and 3:
    //   Fine         a chunk column, round 8's hex, pitch 2 cubes; terrain drawn in cubes.
    //   Parent       a super-chunk column, pitch 4; terrain drawn in chunk-sized blocks (BrickScaleBlocks).
    //   Grandparent  a super-super-chunk column, pitch 8; terrain drawn in super-chunk-sized blocks.
    //
    // THE STAGGER ADJUSTMENT (round 5's finding: in the bricklayer layout no straight vertical line runs along chunk
    // edges in two neighbouring chunk rows, so a straight-sided 4 x 4 block cuts the shifted row's chunks in half).
    // Exact ownership of whole children is still possible, and kept: a parent takes two chunk rows (2R, 2R + 1) and in
    // BOTH the same two chunk columns 2C + o and 2C + o + 1, where o = R & 1, and two chunk tiers. The cost is its
    // footprint's shape: the upper chunk row sits one cube right of the lower, so a parent is a staggered 4 x 4, not a
    // square; and every second parent row moves one chunk right, the bricklayer pattern again one level up. The same
    // rule repeats at every level, so each level's centres form the level below's lattice scaled by 2, moved right by
    // a per-level offset: 0 at level 1, 0.5 cube at level 2, 1.5 cubes at level 3 (it grows by 2^(L-3) per level).
    //
    // Four things are kept apart, in names and on screen (amendment 1, section 3):
    //   1. VOLUME OWNERSHIP: which child slots, and so which fine cubes, a parent owns. Exact 3D containment.
    //   2. PROJECTION: the hexagon drawn for a cell at its scale: the fine hexagon scaled by the level's pitch, centred
    //      on the middle of the cell's owned footprint. It is NOT the union of the children's hexagons: four (or
    //      sixteen) small hexagons never tile a big one (BrickScalesTests measures where they disagree).
    //   3. FOOTPRINT: the ground the owned volume actually covers (its member hexes): same area as the projection,
    //      a staggered shape.
    //   4. SURFACES, and movement: what is walkable inside a cell. A projection gives a footprint, never a floor: from
    //      above the road under the bridge is hidden, yet it is a floor. So a cell holds a short list of surfaces
    //      (CoarseSurface): connected sheets of its own fine walkable cells, each covering a hex at most once, at their
    //      exact floors. The deck and the road under it are never one surface. The fine cells, links and costs stay the
    //      authority; nothing here moves a unit or makes up a cost.
    //
    // Pure C#, no UnityEngine: BrickChunkBootstrap draws this, LedgeRPG.BrickChunks.Tests checks it.

    public enum BrickScale
    {
        Fine = 0,
        Parent = 1,
        Grandparent = 2,
    }

    /// A cell (space) at one scale: a column of that scale's level (1 chunk, 2 super-chunk, 3 super-super-chunk),
    /// named by its column and row at that level. A cell cut by the board's edge keeps its name and shape and simply
    /// owns fewer columns on the board.
    public readonly struct CoarseCell : IEquatable<CoarseCell>
    {
        public BrickScale Scale { get; }
        public int Column { get; }
        public int Row { get; }

        public CoarseCell(BrickScale scale, int column, int row)
        {
            Scale = scale;
            Column = column;
            Row = row;
        }

        /// Level of the cell's columns: 1 (chunk) for Fine, 2 for Parent, 3 for Grandparent.
        public int Level => (int)Scale + 1;
        public bool Equals(CoarseCell other) => Scale == other.Scale && Column == other.Column && Row == other.Row;
        public override bool Equals(object obj) => obj is CoarseCell o && Equals(o);
        public override int GetHashCode() { unchecked { return ((Column * 397) ^ Row) * 3 + (int)Scale; } }
        /// "[1,2]" (fine), "P[0,1]" (parent), "G[0,0]" (grandparent).
        public override string ToString() =>
            (Scale == BrickScale.Parent ? "P" : Scale == BrickScale.Grandparent ? "G" : "") + "[" + Column + "," + Row + "]";
        public static bool operator ==(CoarseCell a, CoarseCell b) => a.Equals(b);
        public static bool operator !=(CoarseCell a, CoarseCell b) => !a.Equals(b);
    }

    /// One volume slot of a level: level 0 a cube (Column = x, Row = z, Tier = layer), level 1 a chunk (its chunk
    /// column, row and tier), level 2 a super-chunk, level 3 a super-super-chunk. Air slots are slots too.
    public readonly struct BrickSlot : IEquatable<BrickSlot>
    {
        public int Level { get; }
        public int Column { get; }
        public int Row { get; }
        public int Tier { get; }

        public BrickSlot(int level, int column, int row, int tier)
        {
            Level = level;
            Column = column;
            Row = row;
            Tier = tier;
        }

        public bool Equals(BrickSlot o) => Level == o.Level && Column == o.Column && Row == o.Row && Tier == o.Tier;
        public override bool Equals(object obj) => obj is BrickSlot o && Equals(o);
        public override int GetHashCode() { unchecked { return (((Column * 397) ^ Row) * 31 + Tier) * 7 + Level; } }
        public override string ToString() => "L" + Level + "[" + Column + "," + Row + "] t" + Tier;
        public static bool operator ==(BrickSlot a, BrickSlot b) => a.Equals(b);
        public static bool operator !=(BrickSlot a, BrickSlot b) => !a.Equals(b);
    }

    /// A point in sixths of a cube on the horizontal plane: every glyph corner of every level is exact in sixths.
    public readonly struct Point6 : IEquatable<Point6>
    {
        public long X6 { get; }
        public long Z6 { get; }

        public Point6(long x6, long z6)
        {
            X6 = x6;
            Z6 = z6;
        }

        public double X => X6 / 6.0;
        public double Z => Z6 / 6.0;
        public bool Equals(Point6 o) => X6 == o.X6 && Z6 == o.Z6;
        public override bool Equals(object obj) => obj is Point6 o && Equals(o);
        public override int GetHashCode() { unchecked { return (X6.GetHashCode() * 397) ^ Z6.GetHashCode(); } }
        public override string ToString() => "(" + X6 + "/6," + Z6 + "/6)";
        internal bool Precedes(Point6 o) => X6 < o.X6 || (X6 == o.X6 && Z6 < o.Z6);
    }

    /// An undirected glyph edge, endpoints in a fixed order so the edge seen from either side is equal.
    public readonly struct Edge6 : IEquatable<Edge6>
    {
        public Point6 A { get; }
        public Point6 B { get; }

        public Edge6(Point6 p, Point6 q)
        {
            if (q.Precedes(p)) { A = q; B = p; }
            else { A = p; B = q; }
        }

        public double Length => Math.Sqrt((B.X - A.X) * (B.X - A.X) + (B.Z - A.Z) * (B.Z - A.Z));
        public bool Equals(Edge6 o) => A.Equals(o.A) && B.Equals(o.B);
        public override bool Equals(object obj) => obj is Edge6 o && Equals(o);
        public override int GetHashCode() { unchecked { return (A.GetHashCode() * 7919) ^ B.GetHashCode(); } }
        public override string ToString() => A + "-" + B;
    }

    public static class BrickScales
    {
        public static string NameOf(BrickScale scale) =>
            scale == BrickScale.Fine ? "fine" : scale == BrickScale.Parent ? "parent" : "grandparent";

        /// Chunk columns a cell owns: 1, 4 or 16 (2^(level-1) squared).
        public static int ColumnsPerCell(BrickScale scale) => 1 << (2 * (int)scale);

        /// The level of the blocks the terrain is drawn in at a scale: 0 cubes, 1 chunks, 2 super-chunks.
        public static int BlockLevelOf(BrickScale scale) => (int)scale;

        /// The hex pitch of a scale, in cubes: 2, 4, 8.
        public static int PitchOf(BrickScale scale) => 2 << (int)scale;

        /// Edge of a slot of a level, in cubes: 1, 2, 4, 8.
        public static int SlotSize(int level) => 1 << level;

        // ------------------------------------------------------------------ 1. volume ownership

        /// The parent column (one level up) of a column: rows 2R and 2R + 1 go to row R; in both, columns 2C + o and
        /// 2C + o + 1 go to column C, with o = R & 1 (the stagger adjustment).
        public static (int column, int row) ParentColumn(int column, int row)
        {
            int r = BrickChunkLayout.FloorDiv(row, 2);
            int o = r & 1;
            return (BrickChunkLayout.FloorDiv(column - o, 2), r);
        }

        /// The four child columns (one level down) of a column: lower row first, then by column.
        public static (int column, int row)[] ChildColumns(int column, int row)
        {
            int o = row & 1;
            return new[]
            {
                (2 * column + o, 2 * row), (2 * column + o + 1, 2 * row),
                (2 * column + o, 2 * row + 1), (2 * column + o + 1, 2 * row + 1),
            };
        }

        /// The slot one level up that owns this one.
        public static BrickSlot ParentOf(BrickSlot slot)
        {
            if (slot.Level == 0)
            {
                var chunk = BrickChunkLayout.ChunkOf(new BrickCell(slot.Column, slot.Row));
                return new BrickSlot(1, chunk.Column, chunk.Row, BrickChunkLayout.FloorDiv(slot.Tier, 2));
            }
            var (c, r) = ParentColumn(slot.Column, slot.Row);
            return new BrickSlot(slot.Level + 1, c, r, BrickChunkLayout.FloorDiv(slot.Tier, 2));
        }

        /// A slot's eight children, air or not: lower tier first, each tier as ChildColumns (for a chunk, its 2 x 2
        /// footprint cubes, row by row).
        public static BrickSlot[] ChildrenOf(BrickSlot slot)
        {
            if (slot.Level < 1) throw new ArgumentOutOfRangeException(nameof(slot), slot, "a cube has no children");
            var children = new BrickSlot[8];
            int i = 0;
            for (int dt = 0; dt < 2; dt++)
            {
                int tier = 2 * slot.Tier + dt;
                if (slot.Level == 1)
                    foreach (var cell in BrickChunkLayout.CellsOf(new BrickChunk(slot.Column, slot.Row)))
                        children[i++] = new BrickSlot(0, cell.X, cell.Z, tier);
                else
                    foreach (var (c, r) in ChildColumns(slot.Column, slot.Row))
                        children[i++] = new BrickSlot(slot.Level - 1, c, r, tier);
            }
            return children;
        }

        /// Every cube a slot owns (8^level), air included.
        public static IEnumerable<BrickCube> CubesOf(BrickSlot slot)
        {
            if (slot.Level == 0)
            {
                yield return new BrickCube(slot.Column, slot.Tier, slot.Row);
                yield break;
            }
            foreach (var child in ChildrenOf(slot))
                foreach (var cube in CubesOf(child))
                    yield return cube;
        }

        /// The cell of a scale that owns a fine hex (chunk column).
        public static CoarseCell CellOf(BrickChunk hex, BrickScale scale)
        {
            int c = hex.Column, r = hex.Row;
            for (int k = 0; k < (int)scale; k++) (c, r) = ParentColumn(c, r);
            return new CoarseCell(scale, c, r);
        }

        /// Every fine hex (chunk column) a cell owns, on any board or none, in (row, column) order.
        public static List<BrickChunk> MembersOf(CoarseCell cell)
        {
            var columns = new List<(int, int)> { (cell.Column, cell.Row) };
            for (int k = 0; k < (int)cell.Scale; k++)
            {
                var next = new List<(int, int)>();
                foreach (var (c, r) in columns) next.AddRange(ChildColumns(c, r));
                columns = next;
            }
            var members = new List<BrickChunk>();
            foreach (var (c, r) in columns) members.Add(new BrickChunk(c, r));
            members.Sort(ByRowThenColumn);
            return members;
        }

        /// The six cells of the same scale around this one. Each level's columns are laid out like chunk columns (a
        /// bricklayer lattice), so they are BrickChunkLayout's six neighbours in that level's own coordinates.
        public static CoarseCell[] NeighboursOf(CoarseCell cell)
        {
            var n = BrickChunkLayout.Neighbours(new BrickChunk(cell.Column, cell.Row));
            var result = new CoarseCell[6];
            for (int k = 0; k < 6; k++) result[k] = new CoarseCell(cell.Scale, n[k].Column, n[k].Row);
            return result;
        }

        // ------------------------------------------------------------------ 2. projection: a hexagon per level

        /// How far right of a plain doubling a level's centres sit, in sixths of a cube: 0 (level 1), 3 (level 2,
        /// half a cube), 9 (level 3, a cube and a half). Each level adds 2^(L - 3) cubes.
        public static long OffsetX6(int level)
        {
            long sixths = 0;
            for (int l = 2; l <= level; l++) sixths += 6L * (1L << l) / 8; // 2^(l - 3) cubes
            return sixths;
        }

        /// The centre of a cell's hexagon, in sixths: the middle of the hexes it owns.
        public static Point6 Centre6(CoarseCell cell)
        {
            long s = 1L << (cell.Level - 1); // scale against the fine hexagon
            long x = 2L * cell.Column + (cell.Row & 1) + 1, z = 2L * cell.Row + 1; // the level-1 lattice point
            return new Point6(6 * s * x + OffsetX6(cell.Level), 6 * s * z);
        }

        /// The hexagon drawn for a cell: the fine hexagon (BrickHexGrid) scaled by 2^(level - 1) about the cell's
        /// centre, corners N, NE, SE, S, SW, NW (clockwise seen from above), in sixths.
        public static Point6[] GlyphVertices6(CoarseCell cell)
        {
            var c = Centre6(cell);
            long s = 1L << (cell.Level - 1);
            var v = new Point6[6];
            for (int i = 0; i < 6; i++)
                v[i] = new Point6(c.X6 + 2 * s * BrickHexGrid.VertexDx3[i], c.Z6 + 2 * s * BrickHexGrid.VertexDz3[i]);
            return v;
        }

        /// The glyph's six edges; edge i joins corners i and i + 1, the side it shares with NeighbourAcross(i) as in
        /// BrickHexGrid (the level's lattice is the chunk lattice, scaled).
        public static Edge6[] GlyphEdges6(CoarseCell cell)
        {
            var v = GlyphVertices6(cell);
            var edges = new Edge6[6];
            for (int i = 0; i < 6; i++) edges[i] = new Edge6(v[i], v[(i + 1) % 6]);
            return edges;
        }

        /// Exact test of a point (in sixths) against a cell's hexagon: +1 strictly inside, 0 on the outline, -1 outside.
        public static int GlyphClassify(CoarseCell cell, long x6, long z6)
        {
            var c = Centre6(cell);
            long s = 1L << (cell.Level - 1);
            long u = x6 - c.X6, v = z6 - c.Z6;
            long f1 = Math.Abs(u) - 6 * s, f2 = Math.Abs(2 * u - 3 * v) - 24 * s, f3 = Math.Abs(2 * u + 3 * v) - 24 * s;
            long worst = Math.Max(f1, Math.Max(f2, f3));
            return worst < 0 ? 1 : worst == 0 ? 0 : -1;
        }

        /// PICKING at a scale's own pitch: the cell whose hexagon contains (x, z), in cubes. The level's hexagons are
        /// the chunk hexagons scaled by 2^(level - 1) and moved right by the level's offset, so this undoes that and asks
        /// BrickHexGrid.Pick. Not the fine hex with coarse decoration.
        public static CoarseCell PickCell(BrickScale scale, double x, double z)
        {
            int level = (int)scale + 1;
            double s = 1 << (level - 1);
            var chunk = BrickHexGrid.Pick((x - OffsetX6(level) / 6.0) / s, z / s);
            return new CoarseCell(scale, chunk.Column, chunk.Row);
        }

        // ------------------------------------------------------------------ 3. footprint

        /// The true outline of a set of hexes: every hexagon edge whose other side is not in the set.
        public static List<(BrickChunk hex, int index, HexEdge3 edge)> FootprintOutline(IEnumerable<BrickChunk> hexes)
        {
            var set = new HashSet<BrickChunk>(hexes);
            var ordered = new List<BrickChunk>(set);
            ordered.Sort(ByRowThenColumn);
            var outline = new List<(BrickChunk, int, HexEdge3)>();
            foreach (var hex in ordered)
            {
                var edges = BrickHexGrid.Edges3(hex);
                for (int i = 0; i < 6; i++)
                    if (!set.Contains(BrickHexGrid.NeighbourAcross(hex, i))) outline.Add((hex, i, edges[i]));
            }
            return outline;
        }

        // ------------------------------------------------------------------ the projection laid onto the floors

        /// Splits a segment (in cubes) into the pieces that lie over each fine hex, as parameters t0 < t1. A piece that
        /// runs exactly along an edge between two hexes is listed for both. Which hexes a line passes over is all a
        /// projection from above can say; it says nothing about any floor.
        public static List<(double t0, double t1, BrickChunk hex)> SplitOverHexes(double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az;
            double len2 = dx * dx + dz * dz;
            var candidates = new HashSet<BrickChunk>();
            int samples = (int)Math.Ceiling(Math.Sqrt(len2) / 0.25) + 1;
            for (int k = 0; k <= samples; k++)
            {
                double t = (double)k / samples;
                var hex = BrickHexGrid.Pick(ax + t * dx, az + t * dz);
                candidates.Add(hex);
                foreach (var n in BrickChunkLayout.Neighbours(hex)) candidates.Add(n);
            }
            var ts = new List<double> { 0.0, 1.0 };
            foreach (var hex in candidates)
                foreach (var e in BrickHexGrid.Edges3(hex))
                {
                    double ex = e.A.X3 / 3.0, ez = e.A.Z3 / 3.0;
                    double fx = e.B.X3 / 3.0 - ex, fz = e.B.Z3 / 3.0 - ez;
                    double wx = ex - ax, wz = ez - az;
                    double denom = dx * fz - dz * fx;
                    if (Math.Abs(denom) < 1e-12)
                    {
                        if (Math.Abs(wx * dz - wz * dx) > 1e-9) continue; // parallel and apart
                        AddParameter(ts, (wx * dx + wz * dz) / len2);   // collinear: the fine edge's two ends
                        AddParameter(ts, ((wx + fx) * dx + (wz + fz) * dz) / len2);
                        continue;
                    }
                    double s = (wx * dz - wz * dx) / denom;
                    if (s < -1e-12 || s > 1.0 + 1e-12) continue;
                    AddParameter(ts, (wx * fz - wz * fx) / denom);
                }
            ts.Sort();
            var pieces = new List<(double, double, BrickChunk)>();
            for (int k = 0; k + 1 < ts.Count; k++)
            {
                double t0 = ts[k], t1 = ts[k + 1];
                if (t1 - t0 < 1e-9) continue;
                double mx = ax + 0.5 * (t0 + t1) * dx, mz = az + 0.5 * (t0 + t1) * dz;
                BrickChunk? inside = null;
                double best = 1e-9;
                var onEdge = new List<BrickChunk>();
                foreach (var hex in candidates)
                {
                    double m = BrickHexGrid.Margin(hex, mx, mz);
                    if (m > best) { best = m; inside = hex; }
                    else if (Math.Abs(m) <= 1e-9) onEdge.Add(hex);
                }
                if (inside.HasValue) pieces.Add((t0, t1, inside.Value));
                else
                {
                    onEdge.Sort(ByRowThenColumn);
                    foreach (var hex in onEdge) pieces.Add((t0, t1, hex));
                }
            }
            return pieces;
        }

        private static void AddParameter(List<double> ts, double t)
        {
            if (t <= 1e-12 || t >= 1.0 - 1e-12) return;
            foreach (var x in ts)
                if (Math.Abs(x - t) < 1e-9) return;
            ts.Add(t);
        }

        /// The hexagons of one scale laid onto the floors: every glyph edge of the level's cells (each once), split over
        /// the fine hexes, and each piece drawn on EVERY walkable cell of its hex that `include` admits (the cutaway), at
        /// the height `heightOf` gives that cell (its display height at this scale). Under the bridge a line is drawn on
        /// the road as well as on the deck: a projection says where a line goes, and each floor carries its own copy.
        /// Pieces over hexes off the board, or with no walkable cell, are not drawn: that is all a cell cut by the
        /// board's edge loses.
        public static List<DrapedPiece> DrapeGlyphs(BrickScaleLevel level, Func<WalkCell, bool> include, Func<WalkCell, double> heightOf)
        {
            var pieces = new List<DrapedPiece>();
            var seen = new HashSet<Edge6>();
            foreach (var cell in level.Cells)
                foreach (var edge in GlyphEdges6(cell))
                {
                    if (!seen.Add(edge)) continue;
                    double ax = edge.A.X, az = edge.A.Z, dx = edge.B.X - ax, dz = edge.B.Z - az;
                    foreach (var (t0, t1, hex) in SplitOverHexes(ax, az, edge.B.X, edge.B.Z))
                        foreach (var walk in level.Grid.CellsIn(hex))
                        {
                            if (include != null && !include(walk)) continue;
                            double h = heightOf != null ? heightOf(walk) : walk.Floor;
                            pieces.Add(new DrapedPiece(ax + t0 * dx, az + t0 * dz, ax + t1 * dx, az + t1 * dz, walk, h, edge));
                        }
                }
            return pieces;
        }

        // ------------------------------------------------------------------ helpers

        public static int ByRowThenColumn(BrickChunk a, BrickChunk b) =>
            a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Column.CompareTo(b.Column);
    }

    /// One piece of a glyph edge, over one fine hex, drawn on one walkable cell of that hex at a height (the cell's
    /// display height at the scale). World x and z in cubes (Pitch 1).
    public readonly struct DrapedPiece
    {
        public double AX { get; }
        public double AZ { get; }
        public double BX { get; }
        public double BZ { get; }
        public WalkCell Cell { get; }
        public double Height { get; }
        public Edge6 GlyphEdge { get; }

        public DrapedPiece(double ax, double az, double bx, double bz, WalkCell cell, double height, Edge6 glyphEdge)
        {
            AX = ax; AZ = az; BX = bx; BZ = bz; Cell = cell; Height = height; GlyphEdge = glyphEdge;
        }

        public double Length => Math.Sqrt((BX - AX) * (BX - AX) + (BZ - AZ) * (BZ - AZ));
    }

    /// 4. A surface of a cell: a connected sheet of its own fine walkable cells, covering each of its hexes at most
    /// once, with its exact height range and terrain mix. Derived from the fine cells and links, never the other way.
    public sealed class CoarseSurface
    {
        private readonly HashSet<WalkCell> _set;
        private readonly HashSet<BrickChunk> _hexes;

        internal CoarseSurface(CoarseCell cell, int index, List<WalkCell> members, BrickWalkGrid grid)
        {
            Cell = cell;
            Index = index;
            members.Sort((a, b) => a.Column.Row != b.Column.Row ? a.Column.Row.CompareTo(b.Column.Row)
                : a.Column.Column != b.Column.Column ? a.Column.Column.CompareTo(b.Column.Column) : a.Floor.CompareTo(b.Floor));
            Members = members;
            _set = new HashSet<WalkCell>(members);
            _hexes = new HashSet<BrickChunk>();
            var mix = new SortedDictionary<BrickTerrainKind, int>();
            MinFloor = int.MaxValue;
            MaxFloor = int.MinValue;
            foreach (var m in members)
            {
                _hexes.Add(m.Column);
                MinFloor = Math.Min(MinFloor, m.Floor);
                MaxFloor = Math.Max(MaxFloor, m.Floor);
                var kind = grid.TerrainOf(m);
                mix[kind] = mix.TryGetValue(kind, out int n) ? n + 1 : 1;
            }
            Mix = mix;
        }

        public CoarseCell Cell { get; }
        /// 1-based, in the order the sheets were grown (lowest seed first).
        public int Index { get; }
        public IReadOnlyList<WalkCell> Members { get; }
        public int MinFloor { get; }
        public int MaxFloor { get; }
        public IReadOnlyDictionary<BrickTerrainKind, int> Mix { get; }
        public bool Contains(WalkCell cell) => _set.Contains(cell);
        public bool CoversHex(BrickChunk hex) => _hexes.Contains(hex);

        /// "floor 1" or "floors 3-5": the exact fine floors, never averaged.
        public string FloorText => MinFloor == MaxFloor ? $"floor {MinFloor}" : $"floors {MinFloor}-{MaxFloor}";

        /// "timber deck 1, rock 1" in the cost table's order.
        public string MixText
        {
            get
            {
                var parts = new List<string>();
                foreach (var pair in Mix) parts.Add(BrickTerrainCosts.NameOf(pair.Key) + " " + pair.Value);
                return string.Join(", ", parts);
            }
        }

        public override string ToString() => $"{Cell} surface {Index}: {FloorText}, {Members.Count} hex{(Members.Count == 1 ? "" : "es")}";

        /// The sheet's true outline, per member: every hexagon edge of a member whose other side is not a hex of this
        /// sheet, with the member it belongs to (so it can be drawn at that member's height). With `include` (round 10
        /// review, Codex: the cutaway), only the included members count, on both sides of an edge: the outline of what
        /// the cut shows is then closed. Pre-review the edges were found against every member and the hidden ones
        /// dropped afterwards, which left a gap where a shown member met a hidden one.
        public List<(HexEdge3 edge, WalkCell member)> Outline(Func<WalkCell, bool> include = null)
        {
            var hexes = _hexes;
            if (include != null)
            {
                hexes = new HashSet<BrickChunk>();
                foreach (var m in Members)
                    if (include(m)) hexes.Add(m.Column);
            }
            var outline = new List<(HexEdge3, WalkCell)>();
            foreach (var m in Members)
            {
                if (include != null && !include(m)) continue;
                var edges = BrickHexGrid.Edges3(m.Column);
                for (int i = 0; i < 6; i++)
                    if (!hexes.Contains(BrickHexGrid.NeighbourAcross(m.Column, i))) outline.Add((edges[i], m));
            }
            return outline;
        }
    }

    /// One scale on a bounded board: the cells with at least one owned column on the board, their owned columns on
    /// the board, and their surfaces. Fine is a level too (each hex its own cell, each walkable cell its own surface),
    /// so every scale answers the same questions. Derived from the walk grid; it never changes it.
    public sealed class BrickScaleLevel
    {
        private readonly Dictionary<CoarseCell, List<BrickChunk>> _members = new Dictionary<CoarseCell, List<BrickChunk>>();
        private readonly Dictionary<CoarseCell, List<CoarseSurface>> _surfaces = new Dictionary<CoarseCell, List<CoarseSurface>>();
        private readonly Dictionary<WalkCell, CoarseSurface> _surfaceOf = new Dictionary<WalkCell, CoarseSurface>();
        private readonly List<CoarseCell> _cells = new List<CoarseCell>();
        private readonly List<CoarseSurface> _all = new List<CoarseSurface>();

        public BrickScaleLevel(BrickWalkGrid grid, BrickScale scale)
        {
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            Scale = scale;
            foreach (var hex in grid.Columns)
            {
                var cell = BrickScales.CellOf(hex, scale);
                if (!_members.TryGetValue(cell, out var list)) _members[cell] = list = new List<BrickChunk>();
                list.Add(hex);
            }
            _cells.AddRange(_members.Keys);
            _cells.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Column.CompareTo(b.Column));
            foreach (var cell in _cells)
            {
                _members[cell].Sort(BrickScales.ByRowThenColumn);
                var surfaces = BuildSurfaces(cell, _members[cell]);
                _surfaces[cell] = surfaces;
                foreach (var s in surfaces)
                {
                    _all.Add(s);
                    foreach (var m in s.Members) _surfaceOf[m] = s;
                }
            }
        }

        public BrickWalkGrid Grid { get; }
        public BrickScale Scale { get; }
        /// Every cell of this scale owning at least one column on the board, by (row, column).
        public IReadOnlyList<CoarseCell> Cells => _cells;
        public IReadOnlyList<CoarseSurface> Surfaces => _all;
        public bool IsOnBoard(CoarseCell cell) => _members.ContainsKey(cell);
        public IReadOnlyList<BrickChunk> MembersOnBoard(CoarseCell cell) =>
            _members.TryGetValue(cell, out var list) ? list : (IReadOnlyList<BrickChunk>)Array.Empty<BrickChunk>();
        /// All of the cell's 1, 4 or 16 columns are on the board. A cell cut by the board's edge is "partial".
        public bool IsComplete(CoarseCell cell) => MembersOnBoard(cell).Count == BrickScales.ColumnsPerCell(Scale);
        public CoarseCell CellOf(BrickChunk hex) => BrickScales.CellOf(hex, Scale);
        public IReadOnlyList<CoarseSurface> SurfacesOf(CoarseCell cell) =>
            _surfaces.TryGetValue(cell, out var list) ? list : (IReadOnlyList<CoarseSurface>)Array.Empty<CoarseSurface>();
        /// The one surface holding a fine walkable cell (in the cell that owns its hex).
        public bool TryGetSurface(WalkCell cell, out CoarseSurface surface) => _surfaceOf.TryGetValue(cell, out surface);

        /// Sheets of one cell. Seeds are taken lowest floor first, then by row and column; each sheet grows along Walk
        /// links between this cell's own walkable cells and never takes a second cell of a hex it already covers. So
        /// every sheet is connected on foot inside the cell, cells that are not connected are never in one sheet, and
        /// where a connected sheet passes over itself (the deck over the road, at the grandparent scale) the upper part
        /// becomes its own sheet instead of sharing a floor with the lower.
        private List<CoarseSurface> BuildSurfaces(CoarseCell cell, List<BrickChunk> members)
        {
            var memberSet = new HashSet<BrickChunk>(members);
            var pool = new List<WalkCell>();
            foreach (var hex in members) pool.AddRange(Grid.CellsIn(hex));
            pool.Sort((a, b) => a.Floor != b.Floor ? a.Floor.CompareTo(b.Floor)
                : a.Column.Row != b.Column.Row ? a.Column.Row.CompareTo(b.Column.Row) : a.Column.Column.CompareTo(b.Column.Column));
            var left = new HashSet<WalkCell>(pool);
            var surfaces = new List<CoarseSurface>();
            foreach (var seed in pool)
            {
                if (!left.Remove(seed)) continue;
                var sheet = new List<WalkCell> { seed };
                var used = new HashSet<BrickChunk> { seed.Column };
                var queue = new Queue<WalkCell>();
                queue.Enqueue(seed);
                while (queue.Count > 0)
                    foreach (var link in Grid.WalkLinksFrom(queue.Dequeue()))
                    {
                        var next = link.To;
                        if (!left.Contains(next) || !memberSet.Contains(next.Column) || used.Contains(next.Column)) continue;
                        left.Remove(next);
                        used.Add(next.Column);
                        sheet.Add(next);
                        queue.Enqueue(next);
                    }
                surfaces.Add(new CoarseSurface(cell, surfaces.Count + 1, sheet, Grid));
            }
            return surfaces;
        }
    }
    /// Round 12. Where a move made at a coarse scale goes (owner: "at each subsequently higher scale, we expect it to
    /// move to the center of the hex. So from wherever it was, it moves to the center"; design triage §2.1, option A,
    /// accepted). A coarse hexagon's centre lies on the edge between two of its own fine columns (Centre6 with the
    /// staggered children), so it is never a fine cell and can sit on a step or a drop. The destination is therefore a
    /// fine cell: of the surface pointed at (deck or road, never the other), the members inside the lit cube (the
    /// cube holding the pointed-at spot, round 11), the one whose centre is nearest the hexagon's centre; if the lit
    /// cube holds none of that surface, its member nearest the centre anywhere. Ties go south, then west, then lower.
    /// It is always a walkable cell; the walker then prices the walk to it from where the unit actually stands.
    public static class BrickCoarseMove
    {
        /// The surface a coarse click means: the pointed fine cell's own surface when the hexagon's cell owns it; near
        /// a hexagon's corner, where the cell may not own the ground under the pointer, that cell's surface with a
        /// member nearest the pointed-at point (cube units; a member stands at its column's centre, at its floor).
        public static CoarseSurface SurfaceFor(BrickScaleLevel level, CoarseCell cell, WalkCell? pointed, double hx, double hy, double hz)
        {
            if (pointed.HasValue && level.TryGetSurface(pointed.Value, out var own) && own.Cell == cell) return own;
            CoarseSurface best = null;
            double bestDistance = double.MaxValue;
            foreach (var surface in level.SurfacesOf(cell))
                foreach (var m in surface.Members)
                {
                    var o = BrickChunkLayout.OriginOf(m.Column);
                    double dx = o.X + 1.0 - hx, dy = m.Floor - hy, dz = o.Z + 1.0 - hz;
                    double d = dx * dx + dy * dy + dz * dz;
                    if (d < bestDistance - 1e-12) { best = surface; bestDistance = d; }
                }
            return best;
        }

        /// The fine cell a move to this surface goes to, given the tier of the lit cube.
        public static WalkCell Destination(CoarseSurface surface, int litTier)
        {
            if (surface == null) throw new ArgumentNullException(nameof(surface));
            var centre = BrickScales.Centre6(surface.Cell);
            double cx = centre.X6 / 6.0, cz = centre.Z6 / 6.0;
            var inCube = new List<WalkCell>();
            foreach (var m in surface.Members)
                if (BrickScaleMesh.TierOf(surface.Cell.Scale, m.Floor) == litTier) inCube.Add(m);
            var pool = inCube.Count > 0 ? (IReadOnlyList<WalkCell>)inCube : surface.Members;
            WalkCell best = pool[0];
            bool first = true;
            (double d, double z, double x, int floor) bestKey = default;
            foreach (var m in pool)
            {
                var o = BrickChunkLayout.OriginOf(m.Column);
                double mx = o.X + 1.0, mz = o.Z + 1.0;
                var key = ((mx - cx) * (mx - cx) + (mz - cz) * (mz - cz), mz, mx, m.Floor);
                if (first || Less(key, bestKey)) { best = m; bestKey = key; first = false; }
            }
            return best;
        }

        private static bool Less((double d, double z, double x, int floor) a, (double d, double z, double x, int floor) b)
        {
            if (Math.Abs(a.d - b.d) > 1e-9) return a.d < b.d;
            if (Math.Abs(a.z - b.z) > 1e-9) return a.z < b.z;
            if (Math.Abs(a.x - b.x) > 1e-9) return a.x < b.x;
            return a.floor < b.floor;
        }
    }
}
