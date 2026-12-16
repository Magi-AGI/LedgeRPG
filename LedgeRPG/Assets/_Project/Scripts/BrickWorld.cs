using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 14: what movement and drawing ask of a walkable world. BrickWalkGrid (the round-10 board alone, rounds 8-13) and
    /// BrickWorld (the board inside a bounded procedural world, round 14) both answer it with the same round-8 rule.
    public interface IWalkWorld
    {
        bool IsCell(WalkCell cell);
        /// The cells of one column, lowest floor first (none outside the world).
        IReadOnlyList<WalkCell> CellsIn(BrickChunk column);
        WalkLink Classify(WalkCell from, WalkCell to);
        List<WalkLink> WalkLinksFrom(WalkCell cell);
        BrickTerrainKind TerrainOf(WalkCell cell);
        /// How far, in tenths, every cell cheaper than open ground could undercut open-ground pricing over one simple path
        /// together (round 14's path search uses it for an admissible distance bound): the board's one timber deck gives 2.
        int CheapCellDiscountTenths { get; }
    }

    /// Round 14 (owner: "Ideally we would create the extended terrain so that it's also rendered in a way that seamlessly meshes
    /// with the rest of what we did ... ideally this would be seamless the one would just connect to the other"). ONE walkable
    /// world, bounded: the round-10 board, unchanged, inside procedural ground that continues it.
    ///  - THE BOARD stays the authority where it is: its cubes, cells and links are round 10's exactly (BoardGrid).
    ///  - THE EXTENSION is one walkable floor per chunk column, a stack of cubes (rock under its top). Its floor is a fixed
    ///    relief (value noise, four octaves, wavelengths 48 to 3,072 cubes) CLAMPED so that it never differs from any board
    ///    column's top floor by more than the hex distance between them (a 1-Lipschitz extension of the board's edge): so next to
    ///    the board it continues the board's own floors, one cube per hex at most (walkable across the old edge wherever the board
    ///    edge itself is walkable), and farther out it is the relief. Where two board columns disagree by more than their distance
    ///    (a mesa's cliff), the lower bound wins, so the cliff continues outward. The relief's slope is bounded below one cube per
    ///    fine step (ReliefSlopeBound), so the extension itself has no cliffs: every neighbouring pair is a walkable step.
    ///  - THE DETAIL REGION is the board plus a ring of RingColumns chunk columns, built as real cubes (DetailTerrain) and a real
    ///    BrickWalkGrid (DetailGrid): the x1..x4 drawing, picking and round-11 meshes use it, so the board and the ground round it
    ///    are one grid there (no seam to stitch). Beyond it the world is implicit: the same floors, computed on demand.
    ///  - Links everywhere follow round 8's rule (BrickWalkGrid.Classify): neighbouring columns, a rise of at most MaxStep, Headroom
    ///    clear at the higher floor in both; the cost is the terrain stepped onto (BrickTerrainCosts, unchanged). Inside the detail
    ///    region the detail grid answers; elsewhere the same rule is applied to the implicit stacks.
    /// Pure C#, deterministic: no seed, no clock.
    public sealed class BrickWorld : IWalkWorld
    {
        /// Chunk columns of detail round the board on every side (cubes: twice that).
        public const int RingColumns = 16;
        /// The world's bound, in chunk columns and rows either side of 0: the x128 view (six 256-cube hexes either side) fits inside.
        public const int HalfExtentColumns = 800;
        /// The relief's level at the landmark (floor 3, the board's open ground).
        public const double BaseFloor = 3;
        public const int MinFloor = 1;

        private readonly BrickTerrain _board;
        private readonly HashSet<BrickChunk> _boardSet;
        private readonly List<(int q, int r, int top)> _boardTops = new List<(int, int, int)>();
        private readonly int _minC, _maxC, _minR, _maxR;          // the board's column/row range
        private readonly int _dMinC, _dMaxC, _dMinR, _dMaxR;      // the detail region's
        private readonly int _boardMinTop, _boardMaxTop;
        private readonly double _relief0;
        private readonly Dictionary<BrickChunk, int> _nearFloors = new Dictionary<BrickChunk, int>();
        private readonly Dictionary<BrickChunk, WalkCell[]> _implicitCells = new Dictionary<BrickChunk, WalkCell[]>();

        public BrickWorld(BrickTerrain board, IReadOnlyList<BrickChunk> boardColumns, int ringColumns = RingColumns)
        {
            _board = board ?? throw new ArgumentNullException(nameof(board));
            BoardGrid = new BrickWalkGrid(board, boardColumns);
            _boardSet = new HashSet<BrickChunk>(boardColumns);
            _minC = int.MaxValue; _maxC = int.MinValue; _minR = int.MaxValue; _maxR = int.MinValue;
            _boardMinTop = int.MaxValue; _boardMaxTop = int.MinValue;
            foreach (var c in boardColumns)
            {
                _minC = Math.Min(_minC, c.Column); _maxC = Math.Max(_maxC, c.Column);
                _minR = Math.Min(_minR, c.Row); _maxR = Math.Max(_maxR, c.Row);
                var cells = BoardGrid.CellsIn(c);
                if (cells.Count == 0) continue;
                int top = cells[cells.Count - 1].Floor;
                BrickChunkLayout.ToAxial(c, out int q, out int r);
                _boardTops.Add((q, r, top));
                _boardMinTop = Math.Min(_boardMinTop, top);
                _boardMaxTop = Math.Max(_boardMaxTop, top);
            }
            RingWidth = ringColumns;
            _dMinC = _minC - ringColumns; _dMaxC = _maxC + ringColumns; _dMinR = _minR - ringColumns; _dMaxR = _maxR + ringColumns;
            _relief0 = Relief(LandmarkX, LandmarkZ);

            // The detail region as real cubes: the board's own, and a stack per ring column.
            DetailTerrain = new BrickTerrain();
            foreach (var cube in board.SortedCubes())
            {
                board.TryGetKind(cube, out var kind);
                DetailTerrain.Set(cube, kind);
            }
            var detailColumns = new List<BrickChunk>();
            for (int r = _dMinR; r <= _dMaxR; r++)
                for (int c = _dMinC; c <= _dMaxC; c++)
                {
                    var column = new BrickChunk(c, r);
                    detailColumns.Add(column);
                    if (_boardSet.Contains(column)) continue;
                    int floor = ExtensionFloor(column);
                    var kind = ExtensionKind(column);
                    var layers = new BrickTerrainKind?[floor];
                    for (int y = 0; y < floor - 1; y++) layers[y] = BrickTerrainKind.Rock;
                    layers[floor - 1] = kind;
                    DetailTerrain.Fill(c, r, layers);
                }
            DetailGrid = new BrickWalkGrid(DetailTerrain, detailColumns);
            int discount = 0;
            foreach (var cell in DetailGrid.Cells)
            {
                int cost = BrickTerrainCosts.TenthsFor(DetailGrid.TerrainOf(cell));
                if (cost < BrickTerrainCosts.TenthsFor(BrickTerrainKind.Ground)) discount += BrickTerrainCosts.TenthsFor(BrickTerrainKind.Ground) - cost;
            }
            CheapCellDiscountTenths = discount; // the extension is never cheaper than open ground (ExtensionKind)
        }

        /// The landmark (the round-8 scene's centre, cubes): the relief is levelled to BaseFloor here.
        public const double LandmarkX = 3.5, LandmarkZ = 4.0;

        public BrickWalkGrid BoardGrid { get; }
        public BrickTerrain BoardTerrain => _board;
        public BrickTerrain DetailTerrain { get; }
        public BrickWalkGrid DetailGrid { get; }
        public int RingWidth { get; }
        public int CheapCellDiscountTenths { get; }
        public (int minColumn, int maxColumn, int minRow, int maxRow) BoardRange => (_minC, _maxC, _minR, _maxR);
        public (int minColumn, int maxColumn, int minRow, int maxRow) DetailRange => (_dMinC, _dMaxC, _dMinR, _dMaxR);

        public bool IsBoard(BrickChunk column) => _boardSet.Contains(column);
        public bool IsDetail(BrickChunk column) =>
            column.Column >= _dMinC && column.Column <= _dMaxC && column.Row >= _dMinR && column.Row <= _dMaxR;
        public bool InBounds(BrickChunk column) =>
            Math.Abs(column.Column) <= HalfExtentColumns && Math.Abs(column.Row) <= HalfExtentColumns;

        // ------------------------------------------------------------------ the extension's floors and kinds

        /// The relief (cubes, continuous): four octaves of value noise, wavelengths 48, 192, 768 and 3,072 cubes, amplitudes 1.2,
        /// 6, 20 and 60. Its slope is at most ReliefSlopeBound cubes per cube (each octave's value noise changes by at most
        /// 4.25 x amplitude / wavelength per cube), so two neighbouring chunk columns' centres (at most sqrt(5) = 2.24 cubes apart)
        /// differ by less than one cube before rounding, hence by at most one after: no cliff in the extension.
        public static double Relief(double x, double z) =>
            1.2 * Noise(x / 48.0 + 1.48, z / 48.0 + 2.44, 1) + 6.0 * Noise(x / 192.0 + 1.48, z / 192.0 + 2.44, 2) +
            20.0 * Noise(x / 768.0 + 2.59, z / 768.0 + 4.27, 3) + 60.0 * Noise(x / 3072.0 + 2.59, z / 3072.0 + 4.27, 4);

        /// Upper bound on |grad Relief| (cubes per cube): sum over octaves of 3 sqrt(2) x amplitude / wavelength.
        public static double ReliefSlopeBound =>
            3.0 * Math.Sqrt(2.0) * (1.2 / 48.0 + 6.0 / 192.0 + 20.0 / 768.0 + 60.0 / 3072.0);

        /// The relief's floor at a column (before the board clamp): BaseFloor at the landmark, never below MinFloor.
        public int ReliefFloor(BrickChunk column)
        {
            var o = BrickChunkLayout.OriginOf(column);
            double h = BaseFloor + Relief(o.X + 1.0, o.Z + 1.0) - _relief0;
            return Math.Max(MinFloor, (int)Math.Round(h, MidpointRounding.AwayFromZero));
        }

        /// The extension's floor at an off-board column: the relief, clamped to within the hex distance of every board column's
        /// top floor (lower bound applied first, then the upper: where they cross, at a continued cliff, the lower floor wins).
        public int ExtensionFloor(BrickChunk column)
        {
            if (_boardSet.Contains(column)) throw new ArgumentException("a board column has the board's own floors", nameof(column));
            int t = ReliefFloor(column);
            int lb = BoardDistanceLowerBound(column);
            if (lb >= Math.Max(Math.Abs(t - _boardMinTop), Math.Abs(t - _boardMaxTop))) return t; // no board bound can bind
            if (_nearFloors.TryGetValue(column, out int cached)) return cached;
            BrickChunkLayout.ToAxial(column, out int q, out int r);
            int lo = int.MinValue, hi = int.MaxValue;
            foreach (var (bq, br, top) in _boardTops)
            {
                int dq = q - bq, dr = r - br;
                int d = Math.Max(Math.Abs(dq), Math.Max(Math.Abs(dr), Math.Abs(dq + dr)));
                lo = Math.Max(lo, top - d);
                hi = Math.Min(hi, top + d);
            }
            int f = Math.Min(Math.Max(t, lo), hi);
            f = Math.Max(MinFloor, f);
            _nearFloors[column] = f;
            return f;
        }

        /// A lower bound on the hex distance from a column to every board column: a hex step moves at most one row, and at most
        /// two cubes east or west.
        public int BoardDistanceLowerBound(BrickChunk column)
        {
            int rowGap = column.Row < _minR ? _minR - column.Row : column.Row > _maxR ? column.Row - _maxR : 0;
            var o = BrickChunkLayout.OriginOf(column);
            double cx = o.X + 1.0;
            double xGap = cx < BoardMinX ? BoardMinX - cx : cx > BoardMaxX ? cx - BoardMaxX : 0;
            return Math.Max(rowGap, (int)Math.Ceiling(xGap / 2.0 - 1e-9));
        }

        /// The board's footprint (cubes) along x: the centres of its westmost and eastmost chunk columns (either row parity).
        private double BoardMinX => 2 * _minC + 1.0;
        private double BoardMaxX => 2 * _maxC + 2.0;

        /// The extension's terrain: rubble where a fixed patch noise is high (about one column in nine), rock on high ground,
        /// open ground elsewhere. Never timber or tunnel (those are the board's own), so never cheaper than open ground.
        public BrickTerrainKind ExtensionKind(BrickChunk column) => KindFor(column, ExtensionFloor(column));

        private static BrickTerrainKind KindFor(BrickChunk column, int floor)
        {
            var o = BrickChunkLayout.OriginOf(column);
            double x = o.X + 1.0, z = o.Z + 1.0;
            if (Noise(x / 40.0 + 7.3, z / 40.0 + 1.9, 5) > 0.55) return BrickTerrainKind.Rubble;
            return floor >= 30 ? BrickTerrainKind.Rock : BrickTerrainKind.Ground;
        }

        /// The top floor of a column as seen from above: the board's highest cell (the deck over the tunnel), else the extension's.
        public int TopFloor(BrickChunk column)
        {
            if (_boardSet.Contains(column))
            {
                var cells = BoardGrid.CellsIn(column);
                return cells.Count > 0 ? cells[cells.Count - 1].Floor : 0;
            }
            return ExtensionFloor(column);
        }

        /// The top floor and kind of a column in one call (the sampled world asks this for every cell it averages).
        public (int floor, BrickTerrainKind kind, bool board) Top(BrickChunk column)
        {
            if (_boardSet.Contains(column))
            {
                var cells = BoardGrid.CellsIn(column);
                return cells.Count > 0 ? (cells[cells.Count - 1].Floor, BoardGrid.TerrainOf(cells[cells.Count - 1]), true) : (0, BrickTerrainKind.Rock, true);
            }
            int f = ExtensionFloor(column);
            return (f, KindFor(column, f), false);
        }

        public BrickTerrainKind TopKind(BrickChunk column)
        {
            if (_boardSet.Contains(column))
            {
                var cells = BoardGrid.CellsIn(column);
                return cells.Count > 0 ? BoardGrid.TerrainOf(cells[cells.Count - 1]) : BrickTerrainKind.Rock;
            }
            return ExtensionKind(column);
        }

        // ------------------------------------------------------------------ IWalkWorld

        public IReadOnlyList<WalkCell> CellsIn(BrickChunk column)
        {
            if (IsDetail(column)) return DetailGrid.CellsIn(column);
            if (!InBounds(column)) return Array.Empty<WalkCell>();
            if (_implicitCells.TryGetValue(column, out var cells)) return cells;
            cells = new[] { new WalkCell(column, ExtensionFloor(column)) };
            if (_implicitCells.Count < 400000) _implicitCells[column] = cells;
            return cells;
        }

        public bool IsCell(WalkCell cell)
        {
            if (IsDetail(cell.Column)) return DetailGrid.IsCell(cell);
            return InBounds(cell.Column) && ExtensionFloor(cell.Column) == cell.Floor;
        }

        public BrickTerrainKind TerrainOf(WalkCell cell) =>
            IsDetail(cell.Column) ? DetailGrid.TerrainOf(cell) : ExtensionKind(cell.Column);

        /// Round 8's rule, everywhere (BrickWalkGrid.Classify, same reasons): inside the detail region the detail grid's own answer.
        public WalkLink Classify(WalkCell from, WalkCell to)
        {
            if (IsDetail(from.Column) && IsDetail(to.Column)) return DetailGrid.Classify(from, to);
            if (!IsCell(from)) return WalkLink.Blocked(from, to, WalkRefusalCode.StartNotACell, "the start is not a walkable cell");
            if (!IsCell(to)) return WalkLink.Blocked(from, to, WalkRefusalCode.NotACell, "not a walkable cell");
            if (from == to) return WalkLink.Blocked(from, to, WalkRefusalCode.AlreadyThere, "already there");
            if (from.Column == to.Column) return WalkLink.Blocked(from, to, WalkRefusalCode.SameColumn, "same column, other floor: solid between them");
            if (Array.IndexOf(BrickChunkLayout.Neighbours(from.Column), to.Column) < 0) return WalkLink.Blocked(from, to, WalkRefusalCode.NotAdjacent, "not next to it");
            int rise = to.Floor - from.Floor;
            if (Math.Abs(rise) > BrickWalkGrid.MaxStep)
                return rise > 0 ? WalkLink.Blocked(from, to, WalkRefusalCode.StepTooHigh, $"{rise} cubes up: more than a step")
                                : WalkLink.Blocked(from, to, WalkRefusalCode.StepTooLow, $"{-rise} cubes down: more than a step");
            int top = Math.Max(from.Floor, to.Floor);
            if (!IsClear(from.Column, top) || !IsClear(to.Column, top)) return WalkLink.Blocked(from, to, WalkRefusalCode.NoHeadroom, "no headroom for the step");
            var terrain = TerrainOf(to);
            return WalkLink.Walk(from, to, terrain, BrickTerrainCosts.TenthsFor(terrain));
        }

        /// Headroom cubes of air from layer `bottom` up in a column: the detail cubes there; an implicit stack is air above its floor.
        private bool IsClear(BrickChunk column, int bottom)
        {
            if (IsDetail(column))
            {
                foreach (var cell in BrickChunkLayout.CellsOf(column))
                    for (int y = bottom; y < bottom + BrickWalkGrid.Headroom; y++)
                        if (DetailTerrain.IsSolid(cell.X, y, cell.Z)) return false;
                return true;
            }
            return bottom >= ExtensionFloor(column);
        }

        /// Every Walk link out of a cell: round 8's rule (Classify) applied without building the reasons of blocked links, which
        /// a search does not read. Checked equal to Classify's Walk links in .NET.
        public List<WalkLink> WalkLinksFrom(WalkCell cell)
        {
            var links = new List<WalkLink>(6);
            if (!IsCell(cell)) return links;
            foreach (var neighbour in BrickChunkLayout.Neighbours(cell.Column))
                foreach (var other in CellsIn(neighbour))
                {
                    int rise = other.Floor - cell.Floor;
                    if (rise > BrickWalkGrid.MaxStep || rise < -BrickWalkGrid.MaxStep) continue;
                    int top = Math.Max(cell.Floor, other.Floor);
                    if (!IsClear(cell.Column, top) || !IsClear(other.Column, top)) continue;
                    var terrain = TerrainOf(other);
                    links.Add(WalkLink.Walk(cell, other, terrain, BrickTerrainCosts.TenthsFor(terrain)));
                }
            return links;
        }

        // ------------------------------------------------------------------ noise

        public static double Noise(double x, double z, int octave)
        {
            int i = (int)Math.Floor(x), j = (int)Math.Floor(z);
            double u = x - i, v = z - j;
            u = u * u * (3 - 2 * u);
            v = v * v * (3 - 2 * v);
            double a = Lattice(i, j, octave), b = Lattice(i + 1, j, octave), c = Lattice(i, j + 1, octave), d = Lattice(i + 1, j + 1, octave);
            return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
        }

        private static double Lattice(int i, int j, int octave)
        {
            unchecked
            {
                uint h = (uint)i * 0x8DA6B343u ^ (uint)j * 0xD8163841u ^ (uint)octave * 0xCB1AB31Fu;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return h / 4294967295.0 * 2.0 - 1.0;
            }
        }

        /// Hex steps between two chunk columns (odd-r axial distance).
        public static int HexDistance(BrickChunk a, BrickChunk b) => BrickTerrain.HexDistance(a, b);
    }

    /// Round 14: the cheapest walkable path, as round 12 defines it (least cost in tenths, then fewest steps), over any walkable
    /// world. Near the unit it is round 12's own search: Dijkstra from where the unit stands, settled in round 12's order (cost,
    /// then steps, then the cell's place in (row, column, floor) order, which on the round-10 board is the board grid's own cell
    /// order), so on the board it gives round 12's paths exactly. It is kept per position and grown on demand. A destination the
    /// tree has not settled after NearSettledCap cells is searched by A* (same least cost, same fewest steps; among equal paths
    /// A* may pick another). A destination whose walkable component is exhausted first, not reaching the unit, has no path.
    public sealed class PathTree
    {
        public const int NearSettledCap = 12000;
        /// Destinations farther than this (hex steps, as the crow flies) are searched by A* at once: the near tree would settle
        /// its whole cap first and still not reach them.
        public const int NearRadius = 48;
        public const int ComponentProbeCap = 1500;
        public const int FarExpansionCap = 600000;

        private readonly IWalkWorld _world;
        private readonly Dictionary<WalkCell, (int cost, int steps, WalkCell? previous)> _best = new Dictionary<WalkCell, (int, int, WalkCell?)>();
        private readonly HashSet<WalkCell> _done = new HashSet<WalkCell>();
        private readonly MinHeap<(int cost, int steps, WalkCell cell)> _open = new MinHeap<(int, int, WalkCell)>(CompareEntries);
        private readonly Dictionary<WalkCell, (List<WalkCell> path, int cost, int steps, string reason)> _far =
            new Dictionary<WalkCell, (List<WalkCell>, int, int, string)>();

        public PathTree(IWalkWorld world, WalkCell start)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            Start = start;
            _best[start] = (0, 0, null);
            _open.Push((0, 0, start));
        }

        public WalkCell Start { get; }
        public int Settled => _done.Count;
        /// Cells A* expanded for far destinations, all queries together (a count, for the report).
        public long FarExpanded { get; private set; }
        public int FarSearches { get; private set; }
        public int LastExpanded { get; private set; }
        /// Cells the last query's component probe visited (before any search; reported apart, review Codex 8).
        public int LastComponentProbe { get; private set; }

        /// Cells compared in (row, column, floor) order: on the round-10 board this is BrickWalkGrid's own cell order.
        public static int CompareCells(WalkCell a, WalkCell b)
        {
            if (a.Column.Row != b.Column.Row) return a.Column.Row.CompareTo(b.Column.Row);
            if (a.Column.Column != b.Column.Column) return a.Column.Column.CompareTo(b.Column.Column);
            return a.Floor.CompareTo(b.Floor);
        }

        private static int CompareEntries((int cost, int steps, WalkCell cell) a, (int cost, int steps, WalkCell cell) b)
        {
            if (a.cost != b.cost) return a.cost.CompareTo(b.cost);
            if (a.steps != b.steps) return a.steps.CompareTo(b.steps);
            return CompareCells(a.cell, b.cell);
        }

        /// The cheapest path to a destination: (path from Start to it, cost, steps, "") or (null, -1, -1, reason).
        public (List<WalkCell> path, int cost, int steps, string reason) Find(WalkCell destination)
        {
            LastExpanded = 0;
            LastComponentProbe = 0;
            if (destination == Start) return (new List<WalkCell> { Start }, 0, 0, "");
            if (_done.Contains(destination)) return (Chain(destination), _best[destination].cost, _best[destination].steps, "");
            if (_far.TryGetValue(destination, out var known)) return known;
            if (!ComponentMayReach(destination)) return Remember(destination, (null, -1, -1, "no walkable path there"));
            if (BrickTerrain.HexDistance(Start.Column, destination.Column) > NearRadius) return Remember(destination, AStar(destination));
            int before = _done.Count;
            while (_open.Count > 0 && _done.Count < NearSettledCap)
            {
                var (cost, steps, cell) = _open.Pop();
                if (_done.Contains(cell)) continue;
                var label = _best[cell];
                if (label.cost != cost || label.steps != steps) continue;
                _done.Add(cell);
                foreach (var link in _world.WalkLinksFrom(cell))
                {
                    if (_done.Contains(link.To)) continue;
                    int c = cost + link.CostTenths, s = steps + 1;
                    if (!_best.TryGetValue(link.To, out var k) || c < k.cost || (c == k.cost && s < k.steps))
                    {
                        _best[link.To] = (c, s, cell);
                        _open.Push((c, s, link.To));
                    }
                }
                if (cell == destination) break;
            }
            LastExpanded = _done.Count - before;
            if (_done.Contains(destination)) return (Chain(destination), _best[destination].cost, _best[destination].steps, "");
            if (_open.Count == 0) return Remember(destination, (null, -1, -1, "no walkable path there"));
            var far = AStar(destination);
            return Remember(destination, far);
        }

        private (List<WalkCell>, int, int, string) Remember(WalkCell destination, (List<WalkCell>, int, int, string) result)
        {
            if (_far.Count > 2000) _far.Clear();
            _far[destination] = result;
            return result;
        }

        private List<WalkCell> Chain(WalkCell destination)
        {
            var path = new List<WalkCell>();
            for (WalkCell? at = destination; at.HasValue; at = _best[at.Value].previous) path.Add(at.Value);
            path.Reverse();
            return path;
        }

        /// Walk links are symmetric (a rise or a drop of one, headroom at the higher floor in both columns), so a destination whose
        /// whole walkable component is smaller than ComponentProbeCap and does not hold the start can never be reached.
        private bool ComponentMayReach(WalkCell destination)
        {
            if (!_world.IsCell(destination)) return false;
            var seen = new HashSet<WalkCell> { destination };
            var queue = new Queue<WalkCell>();
            queue.Enqueue(destination);
            try
            {
                while (queue.Count > 0)
                {
                    if (seen.Count >= ComponentProbeCap) return true;
                    foreach (var link in _world.WalkLinksFrom(queue.Dequeue()))
                    {
                        if (link.To == Start) return true;
                        if (seen.Add(link.To)) queue.Enqueue(link.To);
                    }
                }
                return false;
            }
            finally { LastComponentProbe = seen.Count; }
        }

        /// A* on (cost, steps): admissible bounds, cost >= 10 x hex distance - the world's cheap-cell discount and steps >= hex
        /// distance; closed cells are reopened when a better label arrives (the cost bound is not consistent at a cheap cell), so
        /// the result is the least cost, then the fewest steps.
        private (List<WalkCell> path, int cost, int steps, string reason) AStar(WalkCell goal)
        {
            FarSearches++;
            int discount = _world.CheapCellDiscountTenths;
            int H(WalkCell c) => Math.Max(0, 10 * BrickTerrain.HexDistance(c.Column, goal.Column) - discount);
            int D(WalkCell c) => BrickTerrain.HexDistance(c.Column, goal.Column);
            var best = new Dictionary<WalkCell, (int cost, int steps, WalkCell? previous)> { [Start] = (0, 0, null) };
            var closed = new HashSet<WalkCell>();
            var open = new MinHeap<(int f, int fs, int cost, int steps, WalkCell cell)>((a, b) =>
                a.f != b.f ? a.f.CompareTo(b.f) : a.fs != b.fs ? a.fs.CompareTo(b.fs) : a.cost != b.cost ? b.cost.CompareTo(a.cost) : CompareCells(a.cell, b.cell));
            open.Push((H(Start), D(Start), 0, 0, Start));
            int expanded = 0;
            while (open.Count > 0)
            {
                var (f, fs, cost, steps, cell) = open.Pop();
                var label = best[cell];
                if (label.cost != cost || label.steps != steps) continue;
                if (cell == goal)
                {
                    FarExpanded += expanded;
                    LastExpanded = expanded;
                    var path = new List<WalkCell>();
                    for (WalkCell? at = goal; at.HasValue; at = best[at.Value].previous) path.Add(at.Value);
                    path.Reverse();
                    return (path, cost, steps, "");
                }
                if (!closed.Add(cell)) { } // reopened: expand again with its better label
                if (++expanded > FarExpansionCap)
                {
                    FarExpanded += expanded;
                    LastExpanded = expanded;
                    return (null, -1, -1, $"no path found within the search limit ({FarExpansionCap:N0} cells)");
                }
                foreach (var link in _world.WalkLinksFrom(cell))
                {
                    int c = cost + link.CostTenths, s = steps + 1;
                    if (!best.TryGetValue(link.To, out var k) || c < k.cost || (c == k.cost && s < k.steps))
                    {
                        best[link.To] = (c, s, cell);
                        open.Push((c + H(link.To), s + D(link.To), c, s, link.To));
                    }
                }
            }
            FarExpanded += expanded;
            LastExpanded = expanded;
            return (null, -1, -1, "no walkable path there");
        }
    }

    /// A binary min-heap (duplicates allowed; stale entries are skipped by the caller).
    public sealed class MinHeap<T>
    {
        private readonly List<T> _items = new List<T>();
        private readonly Comparison<T> _compare;
        public MinHeap(Comparison<T> compare) { _compare = compare; }
        public int Count => _items.Count;

        public void Push(T item)
        {
            _items.Add(item);
            int i = _items.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) / 2;
                if (_compare(_items[i], _items[parent]) >= 0) break;
                (_items[i], _items[parent]) = (_items[parent], _items[i]);
                i = parent;
            }
        }

        public T Pop()
        {
            var top = _items[0];
            int last = _items.Count - 1;
            _items[0] = _items[last];
            _items.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < _items.Count && _compare(_items[l], _items[m]) < 0) m = l;
                if (r < _items.Count && _compare(_items[r], _items[m]) < 0) m = r;
                if (m == i) break;
                (_items[i], _items[m]) = (_items[m], _items[i]);
                i = m;
            }
            return top;
        }
    }
}
