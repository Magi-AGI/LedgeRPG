using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    // Round 8: walking on the cube terrain (BrickTerrain). Owner: "Sure, we can try that first. We should also bring
    // in the different terrain movement costs from the previous lane's generations. ... let's start with the
    // simple examples for now." "That" is the accepted proposal: the hex grid goes on WALKABLE SURFACES, a hex
    // cell is (column, floor), vertical faces get no hexes, tested on a bridge over a tunnel. This round builds
    // two link kinds only, Walk and Blocked.
    //
    // Two layers, kept apart everywhere:
    //   SOURCED   A2, inherited: a binding constraint on future design (HANDOFF-TO-LEDGE-RPG-TRACK-B-20261207.md:294
    //             and the constraint table at :298-305), cited below where this demo touches it. This demo only
    //             approximates its pricing rule; see BrickWalker for what is and is not exercised.
    //   PROVISIONAL  every number: headroom, step height and the terrain costs. They are NOT carried forward
    //             from any earlier lane: the sources searched for round 8 (the Track B handoff and the pointers it
    //             names, the live checkout, triad checkpoints 2-7) adopt no terrain kinds or cost numbers, and the
    //             handoff's only numbers are its worked example, stamped "EXAMPLE ONLY, NOT ADOPTED" (:307). These
    //             are new, chosen for this demo, and await the owner's decision.

    /// A walkable cell: one hex column (a chunk's 2 x 2 footprint) and one floor, the height a unit stands at
    /// (the top of the cubes it stands on, which are at layer Floor - 1). One column may hold several cells.
    public readonly struct WalkCell : IEquatable<WalkCell>
    {
        public BrickChunk Column { get; }
        public int Floor { get; }

        public WalkCell(BrickChunk column, int floor)
        {
            Column = column;
            Floor = floor;
        }

        public bool Equals(WalkCell other) => Column == other.Column && Floor == other.Floor;
        public override bool Equals(object obj) => obj is WalkCell o && Equals(o);
        public override int GetHashCode() { unchecked { return Column.GetHashCode() * 31 + Floor; } }
        public override string ToString() => Column + " f" + Floor;
        public static bool operator ==(WalkCell a, WalkCell b) => a.Equals(b);
        public static bool operator !=(WalkCell a, WalkCell b) => !a.Equals(b);
    }

    /// How one cell links to another. Round 8 has exactly two kinds; Climb, Drop and others are later
    /// decisions, to be added to BrickWalkGrid.Classify when the owner asks for them.
    public enum WalkLinkKind
    {
        Walk,
        Blocked,
    }

    /// The answer of BrickWalkGrid.Classify: the link kind, and for a Walk what the step costs (in tenths, so
    /// totals are exact) and on what terrain; for Blocked, why.
    public readonly struct WalkLink
    {
        public WalkCell From { get; }
        public WalkCell To { get; }
        public WalkLinkKind Kind { get; }
        public int CostTenths { get; }
        public BrickTerrainKind Terrain { get; }
        public string Reason { get; }
        /// Round 19 (D1): which rule blocked it (meaningless for a Walk).
        public WalkRefusalCode RefusalCode { get; }

        private WalkLink(WalkCell from, WalkCell to, WalkLinkKind kind, int costTenths, BrickTerrainKind terrain, string reason, WalkRefusalCode code)
        {
            From = from; To = to; Kind = kind; CostTenths = costTenths; Terrain = terrain; Reason = reason; RefusalCode = code;
        }

        public static WalkLink Walk(WalkCell from, WalkCell to, BrickTerrainKind terrain, int costTenths) =>
            new WalkLink(from, to, WalkLinkKind.Walk, costTenths, terrain, "", default);

        public static WalkLink Blocked(WalkCell from, WalkCell to, WalkRefusalCode code, string reason) =>
            new WalkLink(from, to, WalkLinkKind.Blocked, 0, default, reason, code);

        /// Round 19 (D1): the typed refusal of a Blocked link (null for a Walk).
        public WalkRefusal Refusal => IsWalk ? null : new WalkRefusal(RefusalCode, Reason, $"{From} -> {To}");

        public bool IsWalk => Kind == WalkLinkKind.Walk;
        public double Cost => CostTenths / 10.0;
        public override string ToString() =>
            IsWalk ? $"{From} -> {To}: walk, cost {BrickTerrainCosts.Format(CostTenths)} ({BrickTerrainCosts.NameOf(Terrain)})"
                   : $"{From} -> {To}: blocked, {Reason}";
    }

    /// PROVISIONAL - not inherited, awaiting owner review. What one step onto each terrain kind costs, in tenths of a
    /// baseline step (10 = one step on open ground). This is the one place costs live: movement code asks the
    /// link, the link asks this table.
    ///
    /// The unit follows A2's worked example (HANDOFF...:307, itself "EXAMPLE ONLY, NOT ADOPTED"), which counts the
    /// allowance in spaces: 10 tenths is one space-sized step on open ground. That example prices path length at a
    /// per-metre rate, and suggests (does not adopt) the same rate on a slope as on the level. This demo models no
    /// length at all: every step counts as one nominal step, so a one-cube step up or down costs the same as a level
    /// step on that terrain. That is this demo's simplification, not A2's: an equal rate per metre would still
    /// charge a longer, sloped path more. The rates per terrain kind are new provisional numbers; the example has
    /// none.
    public static class BrickTerrainCosts
    {
        public const string Provenance = "PROVISIONAL - not inherited, awaiting owner review";

        private static readonly Dictionary<BrickTerrainKind, int> StepCostTenths = new Dictionary<BrickTerrainKind, int>
        {
            { BrickTerrainKind.Ground, 10 }, // the control: open ground
            { BrickTerrainKind.Rock, 10 },   // a rock floor walks like open ground
            { BrickTerrainKind.Timber, 8 },  // a built, even deck: a little cheaper
            { BrickTerrainKind.Tunnel, 15 }, // dark, uneven, two cubes of headroom
            { BrickTerrainKind.Rubble, 20 }, // loose scree
        };

        public static int TenthsFor(BrickTerrainKind kind) => StepCostTenths[kind];

        public static IReadOnlyDictionary<BrickTerrainKind, int> Table => StepCostTenths;

        public static string NameOf(BrickTerrainKind kind)
        {
            switch (kind)
            {
                case BrickTerrainKind.Ground: return "open ground";
                case BrickTerrainKind.Rock: return "rock";
                case BrickTerrainKind.Timber: return "timber deck";
                case BrickTerrainKind.Tunnel: return "tunnel floor";
                case BrickTerrainKind.Rubble: return "rubble";
                default: return kind.ToString();
            }
        }

        /// Tenths as a one-decimal number: 15 -> "1.5".
        public static string Format(int tenths) => (tenths / 10) + "." + Math.Abs(tenths % 10);
    }

    /// TOPOLOGY + RULES, round 8: the walkable cells of a terrain and the links between them.
    ///
    /// A cell exists at (column, floor h) when all four cube columns of the 2 x 2 footprint have a solid cube
    /// at layer h - 1 and Headroom cubes of air above it. Only top faces make cells: wall sides, cliff faces and
    /// overhang undersides never do. A footprint whose four cube columns disagree gets no cell at that height
    /// (uneven patches are a later question).
    ///
    /// A2, binding ("the rules are 3D and the 2D map is a flattened view of them", HANDOFF...:294, :298-305):
    /// cells and links are computed from the cubes in 3D. The flat hex adjacency (Neighbours) only says which
    /// columns touch; it never grants a link by itself, and no view setting (the cutaway) changes a cell or a
    /// link.
    public sealed class BrickWalkGrid : IWalkWorld
    {
        /// PROVISIONAL: cubes of air a unit needs above the floor it stands on.
        public const int Headroom = 2;

        /// PROVISIONAL: the largest rise or drop, in cubes, that is still a walking step.
        public const int MaxStep = 1;

        private readonly BrickTerrain _terrain;
        private readonly HashSet<BrickChunk> _columns;
        private readonly List<BrickChunk> _columnList;
        private readonly Dictionary<BrickChunk, List<WalkCell>> _byColumn = new Dictionary<BrickChunk, List<WalkCell>>();
        private readonly List<WalkCell> _cells = new List<WalkCell>();
        private readonly HashSet<WalkCell> _cellSet = new HashSet<WalkCell>();
        private readonly List<int> _floors = new List<int>();

        public BrickWalkGrid(BrickTerrain terrain, IEnumerable<BrickChunk> columns)
        {
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _columnList = new List<BrickChunk>(columns);
            _columns = new HashSet<BrickChunk>(_columnList);
            var floors = new SortedSet<int>();
            foreach (var column in _columnList)
            {
                var list = new List<WalkCell>();
                for (int floor = BrickChunkLayout.BaseLayer + 1; floor <= terrain.MaxY + 1; floor++)
                    if (IsStandable(column, floor))
                    {
                        var cell = new WalkCell(column, floor);
                        list.Add(cell);
                        _cells.Add(cell);
                        _cellSet.Add(cell);
                        floors.Add(floor);
                    }
                _byColumn[column] = list;
            }
            _floors.AddRange(floors);
        }

        public BrickTerrain Terrain => _terrain;
        /// Round 14 (IWalkWorld): what all cells cheaper than open ground could save over one path together, in tenths.
        public int CheapCellDiscountTenths
        {
            get
            {
                if (_discount >= 0) return _discount;
                int open = BrickTerrainCosts.TenthsFor(BrickTerrainKind.Ground), d = 0;
                foreach (var cell in _cells)
                {
                    int cost = BrickTerrainCosts.TenthsFor(TerrainOf(cell));
                    if (cost < open) d += open - cost;
                }
                return _discount = d;
            }
        }
        private int _discount = -1;
        public IReadOnlyList<BrickChunk> Columns => _columnList;
        public IReadOnlyList<WalkCell> Cells => _cells;
        /// Every floor height that has at least one cell, lowest first.
        public IReadOnlyList<int> Floors => _floors;
        public bool IsColumn(BrickChunk column) => _columns.Contains(column);
        public bool IsCell(WalkCell cell) => _cellSet.Contains(cell);

        /// The cells of one column, lowest floor first.
        public IReadOnlyList<WalkCell> CellsIn(BrickChunk column) =>
            _byColumn.TryGetValue(column, out var list) ? list : (IReadOnlyList<WalkCell>)Array.Empty<WalkCell>();

        /// A unit can stand at this floor of this column: solid at layer floor - 1, Headroom of air above, in
        /// all four cube columns of the footprint.
        public bool IsStandable(BrickChunk column, int floor)
        {
            foreach (var cell in BrickChunkLayout.CellsOf(column))
            {
                if (!_terrain.IsSolid(cell.X, floor - 1, cell.Z)) return false;
                for (int y = floor; y < floor + Headroom; y++)
                    if (_terrain.IsSolid(cell.X, y, cell.Z)) return false;
            }
            return true;
        }

        /// The terrain a cell stands on: the kind of its four floor cubes. If they differ, the costliest one
        /// (none differ in the demo scene).
        public BrickTerrainKind TerrainOf(WalkCell cell)
        {
            bool any = false;
            var best = BrickTerrainKind.Ground;
            foreach (var footprint in BrickChunkLayout.CellsOf(cell.Column))
            {
                if (!_terrain.TryGetKind(new BrickCube(footprint.X, cell.Floor - 1, footprint.Z), out var kind)) continue;
                if (!any || BrickTerrainCosts.TenthsFor(kind) > BrickTerrainCosts.TenthsFor(best)) best = kind;
                any = true;
            }
            return best;
        }

        /// THE link rule, the one place link kinds are decided (Climb, Drop and the rest would be added here).
        /// Walk: the two cells are in neighbouring columns, their floors differ by at most MaxStep, and there is
        /// Headroom of air at the higher floor in both columns, so nothing solid is in the way of the step. The
        /// cost is the destination's terrain cost (BrickTerrainCosts). Everything else is Blocked, with a reason.
        public WalkLink Classify(WalkCell from, WalkCell to)
        {
            if (!IsCell(from)) return WalkLink.Blocked(from, to, WalkRefusalCode.StartNotACell, "the start is not a walkable cell");
            if (!IsCell(to)) return WalkLink.Blocked(from, to, WalkRefusalCode.NotACell, "not a walkable cell");
            if (from == to) return WalkLink.Blocked(from, to, WalkRefusalCode.AlreadyThere, "already there");
            if (from.Column == to.Column)
                return WalkLink.Blocked(from, to, WalkRefusalCode.SameColumn, "same column, other floor: solid between them");
            if (Array.IndexOf(BrickChunkLayout.Neighbours(from.Column), to.Column) < 0)
                return WalkLink.Blocked(from, to, WalkRefusalCode.NotAdjacent, "not next to it");
            int rise = to.Floor - from.Floor;
            if (Math.Abs(rise) > MaxStep)
                return rise > 0 ? WalkLink.Blocked(from, to, WalkRefusalCode.StepTooHigh, $"{rise} cubes up: more than a step")
                                : WalkLink.Blocked(from, to, WalkRefusalCode.StepTooLow, $"{-rise} cubes down: more than a step");
            int top = Math.Max(from.Floor, to.Floor);
            if (!IsClear(from.Column, top) || !IsClear(to.Column, top))
                return WalkLink.Blocked(from, to, WalkRefusalCode.NoHeadroom, "no headroom for the step");
            var terrain = TerrainOf(to);
            return WalkLink.Walk(from, to, terrain, BrickTerrainCosts.TenthsFor(terrain));
        }

        /// Headroom cubes of air from layer `bottom` up, in all four cube columns of the footprint.
        private bool IsClear(BrickChunk column, int bottom)
        {
            foreach (var cell in BrickChunkLayout.CellsOf(column))
                for (int y = bottom; y < bottom + Headroom; y++)
                    if (_terrain.IsSolid(cell.X, y, cell.Z)) return false;
            return true;
        }

        /// Every Walk link out of a cell, to cells on the board.
        public List<WalkLink> WalkLinksFrom(WalkCell cell)
        {
            var links = new List<WalkLink>();
            foreach (var neighbour in BrickChunkLayout.Neighbours(cell.Column))
                foreach (var other in CellsIn(neighbour))
                {
                    var link = Classify(cell, other);
                    if (link.IsWalk) links.Add(link);
                }
            return links;
        }

        /// PRESENTATION: how each of a cell's six hexagon edges is drawn, at the cell's own floor. Level: a cell at
        /// the same floor across the edge (always walkable). Step: across the edge is a cell one cube up or down
        /// that this cell walks to. Ledge: no walking across this edge at this floor (a wall, a cliff, a big drop,
        /// no headroom, or the board's edge). Step and Ledge are the ledge marks: they show what the flat grid
        /// would hide, that the floors differ.
        public WalkEdgeStyle StyleOf(WalkCell cell, int edge)
        {
            var across = BrickHexGrid.NeighbourAcross(cell.Column, edge);
            var style = WalkEdgeStyle.Ledge;
            foreach (var other in CellsIn(across))
            {
                if (other.Floor == cell.Floor) return WalkEdgeStyle.Level;
                if (Classify(cell, other).IsWalk) style = WalkEdgeStyle.Step;
            }
            return style;
        }

        /// PRESENTATION: every edge to draw for the given cells, each at its own cell's floor. A Level edge is
        /// shared by two cells at the same floor and is listed once, under the earlier column in (row, column)
        /// order; Step and Ledge edges belong to one side each and are drawn at that side's height.
        public List<WalkEdge> OutlineEdges(Func<WalkCell, bool> include)
        {
            var edges = new List<WalkEdge>();
            var levelSeen = new HashSet<(HexEdge3, int)>();
            var ordered = new List<WalkCell>(_cells);
            ordered.Sort((a, b) => a.Column.Row != b.Column.Row ? a.Column.Row.CompareTo(b.Column.Row)
                : a.Column.Column != b.Column.Column ? a.Column.Column.CompareTo(b.Column.Column) : a.Floor.CompareTo(b.Floor));
            foreach (var cell in ordered)
            {
                if (include != null && !include(cell)) continue;
                var hexEdges = BrickHexGrid.Edges3(cell.Column);
                for (int i = 0; i < 6; i++)
                {
                    var style = StyleOf(cell, i);
                    if (style == WalkEdgeStyle.Level && !levelSeen.Add((hexEdges[i], cell.Floor))) continue;
                    edges.Add(new WalkEdge(cell, i, hexEdges[i], style));
                }
            }
            return edges;
        }
    }

    public enum WalkEdgeStyle
    {
        Level, // same floor on both sides: a plain thin line, drawn once
        Step,  // a one-cube step that can be walked: dashed, at each side's own floor
        Ledge, // no walking across here at this floor: a heavy line
    }

    /// One drawn hexagon edge: the cell it belongs to (and so its floor), which of its six edges, and the style.
    public readonly struct WalkEdge
    {
        public WalkCell Cell { get; }
        public int Index { get; }
        public HexEdge3 Edge { get; }
        public WalkEdgeStyle Style { get; }

        public WalkEdge(WalkCell cell, int index, HexEdge3 edge, WalkEdgeStyle style)
        {
            Cell = cell; Index = index; Edge = edge; Style = style;
        }
    }

    /// MOVEMENT, round 8, kept in the demo layer: LedgeRPG.Core is not touched. The one unit's cell, what it has
    /// spent, and how many steps it has taken.
    ///
    /// Round 12: what a planned move would do. Move: the path exists and this turn's movement pays for it. The rest are
    /// refusals, and a refusal changes nothing.
    public enum WalkPlanKind
    {
        Move,
        Here,
        NotACell,
        NoPath,
        TooFar,
        /// Round 19 (D7): an encounter is open; the walker is held and nothing was planned or changed.
        Held,
    }

    /// Round 12: a move planned from where the unit actually stands to a destination: the cheapest path over Walk
    /// links, each step priced as round 8 prices it (the terrain stepped onto, in tenths, so totals are exact and
    /// nothing is ever rounded), and whether the movement left this turn pays for the whole path.
    public sealed class WalkPlan
    {
        public WalkPlan(WalkCell from, WalkCell to, WalkPlanKind kind, IReadOnlyList<WalkCell> path, int costTenths, int remainingTenths, string reason)
        {
            From = from; To = to; Kind = kind; Path = path; CostTenths = costTenths; RemainingTenths = remainingTenths; Reason = reason;
        }

        public WalkCell From { get; }
        public WalkCell To { get; }
        public WalkPlanKind Kind { get; }
        /// From, every cell stepped onto, To; empty when there is no path.
        public IReadOnlyList<WalkCell> Path { get; }
        /// The path's total cost in tenths; -1 when there is no path.
        public int CostTenths { get; }
        /// The movement left this turn when the plan was made, in tenths.
        public int RemainingTenths { get; }
        public string Reason { get; }
        public bool CanMove => Kind == WalkPlanKind.Move;
        public int StepCount => Path.Count == 0 ? 0 : Path.Count - 1;

        /// Round 19 (D1): the typed refusal this plan stands for (null for a Move). TooFar refuses a whole-or-nothing move
        /// (TryMove); an order (Issue) accepts it and walks what this turn pays.
        public WalkRefusal Refusal => Kind == WalkPlanKind.Move ? null : new WalkRefusal(RefusalCodeOf(Kind), Reason, To.ToString());

        public static WalkRefusalCode RefusalCodeOf(WalkPlanKind kind)
        {
            switch (kind)
            {
                case WalkPlanKind.Here: return WalkRefusalCode.AlreadyThere;
                case WalkPlanKind.NotACell: return WalkRefusalCode.NotACell;
                case WalkPlanKind.NoPath: return WalkRefusalCode.NoPath;
                case WalkPlanKind.TooFar: return WalkRefusalCode.TooFar;
                case WalkPlanKind.Held: return WalkRefusalCode.Held;
                default: throw new ArgumentOutOfRangeException(nameof(kind), kind, "a Move is not a refusal");
            }
        }

        public override string ToString() =>
            CanMove ? $"{From} -> {To}: {StepCount} step{(StepCount == 1 ? "" : "s")}, cost {BrickTerrainCosts.Format(CostTenths)} of {BrickTerrainCosts.Format(RemainingTenths)} left"
                    : $"{From} -> {To}: {Reason}";
    }

    /// Round 21 adjudication (Codex's D-B blocker): a read-only, live view of a list of cells. It offers count, index and
    /// enumeration, and nothing else: no ICollection, IList or ICollection<T>. On .NET 10, ReadOnlyCollection<T>'s ICollection.SyncRoot
    /// hands back the wrapped List<T> itself; through it a caller cleared an order an open encounter had frozen. Used for the
    /// walker's kept route (BrickWalker.OrderPath) and for an encounter's frozen copy of it (EncounterResume.OrderPath).
    internal sealed class ReadOnlyCells : IReadOnlyList<WalkCell>
    {
        private readonly IList<WalkCell> _cells;
        internal ReadOnlyCells(IList<WalkCell> cells) { _cells = cells ?? throw new ArgumentNullException(nameof(cells)); }
        public int Count => _cells.Count;
        public WalkCell this[int index] => _cells[index];
        public IEnumerator<WalkCell> GetEnumerator() => _cells.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// The unit. A2 (HANDOFF...:294, :298-305) asks that a move be priced on the actual path walked, from the
    /// exact, unsnapped position, that nothing snap the unit anywhere, and that switching views move it zero metres
    /// and leave its allowance untouched. Round 12 (owner: "we're going to have to record the number of movements
    /// available in a given turn"; "we can move 8 in the lowest level scale"):
    ///   - a unit stands on whole cells; a move is priced along the cheapest walkable path from the cell it stands
    ///     on to the destination, each step at round 8's rate for the cell stepped onto (BrickWalkGrid.Classify);
    ///     the path follows the real 3D links, so walls, cliffs and floors are never cut through;
    ///   - one pool of movement per turn, kept in tenths (AllowanceTenths, provisional: 8 steps on open ground),
    ///     never rounded; a move is made whole or not at all, and only if the pool pays for its whole path;
    ///   - a refused move (no path, too far, already there) changes nothing: position, pool, turn, steps, moves;
    ///   - the pool is refreshed only by EndTurn, never by anything else; nothing here knows of views or scales.
    /// What it does not model: distance within a cell (a unit is always at a cell's centre), and per-metre pricing
    /// (A2's metre-based worked example is NOT adopted, HANDOFF...:307).
    ///
    /// Round 14 (owner: "if you click on a path that's three away, when you only have one turn of movement, it should move to the
    /// one by the end of this turn, and then the next turn it should move to the two, and then the next to the three, as long as
    /// you keep moving the turn forward"; "each turn represents a larger unit of time"):
    ///   - the walker works on any IWalkWorld (the board alone, or round 14's BrickWorld), and plans with PathTree: round 12's own
    ///     Dijkstra near the unit (the same paths on the board), A* for far destinations (same least cost and fewest steps);
    ///   - ORDERS: Issue commits the whole route to a destination, over budget or not; it walks at once as far as this turn's
    ///     movement pays, steps indivisible, and keeps the rest. Each AdvanceTurn (the player's explicit end of turn) refreshes the
    ///     movement and walks the next part. Nothing walks between advances; the route is never paid ahead; CancelOrder drops what
    ///     is left (nothing refunded, nothing spent); a new Issue replaces it from where the unit stands with what is left;
    ///   - TIME TIERS: the movement a turn gives is its tier's (BrickScaleLadder.TurnAllowanceTenths: tier 0 8.0, tier 1 16.0, tier
    ///     2 128.0), LATCHED when the turn starts (EndTurn / AdvanceTurn take the next turn's tier). Nothing else changes the tier or
    ///     the pool: a zoom is a view and never reaches the walker, so it can neither create nor take movement mid-turn.
    public sealed class BrickWalker
    {
        /// PROVISIONAL (the owner's example, round 12): the movement a turn gives, in tenths: 8 steps on open ground (time tier 0).
        public const int AllowanceTenths = 80;

        private readonly IWalkWorld _world;
        private PathTree _tree;
        /// Round 21 (D7 hardening): never reassigned, so OrderPath's read-only view of it stays the walker's own, live.
        private readonly List<WalkCell> _order = new List<WalkCell>();
        private readonly IReadOnlyList<WalkCell> _orderView;

        public BrickWalker(IWalkWorld world, WalkCell start)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            if (!world.IsCell(start)) throw new ArgumentException("the start must be a walkable cell", nameof(start));
            _orderView = new ReadOnlyCells(_order);
            Position = start;
            TurnTier = 0;
            TurnAllowanceTenths = AllowanceTenths;
            RemainingTenths = AllowanceTenths;
            Turn = 1;
        }

        public IWalkWorld World => _world;
        public WalkCell Position { get; private set; }
        /// Everything spent since the start, across turns.
        public int SpentTenths { get; private set; }
        /// Steps walked since the start (a move along a path of n steps adds n).
        public int Steps { get; private set; }
        /// Moves made since the start: one per accepted round-12 click, and (round 14) one per part of an order walked.
        public int Moves { get; private set; }
        public int Turn { get; private set; }
        /// Movement left this turn, in tenths.
        public int RemainingTenths { get; private set; }
        public string Spent => BrickTerrainCosts.Format(SpentTenths);
        /// Round 14: the time tier of the turn in progress, latched when it started (0 for turn 1).
        public int TurnTier { get; private set; }
        /// Round 14: the movement this turn started with (its tier's allowance).
        public int TurnAllowanceTenths { get; private set; }
        /// Round 14: the search behind the last plan (for the report).
        public PathTree Paths => _tree ?? (_tree = new PathTree(_world, Position));

        /// What stepping to a neighbouring cell would do, without doing it (round 8's single link).
        public WalkLink Preview(WalkCell target) => _world.Classify(Position, target);

        /// Round 19 (D1, D7): why the last mutating call (TryStep, TryMove, EndTurn, Issue, ContinueOrder, AdvanceTurn, WalkOn,
        /// ResumeOrder, CancelOrder) was refused; null when it did what it does. Typed and local to this demo. EndTurn reports
        /// here and returns it; CancelOrder keeps its bool for its callers and reports here.
        public WalkRefusal LastRefusal { get; private set; }

        /// Round 19 (D7): an encounter is open (the step gate holds the walker): every mutating call is refused before it
        /// touches anything, the gate included (no reentrancy), and the walker stays exactly as it was frozen.
        public bool IsHeld => StepGate != null && StepGate.HoldsWalker;

        private WalkRefusal Hold(string subject) => LastRefusal = new WalkRefusal(WalkRefusalCode.Held, StepGate.HoldNote, subject);

        private OrderStep HeldStep(string subject)
        {
            var held = Hold(subject);
            return new OrderStep(null, new[] { Position }, 0, false, false, held.Reason, held);
        }

        /// Round 8's single step, now paid from this turn's movement: commits a Walk link the pool pays for, or does
        /// nothing at all. Either way returns the link (a step the pool cannot pay for comes back Blocked).
        public WalkLink TryStep(WalkCell target)
        {
            if (IsHeld) return WalkLink.Blocked(Position, target, WalkRefusalCode.Held, Hold($"step to {target}").Reason);
            var link = _world.Classify(Position, target);
            if (!link.IsWalk) { LastRefusal = link.Refusal; return link; }
            if (link.CostTenths > RemainingTenths)
            {
                var poor = WalkLink.Blocked(Position, target, WalkRefusalCode.NotEnoughMovement,
                    $"not enough movement left: needs {BrickTerrainCosts.Format(link.CostTenths)}, {BrickTerrainCosts.Format(RemainingTenths)} left");
                LastRefusal = poor.Refusal;
                return poor;
            }
            _order.Clear();
            Commit(target, link.CostTenths, 1);
            LastRefusal = null;
            return link;
        }

        /// What moving to the destination would do, without doing it: the cheapest path from where the unit stands,
        /// its exact cost, and whether this turn's movement pays for it.
        public WalkPlan Plan(WalkCell destination)
        {
            var empty = Array.Empty<WalkCell>();
            if (!_world.IsCell(destination)) return new WalkPlan(Position, destination, WalkPlanKind.NotACell, empty, -1, RemainingTenths, "not a walkable cell");
            if (destination == Position) return new WalkPlan(Position, destination, WalkPlanKind.Here, new[] { Position }, 0, RemainingTenths, "already there");
            var (path, cost, _, reason) = Paths.Find(destination);
            if (path == null) return new WalkPlan(Position, destination, WalkPlanKind.NoPath, empty, -1, RemainingTenths, reason);
            if (cost > RemainingTenths)
                return new WalkPlan(Position, destination, WalkPlanKind.TooFar, path, cost, RemainingTenths,
                    $"too far: needs {BrickTerrainCosts.Format(cost)}, {BrickTerrainCosts.Format(RemainingTenths)} left");
            return new WalkPlan(Position, destination, WalkPlanKind.Move, path, cost, RemainingTenths, "");
        }

        /// Round 12: makes the planned move whole, or does nothing at all. Either way returns the plan.
        public WalkPlan TryMove(WalkCell destination)
        {
            if (IsHeld)
                return new WalkPlan(Position, destination, WalkPlanKind.Held, Array.Empty<WalkCell>(), -1, RemainingTenths, Hold($"move to {destination}").Reason);
            var plan = Plan(destination);
            if (plan.CanMove)
            {
                _order.Clear();
                Commit(destination, plan.CostTenths, plan.StepCount);
            }
            LastRefusal = plan.Refusal;
            return plan;
        }

        /// Round 12: the only refresh: a new turn, with the turn's whole movement again, at the same time tier. The unit stays.
        /// Round 19 (D7): refused while held (returns the refusal; null when the turn started).
        public WalkRefusal EndTurn() => EndTurn(TurnTier);

        /// Round 14: a new turn at a tier, latched for that whole turn: its allowance is the movement it gives. The unit stays.
        public WalkRefusal EndTurn(int nextTier)
        {
            if (IsHeld) return Hold("end of turn");
            Turn++;
            TurnTier = nextTier;
            TurnAllowanceTenths = BrickScaleLadder.TurnAllowanceTenths(nextTier);
            RemainingTenths = TurnAllowanceTenths;
            LastRefusal = null;
            return null;
        }

        // ------------------------------------------------------------------ round 14: orders

        /// The rest of the committed route, from where the unit stands to its destination (empty when there is none). Round 21 (D7
        /// hardening, round 19 review): a read-only view of the walker's own route, live as the walker moves it on. Round 21
        /// adjudication: a ReadOnlyCells, so no interface leads back to the List (not even ICollection.SyncRoot). A caller cannot change
        /// the route behind the walker, including while an open encounter holds it.
        public IReadOnlyList<WalkCell> OrderPath => _orderView;
        public bool HasOrder => _order.Count >= 2;
        public WalkCell? OrderDestination => HasOrder ? _order[_order.Count - 1] : (WalkCell?)null;
        public int OrdersIssued { get; private set; }
        public int OrdersArrived { get; private set; }
        public int OrdersCancelled { get; private set; }

        /// Commits the whole route to a destination (round 14: an over-budget route too) and walks this turn's part now. A
        /// destination with no path (or the unit's own cell, or not a cell) is refused and changes nothing, an order included.
        public OrderStep Issue(WalkCell destination)
        {
            if (IsHeld)
            {
                var held = Hold($"order to {destination}");
                return new OrderStep(new WalkPlan(Position, destination, WalkPlanKind.Held, Array.Empty<WalkCell>(), -1, RemainingTenths, held.Reason),
                                     new[] { Position }, 0, false, false, held.Reason, held);
            }
            var plan = Plan(destination);
            if (plan.Kind != WalkPlanKind.Move && plan.Kind != WalkPlanKind.TooFar)
            {
                LastRefusal = plan.Refusal;
                return new OrderStep(plan, new[] { Position }, 0, false, false, plan.Reason, plan.Refusal);
            }
            _order.Clear();
            _order.AddRange(plan.Path);
            OrdersIssued++;
            var walked = ContinueOrder();
            return new OrderStep(plan, walked.Walked, walked.SpentTenths, walked.Arrived, true, walked.Note);
        }

        /// Round 18: what else can end an order's walk (the encounter slice's director, BrickEncounters); null: only the turn's
        /// movement and the route's end do. Asked once per step this order commits, never by a preview.
        public IWalkStepGate StepGate
        {
            get => _stepGate;
            set
            {
                // Round 19 (D7): swapping out a gate that holds the walker would be a way round the hold.
                if (_stepGate != null && _stepGate.HoldsWalker && !ReferenceEquals(value, _stepGate))
                    throw new InvalidOperationException("the walker is held (an encounter is open): its step gate cannot be swapped");
                _stepGate = value;
            }
        }
        private IWalkStepGate _stepGate;

        /// Walks the committed route as far as this turn's movement pays: step by step, each at its real cost (the Walk link
        /// stepped over), a step indivisible; stops when the next step does not fit or the destination is reached. Round 18: or
        /// when the step gate stops it after a step (that step is walked and paid; the rest of the route is kept).
        public OrderStep ContinueOrder()
        {
            if (IsHeld) return HeldStep("the order");
            if (!HasOrder)
            {
                LastRefusal = new WalkRefusal(WalkRefusalCode.NoOrder, "no order", "the order");
                return new OrderStep(null, new[] { Position }, 0, false, false, "no order", LastRefusal);
            }
            var costs = TurnForecast.StepCostsOf(_world, _order);
            int i = 0, spent = 0;
            bool gated = false;
            while (i < costs.Length && costs[i] <= RemainingTenths - spent)
            {
                spent += costs[i];
                i++;
                if (StepGate != null && StepGate.StopsAfterStepOnto(_order[i])) { gated = true; break; }
            }
            var walked = _order.GetRange(0, i + 1);
            if (i > 0) Commit(_order[i], spent, i);
            bool arrived = i == costs.Length;
            if (arrived)
            {
                _order.Clear();
                OrdersArrived++;
            }
            else _order.RemoveRange(0, i);
            string note = arrived ? (gated ? $"arrived; {StepGate.StopNote}" : "arrived")
                        : gated ? $"stopped: {StepGate.StopNote}"
                        : i == 0 ? $"waits: the next step costs {BrickTerrainCosts.Format(costs[0])}, {BrickTerrainCosts.Format(RemainingTenths)} left"
                                 : $"stopped: the next step costs {BrickTerrainCosts.Format(costs[i])}, {BrickTerrainCosts.Format(RemainingTenths)} left";
            LastRefusal = null;
            return new OrderStep(null, walked, spent, arrived, true, note);
        }

        /// The player's explicit end of turn: a new turn at the latched tier, then the next part of the order, if any. The turn
        /// always starts (unless held); with no order the returned step reports NoOrder for the order's part.
        public OrderStep AdvanceTurn(int nextTier)
        {
            if (IsHeld) return HeldStep("end of turn");
            EndTurn(nextTier);
            return ContinueOrder();
        }

        /// Round 18 review: whether the order's next step can be paid from this turn's movement now. Never true after a plain
        /// ContinueOrder (it walks as far as the turn pays); true when the step gate stopped the order mid-turn (an encounter)
        /// with movement left that still pays the next step.
        public bool NextStepPayable =>
            HasOrder && TurnForecast.StepCostsOf(_world, _order.GetRange(0, 2))[0] <= RemainingTenths;

        /// Round 18 review, round 19: live mode's own move-on. What is left of this turn's movement pays first: an order the step
        /// gate stopped mid-turn walks on in the same turn (ResumeOrder). Only when the next step does not fit, or there is no
        /// order, does a new turn start (AdvanceTurn). Without a gate stop this is exactly AdvanceTurn, because after any other
        /// commit the next step never fits. NOT the player's end-of-turn key: that is AdvanceTurn, always a new turn (round 19).
        public OrderStep WalkOn(int nextTier)
        {
            if (IsHeld) return HeldStep("move on");
            return NextStepPayable ? ContinueOrder() : AdvanceTurn(nextTier);
        }

        /// Round 19: resume, not end the turn. Walks the kept route on in THIS turn with the movement left (an order the step gate
        /// stopped mid-turn). Refused, changing nothing, when there is no order or its next step does not fit this turn (that
        /// needs a new turn: AdvanceTurn). With the encounter slice on, call BrickEncounters.ResumeOrder(MoveMode) instead (round
        /// 20): a direct call here bypasses the director, which then cannot raise a contact this walk stops at.
        public OrderStep ResumeOrder()
        {
            if (IsHeld) return HeldStep("resume");
            if (!HasOrder)
            {
                LastRefusal = new WalkRefusal(WalkRefusalCode.NoOrder, "no order to resume", "the order");
                return new OrderStep(null, new[] { Position }, 0, false, false, LastRefusal.Reason, LastRefusal);
            }
            if (!NextStepPayable)
            {
                int next = TurnForecast.StepCostsOf(_world, _order.GetRange(0, 2))[0];
                LastRefusal = new WalkRefusal(WalkRefusalCode.NeedsNewTurn,
                    $"the next step costs {BrickTerrainCosts.Format(next)}, {BrickTerrainCosts.Format(RemainingTenths)} left: it needs a new turn", "the order");
                return new OrderStep(null, new[] { Position }, 0, false, false, LastRefusal.Reason, LastRefusal);
            }
            return ContinueOrder();
        }

        /// Drops what is left of the order. Nothing is refunded and nothing is spent; the unit stays.
        public bool CancelOrder()
        {
            if (IsHeld) { Hold("cancel"); return false; }
            if (!HasOrder)
            {
                LastRefusal = new WalkRefusal(WalkRefusalCode.NoOrder, "no order to cancel", "the order");
                return false;
            }
            _order.Clear();
            OrdersCancelled++;
            LastRefusal = null;
            return true;
        }

        private void Commit(WalkCell destination, int costTenths, int steps)
        {
            Position = destination;
            SpentTenths += costTenths;
            RemainingTenths -= costTenths;
            Steps += steps;
            Moves++;
            _tree = null;
        }
    }

    /// Round 18: what can end an order's walk where it is (the encounter slice: meeting another actor). Asked once for each step
    /// an order commits (ContinueOrder, so Issue and AdvanceTurn), in order, with the cell the step ends on; true ends that part
    /// of the order there: the step is walked and paid, the rest of the route is kept. Previews (Preview, Plan, TurnForecast)
    /// never ask it. TryStep and TryMove, the earlier single commits the demo no longer calls, do not ask it either.
    public interface IWalkStepGate
    {
        bool StopsAfterStepOnto(WalkCell cell);
        /// Why the last stop was made, for the order's note.
        string StopNote { get; }
        /// Round 19 (D7): true while the walker must not change at all (an encounter is open). Every mutating walker call is then
        /// refused with WalkRefusalCode.Held before it touches anything, this gate included.
        bool HoldsWalker { get; }
        /// Why the walker is held, for the refusal.
        string HoldNote { get; }
    }

    /// Round 19 (D1): which rule refused a walk command. Local to this demo (the RPG lane's own callers: the HUD, the encounter
    /// director, tests); not a shared cross-lane contract.
    public enum WalkRefusalCode
    {
        StartNotACell,
        NotACell,
        AlreadyThere,
        SameColumn,
        NotAdjacent,
        StepTooHigh,
        StepTooLow,
        NoHeadroom,
        NotEnoughMovement,
        NoPath,
        TooFar,
        NoOrder,
        /// ResumeOrder: the next step does not fit this turn; it needs a new turn.
        NeedsNewTurn,
        /// An encounter is open: the walker is held (D7).
        Held,
    }

    /// Round 19 (D1): a refused walk command, typed: the rule (Code), the words the HUD shows (Reason) and what it was about.
    public sealed class WalkRefusal
    {
        public WalkRefusal(WalkRefusalCode code, string reason, string subject)
        {
            Code = code;
            // Never empty: a caller that gave no words still gets the rule's name (the .NET tests pin that every path gives words).
            Reason = string.IsNullOrWhiteSpace(reason) ? code.ToString() : reason;
            Subject = subject ?? "";
        }

        public WalkRefusalCode Code { get; }
        public string Reason { get; }
        public string Subject { get; }
        public override string ToString() => $"{Code}: {Reason} ({Subject})";
    }

    /// Round 19 (owner: "make enter the enter key, leave space for a potential jump"): the brick demo's end-turn key in ONE place.
    /// A baseline experiment the owner expects to iterate on, so both choices are one switch each, here (no rebinding menu or
    /// settings):
    ///  - EnterEndsTurn: true = Enter (and the keypad's Enter) ends the turn and Space is reserved and inert (nothing reads it);
    ///    false = Space ends the turn again, as through round 18. The Unity input reads BrickChunkBootstrap.EndTurnKeys /
    ///    ReservedKeys, derived from it; every HUD line names the key with EndTurnKey.
    ///  - EndTurnSpendsMovementLeft (round 18's D10 feel): false = the end-turn key always ends the turn (AdvanceTurn): movement
    ///    an encounter left in the turn is not spent first (resume with it by clicking the destination again); true = the key
    ///    walks the kept route on with that movement first and starts a new turn only when the next step does not fit (WalkOn),
    ///    as in round 18. Live mode's own move-on is WalkOn either way.
    public static class BrickControls
    {
        public static readonly bool EnterEndsTurn = true;
        public static readonly bool EndTurnSpendsMovementLeft = false;
        /// The end-turn key's name in the HUD and help.
        public static readonly string EndTurnKey = EnterEndsTurn ? "Enter" : "Space";
        /// Reserved and inert in this demo (nothing reads it): kept free for a later jump or similar action. Empty when none.
        public static readonly string ReservedKey = EnterEndsTurn ? "Space" : "";
        /// Round 21: the resume key's name in the HUD and help (BrickChunkBootstrap.ResumeKeys holds the key itself). It is read only
        /// with the resume route (BrickSliceActors.ResumeRouteArg). It resumes the kept order through the encounter director
        /// (BrickEncounters.ResumeOrder): this turn's movement left; never a new turn, never a new order. It is neither the end-turn key
        /// nor the reserved key.
        public static readonly string ResumeKey = "G";
    }

    /// Round 14: what one part of an order did: the cells walked (from where the unit stood to where it stands, inclusive; one
    /// cell when it did not move), what that part spent, and whether it arrived.
    public sealed class OrderStep
    {
        public OrderStep(WalkPlan plan, IReadOnlyList<WalkCell> walked, int spentTenths, bool arrived, bool accepted, string note,
                         WalkRefusal refusal = null)
        {
            Plan = plan; Walked = walked; SpentTenths = spentTenths; Arrived = arrived; Accepted = accepted; Note = note; Refusal = refusal;
        }

        /// Round 19 (D1): why it was refused, typed (null when accepted).
        public WalkRefusal Refusal { get; }

        /// The plan an Issue made (null for a continuation).
        public WalkPlan Plan { get; }
        public IReadOnlyList<WalkCell> Walked { get; }
        public int StepsWalked => Walked.Count - 1;
        public int SpentTenths { get; }
        public bool Arrived { get; }
        /// False when an Issue was refused (no path, not a cell, already there): nothing changed.
        public bool Accepted { get; }
        public string Note { get; }
        public override string ToString() => $"{StepsWalked} steps, {BrickTerrainCosts.Format(SpentTenths)} spent, {Note}";
    }

    /// Round 13: one turn of a forecast: where the unit would stand when that turn's movement runs out (or where it
    /// arrives), as an index into the planned path, and what that turn spends.
    public readonly struct TurnStop
    {
        public TurnStop(int turn, int pathIndex, WalkCell cell, int spentTenths, int leftTenths, int budgetTenths)
        {
            Turn = turn; PathIndex = pathIndex; Cell = cell; SpentTenths = spentTenths; LeftTenths = leftTenths; BudgetTenths = budgetTenths;
        }

        /// 1 is the current turn, 2 the next, and so on.
        public int Turn { get; }
        /// Index into the path: 0 is where the unit stands now (a turn that cannot pay for the first step ends there).
        public int PathIndex { get; }
        public WalkCell Cell { get; }
        /// Spent in this turn, in tenths.
        public int SpentTenths { get; }
        /// Left of this turn's budget when it ends, in tenths.
        public int LeftTenths { get; }
        /// What this turn had to spend: the movement actually left for turn 1, a whole turn's allowance after that.
        public int BudgetTenths { get; }
        public override string ToString() =>
            $"turn {Turn}: {Cell} (path index {PathIndex}), spent {BrickTerrainCosts.Format(SpentTenths)} of {BrickTerrainCosts.Format(BudgetTenths)}";
    }

    /// Round 13 (owner: "the line shows the number of turns it would take to make a certain movement ... when it hits
    /// the end of that path, you can put a 1. And then anything beyond that shows a red path with like a 2 following it.
    /// or once you hit the end of the two a three like is standard in 4x games"). A PLANNING overlay only: it spends
    /// nothing, queues nothing and changes no rule; a click still makes a move whole this turn or refuses it.
    ///
    /// The forecast walks the planned path step by step, each step at its real cost (the Walk link's cost: the terrain
    /// stepped onto). A step is indivisible: turn 1 takes steps while the movement actually left this turn pays for the
    /// next one; when the next step does not fit, turn 1 ends where the unit then stands (where it stands now, if it
    /// cannot pay for the first step) and the next turn starts with a whole turn's allowance. An exact fit is taken.
    /// So the stops come from the path's own costs; ceil(total / allowance) is never used: with uneven steps it puts a
    /// stop on the wrong cell, or counts the wrong number of turns.
    ///
    /// No forecast, said plainly, when there is no path, or when one step costs more than a whole turn's allowance (it
    /// could never be taken; this board's dearest step is rubble 2.0 against 8.0, so that needs a test allowance).
    public sealed class TurnForecast
    {
        private TurnForecast(IReadOnlyList<TurnStop> stops, IReadOnlyList<int> stepCosts, string noForecast)
        {
            Stops = stops; StepCosts = stepCosts; NoForecastReason = noForecast;
        }

        /// One stop per turn, in order; the last is the destination. Empty when there is no forecast.
        public IReadOnlyList<TurnStop> Stops { get; }
        /// The cost of each step of the path, in tenths (StepCosts[i] is the step from Path[i] to Path[i + 1]).
        public IReadOnlyList<int> StepCosts { get; }
        /// Why there is no forecast, or empty when there is one.
        public string NoForecastReason { get; }
        public bool HasForecast => NoForecastReason.Length == 0;
        /// How many turns the path takes (the last stop's turn); 0 when there is no forecast.
        public int Turns => Stops.Count == 0 ? 0 : Stops[Stops.Count - 1].Turn;

        public static TurnForecast None(string reason) => new TurnForecast(Array.Empty<TurnStop>(), Array.Empty<int>(), reason);

        /// The forecast for a plan: its path, from the movement left when it was made, each later turn from a whole
        /// allowance. Here, NotACell and NoPath plans have none.
        public static TurnForecast For(IWalkWorld grid, WalkPlan plan, int allowanceTenths)
        {
            if (plan == null) return None("no plan");
            if (plan.Kind != WalkPlanKind.Move && plan.Kind != WalkPlanKind.TooFar) return None(plan.Reason);
            return Split(plan.Path, StepCostsOf(grid, plan.Path), plan.RemainingTenths, allowanceTenths);
        }

        /// Each step's real cost: the Walk link between consecutive cells of the path (the terrain stepped onto).
        public static int[] StepCostsOf(IWalkWorld grid, IReadOnlyList<WalkCell> path)
        {
            var costs = new int[Math.Max(0, path.Count - 1)];
            for (int i = 0; i + 1 < path.Count; i++)
            {
                int cost = -1;
                foreach (var link in grid.WalkLinksFrom(path[i]))
                    if (link.To == path[i + 1]) { cost = link.CostTenths; break; }
                if (cost < 0) throw new ArgumentException($"{path[i]} -> {path[i + 1]} is not a Walk link");
                costs[i] = cost;
            }
            return costs;
        }

        /// The split itself, on the path's own step costs. remainingTenths: what turn 1 can spend; allowanceTenths: what
        /// every later turn can spend.
        public static TurnForecast Split(IReadOnlyList<WalkCell> path, IReadOnlyList<int> stepCosts, int remainingTenths, int allowanceTenths)
        {
            if (allowanceTenths <= 0) throw new ArgumentOutOfRangeException(nameof(allowanceTenths), "a turn's allowance must be positive"); // review, AGY
            if (path.Count < 2) return None("already there");
            if (stepCosts.Count != path.Count - 1) throw new ArgumentException("one cost per step");
            for (int i = 0; i < stepCosts.Count; i++)
                if (stepCosts[i] > allowanceTenths)
                    return new TurnForecast(Array.Empty<TurnStop>(), stepCosts,
                        $"no forecast: the step {path[i]} -> {path[i + 1]} costs {BrickTerrainCosts.Format(stepCosts[i])}, more than a whole turn's {BrickTerrainCosts.Format(allowanceTenths)}");
            var stops = new List<TurnStop>();
            int turn = 1, budget = remainingTenths, left = remainingTenths, spent = 0;
            for (int i = 0; i < stepCosts.Count; i++)
            {
                if (stepCosts[i] > left)
                {
                    stops.Add(new TurnStop(turn, i, path[i], spent, left, budget));
                    turn++;
                    budget = left = allowanceTenths;
                    spent = 0;
                }
                left -= stepCosts[i];
                spent += stepCosts[i];
            }
            stops.Add(new TurnStop(turn, path.Count - 1, path[path.Count - 1], spent, left, budget));
            return new TurnForecast(stops, stepCosts, "");
        }

        public override string ToString() => HasForecast ? string.Join("; ", Stops) : NoForecastReason;
    }

    /// Round 12: movement in a scale's own units (owner: "we can move 8 in the lowest level scale ... When we move to a
    /// higher scale, we can then move 4 ... at the top scale ... two hexes"). One move at a scale is one hex of that
    /// scale on open ground: 2^L fine steps. Shown exactly: tenths / (10 x 2^L) has at most three decimals, so the
    /// figure is never rounded.
    public static class BrickMovementUnits
    {
        public static int FineStepsPerMove(BrickScale scale) => 1 << (int)scale;

        public static string Format(int tenths, BrickScale scale) =>
            (tenths / (10m * FineStepsPerMove(scale))).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        public static string Noun(BrickScale scale) =>
            scale == BrickScale.Fine ? "steps" : scale == BrickScale.Parent ? "parent moves" : "grandparent moves";
    }

    /// PICKING, round 8: the pointer's ray is cast against the real cubes, never a plane, skipping cubes hidden by
    /// the cutaway. Only a top face is a place: a ray that first meets a wall side, a cliff face or an overhang's
    /// underside picks nothing. On a top face at floor h the cell is the hexagon containing the hit point at that
    /// floor (round 7's rule B: the outline that contains the pointer); if that hexagon has no cell at h (near a
    /// change of floor), the cell of the column the hit cube belongs to, at h; otherwise nothing.
    ///
    /// A2, binding: the cutaway is a view. It decides only what the ray can see; cells and links are the same
    /// with it on or off, and changing it costs nothing (it never touches a BrickWalker).
    public static class BrickWalkPicking
    {
        /// The cutaway value that hides nothing.
        public const int NoCut = int.MaxValue;

        public static WalkCell? Pick(BrickWalkGrid grid, double ox, double oy, double oz, double dx, double dy, double dz,
                                     int hideFromLayer, out BrickRayHit hit, out bool hitSomething)
        {
            hitSomething = grid.Terrain.Raycast(ox, oy, oz, dx, dy, dz, hideFromLayer, out hit);
            if (!hitSomething || !hit.IsTopFace) return null;
            int floor = hit.Cube.Y + 1;
            var outline = new WalkCell(BrickHexGrid.Pick(hit.PointX, hit.PointZ), floor);
            if (grid.IsCell(outline)) return outline;
            var own = new WalkCell(BrickChunkLayout.ChunkOf(hit.Cube.Cell), floor);
            if (grid.IsCell(own)) return own;
            return null;
        }

        /// Whether a cell can be seen and picked with the cutaway at hideFromLayer: its floor cubes are shown.
        public static bool IsShown(WalkCell cell, int hideFromLayer) => cell.Floor - 1 < hideFromLayer;
    }

    /// Round 15 (owner, Amendment 2: "we can have turn-based mode as we have now, or we can have a live-action mode where the
    /// character can move smoothly along the path we've designated for them, without waiting for us to advance the turn"): how
    /// a committed order moves on. TURN-BASED (the default, rounds 12-14): an order walks this turn's part and waits for the
    /// player's end of turn (round 19: Enter, BrickControls.EndTurnKey). LIVE: when the unit has stopped with an order left, the
    /// next turn starts at once, exactly the AdvanceTurn the end-turn key makes, so the route is walked on through its turn stops
    /// without waiting. Nothing else differs: the same
    /// plan, costs, tiers, order, cancel and arrival. Switching the mode changes nothing by itself: no step, no turn, no movement.
    public enum MoveMode { TurnBased, Live }

    /// Round 15: when live mode starts the next turn (pure, so .NET tests it; the demo calls it every frame).
    public static class BrickLive
    {
        /// Live mode starts the next turn now when an order is left, the unit is not drawn walking (so each leg is seen walked),
        /// and the last turn it started itself did not stall. Turn-based mode never does.
        public static bool ShouldAdvance(MoveMode mode, bool hasOrder, bool walking, bool stalled) =>
            mode == MoveMode.Live && hasOrder && !walking && !stalled;

        /// A turn live mode started stalled when it walked nothing and the order is still there (a step no whole turn pays for):
        /// live mode then waits for the player (the end-turn key, a new order, a cancel or a mode switch), as turn-based mode would, instead
        /// of passing turn after turn.
        public static bool Stalled(OrderStep step, bool hasOrder) => hasOrder && (step == null || step.StepsWalked == 0);

        /// The other mode (the L key).
        public static MoveMode Toggle(MoveMode mode) => mode == MoveMode.Live ? MoveMode.TurnBased : MoveMode.Live;

        /// The mode in words, for the HUD.
        public static string Describe(MoveMode mode) => mode == MoveMode.Live
            ? $"MODE: live: an order walks on through its turn stops; each stop starts the next turn by itself (as {BrickControls.EndTurnKey}). L: turn-based."
            : $"MODE: turn-based: an order walks this turn's part, then waits for {BrickControls.EndTurnKey}. L: live.";
    }
}
