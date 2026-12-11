using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 8 evidence, Editor closed. Owner: "Sure, we can try that first. We should also bring in the different
    /// terrain movement costs from the previous lane's generations. ... let's start with the simple examples for
    /// now." The accepted proposal: a hex cell is (column, floor) on walkable surfaces, tested on a bridge over a
    /// tunnel; this round has Walk and Blocked links only. Covers BrickTerrain.cs and BrickWalk.cs, both linked from
    /// the Unity project. The terrain costs are PROVISIONAL, not inherited: the sources searched for round 8 adopt
    /// none.
    public class BrickWalkTests
    {
        private readonly ITestOutputHelper _output;

        public BrickWalkTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static BrickWalkGrid DemoGrid() => new BrickWalkGrid(BrickTerrain.Round8Demo(), BrickTerrain.DemoColumnsList());

        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);

        // The round-8 scene's cells, worked out by hand from BrickTerrain.Round8Demo.
        private static readonly WalkCell Deck = C(1, 2, 5);
        private static readonly WalkCell TunnelCell = C(1, 2, 1);
        private static readonly WalkCell RoadSouth = C(1, 1, 1);
        private static readonly WalkCell RoadNorth = C(1, 3, 1);
        private static readonly WalkCell WayDown = C(1, 0, 2);
        private static readonly WalkCell RampWest = C(0, 2, 4);
        private static readonly WalkCell RampEast = C(2, 2, 4);
        private static readonly WalkCell Rubble = C(2, 1, 3);

        [Fact]
        public void Substrate_TheDemoScene_IsTheAuthoredCubes_InTiersOfTwoByTwoByTwoChunks()
        {
            var terrain = BrickTerrain.Round8Demo();
            // 6 ground columns x 4 x 3 + the way down 4 x 2 + road 2 x 4 x 1 + ramps 2 x 4 x 4 + bridge column 4 x 3.
            Assert.Equal(72 + 8 + 8 + 32 + 12, terrain.Count);
            Assert.Equal(0, terrain.MinY);
            Assert.Equal(4, terrain.MaxY);
            Assert.Equal(0, BrickTerrain.TierOf(0));
            Assert.Equal(0, BrickTerrain.TierOf(1));
            Assert.Equal(1, BrickTerrain.TierOf(2));
            Assert.Equal(2, BrickTerrain.TierOf(4));

            // The bridge column: tunnel floor at layer 0, air at layers 1 and 2, a rock slab at 3, the timber deck at 4.
            foreach (var cell in BrickChunkLayout.CellsOf(new BrickChunk(1, 2)))
            {
                Assert.True(terrain.TryGetKind(new BrickCube(cell.X, 0, cell.Z), out var floorKind));
                Assert.Equal(BrickTerrainKind.Tunnel, floorKind);
                Assert.False(terrain.IsSolid(cell.X, 1, cell.Z));
                Assert.False(terrain.IsSolid(cell.X, 2, cell.Z));
                Assert.True(terrain.TryGetKind(new BrickCube(cell.X, 3, cell.Z), out var slab));
                Assert.Equal(BrickTerrainKind.Rock, slab);
                Assert.True(terrain.TryGetKind(new BrickCube(cell.X, 4, cell.Z), out var deck));
                Assert.Equal(BrickTerrainKind.Timber, deck);
            }

            // Every cube lies in one of the twelve board columns, and in chunk tier 0, 1 or 2.
            var columns = new HashSet<BrickChunk>(BrickTerrain.DemoColumnsList());
            foreach (var cube in terrain.SortedCubes())
            {
                Assert.Contains(BrickChunkLayout.ChunkOf(cube.Cell), columns);
                Assert.InRange(BrickTerrain.TierOf(cube.Y), 0, 2);
            }
        }

        [Fact]
        public void Drawing_EveryTerrainCube_FillsItsOwnCell_InEveryTier_AndTierZeroMatchesRoundSeven()
        {
            var terrain = BrickTerrain.Round8Demo();
            int tierZero = 0;
            foreach (var cube in terrain.SortedCubes())
            {
                var box = BrickCubeDrawing.TieredCubeExtent(cube);
                Assert.Equal((double)cube.X, box.MinX);
                Assert.Equal((double)cube.X + 1, box.MaxX);
                Assert.Equal((double)cube.Y, box.MinY);
                Assert.Equal((double)cube.Y + 1, box.MaxY);
                Assert.Equal((double)cube.Z, box.MinZ);
                Assert.Equal((double)cube.Z + 1, box.MaxZ);
                if (cube.Y <= 1)
                {
                    var flat = BrickCubeDrawing.CubeExtent(cube);
                    Assert.Equal(flat.ToString(), box.ToString());
                    tierZero++;
                }
            }
            // Layers 0 and 1: ground columns 6 x 4 x 2, the way down 8, road 8, ramps 2 x 4 x 2, tunnel floor 4.
            Assert.Equal(48 + 8 + 8 + 16 + 4, tierZero);
        }

        [Fact]
        public void Cells_ComeFromTheCubes_TwoCellsAtTheBridgeColumn_AndNoCellOnAVerticalFace()
        {
            var grid = DemoGrid();
            var expected = new[]
            {
                C(0, 0, 3), WayDown, C(2, 0, 3),
                C(0, 1, 3), RoadSouth, Rubble,
                RampWest, TunnelCell, Deck, RampEast,
                C(0, 3, 3), RoadNorth, C(2, 3, 3),
            };
            Assert.Equal(new HashSet<WalkCell>(expected), new HashSet<WalkCell>(grid.Cells));
            Assert.Equal(13, grid.Cells.Count);

            // One horizontal position, two walkable surfaces: the tunnel floor below, the bridge deck above.
            Assert.Equal(new[] { TunnelCell, Deck }, grid.CellsIn(new BrickChunk(1, 2)).ToArray());
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, grid.Floors.ToArray());

            // Each cell stands on solid cubes with two cubes of air above, in all four cube columns of its footprint.
            foreach (var cell in grid.Cells)
                foreach (var footprint in BrickChunkLayout.CellsOf(cell.Column))
                {
                    Assert.True(grid.Terrain.IsSolid(footprint.X, cell.Floor - 1, footprint.Z));
                    for (int y = cell.Floor; y < cell.Floor + BrickWalkGrid.Headroom; y++)
                        Assert.False(grid.Terrain.IsSolid(footprint.X, y, footprint.Z));
                }

            // The rock slab's top under the deck is a top face but not a place: no headroom (the deck is on it).
            Assert.False(grid.IsStandable(new BrickChunk(1, 2), 4));
            // A wall face is never a place: the ramps are solid from layer 0 to 3, so floors 1 to 3 there are not cells.
            for (int floor = 1; floor <= 3; floor++) Assert.False(grid.IsCell(C(0, 2, floor)));
        }

        [Fact]
        public void Cells_AnUnevenFootprint_GetsNoCell()
        {
            var terrain = new BrickTerrain();
            terrain.Fill(0, 0, BrickTerrainKind.Ground, BrickTerrainKind.Ground);
            terrain.Set(new BrickCube(1, 2, 1), BrickTerrainKind.Rock); // one of the four cube columns sticks up one cube
            var grid = new BrickWalkGrid(terrain, new[] { new BrickChunk(0, 0) });
            Assert.Empty(grid.Cells);
        }

        [Fact]
        public void Links_TheFullTable_OnlyWalkAndBlocked_FourteenWalkLinks()
        {
            var grid = DemoGrid();
            var walks = new List<WalkLink>();
            int blocked = 0;
            foreach (var from in grid.Cells)
                foreach (var to in grid.Cells)
                {
                    var link = grid.Classify(from, to);
                    Assert.True(link.Kind == WalkLinkKind.Walk || link.Kind == WalkLinkKind.Blocked);
                    if (link.IsWalk) walks.Add(link);
                    else
                    {
                        blocked++;
                        Assert.Equal(0, link.CostTenths);
                        Assert.False(string.IsNullOrEmpty(link.Reason));
                    }
                    Assert.Equal(link.IsWalk, grid.Classify(to, from).IsWalk); // walking is two-way
                }
            Assert.Equal(28, walks.Count);              // 14 pairs, each both ways
            Assert.Equal(13 * 13 - 28, blocked);
            Assert.Equal(8, walks.Count(w => w.From.Floor == w.To.Floor)); // 4 level pairs
            Assert.Equal(20, walks.Count(w => Math.Abs(w.From.Floor - w.To.Floor) == 1)); // 10 one-cube steps
            foreach (var w in walks)
            {
                Assert.Contains(w.To.Column, BrickChunkLayout.Neighbours(w.From.Column));
                Assert.Equal(BrickTerrainCosts.TenthsFor(grid.TerrainOf(w.To)), w.CostTenths);
            }
            foreach (var w in walks.Where(w => Before(w.From, w.To)))
                _output.WriteLine($"walk {w.From} <-> {w.To}: {BrickTerrainCosts.Format(w.CostTenths)} onto {BrickTerrainCosts.NameOf(w.Terrain)}, " +
                                  $"{BrickTerrainCosts.Format(grid.Classify(w.To, w.From).CostTenths)} back");
        }

        private static bool Before(WalkCell a, WalkCell b) =>
            a.Column.Row != b.Column.Row ? a.Column.Row < b.Column.Row
            : a.Column.Column != b.Column.Column ? a.Column.Column < b.Column.Column : a.Floor < b.Floor;

        [Fact]
        public void Links_NoFalseHopThroughTheRoof_TheSlabBetweenDeckAndTunnelIsSolid()
        {
            var grid = DemoGrid();
            // Straight through the slab, either way: same column, other floor.
            AssertBlocked(grid.Classify(Deck, TunnelCell), "same column");
            AssertBlocked(grid.Classify(TunnelCell, Deck), "same column");
            // From the deck down into the road or tunnel beside it: four cubes, not a step.
            AssertBlocked(grid.Classify(Deck, RoadSouth), "4 cubes down");
            AssertBlocked(grid.Classify(Deck, RoadNorth), "4 cubes down");
            AssertBlocked(grid.Classify(RoadSouth, Deck), "4 cubes up");
            // The tunnel's walls: the ramps beside it are three cubes up; the ground beyond its corners two.
            AssertBlocked(grid.Classify(TunnelCell, RampWest), "3 cubes up");
            AssertBlocked(grid.Classify(TunnelCell, RampEast), "3 cubes up");
            AssertBlocked(grid.Classify(TunnelCell, C(0, 1, 3)), "2 cubes up");
            AssertBlocked(grid.Classify(TunnelCell, C(0, 3, 3)), "2 cubes up");

            // What the tunnel and the deck do connect to.
            Assert.Equal(new HashSet<WalkCell> { RoadSouth, RoadNorth }, new HashSet<WalkCell>(grid.WalkLinksFrom(TunnelCell).Select(l => l.To)));
            Assert.Equal(new HashSet<WalkCell> { RampWest, RampEast }, new HashSet<WalkCell>(grid.WalkLinksFrom(Deck).Select(l => l.To)));

            // Not adjacent, and not a cell.
            AssertBlocked(grid.Classify(WayDown, C(2, 3, 3)), "not next to it");
            AssertBlocked(grid.Classify(WayDown, C(1, 2, 4)), "not a walkable cell");
            AssertBlocked(grid.Classify(WayDown, WayDown), "already there");
        }

        [Fact]
        public void Links_HeadroomIsCheckedAtTheHigherFloor_InBothColumns()
        {
            // A one-cube step up out of a low tunnel is blocked when the tunnel's ceiling is right above.
            var terrain = new BrickTerrain();
            terrain.Fill(0, 0, BrickTerrainKind.Tunnel, null, null, BrickTerrainKind.Rock); // floor 1, ceiling at layer 3
            terrain.Fill(1, 0, BrickTerrainKind.Ground, BrickTerrainKind.Ground);            // floor 2, open sky
            var grid = new BrickWalkGrid(terrain, new[] { new BrickChunk(0, 0), new BrickChunk(1, 0) });
            var low = C(0, 0, 1);
            var high = C(1, 0, 2);
            Assert.True(grid.IsCell(low));
            Assert.True(grid.IsCell(high));
            AssertBlocked(grid.Classify(low, high), "no headroom");
            AssertBlocked(grid.Classify(high, low), "no headroom");
        }

        private static void AssertBlocked(WalkLink link, string reasonContains)
        {
            Assert.Equal(WalkLinkKind.Blocked, link.Kind);
            Assert.Contains(reasonContains, link.Reason);
        }

        [Fact]
        public void Costs_OneTableOfTerrainKinds_ProvisionalAndNotInherited()
        {
            Assert.Equal("PROVISIONAL - not inherited, awaiting owner review", BrickTerrainCosts.Provenance);
            Assert.Equal(10, BrickTerrainCosts.TenthsFor(BrickTerrainKind.Ground));
            Assert.Equal(10, BrickTerrainCosts.TenthsFor(BrickTerrainKind.Rock));
            Assert.Equal(8, BrickTerrainCosts.TenthsFor(BrickTerrainKind.Timber));
            Assert.Equal(15, BrickTerrainCosts.TenthsFor(BrickTerrainKind.Tunnel));
            Assert.Equal(20, BrickTerrainCosts.TenthsFor(BrickTerrainKind.Rubble));
            Assert.Equal(Enum.GetValues(typeof(BrickTerrainKind)).Length, BrickTerrainCosts.Table.Count); // every kind priced
            Assert.Equal("1.5", BrickTerrainCosts.Format(15));
            Assert.Equal("0.8", BrickTerrainCosts.Format(8));
            Assert.Equal("11.3", BrickTerrainCosts.Format(113));

            // A cell's terrain is read from the cubes it stands on.
            var grid = DemoGrid();
            Assert.Equal(BrickTerrainKind.Timber, grid.TerrainOf(Deck));
            Assert.Equal(BrickTerrainKind.Tunnel, grid.TerrainOf(TunnelCell));
            Assert.Equal(BrickTerrainKind.Rubble, grid.TerrainOf(Rubble));
            Assert.Equal(BrickTerrainKind.Rock, grid.TerrainOf(RampWest));
            Assert.Equal(BrickTerrainKind.Ground, grid.TerrainOf(WayDown));

            // A mixed footprint is charged at its costliest cube.
            var terrain = new BrickTerrain();
            terrain.Fill(0, 0, BrickTerrainKind.Ground);
            terrain.Set(new BrickCube(1, 0, 1), BrickTerrainKind.Rubble);
            var mixed = new BrickWalkGrid(terrain, new[] { new BrickChunk(0, 0) });
            Assert.Equal(BrickTerrainKind.Rubble, mixed.TerrainOf(C(0, 0, 1)));
        }

        /// The demo session the in-player self-test also drives: every step attempted, in order.
        public static readonly (WalkCell target, bool walks, int costTenths, string reason)[] Session =
        {
            (RoadSouth, true, 15, ""),                       // down into the sunken road
            (TunnelCell, true, 15, ""),                      // into the tunnel under the bridge (lower level)
            (Deck, false, 0, "same column"),                 // straight up through the slab: refused
            (RoadSouth, true, 15, ""),
            (WayDown, true, 10, ""),
            (C(2, 3, 3), false, 0, "not next to it"),        // too far: refused
            (C(0, 1, 3), true, 10, ""),
            (RampWest, true, 10, ""),
            (Deck, true, 8, ""),                             // onto the timber deck (upper level)
            (TunnelCell, false, 0, "same column"),           // straight down through the slab: refused
            (RoadSouth, false, 0, "4 cubes down"),           // off the bridge into the road: refused
            (RampEast, true, 10, ""),
            (Rubble, true, 20, ""),
        };

        [Fact]
        public void Movement_PreviewEqualsActual_RefusalsChangeNothing_AndTheSessionTotalsUp()
        {
            var grid = DemoGrid();
            var walker = new BrickWalker(grid, WayDown);
            var seen = new HashSet<int>();
            _output.WriteLine("from | to | terrain | preview | actual | total | result | before (pos, spent, steps) | after");
            int index = 0;
            foreach (var (target, walks, cost, reason) in Session)
            {
                // Round 12: a turn's movement is 8.0. By step 9 the turn has paid 7.5, so the deck's 0.8 would be refused
                // for want of movement; the session ends the turn there first (refresh only ever by EndTurn).
                if (++index == 9)
                {
                    Assert.Equal(BrickWalker.AllowanceTenths - 75, walker.RemainingTenths);
                    Assert.Contains("not enough movement left", walker.TryStep(target).Reason); // refused for the pool...
                    Assert.Equal(1, walker.Turn);
                    walker.EndTurn();                                                             // ...until the turn ends
                    Assert.Equal((2, BrickWalker.AllowanceTenths), (walker.Turn, walker.RemainingTenths));
                }
                var before = (walker.Position, walker.SpentTenths, walker.Steps);
                var preview = walker.Preview(target);
                Assert.Equal(before, (walker.Position, walker.SpentTenths, walker.Steps)); // a preview changes nothing
                var link = walker.TryStep(target);
                var after = (walker.Position, walker.SpentTenths, walker.Steps);

                Assert.Equal(walks, link.IsWalk);
                Assert.Equal(preview.Kind, link.Kind);
                Assert.Equal(preview.CostTenths, link.CostTenths);                     // preview == actual
                if (walks)
                {
                    Assert.Equal(cost, link.CostTenths);
                    Assert.Equal(link.CostTenths, after.SpentTenths - before.SpentTenths); // spent exactly the preview
                    Assert.Equal(target, after.Position);
                    Assert.Equal(before.Steps + 1, after.Steps);
                    seen.Add(link.CostTenths);
                }
                else
                {
                    Assert.Contains(reason, link.Reason);
                    Assert.Equal(before, after);                                          // a refusal changes nothing
                }
                _output.WriteLine($"{before.Position} | {target} | {(walks ? BrickTerrainCosts.NameOf(link.Terrain) : "-")} | " +
                                  $"{(preview.IsWalk ? BrickTerrainCosts.Format(preview.CostTenths) : "blocked")} | " +
                                  $"{(walks ? BrickTerrainCosts.Format(after.SpentTenths - before.SpentTenths) : "0")} | " +
                                  $"{BrickTerrainCosts.Format(after.SpentTenths)} | {(walks ? "walked" : "refused: " + link.Reason)} | " +
                                  $"({before.Position}, {BrickTerrainCosts.Format(before.SpentTenths)}, {before.Steps}) | " +
                                  $"({after.Position}, {BrickTerrainCosts.Format(after.SpentTenths)}, {after.Steps})");
            }
            Assert.Equal(Rubble, walker.Position);
            Assert.Equal(9, walker.Steps);
            Assert.Equal(113, walker.SpentTenths);
            Assert.Equal(BrickWalker.AllowanceTenths - (8 + 10 + 20), walker.RemainingTenths); // turn 2 paid deck, ramp, rubble
            Assert.Equal(new HashSet<int> { 8, 10, 15, 20 }, seen); // four different costs in one session
        }

        [Fact]
        public void Picking_RaysHitTheRealCubes_AndFindTheRightFloor_TheCutawayIsAView()
        {
            var grid = DemoGrid();
            const int none = BrickWalkPicking.NoCut;
            // Straight down onto the bridge column (inside cube (2, -, 4) of [1,2]).
            Assert.Equal(Deck, Pick(grid, 2.5, 20, 4.5, 0, -1, 0, none));
            // The cutaway hides layers 3 and up: the same ray now meets the tunnel floor.
            Assert.Equal(TunnelCell, Pick(grid, 2.5, 20, 4.5, 0, -1, 0, 3));
            // Hiding only the deck leaves the slab's top, which is not a place: nothing is picked.
            Assert.Null(Pick(grid, 2.5, 20, 4.5, 0, -1, 0, 4));
            // A low ray into the tunnel mouth from the road picks the tunnel floor, not the deck above it.
            Assert.Equal(TunnelCell, Pick(grid, 3.5, 2.5, 3.5, -0.25, -1, 1, none));
            // A wall face is not a place: a level ray into the west ramp's side picks nothing.
            Assert.False(grid.Terrain.Raycast(-1, 3.5, 4.5, 1, 0, 0, none, out var side) && side.IsTopFace);
            Assert.True(grid.Terrain.Raycast(-1, 3.5, 4.5, 1, 0, 0, none, out side));
            Assert.Equal(-1, side.NormalX);
            Assert.Null(Pick(grid, -1, 3.5, 4.5, 1, 0, 0, none));
            // Past the board: nothing at all.
            Assert.Null(Pick(grid, -0.5, 20, 4.5, 0, -1, 0, none));

            // Every cell, picked straight down at the middle of one of its cubes, with the cutaway just above it.
            foreach (var cell in grid.Cells)
            {
                var origin = BrickChunkLayout.OriginOf(cell.Column);
                Assert.Equal(cell, Pick(grid, origin.X + 0.5, 20, origin.Z + 0.5, 0, -1, 0, cell.Floor));
                Assert.True(BrickWalkPicking.IsShown(cell, cell.Floor));
                Assert.False(BrickWalkPicking.IsShown(cell, cell.Floor - 1));
            }
        }

        private static WalkCell? Pick(BrickWalkGrid grid, double ox, double oy, double oz, double dx, double dy, double dz, int cut) =>
            BrickWalkPicking.Pick(grid, ox, oy, oz, dx, dy, dz, cut, out _, out _);

        [Fact]
        public void View_TheCutawayIsAView_NoCellOrLinkChanges_AndNoHiddenCellIsEverPicked()
        {
            // A2: the rules are 3D and a cut-away picture is only a view of them. In this pure layer a view is just
            // Pick's hideFromLayer argument, and nothing here can reach a walker (Pick takes none). That the real
            // C/V key handler spends nothing is checked in the player, through the key path, by
            // BrickChunkSelfTest.CheckView. (Round 8 review: this test used to assert an untouched walker, which
            // could not fail.)
            var grid = DemoGrid();
            var cellsBefore = grid.Cells.ToArray();
            var linksBefore = grid.Cells.SelectMany(a => grid.Cells.Select(b => grid.Classify(a, b)))
                                        .Select(l => (l.From, l.To, l.Kind, l.CostTenths, l.Reason)).ToArray();
            foreach (var cut in new[] { 4, 3, 2, 1, BrickWalkPicking.NoCut, 3 })
            {
                // Rays over the whole board, straight down and slanted like the demo camera's: whatever they pick
                // is shown at this cut. A hidden cell is never picked.
                int picked = 0;
                var seen = new HashSet<WalkCell>();
                for (double x = -0.75; x <= 7.75; x += 0.25)
                    for (double z = -0.75; z <= 8.75; z += 0.25)
                        foreach (var (dx, dy, dz) in new[] { (0.0, -1.0, 0.0), (0.0, -1.0, 0.6) })
                        {
                            var cell = Pick(grid, x - dx * 20, 20, z - dz * 20, dx, dy, dz, cut);
                            if (!cell.HasValue) continue;
                            picked++;
                            seen.Add(cell.Value);
                            Assert.True(BrickWalkPicking.IsShown(cell.Value, cut), $"{cell} picked with the cutaway at {cut}");
                        }
                Assert.True(picked > 0);
                // The deck is pickable only with nothing above floor 4 hidden; a cut at floor 3 or deeper exposes
                // the tunnel floor to rays from above.
                Assert.Equal(cut > 4, seen.Contains(Deck));
                if (cut <= 3) Assert.Contains(TunnelCell, seen);
            }
            Assert.Equal(cellsBefore, grid.Cells.ToArray());
            var linksAfter = grid.Cells.SelectMany(a => grid.Cells.Select(b => grid.Classify(a, b)))
                                       .Select(l => (l.From, l.To, l.Kind, l.CostTenths, l.Reason)).ToArray();
            Assert.Equal(linksBefore, linksAfter);
        }

        [Fact]
        public void Picking_TheOutlineDecides_EvenOverANeighboursCube_ElseTheCubesOwnColumn()
        {
            var grid = DemoGrid();
            const int none = BrickWalkPicking.NoCut;
            // (1.05, 2.2) lies inside [0,0]'s hexagon (its north tip reaches z = 2 1/3) but over a cube of [0,1]'s
            // footprint. Both are open ground at floor 3, so the drawn outline decides: [0,0] f3.
            Assert.Equal(new BrickChunk(0, 0), BrickHexGrid.Pick(1.05, 2.2));
            var cell = BrickWalkPicking.Pick(grid, 1.05, 20, 2.2, 0, -1, 0, none, out var hit, out _);
            Assert.Equal(new BrickChunk(0, 1), BrickChunkLayout.ChunkOf(hit.Cube.Cell));
            Assert.Equal(C(0, 0, 3), cell);
            // (2.95, 2.1) lies inside [1,0]'s hexagon, over [0,1]'s ground at floor 3; [1,0]'s own cell is at floor
            // 2, so the outline has no cell at floor 3 and the hit cube's own column decides: [0,1] f3.
            Assert.Equal(new BrickChunk(1, 0), BrickHexGrid.Pick(2.95, 2.1));
            cell = BrickWalkPicking.Pick(grid, 2.95, 20, 2.1, 0, -1, 0, none, out hit, out _);
            Assert.Equal(new BrickChunk(0, 1), BrickChunkLayout.ChunkOf(hit.Cube.Cell));
            Assert.Equal(C(0, 1, 3), cell);
        }

        [Fact]
        public void Picking_AnUndersideIsNotAPlace_ARayUpFromTheTunnelMeetsTheSlabAndPicksNothing()
        {
            var grid = DemoGrid();
            // From the tunnel's air (layers 1 and 2 of [1,2]) straight up: the first cube met is the rock slab at
            // layer 3, from below. An underside is never a place.
            var cell = BrickWalkPicking.Pick(grid, 3.5, 1.5, 5.5, 0, 1, 0, BrickWalkPicking.NoCut, out var hit, out bool any);
            Assert.True(any);
            Assert.Equal(new BrickCube(3, 3, 5), hit.Cube);
            Assert.Equal(-1, hit.NormalY);
            Assert.False(hit.IsTopFace);
            Assert.Null(cell);
        }

        [Fact]
        public void Overlay_WithACutaway_OutlinesExactlyTheShownCells_WithTheSameEdges()
        {
            var grid = DemoGrid();
            var all = grid.OutlineEdges(null);
            foreach (var cut in new[] { 4, 3, 2, 1, BrickWalkPicking.NoCut })
            {
                var shown = grid.OutlineEdges(c => BrickWalkPicking.IsShown(c, cut));
                // The same edges, styles and floors as with everything shown, less the hidden cells' own.
                Assert.Equal(all.Where(e => BrickWalkPicking.IsShown(e.Cell, cut)).Select(e => (e.Cell, e.Index, e.Edge, e.Style)),
                             shown.Select(e => (e.Cell, e.Index, e.Edge, e.Style)));
                Assert.Equal(grid.Cells.Where(c => BrickWalkPicking.IsShown(c, cut)).ToHashSet(), shown.Select(e => e.Cell).ToHashSet());
            }
            // At floor 3: the tunnel and the road are outlined; the bridge deck and both ramps are not.
            var at3 = grid.OutlineEdges(c => BrickWalkPicking.IsShown(c, 3)).Select(e => e.Cell).ToHashSet();
            Assert.Equal(10, at3.Count);
            Assert.Contains(TunnelCell, at3);
            Assert.DoesNotContain(Deck, at3);
            Assert.DoesNotContain(RampWest, at3);
            Assert.DoesNotContain(RampEast, at3);
        }

        [Fact]
        public void Overlay_EachCellOutlinedAtItsOwnFloor_LedgeMarksWhereFloorsDiffer()
        {
            var grid = DemoGrid();
            var edges = grid.OutlineEdges(null);
            Assert.Equal(4, edges.Count(e => e.Style == WalkEdgeStyle.Level));  // shared, drawn once
            Assert.Equal(20, edges.Count(e => e.Style == WalkEdgeStyle.Step));  // one-cube steps, each side at its own floor
            Assert.Equal(50, edges.Count(e => e.Style == WalkEdgeStyle.Ledge)); // no walking across
            Assert.Equal(74, edges.Count);
            // Nothing drawn twice at the same height.
            Assert.Equal(edges.Count, edges.Select(e => (e.Edge, e.Cell.Floor)).Distinct().Count());
            // Every cell's six edges are all accounted for: Level edges once per pair, the rest once per side.
            Assert.Equal(13 * 6, edges.Count + edges.Count(e => e.Style == WalkEdgeStyle.Level));

            // The tunnel: level with the road both ways, walls on the other four sides.
            var tunnel = Enumerable.Range(0, 6).Select(i => grid.StyleOf(TunnelCell, i)).ToArray();
            Assert.Equal(new[] { WalkEdgeStyle.Level, WalkEdgeStyle.Ledge, WalkEdgeStyle.Level,
                                 WalkEdgeStyle.Ledge, WalkEdgeStyle.Ledge, WalkEdgeStyle.Ledge }, tunnel);
            // The deck: a step down to each ramp (east, west), ledges everywhere else.
            var deck = Enumerable.Range(0, 6).Select(i => grid.StyleOf(Deck, i)).ToArray();
            Assert.Equal(new[] { WalkEdgeStyle.Ledge, WalkEdgeStyle.Step, WalkEdgeStyle.Ledge,
                                 WalkEdgeStyle.Ledge, WalkEdgeStyle.Step, WalkEdgeStyle.Ledge }, deck);

            // A Level edge always joins two cells at that floor; a Step edge always has a walkable cell one cube away.
            foreach (var e in edges)
            {
                var across = BrickHexGrid.NeighbourAcross(e.Cell.Column, e.Index);
                var there = grid.CellsIn(across);
                if (e.Style == WalkEdgeStyle.Level) Assert.Contains(there, c => c.Floor == e.Cell.Floor);
                if (e.Style == WalkEdgeStyle.Step) Assert.Contains(there, c => Math.Abs(c.Floor - e.Cell.Floor) == 1 && grid.Classify(e.Cell, c).IsWalk);
                if (e.Style == WalkEdgeStyle.Ledge) Assert.DoesNotContain(there, c => grid.Classify(e.Cell, c).IsWalk);
            }
            _output.WriteLine($"outline edges: {edges.Count(e => e.Style == WalkEdgeStyle.Level)} level, " +
                              $"{edges.Count(e => e.Style == WalkEdgeStyle.Step)} step, {edges.Count(e => e.Style == WalkEdgeStyle.Ledge)} ledge");
        }
    }
}
