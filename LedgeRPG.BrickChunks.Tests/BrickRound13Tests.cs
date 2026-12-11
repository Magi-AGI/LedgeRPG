using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 13 (owner: the route line "shows the number of turns it would take ... a 1 ... a red path with like a 2 ...
    /// standard in 4x games", and more scales: "10 scales of gameplay ... powers of 10 ... 1, then 2, then 4, 8, 16, 32,
    /// 64, 128"). Requirement conformance first, then this board's numbers (characterization), pinned so the player
    /// self-test's expectations are checked here first.
    public class BrickRound13Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickRound13Tests(ITestOutputHelper output) { _output = output; }

        private static readonly BrickWalkGrid Grid = new BrickWalkGrid(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
        private static readonly HashSet<BrickChunk> Board = new HashSet<BrickChunk>(BrickTerrain.Round10ColumnsList());
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private const int Allowance = BrickWalker.AllowanceTenths;

        // ------------------------------------------------------------------ the turn forecast (conformance)

        /// An oracle written apart from TurnForecast.Split: prefix sums of the path's link costs; each turn reaches the
        /// farthest cell whose cost from the turn's start fits its budget (turn 1: what is left; later: a whole turn).
        private static List<(int turn, int index, int spent, int budget)> Oracle(IReadOnlyList<WalkCell> path, int remaining, int allowance)
        {
            var prefix = new int[path.Count];
            for (int i = 1; i < path.Count; i++)
                prefix[i] = prefix[i - 1] + Grid.WalkLinksFrom(path[i - 1]).First(l => l.To == path[i]).CostTenths;
            var stops = new List<(int, int, int, int)>();
            int from = 0, turn = 1, cap = remaining, last = path.Count - 1;
            while (true)
            {
                int reach = from;
                while (reach < last && prefix[reach + 1] - prefix[from] <= cap) reach++;
                stops.Add((turn, reach, prefix[reach] - prefix[from], cap));
                if (reach == last) return stops;
                if (reach == from && cap == allowance) return null; // a step dearer than a whole turn: never takeable
                from = reach;
                turn++;
                cap = allowance;
            }
        }

        [Fact]
        public void Conformance_TheForecast_WalksThePathsRealCosts_Turn1FromWhatIsLeft_LaterTurnsWhole_StepsIndivisible()
        {
            var starts = new[] { C(1, 0, 2), C(4, 2, 3), C(2, 4, 3), C(1, 2, 1), C(1, 2, 5), C(-3, 4, 7), C(9, 0, 4) };
            var budgets = new[] { 0, 1, 2, 5, 7, 10, 13, 15, 27, 48, 50, 53, 65, 73, 79, 80 };
            int forecasts = 0, multiTurn = 0, emptyFirst = 0;
            foreach (var start in starts)
            {
                var walker = new BrickWalker(Grid, start);
                foreach (var dest in Grid.Cells)
                {
                    var plan = walker.Plan(dest);
                    if (plan.Kind != WalkPlanKind.Move && plan.Kind != WalkPlanKind.TooFar) continue;
                    var costs = TurnForecast.StepCostsOf(Grid, plan.Path);
                    Assert.Equal(plan.CostTenths, costs.Sum()); // the path's own step costs make up the plan's cost
                    foreach (int remaining in budgets)
                    {
                        var f = TurnForecast.Split(plan.Path, costs, remaining, Allowance);
                        var o = Oracle(plan.Path, remaining, Allowance);
                        Assert.True(f.HasForecast);
                        Assert.Equal(o, f.Stops.Select(s => (s.Turn, s.PathIndex, s.SpentTenths, s.BudgetTenths)).ToList());
                        forecasts++;
                        Assert.Equal(remaining, f.Stops[0].BudgetTenths);                          // turn 1: what is actually left
                        Assert.All(f.Stops.Skip(1), s => Assert.Equal(Allowance, s.BudgetTenths));  // later turns: a whole turn
                        Assert.Equal(plan.CostTenths, f.Stops.Sum(s => s.SpentTenths));               // every step paid once
                        for (int i = 0; i < f.Stops.Count; i++)
                        {
                            var s = f.Stops[i];
                            Assert.Equal(i + 1, s.Turn);
                            Assert.Equal(plan.Path[s.PathIndex], s.Cell);
                            Assert.True(s.SpentTenths <= s.BudgetTenths);
                            Assert.Equal(s.BudgetTenths - s.SpentTenths, s.LeftTenths);
                            if (i + 1 < f.Stops.Count) Assert.True(costs[s.PathIndex] > s.LeftTenths); // stopped only because the next step did not fit
                        }
                        Assert.Equal(plan.Path.Count - 1, f.Stops[f.Stops.Count - 1].PathIndex);    // the last stop is the destination
                        Assert.Equal(plan.CostTenths <= remaining, f.Turns == 1);                    // one turn exactly when this turn pays
                        if (f.Turns > 1) multiTurn++;
                        if (f.Stops[0].PathIndex == 0) emptyFirst++;
                    }
                }
            }
            _output.WriteLine($"{forecasts} forecasts checked against the oracle; {multiTurn} take more than one turn; {emptyFirst} stop turn 1 where the unit stands");
            Assert.True(forecasts > 10000 && multiTurn > 1000 && emptyFirst > 100);
        }

        [Fact]
        public void Conformance_CeilOfTotalOverAllowance_IsWrongOnThisBoard_TheForecastIsNot()
        {
            int Naive(int total, int remaining) => total <= remaining ? 1 : 1 + (int)Math.Ceiling((total - remaining) / (double)Allowance);
            // The owner's uneven terrain: a tunnel step (1.5) does not fit 1.0, so turn 1 moves nothing; 8.3 over 8 steps.
            var plan = new BrickWalker(Grid, C(1, 2, 1)).Plan(C(2, 4, 3));
            var f = TurnForecast.Split(plan.Path, TurnForecast.StepCostsOf(Grid, plan.Path), 10, Allowance);
            Assert.Equal((83, 8), (plan.CostTenths, plan.StepCount));
            Assert.Equal(2, Naive(83, 10));
            Assert.Equal(3, f.Turns);
            Assert.Equal(new[] { 0, 7, 8 }, f.Stops.Select(s => s.PathIndex).ToArray());
            // Tunnel steps of 1.5 waste a turn's end: 14.5 with 6.5 left is 2 turns by ceil, 3 in fact.
            var tunnel = new BrickWalker(Grid, C(4, 2, 3)).Plan(C(1, 7, 1));
            var g = TurnForecast.Split(tunnel.Path, TurnForecast.StepCostsOf(Grid, tunnel.Path), 65, Allowance);
            Assert.Equal(145, tunnel.CostTenths);
            Assert.Equal(2, Naive(145, 65));
            Assert.Equal(3, g.Turns);
            // How often ceil is wrong over this board, from the starts and budgets above.
            int wrong = 0, all = 0;
            foreach (var start in new[] { C(1, 2, 1), C(4, 2, 3), C(2, 4, 3), C(1, 0, 2) })
                foreach (int remaining in new[] { 2, 10, 50, 65, 80 })
                {
                    var walker = new BrickWalker(Grid, start);
                    foreach (var dest in Grid.Cells)
                    {
                        var p = walker.Plan(dest);
                        if (p.Kind != WalkPlanKind.Move && p.Kind != WalkPlanKind.TooFar) continue;
                        all++;
                        if (Naive(p.CostTenths, remaining) != TurnForecast.Split(p.Path, TurnForecast.StepCostsOf(Grid, p.Path), remaining, Allowance).Turns) wrong++;
                    }
                }
            _output.WriteLine($"ceil(total/allowance) counts the wrong number of turns in {wrong} of {all} cases");
            Assert.True(wrong > 0);
        }

        [Fact]
        public void Conformance_NoForecast_ForNoPath_OrAStepDearerThanAWholeTurn()
        {
            var walker = new BrickWalker(Grid, C(1, 0, 2));
            var noPath = walker.Plan(C(6, 6, 6)); // the east plateau: no walkable way up
            Assert.Equal(WalkPlanKind.NoPath, noPath.Kind);
            var none = TurnForecast.For(Grid, noPath, Allowance);
            Assert.False(none.HasForecast);
            Assert.Empty(none.Stops);
            Assert.Equal(0, none.Turns);
            Assert.Contains("no walkable path", none.NoForecastReason);
            // A real path over rubble (2.0) with a test allowance of 1.5: that step could never be taken.
            var rubble = walker.Plan(C(2, 1, 3));
            Assert.Contains(20, TurnForecast.StepCostsOf(Grid, rubble.Path));
            var tooDear = TurnForecast.For(Grid, rubble, 15);
            Assert.False(tooDear.HasForecast);
            Assert.Empty(tooDear.Stops);
            Assert.Contains("costs 2.0, more than a whole turn's 1.5", tooDear.NoForecastReason);
            // With the real allowance every step on this board is takeable (the dearest is rubble, 2.0 against 8.0).
            Assert.True(Grid.Cells.SelectMany(c => Grid.WalkLinksFrom(c)).Max(l => l.CostTenths) <= Allowance);
        }

        [Fact]
        public void Conformance_ExactFitIsTaken_AndAFirstTurnThatPaysNothingStopsWhereTheUnitStands()
        {
            var path = new[] { C(0, 0, 3), C(1, 0, 3), C(2, 0, 3) };
            var costs = new[] { 10, 10 };
            Assert.Equal(1, TurnForecast.Split(path, costs, 20, Allowance).Turns);                       // exact fit: this turn
            var short1 = TurnForecast.Split(path, costs, 19, Allowance);
            Assert.Equal(new[] { (1, 1, 10), (2, 2, 10) }, short1.Stops.Select(s => (s.Turn, s.PathIndex, s.SpentTenths)).ToArray());
            var none = TurnForecast.Split(path, costs, 5, Allowance);
            Assert.Equal(new[] { (1, 0, 0), (2, 2, 20) }, none.Stops.Select(s => (s.Turn, s.PathIndex, s.SpentTenths)).ToArray());
            Assert.False(TurnForecast.Split(new[] { C(0, 0, 3) }, Array.Empty<int>(), 80, Allowance).HasForecast); // already there
            Assert.Throws<ArgumentOutOfRangeException>(() => TurnForecast.Split(path, costs, 10, 0));            // review, AGY: no allowance, no forecast
        }

        [Fact]
        public void Conformance_PlanningTheForecast_ChangesNothing()
        {
            var walker = new BrickWalker(Grid, C(2, 4, 3));
            walker.TryMove(C(2, 3, 3));
            var before = (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.Moves);
            foreach (var dest in Grid.Cells) TurnForecast.For(Grid, walker.Plan(dest), Allowance);
            Assert.Equal(before, (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.Moves));
            var refused = walker.TryMove(C(1, 7, 1)); // a multi-turn destination: refused whole, nothing queued
            Assert.False(refused.CanMove);
            Assert.Equal(before, (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.Moves));
        }

        // ------------------------------------------------------------------ the two ladders (conformance)

        [Fact]
        public void Conformance_TwoLadders_DecimalGameplayScales_BinaryVisualSteps_ExactAndNeverRelabelled()
        {
            long ten = 1;
            for (int g = 0; g < BrickScaleLadder.GameplayScalesDesign; g++, ten *= 10) Assert.Equal(ten, BrickScaleLadder.GameplayFactor(g));
            for (int k = 0; k < BrickScaleLadder.VisualSteps; k++) Assert.Equal(1L << k, BrickScaleLadder.VisualFactor(k));
            Assert.Equal(new long[] { 1, 2, 4, 8, 16, 32, 64, 128 }, Enumerable.Range(0, 8).Select(BrickScaleLadder.VisualFactor).ToArray());
            Assert.Equal(new long[] { 1, 10, 100 }, Enumerable.Range(0, 3).Select(BrickScaleLadder.GameplayFactor).ToArray());
            // The gameplay scale shown at step k: the largest g with 10^g <= 2^k < 10^(g+1).
            Assert.Equal(new[] { 0, 0, 0, 0, 1, 1, 1, 2 }, Enumerable.Range(0, 8).Select(BrickScaleLadder.GameplayScaleAt).ToArray());
            for (int k = 0; k < 8; k++)
            {
                int g = BrickScaleLadder.GameplayScaleAt(k);
                Assert.True(BrickScaleLadder.GameplayFactor(g) <= BrickScaleLadder.VisualFactor(k) && BrickScaleLadder.VisualFactor(k) < BrickScaleLadder.GameplayFactor(g + 1));
            }
            // Exact ratios, with 128 never called 100.
            Assert.Equal("128 / 100 = 1.28", BrickScaleLadder.RatioText(7, 2));
            Assert.Equal("16 / 10 = 1.6", BrickScaleLadder.RatioText(4, 1));
            Assert.Equal("64 / 10 = 6.4", BrickScaleLadder.RatioText(6, 1));
            Assert.Equal("8 / 1 = 8", BrickScaleLadder.RatioText(3, 0));
            Assert.Equal(1.28m, BrickScaleLadder.Ratio(7, 2));
            Assert.NotEqual(BrickScaleLadder.VisualFactor(7), BrickScaleLadder.GameplayFactor(2));
            // Brackets: x10 sits between x8 and x16; x100 between x64 and x128; 10^9 needs step 30.
            Assert.Equal((3, 4), BrickScaleLadder.BinaryNeighbours(1));
            Assert.Equal((6, 7), BrickScaleLadder.BinaryNeighbours(2));
            Assert.Equal((29, 30), BrickScaleLadder.BinaryNeighbours(9));
            Assert.Equal((4, 6), BrickScaleLadder.StepsShowing(1));
            Assert.Equal(7, BrickScaleLadder.StepsShowing(2).first);
            Assert.Equal(1_073_741_824L, BrickScaleLadder.VisualFactor(30));
        }

        [Fact]
        public void Conformance_VisualSteps0To2_AreExactlyRounds10To12sFineParentAndGrandparentCells()
        {
            var scales = new[] { BrickScale.Fine, BrickScale.Parent, BrickScale.Grandparent };
            var rng = new Random(13);
            for (int n = 0; n < 4000; n++)
            {
                double x = -40 + rng.NextDouble() * 120, z = -40 + rng.NextDouble() * 100;
                for (int k = 0; k < 3; k++)
                {
                    var coarse = BrickScales.PickCell(scales[k], x, z);
                    Assert.Equal((coarse.Column, coarse.Row), BrickScaleLadder.VisualCellAt(k, x, z));
                }
            }
            for (int k = 1; k < 3; k++)
                for (int column = -3; column <= 4; column++)
                    for (int row = -3; row <= 4; row++)
                    {
                        var cell = new CoarseCell(scales[k], column, row);
                        var c6 = BrickScales.Centre6(cell);
                        Assert.Equal((c6.X6 / 6.0, c6.Z6 / 6.0), BrickScaleLadder.VisualCentre(k, column, row));
                        Assert.Equal(BrickScaleMesh.CubeSizeOf(scales[k]), BrickScaleLadder.VisualCubeSize(k));
                        Assert.Equal(BrickScaleMesh.CubeBox(scales[k], cell, 1), BrickScaleLadder.VisualCube(k, column, row, 1));
                    }
            Assert.Equal(256, BrickScaleLadder.VisualCubeSize(7)); // x128: a hex 256 cubes across, and its cube
        }

        [Fact]
        public void Conformance_GameplayScale0_IsTheFineHex_AndEveryGameplayLatticeTiles()
        {
            var rng = new Random(7);
            for (int n = 0; n < 4000; n++)
            {
                double x = -300 + rng.NextDouble() * 600, z = -300 + rng.NextDouble() * 600;
                var fine = BrickHexGrid.Pick(x, z);
                Assert.Equal((fine.Column, fine.Row), BrickScaleLadder.GameplaySpaceAt(0, x, z));
                for (int g = 1; g <= 2; g++)
                {
                    var space = BrickScaleLadder.GameplaySpaceAt(g, x, z);
                    Assert.True(Inside(BrickScaleLadder.GameplayCorners(g, space.column, space.row), x, z)); // the space holding a point contains it
                    var (cx, cz) = BrickScaleLadder.GameplayCentre(g, space.column, space.row);
                    Assert.Equal(space, BrickScaleLadder.GameplaySpaceAt(g, cx, cz));
                }
            }
            // A gameplay-1 space is exactly 10 base hexes across: its centre spacing is 10 x the fine hex's (2 cubes).
            Assert.Equal(20.0, BrickScaleLadder.GameplayCentre(1, 1, 0).x - BrickScaleLadder.GameplayCentre(1, 0, 0).x);
            Assert.Equal(200.0, BrickScaleLadder.GameplayCentre(2, 1, 0).x - BrickScaleLadder.GameplayCentre(2, 0, 0).x);
            Assert.Equal(256.0, BrickScaleLadder.VisualCentre(7, 1, 0).x - BrickScaleLadder.VisualCentre(7, 0, 0).x);
        }

        private static bool Inside((double x, double z)[] hexagon, double x, double z)
        {
            // convex, corners clockwise seen from above (N, NE, SE, S, SW, NW): the point is never left of an edge
            for (int i = 0; i < 6; i++)
            {
                var a = hexagon[i];
                var b = hexagon[(i + 1) % 6];
                double cross = (b.x - a.x) * (z - a.z) - (b.z - a.z) * (x - a.x);
                if (cross > 1e-9) return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ the overview ground (conformance)
        // Round 14 replaced round 13's overview ground (procedural ground round a board pasted into it, a sink ring under the
        // board) with one sampled world, board and surroundings alike (owner: "ideally this would be seamless"). Its three tests
        // here are superseded by BrickRound14Tests' world and level-of-detail tests (one rule over the board and the world, the
        // seam, picking what is drawn).

        // ------------------------------------------------------------------ characterization (this board's numbers)

        [Fact]
        public void Characterization_TheSelfTestsRouteProbe()
        {
            // From MovesProbe's end: [4,2] f3, a whole turn. A fine move leaves 5.0.
            var walker = new BrickWalker(Grid, C(4, 2, 3));
            var first = walker.TryMove(C(2, 4, 3));
            Assert.Equal((true, 30, 3), (first.CanMove, first.CostTenths, first.StepCount));
            Assert.Equal(50, walker.RemainingTenths);
            // Fine: the tunnel cell [1,2] f1 (the fine view's pointable cells are few), 8.8 in 8 steps: 2 turns, 1 on [0,1] f3.
            var road = walker.Plan(C(1, 2, 1));
            Assert.Equal((WalkPlanKind.TooFar, 88, 8), (road.Kind, road.CostTenths, road.StepCount));
            Assert.Equal("too far: needs 8.8, 5.0 left", road.Reason);
            var f = TurnForecast.For(Grid, road, Allowance);
            _output.WriteLine($"fine: {string.Join(" ", road.Path)}; {f}");
            Assert.Equal(new[] { (1, 5, C(0, 1, 3), 48, 50), (2, 8, C(1, 2, 1), 40, 80) },
                         f.Stops.Select(s => (s.Turn, s.PathIndex, s.Cell, s.SpentTenths, s.BudgetTenths)).ToArray());
            // Parent: pointing at [1,7] f1 in P[0,3]: that hex's centre is [1,7] f1 itself; 16.3 in 13 steps, 3 turns.
            var parent = new BrickScaleLevel(Grid, BrickScale.Parent);
            Assert.True(parent.TryGetSurface(C(1, 7, 1), out var surface));
            Assert.Equal(new CoarseCell(BrickScale.Parent, 0, 3), surface.Cell);
            Assert.Equal(C(1, 7, 1), BrickCoarseMove.Destination(surface, BrickScaleMesh.TierOf(BrickScale.Parent, 1)));
            var far = walker.Plan(C(1, 7, 1));
            var pf = TurnForecast.For(Grid, far, Allowance);
            _output.WriteLine($"parent: {far}; {pf}");
            Assert.Equal((WalkPlanKind.TooFar, 163, 13), (far.Kind, far.CostTenths, far.StepCount));
            Assert.Equal(new[] { (1, 5, C(0, 1, 3), 48, 50), (2, 10, C(1, 4, 1), 70, 80), (3, 13, C(1, 7, 1), 45, 80) },
                         pf.Stops.Select(s => (s.Turn, s.PathIndex, s.Cell, s.SpentTenths, s.BudgetTenths)).ToArray());
            // A refused click changes nothing; the next turn, the same destination is 2 turns: turn 1 now has 8.0.
            var before = (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.Moves);
            Assert.False(walker.TryMove(C(1, 2, 1)).CanMove);
            Assert.Equal(before, (walker.Position, walker.SpentTenths, walker.RemainingTenths, walker.Turn, walker.Steps, walker.Moves));
            walker.EndTurn();
            var again = TurnForecast.For(Grid, walker.Plan(C(1, 2, 1)), Allowance);
            _output.WriteLine($"after end turn: {again}");
            Assert.Equal(new[] { (1, 7), (2, 8) }, again.Stops.Select(s => (s.Turn, s.PathIndex)).ToArray());
            Assert.Equal((73, 80, 15, 80), (again.Stops[0].SpentTenths, again.Stops[0].BudgetTenths, again.Stops[1].SpentTenths, again.Stops[1].BudgetTenths));
            Assert.Equal(C(1, 1, 1), again.Stops[0].Cell);
            _output.WriteLine($"turn-1 stop after end turn: {again.Stops[0].Cell}");
        }

        [Fact]
        public void Characterization_TheLadderTables_AndEachOverviewStepsCounts()
        {
            _output.WriteLine(BrickScaleLadder.LadderTable());
            _output.WriteLine(BrickScaleLadder.DesignTable());
            Assert.Contains("7 | x128 = 2^7 | 256 | 2 | x100 = 10^2 | 128 / 100 = 1.28", BrickScaleLadder.LadderTable());
            Assert.Contains("9 | 1000000000 | 29.8974 | 2^29 = 536870912 | 2^30 = 1073741824 | 1.073741824 | no", BrickScaleLadder.DesignTable());
            // Round 14: each step's drawn counts are pinned in BrickRound14Tests (the world sampled, board and surroundings alike).
        }
    }
}
