using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 10 as amended (amendment 1), Editor closed. Owner: "if at the default scale that you showed there are eight
    /// cubes to a chunk, then at the next highest scale there would be eight chunks to a super chunk ... powers of 2
    /// cubed". Covers BrickScales.cs (2 x 2 x 2 volume ownership per level, the stagger adjustment, the hexagon per
    /// level, picking at a level's pitch, surfaces, the projection laid onto floors), BrickScaleBlocks.cs (the terrain
    /// redrawn in level-sized blocks) and the round-10 board. The round-5 flower findings stay in BrickChunkLayoutTests
    /// as a property of the chunk graph; they are not this round's hierarchy.
    public class BrickScalesTests
    {
        private readonly ITestOutputHelper _output;

        public BrickScalesTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static BrickWalkGrid Board() => new BrickWalkGrid(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
        private static BrickChunk H(int column, int row) => new BrickChunk(column, row);
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private static CoarseCell P(int column, int row) => new CoarseCell(BrickScale.Parent, column, row);
        private static CoarseCell G(int column, int row) => new CoarseCell(BrickScale.Grandparent, column, row);
        private static readonly WalkCell Deck = C(1, 2, 5);
        private static readonly WalkCell TunnelCell = C(1, 2, 1);
        private static readonly BrickScale[] AllScales = { BrickScale.Fine, BrickScale.Parent, BrickScale.Grandparent };
        private static (long x6, long z6) Centre6(BrickChunk hex) =>
            (6L * (2 * hex.Column + (hex.Row & 1) + 1), 6L * (2 * hex.Row + 1));

        // ------------------------------------------------------------------ the board

        [Fact]
        public void Board_Is15By12Columns_WithTheDesignedCounts_AndTheBridgeIsTheOnlyTwoFloorColumn()
        {
            var grid = Board();
            Assert.Equal(180, grid.Columns.Count);
            Assert.Equal(2584, grid.Terrain.Count);
            Assert.Equal(181, grid.Cells.Count);
            Assert.Equal(878, grid.Cells.Sum(c => grid.WalkLinksFrom(c).Count));
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, grid.Floors);
            Assert.Equal(new[] { H(1, 2) }, grid.Columns.Where(h => grid.CellsIn(h).Count > 1));
            Assert.Equal(new[] { TunnelCell, Deck }, grid.CellsIn(H(1, 2)));
            Assert.All(grid.Columns, h => Assert.True(grid.CellsIn(h).Count >= 1, $"{h} has no walkable cell"));
        }

        [Fact]
        public void Board_OutlineStyles_AsDesigned()
        {
            var edges = Board().OutlineEdges(null);
            // Sides: 2 x 298 + 282 + 208 = 1086 = 181 cells x 6 edges.
            Assert.Equal((298, 282, 208), (edges.Count(e => e.Style == WalkEdgeStyle.Level), edges.Count(e => e.Style == WalkEdgeStyle.Step),
                                            edges.Count(e => e.Style == WalkEdgeStyle.Ledge)));
        }

        [Fact]
        public void Board_KeepsTheRound8SceneExactly_CubesCellsAndEveryLinkInside()
        {
            var r8 = BrickTerrain.Round8Demo();
            var r10 = BrickTerrain.Round10Board();
            var block = BrickTerrain.DemoColumnsList();
            var footprint = new HashSet<(int, int)>(block.SelectMany(BrickChunkLayout.CellsOf).Select(c => (c.X, c.Z)));
            var inBlock = r10.SortedCubes().Where(c => footprint.Contains((c.X, c.Z))).ToList();
            Assert.Equal(r8.SortedCubes(), inBlock);
            foreach (var cube in inBlock)
            {
                r8.TryGetKind(cube, out var a);
                r10.TryGetKind(cube, out var b);
                Assert.Equal(a, b);
            }
            var g8 = new BrickWalkGrid(r8, block);
            var g10 = Board();
            Assert.Equal(g8.Cells, g10.Cells.Where(c => block.Contains(c.Column)));
            foreach (var from in g8.Cells)
                foreach (var to in g8.Cells)
                {
                    var a = g8.Classify(from, to);
                    var b = g10.Classify(from, to);
                    Assert.True(a.Kind == b.Kind && a.CostTenths == b.CostTenths && a.Reason == b.Reason, $"{a} vs {b}");
                }
        }

        // ------------------------------------------------------------------ 1. volume ownership, 2 x 2 x 2

        [Fact]
        public void Ownership_EveryCubeChunkAndSuperChunkHasExactlyOneParent_EachParentHasEightChildSlots_AirIncluded()
        {
            // Over a wide region (negative coordinates included): ParentOf and ChildrenOf are exact inverses.
            for (int level = 0; level <= 2; level++)
                for (int row = -9; row <= 9; row++)
                    for (int col = -9; col <= 9; col++)
                        for (int tier = 0; tier <= 3; tier++)
                        {
                            var slot = new BrickSlot(level, col, row, tier);
                            var parent = BrickScales.ParentOf(slot);
                            Assert.Equal(level + 1, parent.Level);
                            var kids = BrickScales.ChildrenOf(parent);
                            Assert.Equal(8, kids.Length);
                            Assert.Equal(8, kids.Distinct().Count());
                            Assert.Contains(slot, kids);
                            Assert.All(kids, k => Assert.Equal(parent, BrickScales.ParentOf(k)));
                        }
            // A super-chunk owns 64 cubes and a super-super-chunk 512, each exactly once, whether solid or air.
            var super = new BrickSlot(2, 0, 1, 0);
            var cubes = BrickScales.CubesOf(super).ToList();
            Assert.Equal(64, cubes.Count);
            Assert.Equal(64, cubes.Distinct().Count());
            Assert.All(cubes, c => Assert.Equal(super, BrickScales.ParentOf(BrickScales.ParentOf(new BrickSlot(0, c.X, c.Z, c.Y)))));
            Assert.Equal(512, BrickScales.CubesOf(new BrickSlot(3, 0, 0, 0)).Distinct().Count());
        }

        [Fact]
        public void Ownership_TheBridgeParentsEightChunkSlots_SolidAndAirAlike_AsDesigned()
        {
            var terrain = BrickTerrain.Round10Board();
            // P[0,1] owns chunk columns [1,2] [2,2] [1,3] [2,3]; its lowest super-chunk slot (layers 0..3) has these 8
            // chunk slots. Full = all 8 cubes solid; air = none; mixed = some.
            var slot = new BrickSlot(2, 0, 1, 0);
            string State(BrickSlot chunk)
            {
                int n = BrickScales.CubesOf(chunk).Count(c => terrain.IsSolid(c));
                return n == 8 ? "full" : n == 0 ? "air" : "mixed " + n;
            }
            var states = BrickScales.ChildrenOf(slot).Select(k => $"{k}:{State(k)}").ToList();
            _output.WriteLine(string.Join(" ", states));
            Assert.Equal(new[]
            {
                "L1[1,2] t0:mixed 4", "L1[2,2] t0:full", "L1[1,3] t0:mixed 4", "L1[2,3] t0:full",
                "L1[1,2] t1:mixed 4", "L1[2,2] t1:full", "L1[1,3] t1:air", "L1[2,3] t1:mixed 4",
            }, states);
            // Its upper super-chunk slot (layers 4..7): only the deck is there; seven of its eight chunk slots are pure air.
            var upper = BrickScales.ChildrenOf(new BrickSlot(2, 0, 1, 1)).Select(State).ToList();
            Assert.Equal(new[] { "mixed 4", "air", "air", "air", "air", "air", "air", "air" }, upper);
        }

        [Fact]
        public void Ownership_TheStaggerAdjustment_ParentsOwnWholeChunks_InAStaggered4By4_AndEveryOtherRowShiftsOneChunk()
        {
            // Rows 2R and 2R + 1, columns 2C + (R & 1) and the next, in both rows: whole chunks, never half of one.
            Assert.Equal(new[] { (0, 0), (1, 0), (0, 1), (1, 1) }, BrickScales.ChildColumns(0, 0));
            Assert.Equal(new[] { (1, 2), (2, 2), (1, 3), (2, 3) }, BrickScales.ChildColumns(0, 1));     // odd parent row: one chunk right
            Assert.Equal(new[] { (-1, 2), (0, 2), (-1, 3), (0, 3) }, BrickScales.ChildColumns(-1, 1));
            // A parent's cubes: the lower chunk row spans x 4C + 2o .. +4, the upper one starts one cube further right.
            var cubes = BrickScales.CubesOf(new BrickSlot(2, 0, 0, 0)).ToList();
            Assert.Equal(new[] { 0, 1, 2, 3 }, cubes.Where(c => c.Z < 2).Select(c => c.X).Distinct().OrderBy(x => x));
            Assert.Equal(new[] { 1, 2, 3, 4 }, cubes.Where(c => c.Z >= 2).Select(c => c.X).Distinct().OrderBy(x => x));
            // So a straight-sided 4 x 4 square would cut chunks: x = 4 splits the upper row's chunk [1,1] (x 3..4).
            Assert.Contains(new BrickChunk(1, 1), BrickScales.MembersOf(P(0, 0)));
            Assert.Equal(3, BrickChunkLayout.OriginOf(new BrickChunk(1, 1)).X);
        }

        [Fact]
        public void Ownership_OnThisBoard_48Parents42Whole_15Grandparents9Whole_AndTheBridgeInP01AndG00()
        {
            var grid = Board();
            var parents = new BrickScaleLevel(grid, BrickScale.Parent);
            var grands = new BrickScaleLevel(grid, BrickScale.Grandparent);
            Assert.Equal((48, 42), (parents.Cells.Count, parents.Cells.Count(parents.IsComplete)));
            Assert.Equal((15, 9), (grands.Cells.Count, grands.Cells.Count(grands.IsComplete)));
            Assert.Equal(P(0, 1), parents.CellOf(H(1, 2)));
            Assert.Equal(new[] { H(1, 2), H(2, 2), H(1, 3), H(2, 3) }, parents.MembersOnBoard(P(0, 1)));
            Assert.Equal(G(0, 0), grands.CellOf(H(1, 2)));
            Assert.True(grands.IsComplete(G(0, 0)));
            foreach (var scale in AllScales)
            {
                var level = new BrickScaleLevel(grid, scale);
                var seen = new HashSet<BrickChunk>();
                foreach (var cell in level.Cells)
                {
                    Assert.Equal(BrickScales.ColumnsPerCell(scale), BrickScales.MembersOf(cell).Count);
                    foreach (var hex in level.MembersOnBoard(cell))
                    {
                        Assert.True(seen.Add(hex), $"{hex} is in two {scale} cells");
                        Assert.Equal(cell, BrickScales.CellOf(hex, scale));
                    }
                }
                Assert.Equal(grid.Columns.Count, seen.Count);
            }
            // A grandparent is exactly its four parents.
            var four = BrickScales.MembersOf(G(0, 0)).Select(h => parents.CellOf(h)).Distinct().ToList();
            Assert.Equal(4, four.Count);
            _output.WriteLine("partial parents: " + string.Join(" ", parents.Cells.Where(c => !parents.IsComplete(c)).Select(c => $"{c}:{parents.MembersOnBoard(c).Count}")));
            _output.WriteLine("partial grandparents: " + string.Join(" ", grands.Cells.Where(c => !grands.IsComplete(c)).Select(c => $"{c}:{grands.MembersOnBoard(c).Count}")));
        }

        [Fact]
        public void Ownership_ACellCutByTheBoardEdgeKeepsItsNameAndAllEightSlots_AndOwnsFewerColumnsOnTheBoard()
        {
            var grid = Board();
            var parents = new BrickScaleLevel(grid, BrickScale.Parent);
            var cut = P(5, 0); // owns chunk columns 10, 11 of rows 0 and 1; column 11 is off the board
            Assert.False(parents.IsComplete(cut));
            Assert.Equal(new[] { H(10, 0), H(10, 1) }, parents.MembersOnBoard(cut));
            Assert.Equal(4, BrickScales.MembersOf(cut).Count);
            Assert.Equal(8, BrickScales.ChildrenOf(new BrickSlot(2, 5, 0, 0)).Length); // its volume slots exist, on or off the board
            Assert.Equal(2, parents.SurfacesOf(cut).Sum(s => s.Members.Count));
        }

        // ------------------------------------------------------------------ 2. projection: pitch and picking

        [Fact]
        public void Projection_PitchDoublesPerLevel_TheHexagonIsTheFineOneScaled_CentredOnTheOwnedFootprint_WithThePerLevelOffset()
        {
            Assert.Equal((2, 4, 8), (BrickScales.PitchOf(BrickScale.Fine), BrickScales.PitchOf(BrickScale.Parent), BrickScales.PitchOf(BrickScale.Grandparent)));
            Assert.Equal((0L, 3L, 9L), (BrickScales.OffsetX6(1), BrickScales.OffsetX6(2), BrickScales.OffsetX6(3))); // 0, 0.5, 1.5 cubes
            var fine = new CoarseCell(BrickScale.Fine, 1, 2);
            var fineCorners = BrickHexGrid.Vertices3(H(1, 2)).Select(v => (2L * v.X3, 2L * v.Z3)).ToList();
            Assert.Equal(fineCorners, BrickScales.GlyphVertices6(fine).Select(v => (v.X6, v.Z6)));
            foreach (var cell in new[] { P(0, 1), P(-2, -2), P(3, 0), G(0, 0), G(-1, -1), G(1, 0) })
            {
                long s = 1L << (cell.Level - 1);
                var c = BrickScales.Centre6(cell);
                var offsets = BrickScales.GlyphVertices6(cell).Select(v => (v.X6 - c.X6, v.Z6 - c.Z6));
                Assert.Equal(BrickHexGrid.VertexDx3.Zip(BrickHexGrid.VertexDz3, (dx, dz) => (2 * s * dx, 2 * s * dz)), offsets);
                // The centre is the mean of the owned columns' centres.
                var members = BrickScales.MembersOf(cell);
                Assert.Equal(c.X6 * members.Count, members.Sum(h => Centre6(h).x6));
                Assert.Equal(c.Z6 * members.Count, members.Sum(h => Centre6(h).z6));
                // Same area as the owned footprint: 4 or 16 hexes of area 4.
                Assert.Equal(4.0 * members.Count, Area(BrickScales.GlyphVertices6(cell)), 9);
            }
        }

        private static double Area(Point6[] v)
        {
            double sum = 0;
            for (int i = 0; i < v.Length; i++) sum += v[i].X * v[(i + 1) % v.Length].Z - v[(i + 1) % v.Length].X * v[i].Z;
            return Math.Abs(sum) / 2;
        }

        [Fact]
        public void Projection_EachLevelsHexagonsTileThePlane_AndTouchExactlyTheSixNeighbouringCells()
        {
            foreach (var scale in AllScales)
            {
                var cells = new HashSet<CoarseCell>();
                for (int r = -6; r <= 6; r++)
                    for (int c = -6; c <= 6; c++) cells.Add(new CoarseCell(scale, c, r));
                var owners = new Dictionary<Edge6, List<CoarseCell>>();
                foreach (var cell in cells)
                    foreach (var e in BrickScales.GlyphEdges6(cell))
                    {
                        if (!owners.TryGetValue(e, out var list)) owners[e] = list = new List<CoarseCell>();
                        list.Add(cell);
                    }
                foreach (var cell in cells.Where(c => Math.Abs(c.Column) <= 4 && Math.Abs(c.Row) <= 4))
                {
                    var edges = BrickScales.GlyphEdges6(cell);
                    for (int i = 0; i < 6; i++)
                    {
                        var across = BrickHexGrid.NeighbourAcross(new BrickChunk(cell.Column, cell.Row), i);
                        Assert.Equal(2, owners[edges[i]].Count);
                        Assert.Contains(new CoarseCell(scale, across.Column, across.Row), owners[edges[i]]);
                    }
                    // Volume adjacency agrees: the owned columns of an interior cell touch exactly its six neighbours.
                    var touched = new HashSet<CoarseCell>(BrickScales.MembersOf(cell).SelectMany(BrickChunkLayout.Neighbours)
                        .Select(n => BrickScales.CellOf(n, scale)).Where(x => x != cell));
                    Assert.Equal(new HashSet<CoarseCell>(BrickScales.NeighboursOf(cell)), touched);
                }
            }
        }

        [Fact]
        public void Picking_AtEachLevelsOwnPitch_TheCentreAndPointsJustInsideEachEdgePickTheCell_JustOutsidePickTheNeighbour()
        {
            foreach (var scale in new[] { BrickScale.Fine, BrickScale.Parent, BrickScale.Grandparent })
                foreach (var cell in new[] { new CoarseCell(scale, 0, 0), new CoarseCell(scale, 0, 1), new CoarseCell(scale, -1, 1), new CoarseCell(scale, 2, -1) })
                {
                    var c = BrickScales.Centre6(cell);
                    Assert.Equal(cell, BrickScales.PickCell(scale, c.X, c.Z));
                    var v = BrickScales.GlyphVertices6(cell);
                    for (int i = 0; i < 6; i++)
                    {
                        double mx = (v[i].X + v[(i + 1) % 6].X) / 2, mz = (v[i].Z + v[(i + 1) % 6].Z) / 2; // edge middle
                        double ix = mx + (c.X - mx) * 0.02, iz = mz + (c.Z - mz) * 0.02;                // just inside
                        double ox = mx - (c.X - mx) * 0.02, oz = mz - (c.Z - mz) * 0.02;                // just outside
                        Assert.Equal(cell, BrickScales.PickCell(scale, ix, iz));
                        var across = BrickHexGrid.NeighbourAcross(new BrickChunk(cell.Column, cell.Row), i);
                        Assert.Equal(new CoarseCell(scale, across.Column, across.Row), BrickScales.PickCell(scale, ox, oz));
                    }
                }
            // At the parent scale a point on the bridge deck's hex centre picks the bridge's parent, by its pitch-4 hexagon.
            var deck = BrickHexGrid.Centre3(H(1, 2));
            Assert.Equal(P(0, 1), BrickScales.PickCell(BrickScale.Parent, deck.X3 / 3.0, deck.Z3 / 3.0));
            Assert.Equal(G(0, 0), BrickScales.PickCell(BrickScale.Grandparent, deck.X3 / 3.0, deck.Z3 / 3.0));
        }

        // ------------------------------------------------------------------ glyph vs owned footprint: where they disagree

        [Fact]
        public void Disagreement_Parent_CentresAgree_But6Of24MemberCornersPokeOut_AFootprintOf4HexesAgainstOneHexagon()
        {
            foreach (var cell in new[] { P(0, 1), P(0, 0), P(-2, 3) })
            {
                var members = new HashSet<BrickChunk>(BrickScales.MembersOf(cell));
                foreach (var hex in BrickScales.MembersOf(new CoarseCell(BrickScale.Fine, 0, 0)).Concat(Around(cell, 3)))
                {
                    var (x6, z6) = Centre6(hex);
                    Assert.Equal(members.Contains(hex) ? 1 : -1, BrickScales.GlyphClassify(cell, x6, z6));
                }
                int out_ = members.SelectMany(BrickHexGrid.Vertices3).Count(v => BrickScales.GlyphClassify(cell, 2L * v.X3, 2L * v.Z3) < 0);
                Assert.Equal(6, out_);
                Assert.Equal(14, BrickScales.FootprintOutline(members).Count); // 4 hexes in two staggered rows
            }
        }

        [Fact]
        public void Disagreement_Grandparent_SixHexCentresDisagreeWithOwnership_TwoOwnedOnesOutsideOrOn_FourOthersInsideOrOn()
        {
            foreach (var cell in new[] { G(0, 0), G(1, 0), G(-1, -1) })
            {
                var members = new HashSet<BrickChunk>(BrickScales.MembersOf(cell));
                int ownedNotInside = 0, othersInside = 0;
                foreach (var hex in Around(cell, 8))
                {
                    var (x6, z6) = Centre6(hex);
                    int where = BrickScales.GlyphClassify(cell, x6, z6);
                    if (members.Contains(hex) && where < 1) ownedNotInside++;
                    if (!members.Contains(hex) && where > -1) othersInside++;
                }
                Assert.Equal((2, 4), (ownedNotInside, othersInside));
                int out_ = members.SelectMany(BrickHexGrid.Vertices3).Count(v => BrickScales.GlyphClassify(cell, 2L * v.X3, 2L * v.Z3) < 0);
                Assert.Equal(18, out_);
            }
        }

        private static IEnumerable<BrickChunk> Around(CoarseCell cell, int reach)
        {
            var centre = BrickScales.MembersOf(cell)[0];
            for (int r = centre.Row - reach; r <= centre.Row + reach + 4; r++)
                for (int c = centre.Column - reach; c <= centre.Column + reach + 4; c++)
                    yield return new BrickChunk(c, r);
        }

        // ------------------------------------------------------------------ 3. terrain redrawn in level-sized blocks

        [Fact]
        public void Blocks_ParentBlocksAreChunkSlots_GrandparentBlocksAreSuperChunkSlots_SizedForTheirLevel()
        {
            var grid = Board();
            var parent = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Parent);
            var grand = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Grandparent);
            Assert.Equal((1, 2), (parent.BlockLevel, parent.BlockSize));
            Assert.Equal((2, 4), (grand.BlockLevel, grand.BlockSize));
            Assert.All(parent.Blocks, b => Assert.True(b.Slot.Level == 1 && b.Top - b.Bottom == 2 && b.Boxes.Count == 1 &&
                                                       b.Boxes[0].sizeX == 2 && b.Boxes[0].sizeZ == 2, b.ToString()));
            var parents = new BrickScaleLevel(grid, BrickScale.Parent);
            foreach (var b in grand.Blocks)
            {
                Assert.True(b.Slot.Level == 2 && b.Top - b.Bottom == 4, b.ToString());
                var cell = new CoarseCell(BrickScale.Parent, b.Slot.Column, b.Slot.Row);
                if (parents.IsComplete(cell))   // two 4 x 2 halves, the upper one cube to the right
                    Assert.True(b.Boxes.Count == 2 && b.Boxes.All(x => x.sizeX == 4 && x.sizeZ == 2) &&
                                b.Boxes[1].minX == b.Boxes[0].minX + 1 && b.Boxes[1].minZ == b.Boxes[0].minZ + 2, b.ToString());
                else                            // cut by the board's edge: drawn only over its chunk columns on the board
                    Assert.Equal(2 * 2 * parents.MembersOnBoard(cell).Count, b.Boxes.Sum(x => x.sizeX * x.sizeZ));
            }
            _output.WriteLine($"blocks: {grid.Terrain.Count} cubes; parent {parent.Blocks.Count} chunk blocks; grandparent {grand.Blocks.Count} super-chunk blocks");
            Assert.Equal((392, 55), (parent.Blocks.Count, grand.Blocks.Count)); // from 2584 cubes
            // Grandparent blocks are a mip of the parent blocks: solid exactly when at least 4 of 8 children are.
            var candidates = parent.Blocks.Select(b => BrickScales.ParentOf(b.Slot)).Distinct();
            foreach (var slot in candidates)
                Assert.Equal(BrickScales.ChildrenOf(slot).Count(parent.IsSolid) >= 4, grand.IsSolid(slot));
        }

        [Fact]
        public void Blocks_TheParentRuleKeepsTheRoadTheTunnelAndTheDeck_TopsRoundUpByAtMostOneCube()
        {
            var grid = Board();
            var parent = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Parent);
            // The bridge column: tunnel floor block (layers 0-1), the tunnel's air (2-3), the deck block (4-5).
            Assert.Equal(new[] { true, false, true, false }, Enumerable.Range(0, 4).Select(t => parent.IsSolid(new BrickSlot(1, 1, 2, t))));
            // Every column's top block ends within one cube above its highest fine top, never below it.
            foreach (var column in grid.Columns)
            {
                int fineTop = grid.CellsIn(column).Max(c => c.Floor);
                int blockTop = Enumerable.Range(0, 5).Where(t => parent.IsSolid(new BrickSlot(1, column.Column, column.Row, t))).Max(t => 2 * t + 2);
                Assert.InRange(blockTop - fineTop, 0, 1);
            }
        }

        [Fact]
        public void Blocks_AtTheGrandparentScaleTheDeckAndTunnelAreFinerThanABlock_OneSolidBlock_TheSurfacesStayApart()
        {
            var grid = Board();
            var grand = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Grandparent);
            Assert.True(grand.IsSolid(new BrickSlot(2, 0, 1, 0)));   // layers 0-3 round the bridge: solid
            Assert.False(grand.IsSolid(new BrickSlot(2, 0, 1, 1)));  // layers 4-7: the deck is 1 of 8 chunk slots there
            var level = new BrickScaleLevel(grid, BrickScale.Grandparent);
            Assert.True(level.TryGetSurface(Deck, out var deck) && level.TryGetSurface(TunnelCell, out var tunnel) && deck != tunnel);
        }

        // ------------------------------------------------------------------ 4. surfaces: verticality

        [Fact]
        public void Surfaces_TheBridgeParentHasTwo_RoadAndTunnelAtFloor1_AndTheDeckSheetAtFloors3To5()
        {
            var level = new BrickScaleLevel(Board(), BrickScale.Parent);
            var s = level.SurfacesOf(P(0, 1));
            Assert.Equal(2, s.Count);
            Assert.Equal(new[] { TunnelCell, C(1, 3, 1) }, s[0].Members);
            Assert.Equal(new[] { Deck, C(2, 2, 4), C(2, 3, 3) }, s[1].Members);
            Assert.Equal((3, 5), (s[1].MinFloor, s[1].MaxFloor));
        }

        [Fact]
        public void Surfaces_AtEveryScaleTheDeckAndTheTunnelAreDifferentSurfacesOfOneCell_TheGrandparentKeepsTheDeckAsItsOwnSheet()
        {
            var grid = Board();
            foreach (var scale in AllScales)
            {
                var level = new BrickScaleLevel(grid, scale);
                Assert.True(level.TryGetSurface(Deck, out var deck));
                Assert.True(level.TryGetSurface(TunnelCell, out var tunnel));
                Assert.NotSame(deck, tunnel);
                Assert.Equal(deck.Cell, tunnel.Cell);
            }
            var g = new BrickScaleLevel(grid, BrickScale.Grandparent).SurfacesOf(G(0, 0));
            Assert.Equal(2, g.Count);
            Assert.Equal((16, 1, 4), (g[0].Members.Count, g[0].MinFloor, g[0].MaxFloor));
            Assert.Equal(new[] { Deck }, g[1].Members);
        }

        [Fact]
        public void Surfaces_NeverCoverAHexTwice_AreConnectedOnFoot_AndPartitionTheWalkableCells_AtEveryScale()
        {
            var grid = Board();
            var expected = new Dictionary<BrickScale, (int surfaces, int multi)>
            {
                { BrickScale.Fine, (181, 1) }, { BrickScale.Parent, (53, 5) }, { BrickScale.Grandparent, (21, 5) },
            };
            foreach (var scale in AllScales)
            {
                var level = new BrickScaleLevel(grid, scale);
                var all = new HashSet<WalkCell>();
                foreach (var cell in level.Cells)
                {
                    var members = new HashSet<BrickChunk>(level.MembersOnBoard(cell));
                    foreach (var s in level.SurfacesOf(cell))
                    {
                        Assert.Equal(s.Members.Count, s.Members.Select(m => m.Column).Distinct().Count());
                        Assert.All(s.Members, m => Assert.Contains(m.Column, members));
                        Assert.All(s.Members, m => Assert.True(all.Add(m), $"{m} in two surfaces"));
                        var set = new HashSet<WalkCell>(s.Members);
                        var reached = new HashSet<WalkCell> { s.Members[0] };
                        var queue = new Queue<WalkCell>(reached);
                        while (queue.Count > 0)
                            foreach (var link in grid.WalkLinksFrom(queue.Dequeue()))
                                if (set.Contains(link.To) && reached.Add(link.To)) queue.Enqueue(link.To);
                        Assert.True(reached.Count == s.Members.Count, $"{s} is not connected on foot");
                    }
                }
                Assert.Equal(new HashSet<WalkCell>(grid.Cells), all);
                Assert.Equal(expected[scale], (level.Surfaces.Count, level.Cells.Count(c => level.SurfacesOf(c).Count > 1)));
            }
        }

        [Fact]
        public void DisplayHeights_StrictlyRiseWithTheFloorsInEveryColumn_TheDeckAndTunnelNeverShareAHeight_AtEveryScaleAndCut()
        {
            var grid = Board();
            var blocks = new Dictionary<BrickScale, BrickScaleBlocks>
            {
                { BrickScale.Fine, null },
                { BrickScale.Parent, BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Parent) },
                { BrickScale.Grandparent, BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Grandparent) },
            };
            var cuts = SelectableCuts(grid);
            Assert.Equal(new[] { BrickWalkPicking.NoCut, 6, 5, 4, 3, 2, 1 }, cuts); // round 10 review (Codex): every cut C steps to
            foreach (var scale in AllScales)
                foreach (int cut in cuts)
                {
                    var h = BrickScaleBlocks.DisplayHeights(grid, blocks[scale], cut);
                    foreach (var column in grid.Columns)
                    {
                        var cells = grid.CellsIn(column);
                        for (int i = 1; i < cells.Count; i++) Assert.True(h[cells[i]] > h[cells[i - 1]], $"{scale} cut {cut}: {column}");
                        Assert.All(cells, c => Assert.True(h[c] >= c.Floor, $"{c} drawn below its floor"));
                    }
                    Assert.NotEqual(h[Deck], h[TunnelCell]);
                }
            var parentH = BrickScaleBlocks.DisplayHeights(grid, blocks[BrickScale.Parent], BrickWalkPicking.NoCut);
            Assert.Equal((2.0, 6.0), (parentH[TunnelCell], parentH[Deck]));
            var grandH = BrickScaleBlocks.DisplayHeights(grid, blocks[BrickScale.Grandparent], BrickWalkPicking.NoCut);
            Assert.Equal((4.0, 5.0), (grandH[TunnelCell], grandH[Deck]));
            var grandCut = BrickScaleBlocks.DisplayHeights(grid, blocks[BrickScale.Grandparent], 3);
            Assert.Equal(3.0, grandCut[TunnelCell]); // the cutaway slices the 4-cube blocks at floor 3: the tunnel floor shows on the slice
            Assert.True(blocks[BrickScale.Grandparent].IsDrawn(new BrickSlot(2, 0, 1, 0), 3));
            Assert.Equal(3, blocks[BrickScale.Grandparent].DrawnTop(new BrickSlot(2, 0, 1, 0), 3));
            Assert.False(blocks[BrickScale.Grandparent].IsDrawnCube(2, 3, 4, 3)); // above the slice: not covered
        }

        [Fact]
        public void Surfaces_TheDesignedCases_SlopesAndCliffsInsideParents()
        {
            var level = new BrickScaleLevel(Board(), BrickScale.Parent);
            var multi = level.Cells.Where(c => level.SurfacesOf(c).Count > 1)
                .Select(c => $"{c}: " + string.Join(" | ", level.SurfacesOf(c).Select(s => $"{s.FloorText} x{s.Members.Count}"))).ToList();
            _output.WriteLine(string.Join("\n", multi));
            Assert.Equal(5, multi.Count);
            Assert.Contains(level.Surfaces, s => s.MaxFloor - s.MinFloor >= 2);   // a slope across a parent
        }

        // ------------------------------------------------------------------ the projection, drawn on every floor

        [Fact]
        public void Drape_EveryGlyphEdgeSplitsOverTheHexesWithoutGaps_AndEachPieceLiesOverItsHex()
        {
            foreach (var scale in new[] { BrickScale.Parent, BrickScale.Grandparent })
                for (int r = -2; r <= 2; r++)
                    for (int c = -2; c <= 2; c++)
                        foreach (var edge in BrickScales.GlyphEdges6(new CoarseCell(scale, c, r)))
                        {
                            var pieces = BrickScales.SplitOverHexes(edge.A.X, edge.A.Z, edge.B.X, edge.B.Z);
                            var spans = pieces.Select(p => (p.t0, p.t1)).Distinct().OrderBy(p => p.t0).ToList();
                            Assert.Equal(0.0, spans[0].t0, 12);
                            Assert.Equal(1.0, spans[spans.Count - 1].t1, 12);
                            for (int k = 0; k + 1 < spans.Count; k++) Assert.Equal(spans[k].t1, spans[k + 1].t0, 12);
                            double ax = edge.A.X, az = edge.A.Z, dx = edge.B.X - ax, dz = edge.B.Z - az;
                            foreach (var (t0, t1, over) in pieces)
                                Assert.True(BrickHexGrid.Margin(over, ax + 0.5 * (t0 + t1) * dx, az + 0.5 * (t0 + t1) * dz) > -1e-9);
                        }
        }

        [Fact]
        public void Drape_PiecesLieOnlyOverTheBoard_AndOverTheBridgeHexAtBothFloorsAtDistinctHeights_TheCutKeepsOnlyTheTunnel()
        {
            // Round 10 review (Codex, Gemini): pre-review this skipped a scale with no piece over [1,2] (`continue`), so the
            // grandparent was never asserted and a parent regression to none would have passed silently. Now each line the
            // coarse scales draw is asserted explicitly: Scale1 draws the parents' hexagons (black); Scale2 draws the
            // grandparents' (black) and, in teal, the parents' laid at the grandparent's display heights.
            var grid = Board();
            var parents = new BrickScaleLevel(grid, BrickScale.Parent);
            var grands = new BrickScaleLevel(grid, BrickScale.Grandparent);
            foreach (var (scale, drawn, name) in new[]
                     {
                         (BrickScale.Parent, parents, "Scale1 black (parent hexagons)"),
                         (BrickScale.Grandparent, parents, "Scale2 teal (parent hexagons at grandparent heights)"),
                         (BrickScale.Grandparent, grands, "Scale2 black (grandparent hexagons)"),
                     })
            {
                var blocks = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, scale);
                var h = BrickScaleBlocks.DisplayHeights(grid, blocks, BrickWalkPicking.NoCut);
                var all = BrickScales.DrapeGlyphs(drawn, null, c => h[c]);
                Assert.NotEmpty(all);
                Assert.All(all, p => Assert.True(grid.IsColumn(p.Cell.Column)));
                var over = all.Where(p => p.Cell.Column == H(1, 2)).ToList();
                _output.WriteLine($"{name}: {all.Count} pieces, {over.Count} over [1,2]");
                if (drawn == grands)
                {
                    // [1,2] lies inside G[0,0]'s hexagon (its centre strictly, its six corners inside or on), so no pitch-8
                    // edge crosses it: none over it, asserted rather than skipped. The teal case above carries the
                    // grandparent scale's two-floor evidence.
                    var (cx, cz) = Centre6(H(1, 2));
                    Assert.Equal(1, BrickScales.GlyphClassify(G(0, 0), cx, cz));
                    Assert.All(BrickHexGrid.Vertices3(H(1, 2)), v => Assert.True(BrickScales.GlyphClassify(G(0, 0), 2L * v.X3, 2L * v.Z3) >= 0));
                    Assert.Empty(over);
                    continue;
                }
                Assert.Contains(over, p => p.Cell == Deck);
                Assert.Contains(over, p => p.Cell == TunnelCell);
                Assert.True(over.Where(p => p.Cell == Deck).All(p => p.Height == h[Deck]) && over.Where(p => p.Cell == TunnelCell).All(p => p.Height == h[TunnelCell]));
                Assert.NotEqual(h[Deck], h[TunnelCell]);
                var cutHeights = BrickScaleBlocks.DisplayHeights(grid, blocks, 2);
                var cut = BrickScales.DrapeGlyphs(drawn, c => BrickWalkPicking.IsShown(c, 2), c => cutHeights[c]).Where(p => p.Cell.Column == H(1, 2)).ToList();
                Assert.NotEmpty(cut);
                Assert.All(cut, p => Assert.Equal(TunnelCell, p.Cell));
            }
        }

        // ------------------------------------------------------------------ derived, never the authority

        [Fact]
        public void Derived_BuildingScalesSurfacesBlocksAndDrapesChangesNothing_AndIsDeterministic()
        {
            var grid = Board();
            var cubes = grid.Terrain.SortedCubes();
            var cells = grid.Cells.ToList();
            var links = grid.Cells.SelectMany(c => grid.WalkLinksFrom(c)).Select(l => l.ToString()).ToList();
            string Snapshot()
            {
                var parts = new List<string>();
                foreach (var scale in AllScales)
                {
                    var level = new BrickScaleLevel(grid, scale);
                    parts.Add(string.Join(";", level.Surfaces.Select(s => s + ":" + string.Join(",", s.Members))));
                    parts.Add(string.Join(";", BrickScales.DrapeGlyphs(level, null, null).Select(p => $"{p.AX:R},{p.AZ:R},{p.BX:R},{p.BZ:R},{p.Cell}")));
                    if (scale != BrickScale.Fine)
                        parts.Add(string.Join(";", BrickScaleBlocks.Build(grid.Terrain, grid.Columns, scale).Blocks.Select(b => b.ToString())));
                }
                return string.Join("\n", parts);
            }
            var first = Snapshot();
            Assert.Equal(first, Snapshot());
            Assert.Equal(cubes, grid.Terrain.SortedCubes());
            Assert.Equal(cells, grid.Cells);
            Assert.Equal(links, grid.Cells.SelectMany(c => grid.WalkLinksFrom(c)).Select(l => l.ToString()));
        }

        // ------------------------------------------------------------------ round 10 review: picking what is drawn

        /// What C steps through, as BrickChunkBootstrap.NextCutDown does: from showing everything, every floor below
        /// the top one, highest first (6, 5, 4, 3, 2, 1 on this board).
        private static List<int> SelectableCuts(BrickWalkGrid grid)
        {
            var cuts = new List<int> { BrickWalkPicking.NoCut };
            for (int i = grid.Floors.Count - 2; i >= 0; i--) cuts.Add(grid.Floors[i]);
            return cuts;
        }

        /// The zoom poses the player records (selftest-render-result.json, metrics[].viewpoint): never turned, rotation
        /// (pitch, 0, 0).
        private static readonly Dictionary<BrickScale, (double x, double y, double z, double pitch)> Poses =
            new Dictionary<BrickScale, (double, double, double, double)>
            {
                { BrickScale.Parent, (3.5, 17.0, -3.467, 60.0) },
                { BrickScale.Grandparent, (3.5, 30.333, -7.733, 80.0) },
            };

        /// A camera ray as Unity builds it for a screen point (x, y from the bottom left) of a w x h screen: a camera at
        /// `eye` looking `pitchDeg` below the horizon along +z, vertical field of view 60 degrees. The origin is the
        /// camera (Unity starts on the near plane, on the same line; nothing is drawn between).
        private static (double ox, double oy, double oz, double dx, double dy, double dz) CameraRay(
            (double x, double y, double z, double pitch) eye, double sx, double sy, int w = 1280, int h = 720)
        {
            double t = Math.Tan(Math.PI / 6), a = Math.PI * eye.pitch / 180;
            double cx = (2 * sx / w - 1) * t * w / h, cy = (2 * sy / h - 1) * t;
            double dx = cx, dy = cy * Math.Cos(a) - Math.Sin(a), dz = cy * Math.Sin(a) + Math.Cos(a);
            double n = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return (eye.x, eye.y, eye.z, dx / n, dy / n, dz / n);
        }

        private static bool SlabEnter((double ox, double oy, double oz, double dx, double dy, double dz) r,
                                      double x0, double y0, double z0, double x1, double y1, double z1, out double tEnter, out int axis)
        {
            double[] o = { r.ox, r.oy, r.oz }, d = { r.dx, r.dy, r.dz }, lo = { x0, y0, z0 }, hi = { x1, y1, z1 };
            tEnter = double.NegativeInfinity;
            double tExit = double.PositiveInfinity;
            axis = -1;
            for (int k = 0; k < 3; k++)
            {
                if (Math.Abs(d[k]) < 1e-12)
                {
                    if (o[k] < lo[k] || o[k] > hi[k]) return false;
                    continue;
                }
                double t1 = (lo[k] - o[k]) / d[k], t2 = (hi[k] - o[k]) / d[k];
                if (t1 > t2) (t1, t2) = (t2, t1);
                if (t1 > tEnter) { tEnter = t1; axis = k; }
                if (t2 < tExit) tExit = t2;
            }
            return axis >= 0 && tEnter <= tExit && tEnter > 0;
        }

        /// An independent picker for checking the demo's: none of its code. The ray against every drawn block's boxes
        /// (sliced at the cut) by the slab test, and against a plate for each shown floor drawn with no block under it;
        /// the nearest wins. A top face at height h then means the shown cell drawn at h in the fine hexagon under the
        /// point, else in the chunk column of the cube under it; a wall or an underside means none.
        private static WalkCell? BruteForcePick(BrickWalkGrid grid, BrickScaleBlocks blocks, IReadOnlyDictionary<WalkCell, double> heights, int cut,
                                                (double ox, double oy, double oz, double dx, double dy, double dz) r, out double t)
        {
            double best = double.PositiveInfinity, topY = 0;
            bool top = false;
            foreach (var block in blocks.Blocks)
            {
                if (!blocks.IsDrawn(block.Slot, cut)) continue;
                double y0 = blocks.BottomOf(block.Slot), y1 = blocks.DrawnTop(block.Slot, cut);
                foreach (var box in block.Boxes)
                    if (SlabEnter(r, box.minX, y0, box.minZ, box.minX + box.sizeX, y1, box.minZ + box.sizeZ, out double te, out int ax) && te < best)
                    {
                        best = te;
                        top = ax == 1 && r.dy < 0;
                        topY = y1;
                    }
            }
            WalkCell? plate = null;
            double tPlate = double.PositiveInfinity;
            if (r.dy < 0)
                foreach (var cell in grid.Cells)
                {
                    if (!BrickWalkPicking.IsShown(cell, cut) || blocks.VisibleBlockOf(cell, cut).HasValue) continue;
                    double tp = (heights[cell] - r.oy) / r.dy;
                    var o = BrickChunkLayout.OriginOf(cell.Column);
                    double x = r.ox + r.dx * tp, z = r.oz + r.dz * tp;
                    if (tp > 0 && tp < tPlate && x >= o.X && x <= o.X + 2 && z >= o.Z && z <= o.Z + 2) { tPlate = tp; plate = cell; }
                }
            if (plate.HasValue && tPlate < best) { t = tPlate; return plate; }
            t = best;
            if (double.IsPositiveInfinity(best) || !top) return null;
            double px = r.ox + r.dx * best, pz = r.oz + r.dz * best;
            WalkCell? At(BrickChunk column)
            {
                if (!grid.IsColumn(column)) return null;
                foreach (var c in grid.CellsIn(column))
                    if (BrickWalkPicking.IsShown(c, cut) && Math.Abs(heights[c] - topY) < 1e-9) return c;
                return null;
            }
            return At(BrickHexGrid.Pick(px, pz)) ?? At(BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(px), (int)Math.Floor(pz))));
        }

        [Fact]
        public void Picking_CodexCounterexample_AtTheParentPoseAPixelOnTheDrawnDeckPicksTheDeck_NotTheRoadBehindIt()
        {
            // Round 10 review, Codex's blocker: pixel (640, 251) of the 1280 x 720 parent frame (row 468 from the bottom)
            // lies on the drawn deck. Its ray meets the drawn deck top (6) at z 5.72, inside the deck's column (z 4..6),
            // but passes above the fine deck top (5) at its back edge and lands on the road at [1,4], in P[0,2].
            var grid = Board();
            var blocks = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, BrickScale.Parent);
            var heights = BrickScaleBlocks.DisplayHeights(grid, blocks, BrickWalkPicking.NoCut);
            var r = CameraRay(Poses[BrickScale.Parent], 640.5, 468.5);
            var fine = BrickWalkPicking.Pick(grid, r.ox, r.oy, r.oz, r.dx, r.dy, r.dz, BrickWalkPicking.NoCut, out var fineHit, out _);
            Assert.Equal(C(1, 4, 1), fine); // what the pre-review demo hovered at a coarse scale
            Assert.Equal(P(0, 2), BrickScales.PickCell(BrickScale.Parent, fineHit.PointX, fineHit.PointZ));
            var shown = blocks.PickDisplayed(grid, heights, BrickWalkPicking.NoCut, r.ox, r.oy, r.oz, r.dx, r.dy, r.dz,
                                             out double px, out double py, out double pz, out bool any);
            _output.WriteLine($"fine rule: {fine} at ({fineHit.PointX:0.000}, {fineHit.PointY:0.000}, {fineHit.PointZ:0.000}); drawn: {shown} at ({px:0.000}, {py:0.000}, {pz:0.000})");
            Assert.True(any);
            Assert.Equal(Deck, shown);
            Assert.Equal(6.0, py, 9);
            Assert.InRange(pz, 4.0, 6.0);
            Assert.Equal(P(0, 1), BrickScales.PickCell(BrickScale.Parent, px, pz));
        }

        [Fact]
        public void Picking_AtACoarseScale_EveryPixelAgreesWithAnIndependentCastAgainstTheDrawnBoxes_AtBothScalesAndFourCuts()
        {
            var grid = Board();
            int rays = 0, onCell = 0, onPlate = 0;
            foreach (var scale in new[] { BrickScale.Parent, BrickScale.Grandparent })
            {
                var blocks = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, scale);
                foreach (int cut in new[] { BrickWalkPicking.NoCut, 4, 3, 2 })
                {
                    var heights = BrickScaleBlocks.DisplayHeights(grid, blocks, cut);
                    for (int sy = 3; sy < 720; sy += 9)
                        for (int sx = 3; sx < 1280; sx += 9)
                        {
                            var r = CameraRay(Poses[scale], sx + 0.5, sy + 0.5);
                            var want = BruteForcePick(grid, blocks, heights, cut, r, out _);
                            var got = blocks.PickDisplayed(grid, heights, cut, r.ox, r.oy, r.oz, r.dx, r.dy, r.dz, out _, out _, out _, out _);
                            Assert.True(Nullable.Equals(want, got), $"{scale} cut {cut} pixel ({sx},{sy}): picker {got}, independent cast {want}");
                            rays++;
                            if (got.HasValue)
                            {
                                onCell++;
                                if (!blocks.VisibleBlockOf(got.Value, cut).HasValue) onPlate++;
                            }
                        }
                }
            }
            _output.WriteLine($"{rays} rays: {onCell} on a cell ({onPlate} on a floor drawn with no block under it)");
            Assert.True(onCell > rays / 4 && onPlate > 0);
        }

        [Fact]
        public void Picking_EveryVisiblePointOfTheDrawnDeckAndOfTheCutTunnelPicksIt_AtBothCoarseScales_AimedFromTheGeometry()
        {
            // Aim points chosen from the drawn geometry, not by any picker: a 4 x 4 grid over the target's chunk column at
            // its display height. A point counts when the independent cast from the camera meets nothing before it.
            var grid = Board();
            foreach (var scale in new[] { BrickScale.Parent, BrickScale.Grandparent })
            {
                var blocks = BrickScaleBlocks.Build(grid.Terrain, grid.Columns, scale);
                var eye = Poses[scale];
                foreach (var (target, cut) in new[] { (Deck, BrickWalkPicking.NoCut), (TunnelCell, 2) })
                {
                    var heights = BrickScaleBlocks.DisplayHeights(grid, blocks, cut);
                    double h = heights[target];
                    var origin = BrickChunkLayout.OriginOf(target.Column);
                    int visible = 0, preReviewWrong = 0;
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                        {
                            double x = origin.X + 0.25 + 0.5 * i, z = origin.Z + 0.25 + 0.5 * j;
                            double vx = x - eye.x, vy = h - eye.y, vz = z - eye.z, n = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                            var r = (eye.x, eye.y, eye.z, vx / n, vy / n, vz / n);
                            BruteForcePick(grid, blocks, heights, cut, r, out double tNear);
                            if (tNear < n - 1e-6) continue; // something drawn stands in front of it
                            visible++;
                            var got = blocks.PickDisplayed(grid, heights, cut, r.Item1, r.Item2, r.Item3, r.Item4, r.Item5, r.Item6,
                                                           out double px, out double py, out double pz, out _);
                            Assert.True(got == target, $"{scale} cut {cut}: ({x}, {h}, {z}) picks {got}, not {target}");
                            Assert.True(Math.Abs(px - x) < 1e-6 && Math.Abs(py - h) < 1e-6 && Math.Abs(pz - z) < 1e-6, $"hit ({px}, {py}, {pz})");
                            var old = BrickWalkPicking.Pick(grid, r.Item1, r.Item2, r.Item3, r.Item4, r.Item5, r.Item6, cut, out _, out _);
                            if (old != target) preReviewWrong++;
                        }
                    _output.WriteLine($"{scale}, {target}, cut {(cut == BrickWalkPicking.NoCut ? "off" : cut.ToString())}: drawn at {h}; {visible} of 16 points visible, " +
                                      $"all picked; the pre-review rule (the fine cubes) got {preReviewWrong} of them wrong");
                    Assert.True(visible >= 4, $"{scale} {target}: only {visible} visible points");
                    if (scale == BrickScale.Parent && target == Deck) Assert.True(preReviewWrong > 0); // Codex's blocker, reproduced
                }
            }
        }

        [Fact]
        public void Outline_OfWhatTheCutShowsIsClosed_AtEveryScaleSurfaceAndCut_CodexCaseIsParentCut3()
        {
            // Round 10 review, Codex: pre-review the outline was found against every member of the sheet and the hidden
            // members dropped afterwards, which left a gap where a shown member met a hidden one.
            var grid = Board();
            var cuts = SelectableCuts(grid);
            int outlines = 0;
            foreach (var scale in AllScales)
            {
                var level = new BrickScaleLevel(grid, scale);
                foreach (var surface in level.Surfaces)
                    foreach (int cut in cuts)
                    {
                        var outline = surface.Outline(m => BrickWalkPicking.IsShown(m, cut));
                        Assert.Equal(surface.Members.Any(m => BrickWalkPicking.IsShown(m, cut)), outline.Count > 0);
                        Assert.Equal(outline.Count, outline.Select(e => e.edge).Distinct().Count());
                        Assert.True(IsClosed(outline.Select(e => e.edge)), $"{surface}, cut {cut}: the outline is open");
                        outlines++;
                    }
            }
            _output.WriteLine($"{outlines} outlines (surface x cut), every one closed");
            var deckSheet = new BrickScaleLevel(grid, BrickScale.Parent).SurfacesOf(P(0, 1))[1];
            Assert.Equal(new[] { Deck, C(2, 2, 4), C(2, 3, 3) }, deckSheet.Members);
            var shown = deckSheet.Outline(m => BrickWalkPicking.IsShown(m, 3)).Select(e => e.edge);
            Assert.Equal(new HashSet<HexEdge3>(BrickHexGrid.Edges3(H(2, 3))), new HashSet<HexEdge3>(shown)); // only [2,3] f3 shows: its whole hexagon
            var preReview = deckSheet.Outline().Where(e => BrickWalkPicking.IsShown(e.member, 3)).Select(e => e.edge).ToList();
            Assert.False(IsClosed(preReview));
        }

        private static bool IsClosed(IEnumerable<HexEdge3> edges)
        {
            var degree = new Dictionary<HexPoint3, int>();
            foreach (var e in edges)
            {
                degree[e.A] = degree.GetValueOrDefault(e.A) + 1;
                degree[e.B] = degree.GetValueOrDefault(e.B) + 1;
            }
            return degree.Values.All(d => d % 2 == 0);
        }
    }
}
