using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 14 (owner: hexes must match chunks one to one at x16..x128; the home board and the world round it one seamless,
    /// walkable surface, coarser as you zoom out; a clicked route walked a turn at a time; movement at every scale, with longer
    /// turns as the scale grows). Requirement conformance first, then this world's numbers (characterization), pinned so the
    /// player self-test's expectations are checked here first.
    public class BrickRound14Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickRound14Tests(ITestOutputHelper output) { _output = output; }

        private static readonly BrickTerrain BoardTerrain = BrickTerrain.Round10Board();
        private static readonly List<BrickChunk> BoardColumns = BrickTerrain.Round10ColumnsList();
        private static readonly BrickWalkGrid Board = new BrickWalkGrid(BoardTerrain, BoardColumns);
        private static readonly BrickWorld World = new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private static readonly WalkCell Start = new WalkCell(new BrickChunk(1, 0), 2); // the marker's start

        // ------------------------------------------------------------------ the world (conformance)

        [Fact]
        public void Conformance_TheBoardInsideTheWorld_IsRound10sBoardExactly()
        {
            Assert.Equal(181, World.BoardGrid.Cells.Count);
            int links = 0;
            foreach (var column in BoardColumns)
            {
                Assert.Equal(Board.CellsIn(column), World.DetailGrid.CellsIn(column));
                Assert.Equal(Board.CellsIn(column), World.CellsIn(column));
                foreach (var cell in Board.CellsIn(column))
                    foreach (var n in BrickChunkLayout.Neighbours(column))
                    {
                        if (!World.IsBoard(n)) continue;
                        foreach (var other in Board.CellsIn(n))
                        {
                            var a = Board.Classify(cell, other);
                            var b = World.Classify(cell, other);
                            Assert.Equal((a.Kind, a.CostTenths, a.Reason), (b.Kind, b.CostTenths, b.Reason));
                            if (a.IsWalk) links++;
                        }
                    }
            }
            Assert.Equal(878, links); // round 8-13's board links, unchanged
            Assert.Equal(2, World.CheapCellDiscountTenths); // the one timber deck (0.8 against open ground's 1.0)
        }

        [Fact]
        public void Conformance_TheDetailGrid_IsTheWorld_InsideTheDetailRegion_AndTheSameRuleBeyondIt()
        {
            var (minC, maxC, minR, maxR) = World.DetailRange;
            int columns = 0, cells = 0, links = 0, crossing = 0;
            for (int r = minR - 1; r <= maxR + 1; r++)
                for (int c = minC - 1; c <= maxC + 1; c++)
                {
                    var column = new BrickChunk(c, r);
                    var here = World.CellsIn(column);
                    if (World.IsDetail(column))
                    {
                        columns++;
                        Assert.Equal(World.DetailGrid.CellsIn(column), here);
                    }
                    else
                    {
                        Assert.Single(here);
                        Assert.Equal(World.ExtensionFloor(column), here[0].Floor);
                    }
                    cells += here.Count;
                    foreach (var cell in here)
                    {
                        // the search's fast enumeration is exactly Classify's Walk links
                        var viaClassify = BrickChunkLayout.Neighbours(cell.Column).SelectMany(n => World.CellsIn(n))
                                                          .Select(o => World.Classify(cell, o)).Where(l => l.IsWalk)
                                                          .Select(l => (l.To, l.CostTenths)).ToList();
                        Assert.Equal(viaClassify, World.WalkLinksFrom(cell).Select(l => (l.To, l.CostTenths)).ToList());
                    }
                    foreach (var cell in here)
                        foreach (var link in World.WalkLinksFrom(cell))
                        {
                            links++;
                            // the same answer from the other side (walk links are symmetric in kind)
                            Assert.True(World.Classify(link.To, cell).IsWalk);
                            if (World.IsDetail(cell.Column) != World.IsDetail(link.To.Column)) crossing++;
                            if (World.IsDetail(cell.Column) && World.IsDetail(link.To.Column))
                                Assert.Equal(World.DetailGrid.Classify(cell, link.To).CostTenths, link.CostTenths);
                        }
                }
            _output.WriteLine($"detail columns {columns}, cells (with the edge round it) {cells}, walk links {links}, across the detail edge {crossing}");
            Assert.Equal((maxC - minC + 1) * (maxR - minR + 1), columns);
            Assert.True(crossing > 0);
        }

        [Fact]
        public void Conformance_TheOldEdgeIsNotAFence_WalkLinksCrossItOnEverySide_AndARouteCrossesAndArrives()
        {
            var (minC, maxC, minR, maxR) = World.BoardRange;
            var sides = new Dictionary<string, int> { ["south"] = 0, ["north"] = 0, ["west"] = 0, ["east"] = 0 };
            int seamPairs = 0, walkable = 0;
            foreach (var column in BoardColumns)
                foreach (var n in BrickChunkLayout.Neighbours(column))
                {
                    if (World.IsBoard(n)) continue;
                    seamPairs++;
                    var top = World.CellsIn(column).Last();
                    var ext = World.CellsIn(n)[0];
                    if (!World.Classify(top, ext).IsWalk) continue;
                    walkable++;
                    if (n.Row < minR) sides["south"]++;
                    else if (n.Row > maxR) sides["north"]++;
                    else if (n.Column < column.Column) sides["west"]++;
                    else sides["east"]++;
                }
            _output.WriteLine($"seam pairs {seamPairs}, walkable {walkable}: " + string.Join(", ", sides.Select(p => $"{p.Key} {p.Value}")));
            Assert.All(sides.Values, v => Assert.True(v >= 5, "each side of the old board has walkable crossings"));
            // A route from the start out past the south edge, committed and walked a turn at a time, arrives.
            var walker = new BrickWalker(World, Start);
            var target = World.CellsIn(new BrickChunk(2, minR - 6))[0];
            var plan = walker.Plan(target);
            Assert.True(plan.Kind == WalkPlanKind.Move || plan.Kind == WalkPlanKind.TooFar, plan.Reason);
            int crossesAt = -1;
            for (int i = 0; i + 1 < plan.Path.Count; i++)
                if (World.IsBoard(plan.Path[i].Column) && !World.IsBoard(plan.Path[i + 1].Column)) { crossesAt = i; break; }
            Assert.True(crossesAt >= 0, "the path leaves the old board");
            var costs = TurnForecast.StepCostsOf(World, plan.Path);
            _output.WriteLine($"route {plan}; crosses after step {crossesAt}: {plan.Path[crossesAt]} -> {plan.Path[crossesAt + 1]}; costs {string.Join(" ", costs)}");
            var first = walker.Issue(target);
            Assert.True(first.Accepted);
            int guard = 0;
            while (walker.HasOrder && guard++ < 20) walker.AdvanceTurn(0);
            Assert.Equal(target, walker.Position);
            Assert.Equal(1, walker.OrdersArrived);
            Assert.Equal(plan.CostTenths, walker.SpentTenths);
        }

        [Fact]
        public void Conformance_TheGroundContinuesTheBoard_AndHasNoCliffsOfItsOwn()
        {
            // The relief's slope bound keeps two neighbouring columns' centres under one cube apart before rounding.
            Assert.True(BrickWorld.ReliefSlopeBound * Math.Sqrt(5) < 1.0, $"slope bound {BrickWorld.ReliefSlopeBound}");
            // Next to the board: the ground is within one cube of the board's edge floor unless the board's own cliffs force it.
            int pairs = 0, within = 0;
            var cliffs = new List<string>();
            foreach (var column in BoardColumns)
                foreach (var n in BrickChunkLayout.Neighbours(column))
                {
                    if (World.IsBoard(n)) continue;
                    pairs++;
                    int top = World.TopFloor(column), f = World.ExtensionFloor(n);
                    if (Math.Abs(top - f) <= 1) { within++; continue; }
                    // A continued cliff: some other board column within reach of n disagrees with this one by more than their distance.
                    bool forced = BoardColumns.Any(e => Math.Abs(World.TopFloor(e) - top) > BrickWorld.HexDistance(e, column) &&
                                                        BrickWorld.HexDistance(e, n) <= 2);
                    Assert.True(forced, $"{column} f{top} next to {n} f{f}: a step the board does not force");
                    cliffs.Add($"{column} f{top} | {n} f{f}");
                }
            _output.WriteLine($"seam pairs {pairs}, within one cube {within}; continued cliffs {cliffs.Count}: {string.Join("; ", cliffs.Take(12))}");
            // Off the board, every neighbouring pair of columns is a walkable step (no cliffs), over a wide square and far samples.
            int checkedPairs = 0;
            for (int r = -120; r <= 120; r++)
                for (int c = -120; c <= 120; c++)
                {
                    var p = new BrickChunk(c, r);
                    if (World.IsBoard(p)) continue;
                    int fp = World.ExtensionFloor(p);
                    foreach (var q in new[] { new BrickChunk(c + 1, r), BrickChunkLayout.Neighbours(p)[4], BrickChunkLayout.Neighbours(p)[5] })
                    {
                        if (World.IsBoard(q)) continue;
                        Assert.True(Math.Abs(fp - World.ExtensionFloor(q)) <= 1, $"{p} {fp} vs {q} {World.ExtensionFloor(q)}");
                        checkedPairs++;
                    }
                }
            var rng = new Random(14);
            for (int n = 0; n < 20000; n++)
            {
                var p = new BrickChunk(rng.Next(-790, 790), rng.Next(-790, 790));
                if (World.IsBoard(p)) continue;
                foreach (var q in BrickChunkLayout.Neighbours(p))
                {
                    if (World.IsBoard(q)) continue;
                    Assert.True(Math.Abs(World.ExtensionFloor(p) - World.ExtensionFloor(q)) <= 1);
                    checkedPairs++;
                }
            }
            _output.WriteLine($"neighbouring ground pairs checked: {checkedPairs}, every one a walkable step");
        }

        // ------------------------------------------------------------------ one surface, coarser with the zoom (conformance)

        /// An oracle written apart from SampleBox: the mean of TopFloor over the s x s cells round (x, z), every cell up to 8 a side.
        private static double BoxMean(double s, double x, double z)
        {
            int n = (int)Math.Round(s), m = Math.Min(n, BrickOverviewTerrain.MaxBoxSamplesPerAxis);
            double stride = (double)n / m, sum = 0;
            for (int i = 0; i < m; i++)
                for (int j = 0; j < m; j++)
                {
                    int cx = (int)Math.Floor(x - s / 2 + (i + 0.5) * stride), cz = (int)Math.Floor(z - s / 2 + (j + 0.5) * stride);
                    var column = BrickChunkLayout.ChunkOf(new BrickCell(cx, cz));
                    sum += World.IsBoard(column) ? Board.CellsIn(column).Last().Floor : World.ExtensionFloor(column);
                }
            return sum / (m * m);
        }

        [Fact]
        public void Conformance_OneSurface_TheBoardAndTheWorldAreSampledByOneRule_AtEveryStep()
        {
            for (int k = 3; k <= 7; k++)
            {
                var grid = BrickOverviewTerrain.BuildGrid(World, k, BrickWorld.LandmarkX, BrickWorld.LandmarkZ);
                Assert.Equal(Math.Pow(2, k - 2), grid.Spacing);
                Assert.Equal(97 * 97, grid.PointCount);
                int over = 0, mixed = 0;
                double worst = 0;
                for (int j = 0; j < grid.Size; j++)
                    for (int i = 0; i < grid.Size; i++)
                    {
                        double x = grid.X0 + i * grid.Spacing, z = grid.Z0 + j * grid.Spacing;
                        double want = BoxMean(grid.Spacing, x, z);
                        worst = Math.Max(worst, Math.Abs(grid.HeightOfPoint(i, j) - want));
                        var (_, _, share) = BrickOverviewTerrain.SampleBox(World, grid.Spacing, x, z);
                        if (share > 0) over++;
                        if (share > 0 && share < 1) mixed++;
                    }
                Assert.True(worst < 1e-9, $"step {k}: drawn height differs from the box mean by {worst}");
                // Every drawn triangle faces up (the winding is clockwise seen from above): no flipped normal anywhere.
                int down = 0;
                foreach (var band in grid.TrianglesByBand)
                    for (int t = 0; t < band.Count; t += 3)
                    {
                        var (ax, ay, az) = grid.Point(band[t]); var (bx, by, bz) = grid.Point(band[t + 1]); var (cx, cy, cz) = grid.Point(band[t + 2]);
                        double ny = (bz - az) * (cx - ax) - (bx - ax) * (cz - az);
                        if (ny <= 0) down++;
                    }
                Assert.Equal(0, down);
                _output.WriteLine($"step {k}: spacing {grid.Spacing}, points over the board {over} (of them straddling the old edge {mixed}); " +
                                  $"triangles {grid.DrawnTriangles}: board {grid.BoardTriangles}, world {grid.WorldTriangles}");
            }
        }

        [Fact]
        public void Conformance_TheSeam_AtEveryStep_NoGapNoStepBeyondTheBoardsOwn()
        {
            // Along the old edge, the drawn surface is continuous (one mesh) and its rise between neighbouring samples across the
            // edge is never more than the box means allow: bounded here as the largest drawn slope across the seam versus away from it.
            for (int k = 3; k <= 7; k++)
            {
                var grid = BrickOverviewTerrain.BuildGrid(World, k, BrickWorld.LandmarkX, BrickWorld.LandmarkZ);
                double seam = 0, away = 0;
                for (int j = 0; j + 1 < grid.Size; j++)
                    for (int i = 0; i + 1 < grid.Size; i++)
                    {
                        double x = grid.X0 + i * grid.Spacing, z = grid.Z0 + j * grid.Spacing;
                        var (_, _, s0) = BrickOverviewTerrain.SampleBox(World, grid.Spacing, x, z);
                        foreach (var (di, dj) in new[] { (1, 0), (0, 1) }) // review (Codex 8): both directions
                        {
                            var (_, _, s1) = BrickOverviewTerrain.SampleBox(World, grid.Spacing, x + di * grid.Spacing, z + dj * grid.Spacing);
                            double rise = Math.Abs(grid.HeightOfPoint(i + di, j + dj) - grid.HeightOfPoint(i, j)) / grid.Spacing;
                            if ((s0 > 0) != (s1 > 0) || (s0 > 0 && s0 < 1)) seam = Math.Max(seam, rise);
                            else away = Math.Max(away, rise);
                        }
                    }
                _output.WriteLine($"step {k}: largest drawn slope across the old edge (x and z) {seam:0.###} cubes per cube, elsewhere {away:0.###}");
                // Not "no steeper": the board's own mesas and road make its edge steeper at some steps; bounded by the board's own steps.
                Assert.True(seam <= 2.0 + 1e-9, $"step {k}: the drawn slope across the old edge is at most two cubes per cube (the board's own cliffs)");
            }
        }

        // ------------------------------------------------------------------ one actionable cell per step (conformance)

        /// The fine columns a level-L column owns (round 10's stagger rule, recursively).
        private static List<(int c, int r)> Members(int level, int column, int row)
        {
            var cols = new List<(int, int)> { (column, row) };
            for (int l = level; l > 1; l--)
            {
                var next = new List<(int, int)>();
                foreach (var (c, r) in cols) next.AddRange(BrickScales.ChildColumns(c, r));
                cols = next;
            }
            return cols;
        }

        [Fact]
        public void Conformance_OneActionableCellPerStep_EachHexIsExactlyOneChunk_CentreAndArea()
        {
            var rng = new Random(1414);
            for (int k = 0; k <= 7; k++)
            {
                int level = k + 1;
                for (int n = 0; n < (k >= 6 ? 3 : 12); n++)
                {
                    int column = rng.Next(-6, 6), row = rng.Next(-6, 6);
                    var members = Members(level, column, row);
                    Assert.Equal(1 << (2 * k), members.Count);
                    double mx = members.Average(m => BrickHexGrid.Centre3(new BrickChunk(m.c, m.r)).X3 / 3.0);
                    double mz = members.Average(m => BrickHexGrid.Centre3(new BrickChunk(m.c, m.r)).Z3 / 3.0);
                    var (cx, cz) = BrickScaleLadder.VisualCentre(k, column, row);
                    Assert.True(Math.Abs(mx - cx) < 1e-9 && Math.Abs(mz - cz) < 1e-9, $"step {k} [{column},{row}]: hex centre ({cx},{cz}) vs chunk ({mx},{mz})");
                    Assert.Equal((column, row), BrickScaleLadder.ActionableCellAt(k, cx, cz));
                    // the lit cube is centred on the hex, as wide as the hex, and the hex's area is the chunk footprint's
                    var cube = BrickScaleLadder.VisualCube(k, column, row, 0);
                    Assert.Equal(cx, (cube.x0 + cube.x1) / 2, 9);
                    Assert.Equal(cz, (cube.z0 + cube.z1) / 2, 9);
                    Assert.Equal(BrickScaleLadder.VisualCubeSize(k), cube.x1 - cube.x0, 9);
                    double area = 0;
                    var v = BrickScaleLadder.VisualCorners(k, column, row);
                    for (int i = 0; i < 6; i++) area += v[i].x * v[(i + 1) % 6].z - v[(i + 1) % 6].x * v[i].z;
                    Assert.Equal(Math.Pow(BrickScaleLadder.VisualCubeSize(k), 2), Math.Abs(area) / 2, 6);
                }
            }
        }

        [Fact]
        public void Conformance_OneActionableCellPerStep_EdgeAndParityPoints_AndSteps0To2AreRound10sCells()
        {
            var rng = new Random(77);
            for (int k = 0; k <= 7; k++)
            {
                double s = BrickScaleLadder.VisualFactor(k);
                for (int n = 0; n < 40; n++)
                {
                    int column = rng.Next(-20, 20), row = rng.Next(-20, 20); // both row parities
                    var v = BrickScaleLadder.VisualCorners(k, column, row);
                    var (cx, cz) = BrickScaleLadder.VisualCentre(k, column, row);
                    for (int e = 0; e < 6; e++)
                    {
                        double mx = (v[e].x + v[(e + 1) % 6].x) / 2, mz = (v[e].z + v[(e + 1) % 6].z) / 2;
                        double dx = mx - cx, dz = mz - cz, len = Math.Sqrt(dx * dx + dz * dz);
                        var inside = BrickScaleLadder.ActionableCellAt(k, mx - dx / len * 0.01 * s, mz - dz / len * 0.01 * s);
                        var outside = BrickScaleLadder.ActionableCellAt(k, mx + dx / len * 0.01 * s, mz + dz / len * 0.01 * s);
                        Assert.Equal((column, row), inside);
                        var across = BrickHexGrid.NeighbourAcross(new BrickChunk(column, row), e);
                        Assert.Equal((across.Column, across.Row), outside);
                    }
                }
            }
            // Steps 0..2: the one function is round 10's pick, and its corners are round 10's glyphs.
            for (int n = 0; n < 3000; n++)
            {
                double x = rng.NextDouble() * 80 - 40, z = rng.NextDouble() * 80 - 40;
                Assert.Equal(BrickHexGrid.Pick(x, z), new BrickChunk(BrickScaleLadder.ActionableCellAt(0, x, z).column, BrickScaleLadder.ActionableCellAt(0, x, z).row));
                for (int k = 1; k <= 2; k++)
                {
                    var cell = BrickScales.PickCell((BrickScale)k, x, z);
                    Assert.Equal((cell.Column, cell.Row), BrickScaleLadder.ActionableCellAt(k, x, z));
                    var glyph = BrickScales.GlyphVertices6(cell);
                    var corners = BrickScaleLadder.VisualCorners(k, cell.Column, cell.Row);
                    for (int i = 0; i < 6; i++)
                    {
                        Assert.Equal(glyph[i].X, corners[i].x, 9);
                        Assert.Equal(glyph[i].Z, corners[i].z, 9);
                    }
                }
            }
        }

        [Fact]
        public void Conformance_TheDestinationOfACoarseCell_IsTheTopOfTheFineColumnAtItsCentre_InsideTheCell()
        {
            for (int k = 3; k <= 7; k++)
                for (int column = -3; column <= 3; column++)
                    for (int row = -3; row <= 3; row++)
                    {
                        var centre = BrickScaleLadder.CentreColumn(k, column, row);
                        // the centre's fine column is owned by the cell (the chunk), so the unit lands inside the hex it was sent to
                        var (c, r) = (centre.Column, centre.Row);
                        for (int l = 1; l < k + 1; l++) (c, r) = BrickScales.ParentColumn(c, r);
                        Assert.Equal((column, row), (c, r));
                    }
        }

        // ------------------------------------------------------------------ time tiers (conformance)

        [Fact]
        public void Conformance_TimeTiers_SwitchBetweenX8AndX16_AndBetweenX64AndX128_OneHexPerTurnWhereEachBegins()
        {
            Assert.Equal(new[] { 0, 0, 0, 0, 1, 1, 1, 2 }, Enumerable.Range(0, 8).Select(BrickScaleLadder.TimeTierAt).ToArray());
            Assert.Equal((80, 160, 1280), (BrickScaleLadder.TurnAllowanceTenths(0), BrickScaleLadder.TurnAllowanceTenths(1), BrickScaleLadder.TurnAllowanceTenths(2)));
            Assert.Equal((1m, 2m, 16m), (BrickScaleLadder.TurnLengthInBaseTurns(0), BrickScaleLadder.TurnLengthInBaseTurns(1), BrickScaleLadder.TurnLengthInBaseTurns(2)));
            // One hex per turn on open ground: at x8 (the last step before the first switch), at x16 and at x128 (where tiers begin).
            Assert.Equal(1m, BrickScaleLadder.HexesPerTurnOnOpenGround(3, 0));
            Assert.Equal(1m, BrickScaleLadder.HexesPerTurnOnOpenGround(4, 1));
            Assert.Equal(1m, BrickScaleLadder.HexesPerTurnOnOpenGround(7, 2));
            _output.WriteLine(BrickScaleLadder.TimeTierTable());
            // Not an eight-fold multiplication: 8.0 x 8 x 8 would be 64.0 and 512.0.
            Assert.NotEqual(640, BrickScaleLadder.TurnAllowanceTenths(1));
            Assert.NotEqual(5120, BrickScaleLadder.TurnAllowanceTenths(2));
        }

        [Fact]
        public void Conformance_TheTierIsLatchedAtTheTurnsStart_NoMovementIsCreatedOrLost_AcrossAnySequence()
        {
            var rng = new Random(2024);
            var walker = new BrickWalker(World, Start);
            int walkedCost = 0;
            var destinations = new List<WalkCell>();
            foreach (var (c, r) in new[] { (2, 6), (-14, -12), (20, 15), (1, -4), (8, 2), (-30, 3), (40, -30), (3, 3) })
                destinations.Add(World.CellsIn(new BrickChunk(c, r)).Last());
            for (int n = 0; n < 60; n++)
            {
                int before = walker.RemainingTenths, allowance = walker.TurnAllowanceTenths, turn = walker.Turn, tier = walker.TurnTier;
                int op = rng.Next(4);
                if (op == 0)
                {
                    var step = walker.Issue(destinations[rng.Next(destinations.Count)]);
                    walkedCost += step.SpentTenths;
                    Assert.Equal(before - step.SpentTenths, walker.RemainingTenths);
                }
                else if (op == 1)
                {
                    var step = walker.ContinueOrder();
                    walkedCost += step.SpentTenths;
                    Assert.Equal(before - step.SpentTenths, walker.RemainingTenths);
                }
                else if (op == 2)
                {
                    walker.CancelOrder();
                    Assert.Equal(before, walker.RemainingTenths);
                }
                else
                {
                    int next = rng.Next(3);
                    var step = walker.AdvanceTurn(next);
                    walkedCost += step.SpentTenths;
                    Assert.Equal(turn + 1, walker.Turn);
                    Assert.Equal(next, walker.TurnTier);
                    Assert.Equal(BrickScaleLadder.TurnAllowanceTenths(next) - step.SpentTenths, walker.RemainingTenths);
                }
                if (op != 3) Assert.Equal((turn, tier, allowance), (walker.Turn, walker.TurnTier, walker.TurnAllowanceTenths)); // latched
                Assert.InRange(walker.RemainingTenths, 0, walker.TurnAllowanceTenths);
                Assert.Equal(walkedCost, walker.SpentTenths);
            }
            _output.WriteLine($"60 operations: turn {walker.Turn}, spent {walker.Spent}, orders issued {walker.OrdersIssued}, arrived {walker.OrdersArrived}, cancelled {walker.OrdersCancelled}");
        }

        // ------------------------------------------------------------------ orders (conformance)

        [Fact]
        public void Conformance_AnOrderWalksATurnAtATime_NeverAutomatically_NeverTwice_NeverPaidAhead_ArrivesOnce()
        {
            var walker = new BrickWalker(World, Start);
            var target = World.CellsIn(new BrickChunk(-12, -12)).Last(); // out past the old south-west corner
            var plan = walker.Plan(target);
            var forecast = TurnForecast.For(World, plan, BrickWalker.AllowanceTenths);
            _output.WriteLine($"{plan}; {forecast}");
            Assert.True(forecast.Turns >= 3, "a route of three turns or more");
            var issue = walker.Issue(target);
            Assert.True(issue.Accepted);
            // turn 1: exactly to stop 1, paying exactly stop 1's share, not the whole path
            Assert.Equal(forecast.Stops[0].Cell, walker.Position);
            Assert.Equal(forecast.Stops[0].SpentTenths, walker.SpentTenths);
            Assert.True(walker.SpentTenths < plan.CostTenths);
            Assert.Equal(plan.Path.Take(forecast.Stops[0].PathIndex + 1), issue.Walked);
            // nothing moves without an explicit advance: continuing again in the same turn walks nothing
            var again = walker.ContinueOrder();
            Assert.Equal(0, again.StepsWalked);
            Assert.Equal(forecast.Stops[0].Cell, walker.Position);
            for (int t = 1; t < forecast.Turns; t++)
            {
                var step = walker.AdvanceTurn(0);
                Assert.Equal(forecast.Stops[t].Cell, walker.Position);
                Assert.Equal(forecast.Stops[t].SpentTenths, step.SpentTenths);
                Assert.Equal(plan.Path.Skip(forecast.Stops[t - 1].PathIndex).Take(forecast.Stops[t].PathIndex - forecast.Stops[t - 1].PathIndex + 1), step.Walked);
                Assert.Equal(0, walker.ContinueOrder().StepsWalked); // never twice in one advance
            }
            Assert.Equal(target, walker.Position);
            Assert.False(walker.HasOrder);
            Assert.Equal(1, walker.OrdersArrived);
            Assert.Equal(plan.CostTenths, walker.SpentTenths);
            var after = walker.AdvanceTurn(0);
            Assert.Equal(0, after.StepsWalked);
            Assert.Equal(1, walker.OrdersArrived); // arrives exactly once
        }

        [Fact]
        public void Conformance_CancelAndReissue_AreBudgetExact_AndARefusalChangesNothing()
        {
            var walker = new BrickWalker(World, Start);
            var far = World.CellsIn(new BrickChunk(-14, 9)).Last();
            var first = walker.Issue(far);
            Assert.True(first.Accepted && walker.HasOrder);
            var state = (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps);
            Assert.True(walker.CancelOrder());
            Assert.False(walker.HasOrder);
            Assert.Equal(state, (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps));
            Assert.Equal(0, walker.ContinueOrder().StepsWalked);
            walker.AdvanceTurn(0);
            Assert.Equal(state.Position, walker.Position); // a cancelled order does not walk on
            // Reissue to a new destination: from where the unit stands, with what is left.
            int left = walker.RemainingTenths;
            var near = World.CellsIn(new BrickChunk(walker.Position.Column.Column + 2, walker.Position.Column.Row)).Last();
            var plan = walker.Plan(near);
            var re = walker.Issue(near);
            Assert.True(re.Accepted);
            Assert.Equal(left - re.SpentTenths, walker.RemainingTenths);
            Assert.Equal(state.SpentTenths + re.SpentTenths, walker.SpentTenths);
            Assert.Equal(plan.Path.First(), re.Walked.First());
            // A refusal (not a walkable cell: the north-east mesa's floor 2, inside its rock) changes nothing, the order included.
            var before = (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.HasOrder, walker.OrderPath.Count);
            var refused = walker.Issue(C(6, 6, 2));
            Assert.False(refused.Accepted);
            Assert.Equal(WalkPlanKind.NotACell, refused.Plan.Kind);
            Assert.Equal(before, (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.HasOrder, walker.OrderPath.Count));
        }

        // ------------------------------------------------------------------ the path search (conformance)

        /// Round 12's own search, reimplemented as the reference: Dijkstra over the whole grid, the next cell the least by
        /// (cost, steps, the grid's cell order), scanning every cell.
        private static Dictionary<WalkCell, (int cost, int steps, WalkCell? prev)> Round12Tree(BrickWalkGrid grid, WalkCell start)
        {
            var order = new Dictionary<WalkCell, int>();
            for (int i = 0; i < grid.Cells.Count; i++) order[grid.Cells[i]] = i;
            var best = new Dictionary<WalkCell, (int, int, WalkCell?)> { [start] = (0, 0, null) };
            var done = new HashSet<WalkCell>();
            while (true)
            {
                WalkCell? next = null;
                (int cost, int steps, WalkCell? prev) nv = default;
                foreach (var p in best)
                {
                    if (done.Contains(p.Key)) continue;
                    var v = p.Value;
                    if (!next.HasValue || v.Item1 < nv.cost || (v.Item1 == nv.cost && (v.Item2 < nv.steps || (v.Item2 == nv.steps && order[p.Key] < order[next.Value]))))
                    { next = p.Key; nv = v; }
                }
                if (!next.HasValue) break;
                done.Add(next.Value);
                foreach (var link in grid.WalkLinksFrom(next.Value))
                {
                    if (done.Contains(link.To)) continue;
                    var cand = (nv.cost + link.CostTenths, nv.steps + 1, (WalkCell?)next.Value);
                    if (!best.TryGetValue(link.To, out var k) || cand.Item1 < k.Item1 || (cand.Item1 == k.Item1 && cand.Item2 < k.Item2)) best[link.To] = cand;
                }
            }
            return best;
        }

        [Fact]
        public void Conformance_ThePathSearch_OnTheBoardIsRound12sExactly_AndFarRoutesHaveTheLeastCostAndSteps()
        {
            foreach (var start in new[] { Start, C(4, 2, 3), C(1, 2, 5), C(-3, 0, 5) })
            {
                var tree = Round12Tree(Board, start);
                var walker = new BrickWalker(Board, start);
                foreach (var cell in Board.Cells)
                {
                    if (cell == start) continue;
                    var plan = walker.Plan(cell);
                    if (!tree.TryGetValue(cell, out var end)) { Assert.Equal(WalkPlanKind.NoPath, plan.Kind); continue; }
                    var path = new List<WalkCell>();
                    for (WalkCell? at = cell; at.HasValue; at = tree[at.Value].prev) path.Add(at.Value);
                    path.Reverse();
                    Assert.Equal(path, plan.Path);
                    Assert.Equal(end.cost, plan.CostTenths);
                }
            }
            // Far: A* against a plain Dijkstra over the world (no cap), on routes of an x16 to an x128 hex and more.
            foreach (var (c, r) in new[] { (30, 2), (-40, 25), (70, -60), (130, 10) })
            {
                var goal = World.CellsIn(new BrickChunk(c, r)).Last();
                var walker = new BrickWalker(World, Start);
                var watch = Stopwatch.StartNew();
                var plan = walker.Plan(goal);
                double ms = watch.Elapsed.TotalMilliseconds;
                var (refCost, refSteps, settled) = PlainDijkstra(World, Start, goal);
                _output.WriteLine($"to {goal}: {plan.StepCount} steps, {plan.CostTenths} tenths; A* expanded {walker.Paths.LastExpanded} in {ms:0.0} ms (one run); " +
                                  $"reference Dijkstra settled {settled}");
                Assert.Equal((refCost, refSteps), (plan.CostTenths, plan.StepCount));
            }
        }

        private static (int cost, int steps, int settled) PlainDijkstra(IWalkWorld world, WalkCell start, WalkCell goal)
        {
            var best = new Dictionary<WalkCell, (int cost, int steps)> { [start] = (0, 0) };
            var done = new HashSet<WalkCell>();
            var heap = new MinHeap<(int cost, int steps, WalkCell cell)>((a, b) => a.cost != b.cost ? a.cost.CompareTo(b.cost) : a.steps.CompareTo(b.steps));
            heap.Push((0, 0, start));
            while (heap.Count > 0)
            {
                var (cost, steps, cell) = heap.Pop();
                if (!done.Add(cell)) continue;
                if (cell == goal) return (cost, steps, done.Count);
                foreach (var link in world.WalkLinksFrom(cell))
                {
                    int c = cost + link.CostTenths, s = steps + 1;
                    if (!best.TryGetValue(link.To, out var k) || c < k.cost || (c == k.cost && s < k.steps))
                    {
                        best[link.To] = (c, s);
                        heap.Push((c, s, link.To));
                    }
                }
            }
            return (-1, -1, done.Count);
        }

        [Fact]
        public void Conformance_AComponentThatCannotHoldTheUnit_IsRefusedQuickly_AndTheMesaIsReachedFromTheWorld()
        {
            // On the island board the north-east mesa's top was unreachable (round 13 pins it). In the world, the ground north of it
            // continues both the mesa (6) and the ground beside it (3) one cube per hex, so it climbs to the mesa at its corner.
            var island = new BrickWalker(Board, Start);
            Assert.Equal(WalkPlanKind.NoPath, island.Plan(C(6, 6, 6)).Kind);
            var walker = new BrickWalker(World, Start);
            var watch = Stopwatch.StartNew();
            var plan = walker.Plan(C(6, 6, 6));
            _output.WriteLine($"in the world: {plan} in {watch.Elapsed.TotalMilliseconds:0.0} ms (one run); path {string.Join(" ", plan.Path)}");
            Assert.Equal(WalkPlanKind.TooFar, plan.Kind);
            Assert.Contains(plan.Path, c => !World.IsBoard(c.Column)); // by way of the world
            // A destination whose whole walkable component is small and does not hold the unit is refused without searching the world.
            var pillar = new BrickTerrain();
            pillar.Fill(0, 0, BrickTerrainKind.Rock, BrickTerrainKind.Ground);
            for (int c = 2; c <= 4; c++) pillar.Fill(c, 0, BrickTerrainKind.Rock, BrickTerrainKind.Rock, BrickTerrainKind.Rock, BrickTerrainKind.Rock, BrickTerrainKind.Ground);
            var cols = new List<BrickChunk>();
            for (int c = 0; c <= 4; c++) cols.Add(new BrickChunk(c, 0));
            pillar.Fill(1, 0, BrickTerrainKind.Rock, BrickTerrainKind.Ground);
            var small = new BrickWalkGrid(pillar, cols);
            var w = new BrickWalker(small, C(0, 0, 2));
            var no = w.Plan(C(3, 0, 5));
            Assert.Equal((WalkPlanKind.NoPath, "no walkable path there"), (no.Kind, no.Reason));
        }

        // ------------------------------------------------------------------ characterization (this world's numbers)

        [Fact]
        public void Characterization_TheWorld_TheDetailRegion_TheLodCounts_AndTheMeasuredRates()
        {
            var watch = Stopwatch.StartNew();
            var world = new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
            double buildMs = watch.Elapsed.TotalMilliseconds;
            var (minC, maxC, minR, maxR) = world.DetailRange;
            _output.WriteLine($"world built in {buildMs:0} ms (one run): detail columns {minC}..{maxC} x {minR}..{maxR}, {world.DetailGrid.Columns.Count} columns, " +
                              $"{world.DetailGrid.Cells.Count} cells, {world.DetailTerrain.Count} cubes (board {BoardTerrain.Count}); floors {string.Join(",", world.DetailGrid.Floors)}");
            Assert.Equal(47 * 44, world.DetailGrid.Columns.Count);
            for (int k = 3; k <= 7; k++)
            {
                watch.Restart();
                var grid = BrickOverviewTerrain.BuildGrid(world, k, BrickWorld.LandmarkX, BrickWorld.LandmarkZ);
                _output.WriteLine($"step {k} ({BrickScaleLadder.VisualName(k)}): sampled in {watch.Elapsed.TotalMilliseconds:0} ms (one run); spacing {grid.Spacing}; " +
                                  $"{grid.PointCount} points; {grid.DrawnTriangles} triangles: board {grid.BoardTriangles}, world {grid.WorldTriangles}; bands " +
                                  string.Join("/", grid.TrianglesByBand.Select(b => b.Count / 3)));
            }
            var far = BrickOverviewTerrain.BuildFarGrid(world, BrickWorld.LandmarkX, BrickWorld.LandmarkZ);
            _output.WriteLine($"far ground at x1..x4: {far.DrawnTriangles} triangles drawn, {far.SkippedTriangles} left to the detail region");
            // The one seam left at x1..x4: the detail region's outer edge (the ring's cubes or its round-11 meshes) against the far
            // ground drawn beyond it (x32's sampled world). Measured along the edge: the far ground's drawn height just outside, against
            // the top floor of the ring column just inside.
            var (dc0, dc1, dr0, dr1) = world.DetailRange;
            var gaps = new List<double>();
            for (int c = dc0; c <= dc1; c++)
                foreach (int r in new[] { dr0, dr1 })
                {
                    var col = new BrickChunk(c, r);
                    var o = BrickChunkLayout.OriginOf(col);
                    double z = r == dr0 ? o.Z - 0.5 : o.Z + 2.5, x = o.X + 1.0;
                    gaps.Add(far.HeightAt(x, z) - world.TopFloor(col));
                }
            for (int r = dr0; r <= dr1; r++)
                foreach (int c in new[] { dc0, dc1 })
                {
                    var col = new BrickChunk(c, r);
                    var o = BrickChunkLayout.OriginOf(col);
                    double x = c == dc0 ? o.X - 0.5 : o.X + 2.5, z = o.Z + 1.0;
                    gaps.Add(far.HeightAt(x, z) - world.TopFloor(col));
                }
            _output.WriteLine($"detail edge vs far ground: {gaps.Count} points; far ground minus the ring's top: min {gaps.Min():0.00}, max {gaps.Max():0.00}, " +
                              $"mean |gap| {gaps.Average(Math.Abs):0.00} cubes");
            // Review (Codex 2): the far ground is kept under the ring where they overlap, so just outside it sits a little below the
            // ring's edge top; the ring's outer face (drawn: nothing covers it) fills the step. No hole, no poke-through (test above).
            Assert.True(gaps.All(g => g <= 0.0 && g >= -2.0), "just outside the ring the far ground is at most two cubes below the ring's edge top, never above");
            // The rates, open ground and terrain-modified: one hex east of the hex holding the start, at x16 and at x128.
            foreach (int k in new[] { 3, 4, 6, 7 })
            {
                int tier = BrickScaleLadder.TimeTierAt(k);
                var start = BrickScaleLadder.ActionableCellAt(k, 3, 1);
                var a = world.CellsIn(BrickScaleLadder.CentreColumn(k, start.column, start.row)).Last();
                var b = world.CellsIn(BrickScaleLadder.CentreColumn(k, start.column + 1, start.row)).Last();
                var walker = new BrickWalker(world, a);
                var plan = walker.Plan(b);
                var mix = TurnForecast.StepCostsOf(world, plan.Path).GroupBy(c => c).OrderBy(g => g.Key).Select(g => $"{g.Count()} x {BrickTerrainCosts.Format(g.Key)}");
                var f = TurnForecast.Split(plan.Path, TurnForecast.StepCostsOf(world, plan.Path), BrickScaleLadder.TurnAllowanceTenths(tier), BrickScaleLadder.TurnAllowanceTenths(tier));
                _output.WriteLine($"{BrickScaleLadder.VisualName(k)} (tier {tier}, a turn {BrickTerrainCosts.Format(BrickScaleLadder.TurnAllowanceTenths(tier))}): {a} -> {b}: " +
                                  $"{plan.StepCount} steps, {BrickTerrainCosts.Format(plan.CostTenths)} ({string.Join(", ", mix)}): {f.Turns} turn(s)");
            }
        }

        [Fact]
        public void Conformance_TheFarGround_LeavesNoHoleAtTheRingsEdge_AndStaysUnderTheRingWhereTheyOverlap()
        {
            // Review (Codex 2): every point near the detail region's staggered edge is drawn by the ring (a detail column) or by a
            // far-ground triangle that is not left out; and where a kept far triangle overlaps the ring it lies under the ring's top.
            var world = World;
            var far = BrickOverviewTerrain.BuildFarGrid(world, BrickWorld.LandmarkX, BrickWorld.LandmarkZ);
            var (dc0, dc1, dr0, dr1) = world.DetailRange;
            double xMin = 2 * dc0 - 6, xMax = 2 * dc1 + 9, zMin = 2 * dr0 - 6, zMax = 2 * dr1 + 8;
            int points = 0, holes = 0, overlap = 0;
            double worstPoke = double.MinValue;
            for (double x = xMin; x <= xMax; x += 0.25)
                for (double z = zMin; z <= zMax; z += 0.25)
                {
                    // the band within 6 cubes of the region's edge, both sides
                    double ex = Math.Min(Math.Abs(x - 2 * dc0), Math.Abs(x - (2 * dc1 + 3))), ez = Math.Min(Math.Abs(z - 2 * dr0), Math.Abs(z - (2 * dr1 + 2)));
                    if (Math.Min(ex, ez) > 6) continue;
                    points++;
                    var column = BrickChunkLayout.ChunkOf(new BrickCell((int)Math.Floor(x), (int)Math.Floor(z)));
                    bool ring = world.IsDetail(column);
                    bool farDrawn = !far.IsSkippedAt(x, z) && !double.IsNaN(far.HeightAt(x, z));
                    if (!ring && !farDrawn) holes++;
                    if (ring && farDrawn)
                    {
                        overlap++;
                        worstPoke = Math.Max(worstPoke, far.HeightAt(x, z) - world.TopFloor(column));
                    }
                }
            _output.WriteLine($"edge band: {points} points, {holes} drawn by neither; {overlap} under both, the far ground at most {worstPoke:0.00} cube above the ring's top there");
            Assert.Equal(0, holes);
            Assert.True(worstPoke <= 0.0, $"a kept far triangle pokes {worstPoke:0.00} cube above the ring");
        }

        [Fact]
        public void Characterization_HexesOfOneStepDoNotTileTheNext_AFixedPointsHexIsItsParentAboutFiveTimesInSix()
        {
            // Review (Codex 3): the hex holding a fixed point at step k+1 is the volume parent of its hex at step k only where the two
            // hexagons agree; round 10's finding (four small hexagons never tile a big one). Codex's case: fine column [3,3]'s centre.
            var c16 = BrickScaleLadder.ActionableCellAt(4, 8, 7);
            var c32 = BrickScaleLadder.ActionableCellAt(5, 8, 7);
            Assert.Equal((0, 0), c16);
            Assert.Equal((0, 0), BrickScales.ParentColumn(c16.column, c16.row));
            Assert.Equal((-1, 0), c32);
            var rng = new Random(5);
            for (int k = 0; k < 7; k++)
            {
                int nested = 0, n = 20000;
                for (int i = 0; i < n; i++)
                {
                    double x = rng.NextDouble() * 400 - 200, z = rng.NextDouble() * 400 - 200;
                    var c = BrickScaleLadder.ActionableCellAt(k, x, z);
                    if (BrickScales.ParentColumn(c.column, c.row) == BrickScaleLadder.ActionableCellAt(k + 1, x, z)) nested++;
                }
                _output.WriteLine($"x{1 << k} -> x{2 << k}: nested at {100.0 * nested / n:0.0} % of {n} random points");
                Assert.InRange(100.0 * nested / n, 80.0, 88.0);
            }
        }
    }
}
