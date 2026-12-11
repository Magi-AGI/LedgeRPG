using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 10, amendment 1, owner: "the geometry of the terrain might look the same, but it should be re-rendered using
    /// kind of a new set of cubes or blocks that compose the new larger chunks ... we try to keep the terrain geometry as
    /// close as we can as we reduce complexity and simplify things as we go to higher scales."
    ///
    /// The terrain of a coarse scale, redrawn in that scale's own blocks, each block a whole volume slot, solid or air:
    ///   Parent       chunk-sized blocks, one per chunk slot (2 x 2 x 2 cubes).
    ///   Grandparent  super-chunk-sized blocks, one per super-chunk slot (4 x 4 x 4 cubes), drawn as its two staggered
    ///                halves (BrickScales: a super-chunk's upper chunk row sits one cube right of the lower).
    /// Derived from the fine cubes, which stay the authority; never the other way round. My rules, not inherited:
    ///   Parent, per chunk column, from the fine cubes: the column's solid runs (a layer counts as solid where at least
    ///     two of its four cubes are) keep their order, and every boundary between runs moves UP to the next whole
    ///     block (an even layer), never closing a run: every solid run and every air gap keeps at least one block. So the
    ///     sunken road, the tunnel and the deck all survive; a floor at an odd height shows one cube higher.
    ///   Grandparent, a mip of the Parent blocks: a super-chunk slot is solid when at least four of its eight chunk slots
    ///     are. A one-cube deck over a two-cube tunnel is finer than a 4-cube block: at this scale the block layer shows
    ///     them as one solid block, and the surfaces (BrickScaleLevel) keep them apart.
    /// A block's kind (its colour) is the kind of the highest solid fine cube under its top (Parent), or of its highest
    /// solid child (Grandparent).
    public sealed class BrickScaleBlocks
    {
        private readonly Dictionary<BrickSlot, BrickTerrainKind> _solid = new Dictionary<BrickSlot, BrickTerrainKind>();
        private readonly List<ScaleBlock> _blocks = new List<ScaleBlock>();
        private readonly HashSet<BrickChunk> _board;

        private BrickScaleBlocks(BrickScale scale, IEnumerable<BrickChunk> board)
        {
            _board = new HashSet<BrickChunk>(board);
            Scale = scale;
            BlockLevel = BrickScales.BlockLevelOf(scale);
            BlockSize = BrickScales.SlotSize(BlockLevel);
        }

        public BrickScale Scale { get; }
        /// 1 (chunk slots) for Parent, 2 (super-chunk slots) for Grandparent.
        public int BlockLevel { get; }
        /// Block edge in cubes: 2 or 4.
        public int BlockSize { get; }
        /// The solid blocks, by tier, then row, then column.
        public IReadOnlyList<ScaleBlock> Blocks => _blocks;
        public bool IsSolid(BrickSlot slot) => _solid.ContainsKey(slot);

        /// The block slot of this scale that owns a cube.
        public BrickSlot SlotOfCube(int x, int y, int z)
        {
            var slot = new BrickSlot(0, x, z, y);
            while (slot.Level < BlockLevel) slot = BrickScales.ParentOf(slot);
            return slot;
        }

        public int BottomOf(BrickSlot slot) => slot.Tier * BlockSize;
        public int TopOf(BrickSlot slot) => (slot.Tier + 1) * BlockSize;

        /// VIEW: a block is drawn when it is solid and starts below the cutaway; one that reaches above the cut is drawn
        /// sliced at the cut (DrawnTop), so what lies under the cut inside a coarse block shows on the slice.
        /// BrickWalkPicking.NoCut draws every solid block whole.
        public bool IsDrawn(BrickSlot slot, int cut) => _solid.ContainsKey(slot) && BottomOf(slot) < cut;

        /// Where a drawn block's top is under the cutaway: its own top, or the cut where it slices the block.
        public int DrawnTop(BrickSlot slot, int cut) => Math.Min(TopOf(slot), cut);

        public BrickTerrainKind KindOf(BrickSlot slot) => _solid[slot];

        /// Whether a cube's place is covered by a drawn block. A block of a cell cut by the board's edge is drawn only
        /// over the board, so a place off the board is never covered.
        public bool IsDrawnCube(int x, int y, int z, int cut) =>
            y < cut && _board.Contains(BrickChunkLayout.ChunkOf(new BrickCell(x, z))) && IsDrawn(SlotOfCube(x, y, z), cut);

        /// The highest layer any block reaches (exclusive): the top of the grid a ray against the blocks crosses.
        public int MaxTop { get; private set; }

        /// The drawn block a fine walkable cell shows on at this scale: the top block of the drawn run that holds the
        /// cell's floor cube, if any (null when that block is not drawn, or the cut hides the cell's floor).
        public BrickSlot? VisibleBlockOf(WalkCell cell, int cut)
        {
            if (cell.Floor - 1 >= cut) return null; // the cell's own floor is above the cut: not drawn at all
            var origin = BrickChunkLayout.OriginOf(cell.Column);
            var slot = SlotOfCube(origin.X, cell.Floor - 1, origin.Z);
            if (!IsDrawn(slot, cut)) return null;
            while (true)
            {
                var above = new BrickSlot(slot.Level, slot.Column, slot.Row, slot.Tier + 1);
                if (!IsDrawn(above, cut)) return slot;
                slot = above;
            }
        }

        /// PRESENTATION: where each walkable cell is drawn at this scale. A cell whose floor cube lies in a drawn block
        /// shows on top of that block's drawn run (up to one block above its floor, or on the slice where the cutaway
        /// slices the run); otherwise at its own floor. Within a column the heights then strictly increase with the floors, so two floors of one column are
        /// never drawn at one height (no collapse). At the Fine scale (no blocks) every cell is drawn at its floor.
        public static Dictionary<WalkCell, double> DisplayHeights(BrickWalkGrid grid, BrickScaleBlocks blocks, int cut)
        {
            var heights = new Dictionary<WalkCell, double>();
            foreach (var column in grid.Columns)
            {
                double previous = double.NegativeInfinity;
                foreach (var cell in grid.CellsIn(column))
                {
                    double h = cell.Floor;
                    if (blocks != null)
                    {
                        var top = blocks.VisibleBlockOf(cell, cut);
                        if (top.HasValue) h = blocks.DrawnTop(top.Value, cut);
                    }
                    if (h <= previous) h = previous + 1;
                    heights[cell] = h;
                    previous = h;
                }
            }
            return heights;
        }

        /// PICKING at a coarse scale (round 10, after review: Codex's blocker, which Gemini's parallax note corroborates).
        /// The pointer's ray is cast against what this scale DRAWS, never against the fine cubes: the scale's blocks
        /// (sliced at the cut, only over the board) and, for each shown floor drawn with no block under it (the deck at
        /// the grandparent scale), a plate at its display height over its chunk column. Pre-review the ray met the fine
        /// cubes, which can lie up to a cube below the drawn blocks: at Scale1 a ray over the drawn deck (top 6) passed
        /// above the fine deck (top 5) and landed on the road behind it, another floor in another parent.
        /// As at Scale0 only a top face is a place: a wall or an underside picks nothing. The cell is the shown walkable
        /// cell drawn at that height there: in the fine hexagon under the point first (round 8's rule: the hexagon you
        /// see is the one you pick), else in the chunk column the face belongs to. The fine walking rules are untouched;
        /// this only decides which fine cell the pointer means. hitSomething: the ray met anything drawn (p = where).
        public WalkCell? PickDisplayed(BrickWalkGrid grid, IReadOnlyDictionary<WalkCell, double> heights, int cut,
                                       double ox, double oy, double oz, double dx, double dy, double dz,
                                       out double px, out double py, out double pz, out bool hitSomething)
        {
            var terrain = grid.Terrain;
            int[] lo = { terrain.MinX, 0, terrain.MinZ };
            int[] hi = { terrain.MaxX + 1, Math.Max(MaxTop, terrain.MaxY + 1), terrain.MaxZ + 1 };
            bool onBlock = BrickTerrain.RaycastGrid(ox, oy, oz, dx, dy, dz, lo, hi, (x, y, z) => IsDrawnCube(x, y, z, cut), out var hit);
            double tBlock = onBlock ? hit.T : double.PositiveInfinity;

            // Floors drawn with no block under them: a plate each, met from above, over the cell's own chunk column.
            WalkCell? plate = null;
            double tPlate = double.PositiveInfinity;
            if (dy < -1e-12)
                foreach (var cell in grid.Cells)
                {
                    if (!BrickWalkPicking.IsShown(cell, cut) || VisibleBlockOf(cell, cut).HasValue) continue;
                    double t = (heights[cell] - oy) / dy;
                    if (t <= 0 || t >= tPlate) continue;
                    var origin = BrickChunkLayout.OriginOf(cell.Column);
                    double x = ox + dx * t, z = oz + dz * t;
                    if (x < origin.X || x > origin.X + 2 || z < origin.Z || z > origin.Z + 2) continue;
                    tPlate = t;
                    plate = cell;
                }
            if (plate.HasValue && tPlate < tBlock)
            {
                hitSomething = true;
                px = ox + dx * tPlate; py = oy + dy * tPlate; pz = oz + dz * tPlate;
                return plate;
            }
            hitSomething = onBlock;
            px = hit.PointX; py = hit.PointY; pz = hit.PointZ;
            if (!onBlock || !hit.IsTopFace) return null;
            double top = hit.Cube.Y + 1;
            return DrawnAt(grid, heights, cut, BrickHexGrid.Pick(hit.PointX, hit.PointZ), top)
                ?? DrawnAt(grid, heights, cut, BrickChunkLayout.ChunkOf(hit.Cube.Cell), top);
        }

        /// The shown walkable cell of a column drawn at this height, if any (heights strictly rise within a column, so
        /// there is at most one).
        private static WalkCell? DrawnAt(BrickWalkGrid grid, IReadOnlyDictionary<WalkCell, double> heights, int cut, BrickChunk column, double height)
        {
            if (!grid.IsColumn(column)) return null;
            foreach (var cell in grid.CellsIn(column))
                if (BrickWalkPicking.IsShown(cell, cut) && Math.Abs(heights[cell] - height) < 1e-9) return cell;
            return null;
        }

        /// The blocks of a coarse scale for a board. Fine has none (the cubes themselves are drawn).
        public static BrickScaleBlocks Build(BrickTerrain terrain, IReadOnlyList<BrickChunk> columns, BrickScale scale)
        {
            if (scale == BrickScale.Fine) throw new ArgumentOutOfRangeException(nameof(scale), scale, "the fine scale draws the cubes");
            var parent = BuildParent(terrain, columns);
            return scale == BrickScale.Parent ? parent : BuildGrandparent(parent);
        }

        private static BrickScaleBlocks BuildParent(BrickTerrain terrain, IReadOnlyList<BrickChunk> columns)
        {
            var result = new BrickScaleBlocks(BrickScale.Parent, columns);
            int layers = terrain.MaxY + 1;
            foreach (var column in columns)
            {
                var cells = BrickChunkLayout.CellsOf(column);
                var solid = new bool[layers];
                for (int y = 0; y < layers; y++)
                {
                    int n = 0;
                    foreach (var cell in cells) if (terrain.IsSolid(cell.X, y, cell.Z)) n++;
                    solid[y] = 2 * n >= cells.Length;
                }
                // Runs (start, solid), bottom to top; the last run is followed by air for ever.
                var starts = new List<int> { 0 };
                var kinds = new List<bool> { layers > 0 && solid[0] };
                for (int y = 1; y < layers; y++)
                    if (solid[y] != solid[y - 1]) { starts.Add(y); kinds.Add(solid[y]); }
                if (kinds[kinds.Count - 1]) { starts.Add(layers); kinds.Add(false); }
                // Snap every boundary up to an even layer, keeping each run at least one block (2 layers).
                var snapped = new int[starts.Count];
                snapped[0] = 0;
                for (int i = 1; i < starts.Count; i++)
                    snapped[i] = Math.Max(RoundUp(starts[i], 2), snapped[i - 1] + 2);
                for (int i = 0; i + 1 < starts.Count; i++)
                {
                    if (!kinds[i]) continue;
                    for (int t = snapped[i] / 2; t < snapped[i + 1] / 2; t++)
                    {
                        var slot = new BrickSlot(1, column.Column, column.Row, t);
                        result._solid[slot] = KindUnder(terrain, cells, solid, Math.Min(layers, 2 * t + 2));
                    }
                }
            }
            result.Finish();
            return result;
        }

        /// The kind of the highest solid layer under `top` (exclusive) in a column: the first of its cubes that is solid.
        private static BrickTerrainKind KindUnder(BrickTerrain terrain, BrickCell[] cells, bool[] solid, int top)
        {
            for (int y = top - 1; y >= 0; y--)
            {
                if (!solid[y]) continue;
                foreach (var cell in cells)
                    if (terrain.TryGetKind(new BrickCube(cell.X, y, cell.Z), out var kind)) return kind;
            }
            return BrickTerrainKind.Rock;
        }

        private static BrickScaleBlocks BuildGrandparent(BrickScaleBlocks parent)
        {
            var result = new BrickScaleBlocks(BrickScale.Grandparent, parent._board);
            var candidates = new HashSet<BrickSlot>();
            foreach (var pair in parent._solid) candidates.Add(BrickScales.ParentOf(pair.Key));
            foreach (var slot in candidates)
            {
                int n = 0;
                BrickSlot? highest = null;
                foreach (var child in BrickScales.ChildrenOf(slot))
                {
                    if (!parent._solid.ContainsKey(child)) continue;
                    n++;
                    if (!highest.HasValue || child.Tier > highest.Value.Tier) highest = child;
                }
                if (n >= 4) result._solid[slot] = parent._solid[highest.Value];
            }
            result.Finish();
            return result;
        }

        private void Finish()
        {
            foreach (var pair in _solid) _blocks.Add(new ScaleBlock(pair.Key, pair.Value, BlockSize, _board.Contains));
            MaxTop = 0;
            foreach (var b in _blocks) MaxTop = Math.Max(MaxTop, b.Top);
            _blocks.Sort((a, b) => a.Slot.Tier != b.Slot.Tier ? a.Slot.Tier.CompareTo(b.Slot.Tier)
                : a.Slot.Row != b.Slot.Row ? a.Slot.Row.CompareTo(b.Slot.Row) : a.Slot.Column.CompareTo(b.Slot.Column));
        }

        private static int RoundUp(int value, int step) => BrickChunkLayout.FloorDiv(value + step - 1, step) * step;
    }

    /// One drawn block: its slot, its kind, its height range in layers and the boxes it is drawn as (one for a chunk,
    /// two for a super-chunk: its lower and upper chunk rows, the upper one cube to the right). Only the parts over the
    /// board are drawn: a super-chunk cut by the board's edge loses the boxes of its chunk columns off the board.
    public readonly struct ScaleBlock
    {
        public BrickSlot Slot { get; }
        public BrickTerrainKind Kind { get; }
        public int Bottom { get; }
        public int Top { get; }
        public IReadOnlyList<(int minX, int minZ, int sizeX, int sizeZ)> Boxes { get; }

        public ScaleBlock(BrickSlot slot, BrickTerrainKind kind, int size, Func<BrickChunk, bool> onBoard)
        {
            Slot = slot;
            Kind = kind;
            Bottom = slot.Tier * size;
            Top = Bottom + size;
            // Its chunk columns on the board, row by row, side-by-side ones merged into one box.
            var members = BrickScales.MembersOf(new CoarseCell((BrickScale)(slot.Level - 1), slot.Column, slot.Row));
            var boxes = new List<(int, int, int, int)>();
            foreach (var chunk in members)
            {
                if (!onBoard(chunk)) continue;
                var o = BrickChunkLayout.OriginOf(chunk);
                int last = boxes.Count - 1;
                if (last >= 0 && boxes[last].Item2 == o.Z && boxes[last].Item1 + boxes[last].Item3 == o.X)
                    boxes[last] = (boxes[last].Item1, o.Z, boxes[last].Item3 + 2, 2);
                else boxes.Add((o.X, o.Z, 2, 2));
            }
            Boxes = boxes;
        }

        public override string ToString() => $"{Slot} {Kind} layers {Bottom}..{Top}";
    }
}
