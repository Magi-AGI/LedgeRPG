using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 11. Owner: "we need to distinguish the terrain from the cube size ... If we are going to represent the
    /// terrain as a series of polygons, then we need a polygonal definition of the bridge at this scale so that it
    /// still looks correct. And that applies to all the other terrain also." And, approving the design: "you probably
    /// should build it with a mesh".
    ///
    /// At a coarse scale the CUBE (the chunk a hex stands for: 4 cubes on a side at the parent scale, 8 at the
    /// grandparent) is the unit of space, picked and highlighted whole (CubeBox). The TERRAIN inside it is a surface
    /// mesh, derived from the fine cubes, which stay the authority: never from the coarse blocks, never hand-authored.
    /// Each cube carries the triangles of the fine columns it owns (one mesh per cube). Cube size no longer decides
    /// what shapes the ground can have. The rules (mine, not inherited):
    ///
    ///   Surface. Each fine column's solid runs (clipped at the cutaway) get a top, the walls of their sides where the
    ///     neighbour across is air, and an underside where air is below. The walls are found exactly, edge by edge,
    ///     including the half-length edges between brick-offset rows, by subtracting the neighbour's runs.
    ///   Smoothing. Where two neighbouring floors are walk-linked (the walk rules say you can step between them), their
    ///     shared corners take one height, the mean of the linked floors meeting there: a stair you can walk becomes a
    ///     slope. Where they are not linked, each keeps its own height and a wall fills the difference: a cliff you
    ///     cannot climb stays a wall. A cliff wins over a slope (round 11 review, both reviewers): where the floors
    ///     meeting at a corner are joined only through one in between (a ramp beside a drop), they cannot all meet at
    ///     one height without pinching the drop to nothing there, so every floor at that corner keeps its exact height.
    ///   Protected shapes. A column with an opening (more than one run, or a run not standing on the ground: the bridge
    ///     over the tunnel) is never smoothed, and every corner it touches keeps exact heights, so the opening stays real
    ///     empty space and the deck stays a slab with an underside, touching its banks.
    ///   Shared edges. Every height comes from one rule that depends only on the fine walk graph and the corner, never on
    ///     which cube a triangle belongs to, so neighbouring cubes (half-offset ones included) agree on every shared
    ///     edge: nothing cracks, steps or comes loose at a cube boundary.
    ///   Cubes. Every face lies in one cube's height: walls and tops are cut by the horizontal planes between tiers, and
    ///     each piece goes to the cube whose tier holds it (round 11 review, Codex: a smoothed slope can rise past its
    ///     floor's cube; that part lies in the cube above, the cube the pointer then lights). Across, a cube holds the
    ///     columns it owns, which the brick offsets stagger past its ideal square (CubeBox).
    ///   Level of detail. The mesh inside a cube has the detail of its eight children. At the parent scale the children
    ///     are chunks, so every fine floor keeps its own top (its six corners, its centre at their mean). At the grandparent scale the
    ///     children are parents: the walk-linked floors of one parent footprint that share a kind and touch no protected
    ///     shape are drawn as one merged top over their union (its outline keeps every shared corner; the inside loses
    ///     the per-floor centres and the corners inside the union: it is triangulated from its outline alone, each step
    ///     clipping the ear with the widest smallest angle). Protected shapes and walls keep full detail at every scale.
    public enum TerrainFaceRole
    {
        /// The top of a walkable floor: the only kind of face the pointer can pick.
        Top,
        /// A top that is not a floor: where the cutaway slices a run, or a run with no headroom above it.
        Cap,
        Wall,
        Underside,
    }

    /// One triangle of a coarse scale's terrain, in cube units. Front face: (B - A) x (C - A) points out of the solid.
    public readonly struct TerrainTriangle
    {
        public TerrainTriangle(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz,
                               TerrainFaceRole role, BrickTerrainKind kind, BrickChunk column, WalkCell? cell, int merge, BrickSlot cube)
        {
            AX = ax; AY = ay; AZ = az; BX = bx; BY = by; BZ = bz; CX = cx; CY = cy; CZ = cz;
            Role = role; Kind = kind; Column = column; Cell = cell; Merge = merge; Cube = cube;
        }

        public double AX { get; }
        public double AY { get; }
        public double AZ { get; }
        public double BX { get; }
        public double BY { get; }
        public double BZ { get; }
        public double CX { get; }
        public double CY { get; }
        public double CZ { get; }
        public TerrainFaceRole Role { get; }
        public BrickTerrainKind Kind { get; }
        /// The fine column whose geometry this is (for a merged top: the first member's).
        public BrickChunk Column { get; }
        /// A Top drawn for one floor on its own: that floor.
        public WalkCell? Cell { get; }
        /// A merged top (grandparent scale): the index of its group (BrickScaleMesh.MergedGroups), else -1.
        public int Merge { get; }
        /// The active scale's cube that carries it (one mesh per cube).
        public BrickSlot Cube { get; }

        /// The unnormalised face normal, (B - A) x (C - A).
        public (double x, double y, double z) Normal
        {
            get
            {
                double ux = BX - AX, uy = BY - AY, uz = BZ - AZ, vx = CX - AX, vy = CY - AY, vz = CZ - AZ;
                return (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
            }
        }

        public double Area
        {
            get
            {
                var (x, y, z) = Normal;
                return 0.5 * Math.Sqrt(x * x + y * y + z * z);
            }
        }
    }

    /// A glyph line laid on the terrain surface: a straight piece lying in one top triangle, with that triangle's unit
    /// normal (so the drawn ribbon can lie in the surface instead of floating level above a slope).
    public readonly struct SurfaceSegment
    {
        public SurfaceSegment(double ax, double ay, double az, double bx, double by, double bz, double nx, double ny, double nz, WalkCell cell)
        {
            AX = ax; AY = ay; AZ = az; BX = bx; BY = by; BZ = bz; NX = nx; NY = ny; NZ = nz; Cell = cell;
        }

        public double AX { get; }
        public double AY { get; }
        public double AZ { get; }
        public double BX { get; }
        public double BY { get; }
        public double BZ { get; }
        public double NX { get; }
        public double NY { get; }
        public double NZ { get; }
        public WalkCell Cell { get; }
    }

    public sealed class BrickScaleMesh
    {
        private sealed class Run
        {
            public int Bottom;                 // first solid layer
            public int Top;                    // one past the last solid layer, after the cut
            public bool Clipped;               // the cutaway sliced it: its top is a cap
            public WalkCell? Cell;             // the shown walkable floor on top of it
            public BrickTerrainKind[] Kinds;   // per layer, Bottom..Top-1

            public BrickTerrainKind KindAt(double y)
            {
                int i = (int)Math.Floor(y + 1e-9) - Bottom;
                return Kinds[Math.Max(0, Math.Min(Kinds.Length - 1, i))];
            }
        }

        private readonly BrickWalkGrid _grid;
        private readonly Dictionary<BrickChunk, List<Run>> _runs = new Dictionary<BrickChunk, List<Run>>();
        private readonly HashSet<BrickChunk> _protected = new HashSet<BrickChunk>();
        private readonly Dictionary<(int x, int z), List<BrickChunk>> _columnsAt = new Dictionary<(int, int), List<BrickChunk>>();
        private readonly HashSet<(WalkCell, WalkCell)> _links = new HashSet<(WalkCell, WalkCell)>();
        private readonly Dictionary<(BrickChunk, int, int), double> _heights = new Dictionary<(BrickChunk, int, int), double>();
        private readonly List<TerrainTriangle> _tris = new List<TerrainTriangle>();
        private readonly Dictionary<BrickSlot, List<int>> _byCube = new Dictionary<BrickSlot, List<int>>();
        private readonly Dictionary<BrickSlot, (double x0, double y0, double z0, double x1, double y1, double z1)> _bounds =
            new Dictionary<BrickSlot, (double, double, double, double, double, double)>();
        private readonly Dictionary<WalkCell, List<int>> _topsOf = new Dictionary<WalkCell, List<int>>();
        private readonly List<List<WalkCell>> _merged = new List<List<WalkCell>>();
        private readonly Dictionary<WalkCell, int> _mergeOf = new Dictionary<WalkCell, int>();

        private BrickScaleMesh(BrickWalkGrid grid, BrickScale scale, int cut)
        {
            _grid = grid;
            Scale = scale;
            Cut = cut;
            CubeSize = CubeSizeOf(scale);
        }

        public BrickScale Scale { get; }
        /// The cutaway it was built for (BrickWalkPicking.NoCut: none).
        public int Cut { get; }
        /// The edge of this scale's cube in fine cubes: 2 (a chunk), 4 (a parent's super-chunk), 8 (a grandparent's).
        public int CubeSize { get; }
        public IReadOnlyList<TerrainTriangle> Triangles => _tris;
        /// The cubes that carry triangles, each with its triangles: one mesh per cube.
        public IReadOnlyDictionary<BrickSlot, List<int>> ByCube => _byCube;
        /// Grandparent scale: the groups of floors drawn as one merged top (the parent footprints' linked floors).
        public IReadOnlyList<List<WalkCell>> MergedGroups => _merged;
        /// Columns kept exact because they have an opening (more than one run, or one not standing on the ground).
        public IReadOnlyCollection<BrickChunk> ProtectedColumns => _protected;

        public static int CubeSizeOf(BrickScale scale) => 2 << (int)scale;

        /// The tier (layer of cubes) of this scale that holds a floor's own cube.
        public static int TierOf(BrickScale scale, int floor) => BrickChunkLayout.FloorDiv(floor - 1, CubeSizeOf(scale));

        /// The tier holding a point at height y (in cubes) on the drawn ground: the cube the pointer lights (round 11
        /// review). A point on a tier plane belongs to the tier below, whose roof it is; the 1e-4 absorbs the pointer's
        /// float hit. On a flat floor this is TierOf(floor); on a slope that rises past its floor's cube, the cube above.
        public static int TierAt(BrickScale scale, double y) => (int)Math.Floor((y - 1e-4) / CubeSizeOf(scale));

        /// THE CUBE, the unit of space a hex stands for at a scale: an upright cube CubeSizeOf(scale) on a side, under
        /// the cell's hexagon (centred on it), in the given tier. Its eight children are brick-offset inside it (the
        /// owned volume is a staggered 4 x 4 at the parent scale), so it is the ideal cube of the hexagon, not the outline
        /// of the owned chunks: that is what the pointer lights up.
        public static (double x0, double y0, double z0, double x1, double y1, double z1) CubeBox(BrickScale scale, CoarseCell cell, int tier)
        {
            int s = CubeSizeOf(scale);
            var c = BrickScales.Centre6(cell);
            double cx = c.X, cz = c.Z;
            return (cx - s / 2.0, tier * (double)s, cz - s / 2.0, cx + s / 2.0, (tier + 1) * (double)s, cz + s / 2.0);
        }

        /// The cube's twelve edges, as segments.
        public static List<((double x, double y, double z) a, (double x, double y, double z) b)> CubeEdges(BrickScale scale, CoarseCell cell, int tier)
        {
            var (x0, y0, z0, x1, y1, z1) = CubeBox(scale, cell, tier);
            var c = new[]
            {
                (x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1),
                (x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1),
            };
            var e = new List<((double, double, double), (double, double, double))>();
            for (int i = 0; i < 4; i++)
            {
                e.Add((c[i], c[(i + 1) % 4]));         // bottom
                e.Add((c[4 + i], c[4 + (i + 1) % 4])); // top
                e.Add((c[i], c[4 + i]));               // upright
            }
            return e;
        }

        /// A fine column's six corners, counter-clockwise seen from above (x east, z north): its square's four corners
        /// and the middles of its south and north sides, where the brick-offset rows meet it.
        public static (int x, int z)[] Corners(BrickChunk column)
        {
            var o = BrickChunkLayout.OriginOf(column);
            return new[] { (o.X, o.Z), (o.X + 1, o.Z), (o.X + 2, o.Z), (o.X + 2, o.Z + 2), (o.X + 1, o.Z + 2), (o.X, o.Z + 2) };
        }

        // ------------------------------------------------------------------ building

        public static BrickScaleMesh Build(BrickWalkGrid grid, BrickScale scale, int cut)
        {
            var mesh = new BrickScaleMesh(grid, scale, cut);
            mesh.FindRuns();
            mesh.FindLinks();
            var merged = mesh.MergeTops();
            foreach (var column in grid.Columns)
            {
                var corners = Corners(column);
                foreach (var run in mesh._runs[column])
                {
                    if (!(run.Cell.HasValue && merged.Contains(run.Cell.Value))) mesh.AddTop(column, run, corners);
                    if (run.Bottom > 0) mesh.AddUnderside(column, run, corners);
                }
                mesh.AddWalls(column, corners);
            }
            mesh.FinishBounds();
            return mesh;
        }

        private void FindRuns()
        {
            var terrain = _grid.Terrain;
            foreach (var column in _grid.Columns)
            {
                var cubes = BrickChunkLayout.CellsOf(column);
                int top = Math.Min(terrain.MaxY + 1, Cut);
                var runs = new List<Run>();
                Run current = null;
                var kinds = new List<BrickTerrainKind>();
                for (int y = 0; y < top; y++)
                {
                    int solid = 0;
                    BrickTerrainKind kind = default;
                    foreach (var c in cubes)
                        if (terrain.TryGetKind(new BrickCube(c.X, y, c.Z), out var k)) { solid++; kind = k; }
                    if (solid >= 2)
                    {
                        if (current == null) { current = new Run { Bottom = y }; kinds.Clear(); }
                        kinds.Add(kind);
                    }
                    else if (current != null)
                    {
                        current.Top = y;
                        current.Kinds = kinds.ToArray();
                        runs.Add(current);
                        current = null;
                    }
                }
                if (current != null)
                {
                    current.Top = top;
                    current.Kinds = kinds.ToArray();
                    // The run goes on above the cut: the same at-least-2-of-4 rule as every layer below (round 11 review,
                    // Gemini: pre-review this looked at the column's corner cube alone).
                    int above = 0;
                    foreach (var c in cubes)
                        if (terrain.IsSolid(c.X, top, c.Z)) above++;
                    current.Clipped = above >= 2;
                    runs.Add(current);
                }
                foreach (var run in runs)
                {
                    if (run.Clipped) continue;
                    var cell = new WalkCell(column, run.Top);
                    if (_grid.IsCell(cell) && BrickWalkPicking.IsShown(cell, Cut)) run.Cell = cell;
                }
                _runs[column] = runs;
                if (runs.Count != 1 || runs[0].Bottom != 0) _protected.Add(column);
                foreach (var p in Corners(column))
                {
                    if (!_columnsAt.TryGetValue(p, out var list)) _columnsAt[p] = list = new List<BrickChunk>();
                    list.Add(column);
                }
            }
        }

        private void FindLinks()
        {
            foreach (var column in _grid.Columns)
                foreach (var run in _runs[column])
                    if (run.Cell.HasValue)
                        foreach (var link in _grid.WalkLinksFrom(run.Cell.Value))
                            if (BrickWalkPicking.IsShown(link.To, Cut)) _links.Add((run.Cell.Value, link.To));
        }

        private bool Linked(WalkCell a, WalkCell b) => _links.Contains((a, b)) || _links.Contains((b, a));

        /// Whether a corner keeps exact heights: it touches a protected column.
        public bool IsProtectedCorner(int x, int z)
        {
            if (!_columnsAt.TryGetValue((x, z), out var columns)) return false;
            foreach (var c in columns)
                if (_protected.Contains(c)) return true;
            return false;
        }

        private WalkCell? SmoothableCell(BrickChunk column)
        {
            if (_protected.Contains(column)) return null;
            var runs = _runs[column];
            return runs.Count == 1 ? runs[0].Cell : null;
        }

        /// The height a column's run takes at one of its corners: exact for a protected corner, a cap or a run with no
        /// shown floor; otherwise the mean floor of the walk-linked floors meeting at that corner (its smoothing group),
        /// unless two floors of that group are not linked to each other, when it is exact too (a cliff wins).
        private double CornerHeight(BrickChunk column, Run run, (int x, int z) p)
        {
            if (!run.Cell.HasValue || run.Clipped || _protected.Contains(column) || IsProtectedCorner(p.x, p.z)) return run.Top;
            var key = (column, p.x, p.z);
            if (_heights.TryGetValue(key, out var h)) return h;
            var at = new List<WalkCell>();
            foreach (var c in _columnsAt[p])
            {
                var cell = SmoothableCell(c);
                if (cell.HasValue) at.Add(cell.Value);
            }
            var group = new List<WalkCell> { run.Cell.Value };
            for (int i = 0; i < group.Count; i++)
                foreach (var other in at)
                    if (!group.Contains(other) && Linked(group[i], other)) group.Add(other);
            // A cliff wins over a slope (round 11 review, both reviewers): if two floors of the group cannot be walked
            // between, sharing one height here would pinch the drop between them to nothing at this corner.
            for (int i = 0; i < group.Count; i++)
                for (int j = i + 1; j < group.Count; j++)
                    if (!Linked(group[i], group[j]))
                    {
                        _heights[key] = run.Top;
                        return run.Top;
                    }
            double sum = 0;
            foreach (var g in group) sum += g.Floor;
            h = sum / group.Count;
            _heights[key] = h;
            return h;
        }

        /// Each of a column's runs at one of its corners: its bottom, and its top as drawn there (smoothed or exact).
        public List<(double bottom, double top)> RunsAt(BrickChunk column, int x, int z)
        {
            var result = new List<(double, double)>();
            foreach (var run in _runs[column]) result.Add((run.Bottom, CornerHeight(column, run, (x, z))));
            return result;
        }

        /// Public for tests and the drawing: the height of a floor's top at one of its column's corners.
        public double CornerHeightOf(WalkCell cell, int x, int z)
        {
            foreach (var run in _runs[cell.Column])
                if (run.Cell.HasValue && run.Cell.Value.Equals(cell)) return CornerHeight(cell.Column, run, (x, z));
            throw new ArgumentException($"{cell} is not a shown floor at this cut");
        }

        private BrickSlot CubeOf(BrickChunk column, int tier)
        {
            var cell = BrickScales.CellOf(column, Scale);
            return new BrickSlot((int)Scale + 1, cell.Column, cell.Row, tier);
        }

        private int Tier(double y) => (int)Math.Floor(y / CubeSize + 1e-9);

        private void Add(TerrainTriangle t)
        {
            if (t.Area < 1e-9) return;
            int i = _tris.Count;
            _tris.Add(t);
            if (!_byCube.TryGetValue(t.Cube, out var list)) _byCube[t.Cube] = list = new List<int>();
            list.Add(i);
            if (t.Role == TerrainFaceRole.Top)
            {
                if (t.Cell.HasValue) AddTopOf(t.Cell.Value, i);
                else foreach (var member in _merged[t.Merge]) AddTopOf(member, i);
            }
        }

        private void AddTopOf(WalkCell cell, int i)
        {
            if (!_topsOf.TryGetValue(cell, out var list)) _topsOf[cell] = list = new List<int>();
            list.Add(i);
        }

        /// Adds a triangle facing `want` (swapping two corners if it faces the other way).
        private void AddFacing((double x, double y, double z) a, (double x, double y, double z) b, (double x, double y, double z) c,
                               (double x, double y, double z) want, TerrainFaceRole role, BrickTerrainKind kind, BrickChunk column,
                               WalkCell? cell, int merge, BrickSlot cube)
        {
            double ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z, vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z;
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            if (nx * want.x + ny * want.y + nz * want.z < 0) { var swap = b; b = c; c = swap; }
            Add(new TerrainTriangle(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z, role, kind, column, cell, merge, cube));
        }

        /// A floor's own top: a fan from its column's centre to its six corners. The centre sits at the mean of the corner
        /// heights (round 11, first playtest pass: pinned at the floor it made every floor a little tent or pyramid on a
        /// slope); a protected shape or a cap has all its corners at its exact top, so its centre is exactly there too.
        private void AddTop(BrickChunk column, Run run, (int x, int z)[] corners)
        {
            var o = BrickChunkLayout.OriginOf(column);
            var heights = new double[6];
            double sum = 0;
            for (int i = 0; i < 6; i++) { heights[i] = CornerHeight(column, run, corners[i]); sum += heights[i]; }
            var centre = (o.X + 1.0, sum / 6, o.Z + 1.0);
            var role = run.Cell.HasValue ? TerrainFaceRole.Top : TerrainFaceRole.Cap;
            var kind = run.Kinds[run.Kinds.Length - 1];
            for (int i = 0; i < 6; i++)
            {
                var p = corners[i];
                var q = corners[(i + 1) % 6];
                AddTopPieces(centre, (p.x, heights[i], p.z), (q.x, heights[(i + 1) % 6], q.z), role, kind, column, run.Cell, -1);
            }
        }

        /// One triangle of a top, cut by the horizontal planes between tiers; each piece goes to the cube whose tier holds
        /// it (round 11 review, Codex: pre-review the whole top went to its floor's cube, so a slope rising past that cube's
        /// roof belonged to a cube it was not in). A piece lying on a tier plane is the roof of the tier below. The cut
        /// points are shared with every face along the same edge (the neighbouring top, the wall below it, both cut at the
        /// same planes), so the cutting adds no crack.
        private void AddTopPieces((double x, double y, double z) a, (double x, double y, double z) b, (double x, double y, double z) c,
                                  TerrainFaceRole role, BrickTerrainKind kind, BrickChunk column, WalkCell? cell, int merge)
        {
            double lo = Math.Min(a.y, Math.Min(b.y, c.y)), hi = Math.Max(a.y, Math.Max(b.y, c.y));
            var pieces = new List<List<(double x, double y, double z)>> { new List<(double x, double y, double z)> { a, b, c } };
            for (int k = (int)Math.Floor(lo / CubeSize) + 1; k * CubeSize < hi; k++)
            {
                double plane = k * CubeSize;
                if (plane <= lo + 1e-12 || plane >= hi - 1e-12) continue;
                var next = new List<List<(double x, double y, double z)>>();
                foreach (var piece in pieces)
                    foreach (bool above in new[] { false, true })
                    {
                        var part = ClipAtHeight(piece, plane, above);
                        if (part.Count >= 3) next.Add(part);
                    }
                pieces = next;
            }
            foreach (var piece in pieces)
            {
                double cy = 0;
                foreach (var v in piece) cy += v.y;
                cy /= piece.Count;
                var cube = CubeOf(column, (int)Math.Floor((cy - 1e-9) / CubeSize));
                for (int i = 1; i + 1 < piece.Count; i++)
                    AddFacing(piece[0], piece[i], piece[i + 1], (0, 1, 0), role, kind, column, cell, merge, cube);
            }
        }

        /// The part of a convex polygon above (or below) the plane y = h (Sutherland-Hodgman).
        private static List<(double x, double y, double z)> ClipAtHeight(List<(double x, double y, double z)> poly, double h, bool keepAbove)
        {
            var result = new List<(double x, double y, double z)>();
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                var q = poly[(i + 1) % poly.Count];
                bool pin = keepAbove ? p.y >= h : p.y <= h;
                bool qin = keepAbove ? q.y >= h : q.y <= h;
                if (pin) result.Add(p);
                if (pin != qin && Math.Abs(q.y - p.y) > 1e-15)
                {
                    double t = (h - p.y) / (q.y - p.y);
                    if (t > 0 && t < 1) result.Add((p.x + (q.x - p.x) * t, h, p.z + (q.z - p.z) * t));
                }
            }
            return result;
        }

        private void AddUnderside(BrickChunk column, Run run, (int x, int z)[] corners)
        {
            var o = BrickChunkLayout.OriginOf(column);
            var cube = CubeOf(column, Tier(run.Bottom));
            for (int i = 0; i < 6; i++)
            {
                var p = corners[i];
                var q = corners[(i + 1) % 6];
                AddFacing((o.X + 1.0, run.Bottom, o.Z + 1.0), (p.x, run.Bottom, p.z), (q.x, run.Bottom, q.z), (0, -1, 0),
                          TerrainFaceRole.Underside, run.Kinds[0], column, null, -1, cube);
            }
        }

        // ------------------------------------------------------------------ walls

        private sealed class Line
        {
            public double V0, V1;
            public double At(double s) => V0 + (V1 - V0) * s;
        }

        private BrickChunk? ColumnAt(double x, double z)
        {
            var column = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(x), (int)Math.Floor(z)));
            return _grid.IsColumn(column) ? column : (BrickChunk?)null;
        }

        /// The exposed sides of a column's runs along its six edges: where the column across is air (or there is no
        /// column: the board's edge). Exact: the edge is cut wherever two of the boundary lines cross, so within each
        /// piece the order of all tops and bottoms is fixed and the subtraction holds along the whole piece.
        private void AddWalls(BrickChunk column, (int x, int z)[] corners)
        {
            var runs = _runs[column];
            for (int i = 0; i < 6; i++)
            {
                var p = corners[i];
                var q = corners[(i + 1) % 6];
                double dx = q.x - p.x, dz = q.z - p.z, len = Math.Sqrt(dx * dx + dz * dz);
                double nx = dz / len, nz = -dx / len;
                var across = ColumnAt(p.x + dx * 0.5 + nx * 0.5, p.z + dz * 0.5 + nz * 0.5);
                var mine = new List<(Line bottom, Line top, Run run)>();
                foreach (var r in runs)
                    mine.Add((new Line { V0 = r.Bottom, V1 = r.Bottom }, new Line { V0 = CornerHeight(column, r, p), V1 = CornerHeight(column, r, q) }, r));
                var theirs = new List<(Line bottom, Line top)>();
                if (across.HasValue)
                    foreach (var u in _runs[across.Value])
                        theirs.Add((new Line { V0 = u.Bottom, V1 = u.Bottom }, new Line { V0 = CornerHeight(across.Value, u, p), V1 = CornerHeight(across.Value, u, q) }));
                var lines = new List<Line>();
                foreach (var m in mine) { lines.Add(m.bottom); lines.Add(m.top); }
                foreach (var t in theirs) { lines.Add(t.bottom); lines.Add(t.top); }
                var cuts = new List<double> { 0, 1 };
                for (int a = 0; a < lines.Count; a++)
                    for (int b = a + 1; b < lines.Count; b++)
                    {
                        double d0 = lines[a].V0 - lines[b].V0, d1 = lines[a].V1 - lines[b].V1;
                        if (d0 * d1 < 0) cuts.Add(d0 / (d0 - d1));
                    }
                cuts.Sort();
                for (int k = 0; k + 1 < cuts.Count; k++)
                {
                    double s0 = cuts[k], s1 = cuts[k + 1];
                    if (s1 - s0 < 1e-9) continue;
                    double sm = 0.5 * (s0 + s1);
                    foreach (var (bottom, top, run) in mine)
                    {
                        var pieces = new List<(Line lo, Line hi)>();
                        if (top.At(sm) > bottom.At(sm) + 1e-9) pieces.Add((bottom, top));
                        foreach (var (ub, ut) in theirs)
                        {
                            var next = new List<(Line, Line)>();
                            foreach (var (lo, hi) in pieces)
                            {
                                double a = lo.At(sm), b = hi.At(sm), c = ub.At(sm), d = ut.At(sm);
                                if (d <= a + 1e-9 || c >= b - 1e-9) { next.Add((lo, hi)); continue; }
                                if (c > a + 1e-9) next.Add((lo, ub));
                                if (d < b - 1e-9) next.Add((ut, hi));
                            }
                            pieces = next;
                        }
                        foreach (var (lo, hi) in pieces)
                            AddWallPiece(column, run, p, dx, dz, nx, nz, s0, s1, lo, hi);
                    }
                }
            }
        }

        /// One exposed piece of a run's side, a trapezoid in the edge's vertical plane, split where the scale's cube
        /// tiers and the column's layer kinds change, so each piece has one colour and belongs to one cube.
        private void AddWallPiece(BrickChunk column, Run run, (int x, int z) p, double dx, double dz, double nx, double nz,
                                  double s0, double s1, Line lo, Line hi)
        {
            var poly = new List<(double s, double y)> { (s0, lo.At(s0)), (s1, lo.At(s1)), (s1, hi.At(s1)), (s0, hi.At(s0)) };
            double yMin = Math.Min(lo.At(s0), lo.At(s1)), yMax = Math.Max(hi.At(s0), hi.At(s1));
            var levels = new List<double> { yMin, yMax };
            for (int y = (int)Math.Ceiling(yMin + 1e-9); y < yMax - 1e-9; y++)
                if (y % CubeSize == 0 || (y > run.Bottom && y < run.Top && !run.KindAt(y).Equals(run.KindAt(y - 1)))) levels.Add(y);
            levels.Sort();
            for (int k = 0; k + 1 < levels.Count; k++)
            {
                double ya = levels[k], yb = levels[k + 1];
                if (yb - ya < 1e-9) continue;
                var piece = ClipY(ClipY(poly, ya, true), yb, false);
                if (piece.Count < 3) continue;
                var cube = CubeOf(column, Tier(ya));
                var kind = run.KindAt(ya);
                var p0 = (p.x + piece[0].s * dx, piece[0].y, p.z + piece[0].s * dz);
                for (int j = 1; j + 1 < piece.Count; j++)
                {
                    var p1 = (p.x + piece[j].s * dx, piece[j].y, p.z + piece[j].s * dz);
                    var p2 = (p.x + piece[j + 1].s * dx, piece[j + 1].y, p.z + piece[j + 1].s * dz);
                    AddFacing(p0, p1, p2, (nx, 0, nz), TerrainFaceRole.Wall, kind, column, null, -1, cube);
                }
            }
        }

        /// Sutherland-Hodgman against y >= bound (keepAbove) or y <= bound.
        private static List<(double s, double y)> ClipY(List<(double s, double y)> poly, double bound, bool keepAbove)
        {
            var result = new List<(double, double)>();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                bool ina = keepAbove ? a.y >= bound - 1e-12 : a.y <= bound + 1e-12;
                bool inb = keepAbove ? b.y >= bound - 1e-12 : b.y <= bound + 1e-12;
                if (ina) result.Add(a);
                if (ina != inb)
                {
                    double t = (bound - a.y) / (b.y - a.y);
                    result.Add((a.s + (b.s - a.s) * t, bound));
                }
            }
            return result;
        }

        // ------------------------------------------------------------------ level of detail: merged tops

        /// Grandparent scale (and any scale whose children are wider than one chunk): inside each child footprint, the
        /// shown smoothable floors that are walk-linked across every edge they share, share a kind and touch no protected
        /// corner are drawn as one top over their union. Returns the floors so drawn.
        private HashSet<WalkCell> MergeTops()
        {
            var done = new HashSet<WalkCell>();
            if (Scale == BrickScale.Fine) return done;
            var childScale = (BrickScale)((int)Scale - 1);
            var byChild = new Dictionary<CoarseCell, List<WalkCell>>();
            var order = new List<CoarseCell>();
            foreach (var column in _grid.Columns)
            {
                var cell = SmoothableCell(column);
                if (!cell.HasValue) continue;
                var child = BrickScales.CellOf(column, childScale);
                if (!byChild.TryGetValue(child, out var list)) { byChild[child] = list = new List<WalkCell>(); order.Add(child); }
                list.Add(cell.Value);
            }
            foreach (var child in order)
            {
                var members = byChild[child];
                var seen = new HashSet<WalkCell>();
                foreach (var start in members)
                {
                    if (seen.Contains(start)) continue;
                    var group = new List<WalkCell> { start };
                    seen.Add(start);
                    for (int i = 0; i < group.Count; i++)
                        foreach (var other in members)
                            if (!seen.Contains(other) && Linked(group[i], other)) { seen.Add(other); group.Add(other); }
                    if (group.Count < 2 || !Mergeable(group, out var loop, out var owner)) continue;
                    int index = _merged.Count;
                    _merged.Add(group);
                    foreach (var g in group) { done.Add(g); _mergeOf[g] = index; }
                    AddMergedTop(index, group, loop, owner);
                }
            }
            return done;
        }

        private bool Mergeable(List<WalkCell> group, out List<(int x, int z)> loop, out Dictionary<(int, int), WalkCell> owner)
        {
            loop = null;
            owner = new Dictionary<(int, int), WalkCell>();
            var kind = TopKind(group[0]);
            var columns = new HashSet<BrickChunk>();
            foreach (var g in group)
            {
                if (!TopKind(g).Equals(kind)) return false;
                columns.Add(g.Column);
                foreach (var p in Corners(g.Column))
                    if (IsProtectedCorner(p.x, p.z)) return false;
            }
            // Every edge two members share must be walk-linked; collect the outline's directed edges.
            var next = new Dictionary<(int, int), (int, int)>();
            foreach (var g in group)
            {
                var corners = Corners(g.Column);
                for (int i = 0; i < 6; i++)
                {
                    var p = corners[i];
                    var q = corners[(i + 1) % 6];
                    double dx = q.x - p.x, dz = q.z - p.z, len = Math.Sqrt(dx * dx + dz * dz);
                    var across = ColumnAt(p.x + dx * 0.5 + dz / len * 0.5, p.z + dz * 0.5 - dx / len * 0.5);
                    if (across.HasValue && columns.Contains(across.Value))
                    {
                        WalkCell other = default;
                        foreach (var h in group) if (h.Column == across.Value) other = h;
                        if (!Linked(g, other)) return false;
                        continue;
                    }
                    if (next.ContainsKey(p)) return false; // the outline touches itself at a corner
                    next[p] = q;
                    owner[p] = g;
                }
            }
            // One simple loop through every outline corner.
            loop = new List<(int, int)>();
            var startCorner = default((int, int));
            foreach (var k in next.Keys) { startCorner = k; break; }
            var at = startCorner;
            do
            {
                loop.Add(at);
                if (!next.TryGetValue(at, out at)) return false;
            } while (!at.Equals(startCorner) && loop.Count <= next.Count);
            return loop.Count == next.Count;
        }

        private BrickTerrainKind TopKind(WalkCell cell)
        {
            var run = _runs[cell.Column][0];
            return run.Kinds[run.Kinds.Length - 1];
        }

        private void AddMergedTop(int index, List<WalkCell> group, List<(int x, int z)> loop, Dictionary<(int, int), WalkCell> owner)
        {
            var kind = TopKind(group[0]);
            var heights = new double[loop.Count];
            for (int i = 0; i < loop.Count; i++)
            {
                var m = owner[loop[i]];
                heights[i] = CornerHeight(m.Column, _runs[m.Column][0], loop[i]);
            }
            foreach (var (a, b, c) in EarClip(loop))
                AddTopPieces((loop[a].x, heights[a], loop[a].z), (loop[b].x, heights[b], loop[b].z), (loop[c].x, heights[c], loop[c].z),
                             TerrainFaceRole.Top, kind, group[0].Column, null, index);
        }

        /// Ear clipping of a simple counter-clockwise polygon (seen from above), keeping every outline corner and adding
        /// none. Each step clips the ear whose smallest angle is widest (round 11, first review pass: clipping the first ear
        /// found left long slivers across a sloped merged top, drawn as streaks); ties go to the first such ear, so the
        /// result is deterministic.
        public static List<(int a, int b, int c)> EarClip(IReadOnlyList<(int x, int z)> poly)
        {
            var result = new List<(int, int, int)>();
            var idx = new List<int>();
            for (int i = 0; i < poly.Count; i++) idx.Add(i);
            double Cross((int x, int z) o, (int x, int z) a, (int x, int z) b) => (double)(a.x - o.x) * (b.z - o.z) - (double)(a.z - o.z) * (b.x - o.x);
            bool Inside((int x, int z) p, (int x, int z) a, (int x, int z) b, (int x, int z) c) =>
                Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0;
            double Angle((int x, int z) o, (int x, int z) a, (int x, int z) b)
            {
                double ux = a.x - o.x, uz = a.z - o.z, vx = b.x - o.x, vz = b.z - o.z;
                return Math.Atan2(Math.Abs(ux * vz - uz * vx), ux * vx + uz * vz);
            }
            int guard = 0;
            while (idx.Count > 3 && guard++ < 10000)
            {
                int best = -1;
                double widest = -1;
                for (int k = 0; k < idx.Count; k++)
                {
                    int ia = idx[(k + idx.Count - 1) % idx.Count], ib = idx[k], ic = idx[(k + 1) % idx.Count];
                    if (Cross(poly[ia], poly[ib], poly[ic]) <= 1e-12) continue; // reflex or straight: not an ear
                    bool empty = true;
                    foreach (int j in idx)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        if (Inside(poly[j], poly[ia], poly[ib], poly[ic])) { empty = false; break; }
                    }
                    if (!empty) continue;
                    double smallest = Math.Min(Angle(poly[ia], poly[ib], poly[ic]), Math.Min(Angle(poly[ib], poly[ic], poly[ia]), Angle(poly[ic], poly[ia], poly[ib])));
                    if (smallest > widest + 1e-12) { widest = smallest; best = k; }
                }
                if (best < 0) break;
                result.Add((idx[(best + idx.Count - 1) % idx.Count], idx[best], idx[(best + 1) % idx.Count]));
                idx.RemoveAt(best);
            }
            if (idx.Count == 3) result.Add((idx[0], idx[1], idx[2]));
            return result;
        }

        private void FinishBounds()
        {
            foreach (var pair in _byCube)
            {
                double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
                foreach (int i in pair.Value)
                {
                    var t = _tris[i];
                    foreach (var (x, y, z) in new[] { (t.AX, t.AY, t.AZ), (t.BX, t.BY, t.BZ), (t.CX, t.CY, t.CZ) })
                    {
                        x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); z0 = Math.Min(z0, z);
                        x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); z1 = Math.Max(z1, z);
                    }
                }
                _bounds[pair.Key] = (x0, y0, z0, x1, y1, z1);
            }
        }

        // ------------------------------------------------------------------ picking and surface queries

        /// PICKING at a coarse scale: the pointer's ray against the triangles this scale draws (front faces only, as the
        /// renderer culls back faces). Only a floor's top is a place: a wall, an underside or a cap picks nothing. On a
        /// merged top, the floor is the member whose column is under the point.
        public WalkCell? Pick(double ox, double oy, double oz, double dx, double dy, double dz,
                              out double px, out double py, out double pz, out bool hitSomething)
        {
            int best = -1;
            double bestT = double.PositiveInfinity;
            foreach (var pair in _byCube)
            {
                var b = _bounds[pair.Key];
                if (!RayBox(ox, oy, oz, dx, dy, dz, b, out double enter) || enter > bestT) continue;
                foreach (int i in pair.Value)
                    if (Intersect(_tris[i], ox, oy, oz, dx, dy, dz, out double t) && t < bestT) { bestT = t; best = i; }
            }
            hitSomething = best >= 0;
            px = ox + dx * bestT; py = oy + dy * bestT; pz = oz + dz * bestT;
            if (best < 0) { px = py = pz = 0; return null; }
            var tri = _tris[best];
            if (tri.Role != TerrainFaceRole.Top) return null;
            if (tri.Cell.HasValue) return tri.Cell;
            return MemberAt(tri.Merge, px, pz);
        }

        /// The triangle the pick met, for checks: its index, or -1.
        public int PickTriangle(double ox, double oy, double oz, double dx, double dy, double dz, out double t)
        {
            int best = -1;
            t = double.PositiveInfinity;
            foreach (var pair in _byCube)
            {
                if (!RayBox(ox, oy, oz, dx, dy, dz, _bounds[pair.Key], out double enter) || enter > t) continue;
                foreach (int i in pair.Value)
                    if (Intersect(_tris[i], ox, oy, oz, dx, dy, dz, out double ti) && ti < t) { t = ti; best = i; }
            }
            return best;
        }

        private WalkCell? MemberAt(int merge, double x, double z)
        {
            var column = ColumnAt(x, z);
            if (column.HasValue)
                foreach (var m in _merged[merge])
                    if (m.Column == column.Value) return m;
            // On the merged top's own east or north edge the rounding names the next column (round 11 review, Gemini):
            // take the member whose square holds the point, within a hair.
            foreach (var m in _merged[merge])
            {
                var o = BrickChunkLayout.OriginOf(m.Column);
                if (x >= o.X - 1e-7 && x <= o.X + 2 + 1e-7 && z >= o.Z - 1e-7 && z <= o.Z + 2 + 1e-7) return m;
            }
            return null;
        }

        private static bool RayBox(double ox, double oy, double oz, double dx, double dy, double dz,
                                   (double x0, double y0, double z0, double x1, double y1, double z1) b, out double enter)
        {
            double t0 = 0, t1 = double.PositiveInfinity;
            enter = 0;
            double[] o = { ox, oy, oz }, d = { dx, dy, dz }, lo = { b.x0 - 1e-6, b.y0 - 1e-6, b.z0 - 1e-6 }, hi = { b.x1 + 1e-6, b.y1 + 1e-6, b.z1 + 1e-6 };
            for (int k = 0; k < 3; k++)
            {
                if (Math.Abs(d[k]) < 1e-15)
                {
                    if (o[k] < lo[k] || o[k] > hi[k]) return false;
                    continue;
                }
                double a = (lo[k] - o[k]) / d[k], c = (hi[k] - o[k]) / d[k];
                if (a > c) { double s = a; a = c; c = s; }
                t0 = Math.Max(t0, a);
                t1 = Math.Min(t1, c);
                if (t0 > t1) return false;
            }
            enter = t0;
            return true;
        }

        /// Moller-Trumbore, front faces only.
        private static bool Intersect(TerrainTriangle tri, double ox, double oy, double oz, double dx, double dy, double dz, out double t)
        {
            t = 0;
            var (nx, ny, nz) = tri.Normal;
            if (nx * dx + ny * dy + nz * dz >= 0) return false;
            double e1x = tri.BX - tri.AX, e1y = tri.BY - tri.AY, e1z = tri.BZ - tri.AZ;
            double e2x = tri.CX - tri.AX, e2y = tri.CY - tri.AY, e2z = tri.CZ - tri.AZ;
            double px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
            double det = e1x * px + e1y * py + e1z * pz;
            if (Math.Abs(det) < 1e-15) return false;
            double inv = 1.0 / det;
            double sx = ox - tri.AX, sy = oy - tri.AY, sz = oz - tri.AZ;
            double u = (sx * px + sy * py + sz * pz) * inv;
            if (u < -1e-12 || u > 1 + 1e-12) return false;
            double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
            double v = (dx * qx + dy * qy + dz * qz) * inv;
            if (v < -1e-12 || u + v > 1 + 1e-12) return false;
            t = (e2x * qx + e2y * qy + e2z * qz) * inv;
            return t > 1e-9;
        }

        /// The triangles drawn as a shown floor's top (its own, or its merged group's).
        public IReadOnlyList<int> TopTrianglesOf(WalkCell cell) =>
            _topsOf.TryGetValue(cell, out var list) ? list : (IReadOnlyList<int>)Array.Empty<int>();

        /// The height of a shown floor's drawn top at a point over its column (null if no top triangle is there).
        public double? TopHeightAt(WalkCell cell, double x, double z)
        {
            foreach (int i in TopTrianglesOf(cell))
                if (HeightIn(_tris[i], x, z, out double h)) return h;
            return null;
        }

        /// The height of a floor's drawn top at its column's centre (its exact floor for a protected shape; on a smoothed
        /// slope the mean of its corners): where the marker stands at a coarse scale.
        public double CentreHeightOf(WalkCell cell)
        {
            var o = BrickChunkLayout.OriginOf(cell.Column);
            return TopHeightAt(cell, o.X + 1.0, o.Z + 1.0) ?? cell.Floor;
        }

        private static bool HeightIn(TerrainTriangle t, double x, double z, out double h)
        {
            h = 0;
            double d = (t.BZ - t.CZ) * (t.AX - t.CX) + (t.CX - t.BX) * (t.AZ - t.CZ);
            if (Math.Abs(d) < 1e-15) return false;
            double l1 = ((t.BZ - t.CZ) * (x - t.CX) + (t.CX - t.BX) * (z - t.CZ)) / d;
            double l2 = ((t.CZ - t.AZ) * (x - t.CX) + (t.AX - t.CX) * (z - t.CZ)) / d;
            double l3 = 1 - l1 - l2;
            if (l1 < -1e-9 || l2 < -1e-9 || l3 < -1e-9) return false;
            h = l1 * t.AY + l2 * t.BY + l3 * t.CY;
            return true;
        }

        // ------------------------------------------------------------------ the hexagons laid on the surface

        /// A scale's hexagons (each glyph edge once) laid on the drawn floors: each edge is split where it crosses a fine
        /// column's square, then where it crosses the edges of the floor's top triangles, so every piece lies in one
        /// triangle and follows the surface exactly. Drawn on every shown floor of the column under it; a cap (the cut's
        /// slice) carries no line, as it is not a floor.
        public List<SurfaceSegment> Drape(BrickScaleLevel glyphs)
        {
            var edges = new List<Edge6>();
            var seen = new HashSet<Edge6>();
            foreach (var cell in glyphs.Cells)
                foreach (var e in BrickScales.GlyphEdges6(cell))
                    if (seen.Add(e)) edges.Add(e);
            edges.Sort((a, b) =>
            {
                int c = a.A.X6.CompareTo(b.A.X6);
                if (c != 0) return c;
                c = a.A.Z6.CompareTo(b.A.Z6);
                if (c != 0) return c;
                c = a.B.X6.CompareTo(b.B.X6);
                return c != 0 ? c : a.B.Z6.CompareTo(b.B.Z6);
            });
            var result = new List<SurfaceSegment>();
            foreach (var e in edges)
            {
                double ax = e.A.X, az = e.A.Z, bx = e.B.X, bz = e.B.Z;
                foreach (var (t0, t1) in SplitBySquares(ax, az, bx, bz))
                {
                    double mx = ax + (bx - ax) * 0.5 * (t0 + t1), mz = az + (bz - az) * 0.5 * (t0 + t1);
                    var column = ColumnAt(mx, mz);
                    if (!column.HasValue) continue;
                    foreach (var run in _runs[column.Value])
                    {
                        if (!run.Cell.HasValue) continue;
                        var cell = run.Cell.Value;
                        var tops = TopTrianglesOf(cell);
                        var cuts = new List<double> { t0, t1 };
                        foreach (int i in tops)
                        {
                            var t = _tris[i];
                            foreach (var (px, pz, qx, qz) in new[] { (t.AX, t.AZ, t.BX, t.BZ), (t.BX, t.BZ, t.CX, t.CZ), (t.CX, t.CZ, t.AX, t.AZ) })
                                if (SegmentCross(ax, az, bx, bz, px, pz, qx, qz, out double s) && s > t0 + 1e-9 && s < t1 - 1e-9) cuts.Add(s);
                        }
                        cuts.Sort();
                        for (int k = 0; k + 1 < cuts.Count; k++)
                        {
                            double s0 = cuts[k], s1 = cuts[k + 1];
                            if (s1 - s0 < 1e-9) continue;
                            double sm = 0.5 * (s0 + s1);
                            double x0 = ax + (bx - ax) * s0, z0 = az + (bz - az) * s0, x1 = ax + (bx - ax) * s1, z1 = az + (bz - az) * s1;
                            double xm = ax + (bx - ax) * sm, zm = az + (bz - az) * sm;
                            foreach (int i in tops)
                            {
                                var t = _tris[i];
                                if (!HeightIn(t, xm, zm, out _)) continue;
                                if (!Plane(t, x0, z0, out double h0) || !Plane(t, x1, z1, out double h1)) continue;
                                var (nx, ny, nz) = t.Normal;
                                double n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                                result.Add(new SurfaceSegment(x0, h0, z0, x1, h1, z1, nx / n, ny / n, nz / n, cell));
                                break;
                            }
                        }
                    }
                }
            }
            return result;
        }

        /// The height of a triangle's plane above a point (for points on its edges, where the barycentric test is fussy).
        private static bool Plane(TerrainTriangle t, double x, double z, out double h)
        {
            var (nx, ny, nz) = t.Normal;
            h = 0;
            if (Math.Abs(ny) < 1e-12) return false;
            h = t.AY - (nx * (x - t.AX) + nz * (z - t.AZ)) / ny;
            return true;
        }

        private static bool SegmentCross(double ax, double az, double bx, double bz, double px, double pz, double qx, double qz, out double s)
        {
            s = 0;
            double rx = bx - ax, rz = bz - az, ux = qx - px, uz = qz - pz;
            double den = rx * uz - rz * ux;
            if (Math.Abs(den) < 1e-15) return false;
            double wx = px - ax, wz = pz - az;
            s = (wx * uz - wz * ux) / den;
            double u = (wx * rz - wz * rx) / den;
            return u >= -1e-12 && u <= 1 + 1e-12 && s >= 0 && s <= 1;
        }

        /// The parameters where a segment crosses the boundaries of the fine columns' squares: the row lines z = 2r, and
        /// within each row the column lines x = 2c + (r & 1).
        public static List<(double t0, double t1)> SplitBySquares(double ax, double az, double bx, double bz)
        {
            var ts = new List<double> { 0, 1 };
            double dx = bx - ax, dz = bz - az;
            if (Math.Abs(dz) > 1e-15)
            {
                double zlo = Math.Min(az, bz), zhi = Math.Max(az, bz);
                for (int k = (int)Math.Ceiling(zlo / 2.0); 2 * k <= zhi; k++)
                {
                    double t = (2 * k - az) / dz;
                    if (t > 1e-12 && t < 1 - 1e-12) ts.Add(t);
                }
            }
            ts.Sort();
            var result = new List<(double, double)>();
            for (int k = 0; k + 1 < ts.Count; k++)
            {
                double s0 = ts[k], s1 = ts[k + 1];
                if (s1 - s0 < 1e-12) continue;
                double zm = az + dz * 0.5 * (s0 + s1);
                int row = (int)Math.Floor(zm / 2.0);
                int offset = row & 1;
                var inner = new List<double> { s0, s1 };
                if (Math.Abs(dx) > 1e-15)
                {
                    double x0 = ax + dx * s0, x1 = ax + dx * s1;
                    double xlo = Math.Min(x0, x1), xhi = Math.Max(x0, x1);
                    for (int c = (int)Math.Ceiling((xlo - offset) / 2.0); 2 * c + offset <= xhi; c++)
                    {
                        double t = (2 * c + offset - ax) / dx;
                        if (t > s0 + 1e-12 && t < s1 - 1e-12) inner.Add(t);
                    }
                }
                inner.Sort();
                for (int j = 0; j + 1 < inner.Count; j++)
                    if (inner[j + 1] - inner[j] > 1e-12) result.Add((inner[j], inner[j + 1]));
            }
            return result;
        }

        /// Counts for the metrics: triangles by role, and the cubes (meshes) that carry them.
        public (int top, int cap, int wall, int underside) RoleCounts
        {
            get
            {
                int top = 0, cap = 0, wall = 0, under = 0;
                foreach (var t in _tris)
                {
                    if (t.Role == TerrainFaceRole.Top) top++;
                    else if (t.Role == TerrainFaceRole.Cap) cap++;
                    else if (t.Role == TerrainFaceRole.Wall) wall++;
                    else under++;
                }
                return (top, cap, wall, under);
            }
        }
    }
}
