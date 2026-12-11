using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 12. Owner: "we're going to have to allow multi-step moves ... record the number of movements available in a
    /// given turn ... normally we can move 8 in the lowest level scale ... When we move to a higher scale, we can then
    /// move 4 ... at the top scale ... two hexes ... at each subsequently higher scale, we expect it to move to the center
    /// of the hex ... this would allow for partial moves ... 0.75 of a move". Design triage §2.1 and §2.2, options A.
    ///
    /// Two kinds of test, kept apart:
    ///   REQUIREMENT CONFORMANCE (Conformance_*): what the owner asked and the round's guardrails require: one pool in tenths,
    ///     never rounded, conserved; refusals change nothing; only EndTurn refreshes; 8/4/2 as the open-ground reference;
    ///     the owner's 0.75 then the leftover; coarse destinations always walkable, on the surface pointed at, in the lit cube;
    ///     moves priced from where the unit actually stands; paths that respect the 3D links. The walker's own Dijkstra is
    ///     checked against an independent oracle (Bellman-Ford straight from BrickWalkGrid.Classify).
    ///   CHARACTERIZATION (Characterization_*): numbers this board happens to produce (the bridge routes the self-test
    ///     walks), pinned so a change shows up; they are not requirements.
    public class BrickMovementTests
    {
        private readonly ITestOutputHelper _output;
        public BrickMovementTests(ITestOutputHelper output) { _output = output; }

        private static readonly BrickWalkGrid Grid = new BrickWalkGrid(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);

        private static (WalkCell pos, int spent, int steps, int moves, int turn, int remaining) State(BrickWalker w) =>
            (w.Position, w.SpentTenths, w.Steps, w.Moves, w.Turn, w.RemainingTenths);

        /// The independent oracle: the cheapest cost from a cell to every cell, by Bellman-Ford over every neighbouring
        /// pair the link rule calls a Walk. Shares nothing with BrickWalker's planner but the link rule itself.
        private static Dictionary<WalkCell, int> Cheapest(WalkCell from)
        {
            var cost = new Dictionary<WalkCell, int> { [from] = 0 };
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var a in Grid.Cells)
                {
                    if (!cost.TryGetValue(a, out int ca)) continue;
                    foreach (var column in BrickChunkLayout.Neighbours(a.Column))
                        foreach (var b in Grid.CellsIn(column))
                        {
                            var link = Grid.Classify(a, b);
                            if (!link.IsWalk) continue;
                            if (!cost.TryGetValue(b, out int cb) || ca + link.CostTenths < cb) { cost[b] = ca + link.CostTenths; changed = true; }
                        }
                }
            }
            return cost;
        }

        private static WalkCell DestinationOf(BrickScale scale, int column, int row, int tier)
        {
            var level = new BrickScaleLevel(Grid, scale);
            var cell = new CoarseCell(scale, column, row);
            var surface = level.SurfacesOf(cell).Single(s => s.Members.Any(m => BrickScaleMesh.TierOf(scale, m.Floor) == tier));
            return BrickCoarseMove.Destination(surface, tier);
        }

        // ------------------------------------------------------------------ requirement conformance

        [Fact]
        public void Conformance_ThePoolIsTenths_ConservedAcrossMovesRefusalsAndTurns_AndEveryPlanMatchesAnIndependentOracle()
        {
            var rng = new Random(12);
            var cells = Grid.Cells.ToList();
            var walker = new BrickWalker(Grid, C(1, 0, 2));
            int spentThisTurn = 0, accepted = 0, refused = 0, turns = 1, allSpent = 0;
            var oracle = Cheapest(walker.Position);
            for (int i = 0; i < 600; i++)
            {
                if (i % 10 == 9)
                {
                    var p = walker.Position;
                    walker.EndTurn();
                    turns++;
                    spentThisTurn = 0;
                    Assert.Equal((p, turns, BrickWalker.AllowanceTenths), (walker.Position, walker.Turn, walker.RemainingTenths));
                    continue;
                }
                // Half the time a target the oracle says this turn can pay for, so moves are exercised as much as refusals.
                var affordable = oracle.Where(kv => kv.Value > 0 && kv.Value <= walker.RemainingTenths).Select(kv => kv.Key).OrderBy(c => c.ToString()).ToList();
                var target = rng.Next(2) == 0 && affordable.Count > 0 ? affordable[rng.Next(affordable.Count)] : cells[rng.Next(cells.Count)];
                var before = State(walker);
                var plan = walker.Plan(target);
                Assert.Equal(before, State(walker)); // planning changes nothing
                Assert.Equal(walker.Position, plan.From); // priced from where the unit actually stands
                // The plan against the oracle: reachable exactly when the oracle reaches it, at exactly the oracle's cost.
                if (target == walker.Position) Assert.Equal(WalkPlanKind.Here, plan.Kind);
                else if (!oracle.TryGetValue(target, out int cheapest)) Assert.Equal(WalkPlanKind.NoPath, plan.Kind);
                else
                {
                    Assert.Equal(cheapest, plan.CostTenths);
                    Assert.Equal(cheapest <= walker.RemainingTenths ? WalkPlanKind.Move : WalkPlanKind.TooFar, plan.Kind);
                    // The path is real: consecutive Walk links whose costs sum to the plan's cost.
                    int sum = 0;
                    for (int k = 0; k + 1 < plan.Path.Count; k++)
                    {
                        var link = Grid.Classify(plan.Path[k], plan.Path[k + 1]);
                        Assert.True(link.IsWalk, $"{plan.Path[k]} -> {plan.Path[k + 1]} is not a walk");
                        sum += link.CostTenths;
                    }
                    Assert.Equal(plan.CostTenths, sum);
                    Assert.Equal(plan.From, plan.Path[0]);
                    Assert.Equal(target, plan.Path[plan.Path.Count - 1]);
                }
                var result = walker.TryMove(target);
                if (result.CanMove)
                {
                    accepted++;
                    spentThisTurn += result.CostTenths;
                    allSpent += result.CostTenths;
                    Assert.Equal((target, before.spent + result.CostTenths, before.steps + result.StepCount, before.moves + 1, before.turn, before.remaining - result.CostTenths),
                                 State(walker));
                    oracle = Cheapest(walker.Position);
                }
                else
                {
                    refused++;
                    Assert.Equal(before, State(walker)); // a refusal changes nothing at all
                }
                // Conservation: nothing is lost or created; the pool is never negative and never above the allowance.
                Assert.Equal(BrickWalker.AllowanceTenths - spentThisTurn, walker.RemainingTenths);
                Assert.InRange(walker.RemainingTenths, 0, BrickWalker.AllowanceTenths);
                Assert.Equal(allSpent, walker.SpentTenths);
            }
            _output.WriteLine($"600 actions: {accepted} moves, {refused} refusals, {turns} turns; spent {BrickTerrainCosts.Format(walker.SpentTenths)} in {walker.Steps} steps");
            Assert.True(accepted > 100 && refused > 100 && turns > 50);
        }

        [Fact]
        public void Conformance_EightFourTwo_IsTheOpenGroundReference_OneMoveAtEachScaleIsOneHexOfThatScale_NotAFlatRate()
        {
            // Fine: 8 steps east along open ground (row -4, floor 3) use exactly a turn.
            var fine = new BrickWalker(Grid, C(1, -4, 3));
            for (int c = 2; c <= 9; c++) Assert.True(fine.TryMove(C(c, -4, 3)).CanMove);
            Assert.Equal((0, 8), (fine.RemainingTenths, fine.Steps));
            Assert.False(fine.TryMove(C(10, -4, 3)).CanMove);
            // Parent: the destinations of the parents along row -2 (open ground), each one parent hex apart, are one parent
            // move apart: 2.0 steps, so 4 of them a turn.
            var parents = Enumerable.Range(0, 5).Select(c => DestinationOf(BrickScale.Parent, c, -2, 0)).ToList();
            Assert.Equal(new[] { C(1, -4, 3), C(3, -4, 3), C(5, -4, 3), C(7, -4, 3), C(9, -4, 3) }, parents);
            var p = new BrickWalker(Grid, parents[0]);
            for (int i = 1; i < parents.Count; i++)
            {
                var plan = p.TryMove(parents[i]);
                Assert.Equal(20, plan.CostTenths);
                Assert.Equal("1", BrickMovementUnits.Format(plan.CostTenths, BrickScale.Parent));
            }
            Assert.Equal(0, p.RemainingTenths);
            // Grandparent: the destinations of G[-1,-1], G[0,-1], G[1,-1] are one grandparent move apart: 4.0 steps, 2 a turn.
            var grands = Enumerable.Range(-1, 3).Select(c => DestinationOf(BrickScale.Grandparent, c, -1, 0)).ToList();
            Assert.Equal(new[] { C(0, -3, 3), C(4, -3, 3), C(8, -3, 3) }, grands);
            var g = new BrickWalker(Grid, grands[0]);
            Assert.Equal(40, g.TryMove(grands[1]).CostTenths);
            Assert.Equal(40, g.TryMove(grands[2]).CostTenths);
            Assert.Equal(0, g.RemainingTenths);
            // Not a flat rate: a coarse move over other terrain costs what its steps cost. From the deck, the parent move to
            // P[0,1]'s road centre goes round by the ramp and the road (tunnel floor, 1.5 a step): 7.5 steps = 3.75 parent moves.
            Assert.True(new BrickScaleLevel(Grid, BrickScale.Parent).TryGetSurface(C(1, 2, 1), out var roadSurface));
            var roadCentre = BrickCoarseMove.Destination(roadSurface, 0);
            Assert.Equal(C(1, 3, 1), roadCentre);
            var road = new BrickWalker(Grid, C(1, 2, 5)).Plan(roadCentre);
            Assert.Equal(75, road.CostTenths);
            Assert.Equal("3.75", BrickMovementUnits.Format(road.CostTenths, BrickScale.Parent));
            Assert.Equal("1.875", BrickMovementUnits.Format(road.CostTenths, BrickScale.Grandparent));
        }

        [Fact]
        public void Conformance_OwnerExample_APartialTopScaleMove_ThenAWholeOne_ThenTheLeftoverCannotBuyATopScaleMove_ButBuysAFineStep()
        {
            // The unit near the east edge of G[0,-1], at [5,-3]: G[1,-1]'s centre ([8,-3]) is 3 steps away, not 4.
            var w = new BrickWalker(Grid, C(5, -3, 3));
            var east = DestinationOf(BrickScale.Grandparent, 1, -1, 0);
            var west = DestinationOf(BrickScale.Grandparent, 0, -1, 0);
            var partial = w.TryMove(east);
            Assert.True(partial.CanMove);
            Assert.Equal(30, partial.CostTenths);
            Assert.Equal("0.75", BrickMovementUnits.Format(partial.CostTenths, BrickScale.Grandparent));
            var whole = w.TryMove(west);
            Assert.Equal(40, whole.CostTenths);
            Assert.Equal("1", BrickMovementUnits.Format(whole.CostTenths, BrickScale.Grandparent));
            Assert.Equal(10, w.RemainingTenths);
            Assert.Equal("0.25", BrickMovementUnits.Format(w.RemainingTenths, BrickScale.Grandparent));
            Assert.Equal("0.5", BrickMovementUnits.Format(w.RemainingTenths, BrickScale.Parent));
            // At the top scale the next hex's centre costs a whole move: refused, nothing changes.
            var before = State(w);
            var tooFar = w.TryMove(east);
            Assert.Equal(WalkPlanKind.TooFar, tooFar.Kind);
            Assert.Contains("needs 4.0, 1.0 left", tooFar.Reason);
            Assert.Equal(before, State(w));
            // Zoomed in, the same 1.0 buys one fine step on open ground: one pool, at any scale (triage §2.2 A).
            Assert.True(w.TryMove(C(5, -3, 3)).CanMove);
            Assert.Equal(0, w.RemainingTenths);
            before = State(w);
            Assert.Equal(WalkPlanKind.TooFar, w.TryMove(C(6, -3, 3)).Kind);
            Assert.Equal(before, State(w));
            // Only the end of the turn refreshes it; the unit stays.
            w.EndTurn();
            Assert.Equal((C(5, -3, 3), 2, BrickWalker.AllowanceTenths), (w.Position, w.Turn, w.RemainingTenths));
        }

        [Fact]
        public void Conformance_EveryRefusal_Here_NotACell_NoPath_TooFar_LeavesEveryFieldIdentical()
        {
            var w = new BrickWalker(Grid, C(1, 0, 2));
            Assert.True(w.TryMove(C(1, 2, 5)).CanMove); // 2.8: onto the deck by the west ramp
            var unreachable = Grid.Cells.Where(c => !Cheapest(w.Position).ContainsKey(c)).ToList();
            _output.WriteLine($"cells no path reaches from {w.Position}: {string.Join(" ", unreachable)}");
            Assert.NotEmpty(unreachable);
            foreach (var (target, kind) in new[] { (w.Position, WalkPlanKind.Here), (C(1, 2, 3), WalkPlanKind.NotACell),
                                                    (unreachable[0], WalkPlanKind.NoPath), (C(10, -4, 3), WalkPlanKind.TooFar) })
            {
                var before = State(w);
                var plan = w.TryMove(target);
                Assert.Equal(kind, plan.Kind);
                Assert.False(plan.CanMove);
                Assert.Equal(before, State(w));
            }
            // A single step the pool cannot pay for is refused too, and changes nothing.
            var spend = new BrickWalker(Grid, C(1, -4, 3));
            Assert.Equal(70, spend.TryMove(C(8, -4, 3)).CostTenths);
            Assert.True(spend.TryStep(C(9, -4, 3)).IsWalk);
            Assert.Equal(0, spend.RemainingTenths);
            var s0 = State(spend);
            var step = spend.TryStep(C(10, -4, 3));
            Assert.False(step.IsWalk);
            Assert.Contains("not enough movement left: needs 1.0, 0.0 left", step.Reason);
            Assert.Equal(s0, State(spend));
        }

        [Fact]
        public void Conformance_OnlyEndTurnRefreshes_AndItNeverMovesTheUnit()
        {
            var w = new BrickWalker(Grid, C(1, 0, 2));
            Assert.Equal((1, 80), (w.Turn, w.RemainingTenths));
            w.TryMove(C(1, 1, 1));
            int left = w.RemainingTenths;
            foreach (var target in Grid.Cells.Take(60))
            {
                w.Plan(target);
                var r = w.TryMove(target);
                Assert.True(w.RemainingTenths <= left); // nothing but EndTurn ever raises it
                left = w.RemainingTenths;
                if (!r.CanMove) continue;
            }
            var at = w.Position;
            w.EndTurn();
            Assert.Equal((at, 80), (w.Position, w.RemainingTenths));
            w.EndTurn();
            Assert.Equal((at, 80, 3), (w.Position, w.RemainingTenths, w.Turn)); // an unused turn does not bank movement
        }

        [Fact]
        public void Conformance_CoarseDestinations_AreAlwaysWalkableCellsOfThePointedSurface_InTheLitCubeWhenItHoldsAny_NearestTheCentre()
        {
            int checkedCount = 0, inCube = 0, fallback = 0;
            foreach (var scale in new[] { BrickScale.Parent, BrickScale.Grandparent })
            {
                var level = new BrickScaleLevel(Grid, scale);
                foreach (var cell in level.Cells)
                    foreach (var surface in level.SurfacesOf(cell))
                        for (int tier = Math.Max(0, surface.Members.Min(m => BrickScaleMesh.TierOf(scale, m.Floor)) - 1);
                             tier <= surface.Members.Max(m => BrickScaleMesh.TierOf(scale, m.Floor)) + 1; tier++)
                        {
                            var d = BrickCoarseMove.Destination(surface, tier);
                            checkedCount++;
                            Assert.True(Grid.IsCell(d));                      // never a wall, never "no cell"
                            Assert.Contains(d, surface.Members);              // never the other surface, never the other floor
                            Assert.Equal(d, BrickCoarseMove.Destination(surface, tier)); // the same every time
                            var candidates = surface.Members.Where(m => BrickScaleMesh.TierOf(scale, m.Floor) == tier).ToList();
                            if (candidates.Count > 0) { Assert.Equal(tier, BrickScaleMesh.TierOf(scale, d.Floor)); inCube++; }
                            else { candidates = surface.Members.ToList(); fallback++; }
                            // Brute force: no candidate is nearer the hexagon's centre.
                            var c6 = BrickScales.Centre6(cell);
                            double Dist(WalkCell m)
                            {
                                var o = BrickChunkLayout.OriginOf(m.Column);
                                return Math.Pow(o.X + 1 - c6.X6 / 6.0, 2) + Math.Pow(o.Z + 1 - c6.Z6 / 6.0, 2);
                            }
                            Assert.True(candidates.All(m => Dist(m) >= Dist(d) - 1e-9));
                        }
            }
            _output.WriteLine($"{checkedCount} (surface, tier) destinations: {inCube} inside the lit cube, {fallback} with none of the surface in it (a tier above or below the surface)");
            Assert.True(checkedCount > 100 && inCube > 60 && fallback > 20);
        }

        [Fact]
        public void Conformance_AtTheBridge_TheDestinationFollowsTheSurfacePointedAt_DeckToDeck_BankToBank_RoadToRoad()
        {
            var parent = new BrickScaleLevel(Grid, BrickScale.Parent);
            var p01 = new CoarseCell(BrickScale.Parent, 0, 1);
            // The hexagon's centre (4.5, 6) lies on the 3-cube drop between the east bank [2,2] f4 and the road [1,3] f1.
            var c6 = BrickScales.Centre6(p01);
            Assert.Equal((4.5, 6.0), (c6.X6 / 6.0, c6.Z6 / 6.0));
            var deckSurface = BrickCoarseMove.SurfaceFor(parent, p01, C(1, 2, 5), 3.5, 5.0, 4.5);
            var roadSurface = BrickCoarseMove.SurfaceFor(parent, p01, C(1, 2, 1), 3.5, 1.0, 4.5);
            Assert.NotEqual(deckSurface, roadSurface);
            Assert.Contains(C(1, 2, 5), deckSurface.Members);
            Assert.Contains(C(1, 2, 1), roadSurface.Members);
            // Pointing at the deck lights layers 4-8 (its floor is 5): the destination is the deck itself.
            Assert.Equal(1, BrickScaleMesh.TierAt(BrickScale.Parent, 5.0));
            Assert.Equal(C(1, 2, 5), BrickCoarseMove.Destination(deckSurface, 1));
            // Pointing at the bank beside it lights layers 0-4: the bank nearest the centre.
            Assert.Equal(0, BrickScaleMesh.TierAt(BrickScale.Parent, 4.0));
            Assert.Equal(C(2, 2, 4), BrickCoarseMove.Destination(deckSurface, 0));
            // The road under the cut: the road cell nearest the centre, north of the tunnel.
            Assert.Equal(C(1, 3, 1), BrickCoarseMove.Destination(roadSurface, 0));
            // Grandparent G[0,0]: the deck is its own surface, the ground another.
            var grand = new BrickScaleLevel(Grid, BrickScale.Grandparent);
            var g00 = new CoarseCell(BrickScale.Grandparent, 0, 0);
            var gDeck = BrickCoarseMove.SurfaceFor(grand, g00, C(1, 2, 5), 3.5, 5.0, 4.5);
            Assert.Equal(C(1, 2, 5), BrickCoarseMove.Destination(gDeck, 0));
            var gGround = BrickCoarseMove.SurfaceFor(grand, g00, C(2, 1, 3), 5.0, 3.0, 3.0);
            Assert.Equal(C(2, 1, 3), BrickCoarseMove.Destination(gGround, 0)); // [2,1] f3 and [2,2] f4 tie: south wins
        }

        [Fact]
        public void Conformance_MovesArePricedFromWhereTheUnitActuallyStands_SoTheSameCoarseDestinationCostsLessFromNearer()
        {
            var east = DestinationOf(BrickScale.Grandparent, 1, -1, 0); // [8,-3]
            var costs = new[] { 4, 5, 6, 7 }.Select(c => new BrickWalker(Grid, C(c, -3, 3)).Plan(east).CostTenths).ToArray();
            Assert.Equal(new[] { 40, 30, 20, 10 }, costs);
        }

        [Fact]
        public void Conformance_MovementUnits_AreExact_NeverRounded()
        {
            for (int tenths = 0; tenths <= 200; tenths++)
                foreach (BrickScale scale in Enum.GetValues(typeof(BrickScale))) // every scale there is (review, AGY: a fourth would need more places)
                {
                    string shown = BrickMovementUnits.Format(tenths, scale);
                    decimal back = decimal.Parse(shown, System.Globalization.CultureInfo.InvariantCulture) * 10m * BrickMovementUnits.FineStepsPerMove(scale);
                    Assert.Equal(tenths, back); // the figure shown is the exact value: nothing rounded, up or down
                }
            Assert.Equal("0.075", BrickMovementUnits.Format(3, BrickScale.Grandparent));
            Assert.Equal("0.375", BrickMovementUnits.Format(15, BrickScale.Grandparent));
        }

        // ------------------------------------------------------------------ characterization (this board's numbers)

        /// The player self-test's whole route (BrickChunkSelfTest: the session, the turned view's two clicks, MovesProbe),
        /// replayed through the walker and the coarse destination rule, so its expected numbers are checked here first.
        [Fact]
        public void Characterization_ThePlayerSelfTestsRoute_SessionTurnedViewAndMovesProbe()
        {
            var w = new BrickWalker(Grid, C(1, 0, 2));
            void Move(WalkCell to, bool moves, int tenths, int steps)
            {
                var before = State(w);
                var plan = w.TryMove(to);
                Assert.True(plan.CanMove == moves, $"{to}: {plan}");
                Assert.Equal((tenths, steps), (plan.CostTenths, plan.StepCount));
                if (!moves) Assert.Equal(before, State(w));
            }
            WalkCell Coarse(BrickScale scale, WalkCell pointed, double hitY)
            {
                var level = new BrickScaleLevel(Grid, scale);
                Assert.True(level.TryGetSurface(pointed, out var surface));
                return BrickCoarseMove.Destination(surface, BrickScaleMesh.TierAt(scale, hitY));
            }
            // The session.
            Move(C(1, 1, 1), true, 15, 1);
            Move(C(1, 2, 1), true, 15, 1);
            Move(C(1, 2, 5), false, 53, 5);
            w.EndTurn();
            Move(C(1, 2, 5), true, 53, 5);
            Move(C(2, 1, 3), false, 30, 2);
            Move(C(2, 2, 4), true, 10, 1);
            Move(C(1, 2, 1), false, 68, 6);
            w.EndTurn();
            Move(C(2, 1, 3), true, 20, 1);
            Move(C(1, 0, 2), true, 20, 2);
            Assert.Equal((C(1, 0, 2), 133, 11, 6, 3, 40), State(w));
            // The turned view.
            Move(C(2, 3, 3), false, 48, 5);
            Move(C(2, 0, 3), true, 10, 1);
            Assert.Equal((143, 12, 30), (w.SpentTenths, w.Steps, w.RemainingTenths));
            // MovesProbe.
            w.EndTurn();
            Move(C(3, 1, 3), true, 20, 2);
            Assert.Equal(C(4, 2, 3), Coarse(BrickScale.Parent, C(4, 2, 3), 3.0));
            Move(C(4, 2, 3), true, 10, 1);
            Assert.Equal(C(1, 2, 5), Coarse(BrickScale.Parent, C(1, 2, 5), 5.0));
            Move(C(1, 2, 5), true, 28, 3);
            Move(C(4, 2, 3), false, 30, 3);
            w.EndTurn();
            Assert.Equal(C(2, 1, 3), Coarse(BrickScale.Grandparent, C(2, 1, 3), 3.0));
            Move(C(2, 1, 3), true, 30, 2);
            Assert.Equal(C(1, 2, 5), Coarse(BrickScale.Grandparent, C(1, 2, 5), 5.0));
            Move(C(1, 2, 5), true, 18, 2);
            Assert.Equal(C(6, 1, 5), Coarse(BrickScale.Grandparent, C(6, 1, 5), 5.0));
            Move(C(6, 1, 5), false, 70, 6); // over a rubble cell on the way: 7.0, not 6.0
            Move(C(4, 2, 3), true, 30, 3);
            Move(C(5, 2, 3), false, 10, 1);
            w.EndTurn();
            Assert.Equal((C(4, 2, 3), 279, 25, 13, 6, 80), State(w));
        }

        [Fact]
        public void Characterization_TheBridgeRoutesTheSelfTestWalks()
        {
            (int cost, int steps, string path) P(WalkCell from, WalkCell to)
            {
                var plan = new BrickWalker(Grid, from).Plan(to);
                return (plan.CostTenths, plan.StepCount, string.Join(" ", plan.Path));
            }
            var tunnelToDeck = P(C(1, 2, 1), C(1, 2, 5));
            Assert.Equal((53, 5), (tunnelToDeck.cost, tunnelToDeck.steps)); // round by the road, the way up and the west ramp
            Assert.Equal((28, 3), (P(C(1, 0, 2), C(1, 2, 5)).cost, P(C(1, 0, 2), C(1, 2, 5)).steps));
            Assert.Equal((30, 2), (P(C(1, 2, 5), C(2, 1, 3)).cost, P(C(1, 2, 5), C(2, 1, 3)).steps)); // deck, east ramp, rubble
            Assert.Equal((75, 6), (P(C(1, 2, 5), C(1, 3, 1)).cost, P(C(1, 2, 5), C(1, 3, 1)).steps));
            var rampToTunnel = P(C(2, 2, 4), C(1, 2, 1));
            _output.WriteLine($"tunnel -> deck {tunnelToDeck}; east ramp -> tunnel {rampToTunnel}");
            // Across the deck and round by the west ramp: 0.8 + 1.0 + 1.0 + 1.0 + 1.5 + 1.5 = 6.8 (over the rubble it is 7.0).
            Assert.Equal((68, 6), (rampToTunnel.cost, rampToTunnel.steps));
            // Deterministic: the same plan twice.
            Assert.Equal(tunnelToDeck.path, P(C(1, 2, 1), C(1, 2, 5)).path);
        }

        /// Round 12 review (Codex B2): the player self-test's slope candidates (BrickChunkSelfTest.TierProbe). Each fine hex's
        /// drawn parent top crosses from the cube of its own floor into the cube above inside one hexagon, and the centre
        /// of the surface pointed at differs between the two cubes, so a stale lit cube would command the wrong one.
        [Fact]
        public void Characterization_TheSelfTestsSlopeCandidates_CrossIntoTheCubeAbove_WithAnotherCentre()
        {
            var mesh = BrickScaleMesh.Build(Grid, BrickScale.Parent, BrickWalkPicking.NoCut);
            var level = new BrickScaleLevel(Grid, BrickScale.Parent);
            var candidates = new[]
            {
                (C(5, -1, 4), new CoarseCell(BrickScale.Parent, 2, -1), C(6, -2, 4), C(6, -1, 5)),
                (C(6, -2, 4), new CoarseCell(BrickScale.Parent, 2, -1), C(6, -2, 4), C(6, -1, 5)),
                (C(-2, 2, 4), new CoarseCell(BrickScale.Parent, -2, 1), C(-2, 2, 4), C(-3, 3, 5)),
                (C(-2, -2, 4), new CoarseCell(BrickScale.Parent, -2, -1), C(-2, -2, 4), C(-3, -1, 5)),
            };
            foreach (var (target, inCell, lowCentre, highCentre) in candidates)
            {
                var origin = BrickChunkLayout.OriginOf(target.Column);
                var centres = new Dictionary<int, HashSet<WalkCell>>();
                for (int i = 0; i < 20; i++)
                    for (int j = 0; j < 20; j++)
                    {
                        double x = origin.X + 0.05 + 0.1 * i, z = origin.Z + 0.05 + 0.1 * j;
                        var got = mesh.Pick(x, 50, z, 0, -1, 0, out var px, out var py, out var pz, out _);
                        if (got != target || BrickScales.PickCell(BrickScale.Parent, x, z) != inCell) continue;
                        int tier = BrickScaleMesh.TierAt(BrickScale.Parent, py);
                        var surface = BrickCoarseMove.SurfaceFor(level, inCell, got, px, py, pz);
                        Assert.NotNull(surface);
                        if (!centres.TryGetValue(tier, out var set)) centres[tier] = set = new HashSet<WalkCell>();
                        set.Add(BrickCoarseMove.Destination(surface, tier));
                    }
                int own = BrickScaleMesh.TierOf(BrickScale.Parent, target.Floor);
                _output.WriteLine($"{target} in {inCell}: " + string.Join("; ", centres.OrderBy(kv => kv.Key).Select(kv => $"tier {kv.Key} -> {string.Join(" ", kv.Value)}")));
                Assert.Equal(new[] { own, own + 1 }, centres.Keys.OrderBy(t => t).ToArray());
                Assert.Equal(new[] { lowCentre }, centres[own].ToArray());      // one centre per cube, whatever point of it
                Assert.Equal(new[] { highCentre }, centres[own + 1].ToArray());
                Assert.NotEqual(lowCentre, highCentre);
            }
        }

        /// Round 12 review (Codex): how far from a hexagon's exact centre the unit lands, on this board, over every
        /// (cell, surface, cube) with ground in that cube. The exact centre always lies on an edge between two fine hexes,
        /// so the nearest is at least 1.0 cube from it; broken ground pushes it further. Measured, not a designed bound.
        [Fact]
        public void Characterization_LandingOffsets_FromTheHexagonCentre_OnThisBoard()
        {
            foreach (var (scale, count, max) in new[] { (BrickScale.Parent, 59, 1.803), (BrickScale.Grandparent, 21, 3.640) })
            {
                var level = new BrickScaleLevel(Grid, scale);
                var offsets = new List<double>();
                foreach (var cell in level.Cells)
                {
                    var centre = BrickScales.Centre6(cell);
                    foreach (var surface in level.SurfacesOf(cell))
                        foreach (int tier in surface.Members.Select(m => BrickScaleMesh.TierOf(scale, m.Floor)).Distinct())
                        {
                            var c3 = BrickHexGrid.Centre3(BrickCoarseMove.Destination(surface, tier).Column);
                            offsets.Add(Math.Sqrt(Math.Pow(c3.X3 / 3.0 - centre.X6 / 6.0, 2) + Math.Pow(c3.Z3 / 3.0 - centre.Z6 / 6.0, 2)));
                        }
                }
                _output.WriteLine($"{scale}: {offsets.Count} destinations, {offsets.Min():0.000} to {offsets.Max():0.000} cubes from the exact centre, " +
                                  $"{offsets.Count(o => o < 1.25)} within 1.25 cubes");
                Assert.Equal(count, offsets.Count);
                Assert.True(offsets.Min() >= 1.0 - 1e-9);
                Assert.Equal(max, offsets.Max(), 3);
                // Under half the coarse cube's width in both scales (parent cube 4 cubes, grandparent 8), on this board.
                Assert.True(offsets.Max() < 0.5 * BrickScaleMesh.CubeSizeOf(scale));
            }
        }

        /// Round 12 review (Codex, AGY): the cutaway hides floors from view only (triage §2.3), so a hex's centre can lie on a
        /// hidden floor. The player self-test's case (HiddenDestinationProbe): at the grandparent scale, cut at floor 2,
        /// pointing anywhere on the exposed road in the tunnel, G[0,0]'s ground surface reaches from it to its centre
        /// [2,1] f3, which that cut hides and the next one (floor 3) shows. Same destination, same price, either way.
        [Fact]
        public void Characterization_UnderTheCut_TheGrandparentGroundCentreFromTheTunnelRoad_IsHidden_ButUnchanged()
        {
            var level = new BrickScaleLevel(Grid, BrickScale.Grandparent);
            foreach (int cut in new[] { 2, 3, BrickWalkPicking.NoCut })
            {
                var mesh = BrickScaleMesh.Build(Grid, BrickScale.Grandparent, cut);
                var road = C(1, 2, 1);
                var origin = BrickChunkLayout.OriginOf(road.Column);
                var destinations = new HashSet<WalkCell>();
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++)
                    {
                        double x = origin.X + 0.25 + 0.5 * i, z = origin.Z + 0.25 + 0.5 * j;
                        var h = mesh.TopHeightAt(road, x, z);
                        if (!h.HasValue) continue;
                        var cell = BrickScales.PickCell(BrickScale.Grandparent, x, z);
                        Assert.Equal(new CoarseCell(BrickScale.Grandparent, 0, 0), cell);
                        var surface = BrickCoarseMove.SurfaceFor(level, cell, road, x, h.Value, z);
                        destinations.Add(BrickCoarseMove.Destination(surface, BrickScaleMesh.TierAt(BrickScale.Grandparent, h.Value)));
                    }
                Assert.Equal(new[] { C(2, 1, 3) }, destinations.ToArray());
                Assert.Equal(cut != 2, BrickWalkPicking.IsShown(C(2, 1, 3), cut)); // hidden only by the cut at floor 2
            }
            var plan = new BrickWalker(Grid, C(1, 2, 5)).Plan(C(2, 1, 3)); // from the deck, as in the self-test (3.2 left there)
            Assert.Equal((WalkPlanKind.Move, 30, 2), (plan.Kind, plan.CostTenths, plan.StepCount));
        }
    }
}
