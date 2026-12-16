using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 26: the walkable oblate planet (OblatePlanet.cs, the pure-C# core of the opt-in --oblate-planet demo). Pins the planet
    /// the player builds (the self-test compares the same digest), the playtest's cap-to-belt leg and its return, the step costs,
    /// the tiles the player sees and clicks, the turn economy, and the guard that keeps camera movement out of it.
    public class OblatePlanetTests
    {
        private static readonly Lazy<OblatePlanetGraph> Shared = new Lazy<OblatePlanetGraph>(() => new OblatePlanetGraph());
        private static OblatePlanetGraph G => Shared.Value;
        private static int Cell(OblateRegion r, int i, int j) => G.IndexOf(new OblateCellId(r, i, j));
        private static int Start => Cell(OblateRegion.North, 0, 46);
        private static int Dest => Cell(OblateRegion.Belt, 78, 2);
        private static int Focus => Cell(OblateRegion.North, 0, 49);
        private static string Ids(IEnumerable<int> cells) => string.Join(" ", cells.Select(c => G.Cells[c].ToString()));

        public const string ExpectedDigest = "7664034c87e1fbda";

        private static OVec StartFocus => G.StepPath(Focus, Cell(OblateRegion.Belt, 77, 0))[OblatePlanetGraph.PathSegments / 2];
        // The demo's start view (OblatePlanetDemo.StartViewFocus, a Unity script): the middle of the seam step, looking north.
        private static OblateController NewController() => new OblateController(G, Start, StartFocus, G.P[Start] - StartFocus);

        [Fact]
        public void ThePlanet_PassesRound25sAudits()
        {
            var a = G.Audit();
            Assert.Equal(18306, a.Cells);
            Assert.Equal(54912, a.Links);
            Assert.Equal(36608, a.Triangles);
            Assert.Equal(0, a.NonReciprocal);
            Assert.Equal(0, a.LinksNotInTwoTriangles);
            Assert.Equal(2, a.Euler);
            Assert.Equal(12, a.DefectSum);
            Assert.Equal(0, a.TilesWithWrongCornerCount);
            Assert.Equal(0, a.InteriorCapCellsDifferent);
            Assert.True(a.InteriorCapCellsChecked > 14000);
            // Round 26 review: the belt's inner rows against today's rule too (the column modulo N): 314 x 8 cells, none different.
            Assert.Equal(314 * 8, a.InteriorBeltCellsChecked);
            Assert.Equal(0, a.InteriorBeltCellsDifferent);
            Assert.Equal(500, a.NonSix);
            Assert.Equal(10, G.K);
            Assert.Equal(314, G.N);
        }

        [Fact]
        public void ThePlanet_IsPinnedByItsDigest_AndRebuildsTheSame()
        {
            Assert.Equal(ExpectedDigest, G.Digest());
            Assert.Equal(ExpectedDigest, new OblatePlanetGraph().Digest());
            Assert.Equal(ExpectedDigest, OblatePlanetSelfTest_ExpectedDigest);
        }

        // The player's self-test pins the same value (OblatePlanetSelfTest.ExpectedDigest, a Unity script): kept equal by hand.
        private const string OblatePlanetSelfTest_ExpectedDigest = "7664034c87e1fbda";

        [Fact]
        public void TheProvisionalShape_IsTheRound25IllustrativeOne()
        {
            Assert.Equal(100.0, G.Sp.A);
            Assert.Equal(30.0, G.Sp.C, 12);
            Assert.Contains("PROVISIONAL", OblatePlanetGraph.ProvisionalLabel);
            Assert.Contains("not canon", OblatePlanetGraph.ProvisionalLabel);
        }

        [Fact]
        public void InteriorTiles_AreTodaysHexagons()
        {
            // An interior cap chunk and an interior belt chunk: their tile corners are the chart hexagon (+-1, +-2/3), (0, +-4/3)
            // round the centre (the belt's x scaled by Wa / 2), mapped onto the surface.
            foreach (int i in new[] { Cell(OblateRegion.North, 3, 5), Cell(OblateRegion.South, -7, 2), Cell(OblateRegion.Belt, 40, 5) })
            {
                Assert.False(G.OnSeam(i));
                var region = G.Cells[i].Region;
                double sx = region == OblateRegion.Belt ? G.Wa / 2 : 1.0;
                var expected = new[] { (sx, 2.0 / 3), (0.0, 4.0 / 3), (-sx, 2.0 / 3), (-sx, -2.0 / 3), (0.0, -4.0 / 3), (sx, -2.0 / 3) }
                    .Select(o => G.FromChart(region, G.ChartA[i] + o.Item1, G.ChartB[i] + o.Item2)).ToList();
                var corners = G.Tile[i].Select(t => G.Corner[t]).ToList();
                Assert.Equal(6, corners.Count);
                foreach (var c in corners) Assert.Contains(expected, e => (e - c).Length < 1e-9);
            }
        }

        [Fact]
        public void EveryTileMarkedTodaysHexagon_IsExactlyTheChartHexagon_SoItsCubeLinesStayInside()
        {
            // Round 26 review: the x1 cube lines are drawn from the ideal chart hexagon; they are drawn only on tiles for which
            // TileIsTodaysHexagon holds, and every such tile's six corners are exactly that hexagon.
            int marked = 0;
            for (int i = 0; i < G.Count; i++)
            {
                if (!G.TileIsTodaysHexagon(i)) continue;
                marked++;
                var region = G.Cells[i].Region;
                double sx = region == OblateRegion.Belt ? G.Wa / 2 : 1.0;
                var expected = new[] { (sx, 2.0 / 3), (0.0, 4.0 / 3), (-sx, 2.0 / 3), (-sx, -2.0 / 3), (0.0, -4.0 / 3), (sx, -2.0 / 3) }
                    .Select(o => G.FromChart(region, G.ChartA[i] + o.Item1, G.ChartB[i] + o.Item2)).ToList();
                foreach (int t in G.Tile[i]) Assert.Contains(expected, e => (e - G.Corner[t]).Length < 1e-9);
                Assert.False(G.OnSeam(i));
            }
            Assert.Equal(ExpectedTodaysHexagonTiles, marked);
        }

        public const int ExpectedTodaysHexagonTiles = 17050; // of 18,306 cells; the rest are seam tiles or touch one

        [Fact]
        public void Tiles_ShareAnEdgeExactlyWhereTheirCellsAreLinked()
        {
            for (int i = 0; i < G.Count; i++)
            {
                var tile = G.Tile[i];
                for (int k = 0; k < tile.Length; k++)
                {
                    var (a, b, c) = G.Triangles[tile[k]];
                    var (d, e, f) = G.Triangles[tile[(k + 1) % tile.Length]];
                    var shared = new[] { a, b, c }.Intersect(new[] { d, e, f }).Where(x => x != i).ToList();
                    Assert.Single(shared); // consecutive corners: the two triangles on either side of one link (i, j)
                    Assert.True(G.IsEdge(i, shared[0]));
                }
            }
        }

        [Fact]
        public void Pick_ChoosesTheTileTheRayMeets_OneSelectableChunkPerDisplayedSpace()
        {
            // Rays from 40 cubes out, straight down onto every tenth cell's centre and onto a point inside its tile (towards each corner).
            int checkedRays = 0;
            for (int i = 0; i < G.Count; i += 10)
            {
                var n = G.Nrm[i];
                Assert.Equal(i, G.Pick(G.P[i] + n * 40.0, -n, out _));
                foreach (int t in G.Tile[i])
                {
                    var inside = OVec.Lerp(G.P[i], G.Corner[t], 0.6);
                    var origin = inside + n * 40.0;
                    Assert.Equal(i, G.Pick(origin, inside - origin, out _));
                    checkedRays++;
                }
            }
            Assert.True(checkedRays > 10000);
            // Off the planet: nothing.
            Assert.Equal(-1, G.Pick(new OVec(0, 500, 0), new OVec(1, 0, 0), out _));
        }

        [Fact]
        public void TheGuideLeg_CapToBelt_SixStepsCostSixPointFour_CrossingTheSeamOnce()
        {
            var plan = OblateRoute.Plan(G, Start, Dest);
            Assert.True(plan.Ok);
            Assert.Equal("N(0,46) N(-1,47) N(0,48) N(0,49) E(77,0) E(77,1) E(78,2)", Ids(plan.Cells));
            Assert.Equal(new[] { 10, 10, 10, 14, 10, 10 }, plan.StepTenths);
            Assert.Equal(64, plan.CostTenths);
            var kinds = Enumerable.Range(1, plan.StepCount).Select(k => G.KindOf(plan.Cells[k - 1], plan.Cells[k])).ToList();
            Assert.Equal(new[] { OblateLinkKind.CapLattice, OblateLinkKind.CapLattice, OblateLinkKind.CapLattice, OblateLinkKind.Seam,
                                 OblateLinkKind.BeltLattice, OblateLinkKind.BeltLattice }, kinds);
            // The seam step: N(0,49) -> E(77,0), 2.75 cubes along the surface (more than its chord), 1.4 steps.
            double len = G.SurfaceLength(plan.Cells[3], plan.Cells[4]);
            double chord = (G.P[plan.Cells[3]] - G.P[plan.Cells[4]]).Length;
            Assert.InRange(len, 2.65, 2.85);
            Assert.True(len > chord);
            // Down turns with the ground: 31.2 deg off the planet's axis at the start, 61.7 at the destination.
            Assert.Equal(31.18, G.DownFromAxisDeg(Start), 2);
            Assert.Equal(61.72, G.DownFromAxisDeg(Dest), 2);
        }

        [Fact]
        public void TheGuideReturn_BeltToCap_SixStepsCostSixPointFour()
        {
            var plan = OblateRoute.Plan(G, Dest, Start);
            Assert.Equal("E(78,2) E(78,1) E(79,0) N(-2,49) N(-1,48) N(-1,47) N(0,46)", Ids(plan.Cells));
            Assert.Equal(new[] { 10, 10, 14, 10, 10, 10 }, plan.StepTenths);
            Assert.Equal(64, plan.CostTenths);
        }

        [Fact]
        public void StepCosts_LatticeStepsAreTodaysAndSeamStepsTheirSurfaceLength()
        {
            int seamLinks = 0, min = int.MaxValue, max = 0;
            for (int u = 0; u < G.Count; u++)
                foreach (int v in G.Adj[u])
                {
                    if (v < u) continue;
                    var kind = G.KindOf(u, v);
                    int cost = G.CostTenths(u, v);
                    Assert.Equal(cost, G.CostTenths(v, u));
                    if (kind == OblateLinkKind.CapLattice || kind == OblateLinkKind.BeltLattice) { Assert.Equal(10, cost); continue; }
                    seamLinks++;
                    double len = G.SurfaceLength(u, v);
                    Assert.Equal(Math.Max(10, (int)Math.Round(10 * len / 2.0, MidpointRounding.AwayFromZero)), cost);
                    Assert.True(len >= (G.P[u] - G.P[v]).Length); // along the surface, never the chord
                    min = Math.Min(min, cost);
                    max = Math.Max(max, cost);
                }
            Assert.True(seamLinks > 1000);
            // Round 26 review: the guide's "a seam step costs 1.2-2.2", exactly.
            Assert.Equal(12, min);
            Assert.Equal(22, max);
        }

        [Fact]
        public void TheWalker_PlaysTheGuideLoop()
        {
            var w = new OblateWalker(G, Start);
            var out1 = w.Issue(Dest);
            Assert.True(out1.Accepted && out1.Arrived);
            Assert.Equal("N(0,46) N(-1,47) N(0,48) N(0,49) E(77,0) E(77,1) E(78,2)", Ids(out1.Walked));
            Assert.Equal(64, out1.SpentTenths);
            Assert.Equal(16, w.RemainingTenths);
            Assert.Equal(Dest, w.Position);
            // Clicking the way back BEFORE Enter: 1.6 is left, so one 1.0 step is walked now and the rest waits for the end of turn.
            var early = new OblateWalker(G, Start);
            early.Issue(Dest);
            var waiting = early.Issue(Start);
            Assert.True(waiting.Accepted && !waiting.Arrived);
            Assert.Equal(1, waiting.StepsWalked);
            Assert.Equal(6, early.RemainingTenths);
            var next = early.AdvanceTurn();
            Assert.True(next.Arrived);
            Assert.Equal(Start, early.Position);
            // The guide's way: Enter first, then the click.
            var turn2 = w.AdvanceTurn();
            Assert.False(turn2.Accepted);
            Assert.Equal(2, w.Turn);
            Assert.Equal(80, w.RemainingTenths);
            var back = w.Issue(Start);
            Assert.True(back.Accepted && back.Arrived);
            Assert.Equal(Start, w.Position);
            Assert.Equal(16, w.RemainingTenths);
            Assert.Equal(128, w.SpentTenths);
            Assert.Equal(160, w.GrantedTenths);
        }

        [Fact]
        public void TheWalker_EndOfTurnReplacesMovement_AndCancelRefundsNothing()
        {
            var w = new OblateWalker(G, Start);
            var far = Cell(OblateRegion.Belt, 78, 5);
            var first = w.Issue(far);
            Assert.True(first.Accepted && !first.Arrived && w.HasOrder);
            int left = w.RemainingTenths;
            var before = w.Ledger;
            Assert.True(w.Cancel());
            Assert.False(w.HasOrder);
            Assert.Equal(left, w.RemainingTenths);
            Assert.Equal(before.SpentTenths, w.SpentTenths);
            Assert.Equal(before.Position, w.Position);
            w.AdvanceTurn();
            Assert.Equal(80, w.RemainingTenths); // replaced, not topped up: the old turn's leftover does not carry over
        }

        [Fact]
        public void CameraMovement_NeverTouchesTheEconomy()
        {
            var ctl = NewController();
            ctl.Click(Dest, false); // an order in flight: the ledger has something to lose
            ctl.Click(Cell(OblateRegion.Belt, 78, 9), false);
            Assert.True(ctl.Walker.HasOrder);
            var before = ctl.Walker.Ledger;
            var rng = new Random(26);
            int actions = 0;
            for (int i = 0; i < 600; i++)
            {
                switch (rng.Next(5))
                {
                    case 0: ctl.ViewZoom(rng.Next(2) == 0 ? -1 : 1); break;
                    case 1: ctl.ViewOrbit(rng.NextDouble() * 60 - 30, rng.NextDouble() * 20 - 10); break;
                    case 2: ctl.ViewPan(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, 0.05); break;
                    case 3: ctl.ViewFocus(G.P[rng.Next(G.Count)]); break;
                    default: ctl.ViewReset(); break;
                }
                actions++;
                Assert.Equal(before, ctl.Walker.Ledger);
            }
            Assert.Equal(actions, ctl.Guard.ViewActions);
            Assert.Equal(0, ctl.Guard.Violations);
        }

        [Fact]
        public void TheEconomyGuard_CatchesAndUndoesALeak()
        {
            // The mutation proof: actions that grant, spend or drop movement, run as if they were view actions, are each caught.
            var ctl = NewController();
            ctl.Click(Cell(OblateRegion.Belt, 78, 9), false);
            var before = ctl.Walker.Ledger;
            var committed = ctl.Walker.Committed;
            Assert.NotNull(committed); // an order is in flight: there is a committed plan to lose
            ctl.ViewActionForProbe("grant", () => { ctl.Walker.AdvanceTurn(); return true; });
            Assert.Equal(1, ctl.Guard.Violations);
            Assert.Equal(before, ctl.Walker.Ledger);
            Assert.Same(committed, ctl.Walker.Committed);
            ctl.ViewActionForProbe("spend", () => { ctl.Walker.Issue(Dest); return true; });
            Assert.Equal(2, ctl.Guard.Violations);
            Assert.Equal(before, ctl.Walker.Ledger);
            Assert.Same(committed, ctl.Walker.Committed);
            // Round 26 review: a guarded Cancel clears the committed plan; the undo must put the plan back, not only its cells.
            ctl.ViewActionForProbe("drop", () => ctl.Walker.Cancel());
            Assert.Equal(3, ctl.Guard.Violations);
            Assert.Equal(before, ctl.Walker.Ledger);
            Assert.Same(committed, ctl.Walker.Committed);
            Assert.Contains("undone", ctl.Guard.LastViolation);
            // And the restored order still walks on: the next turn walks the committed route's next part.
            var next = ctl.EndTurn();
            Assert.True(next.Accepted);
            Assert.Same(committed, next.Plan);
        }

        [Fact]
        public void TheTurnsMovement_IsTheSameAtEveryZoom_AndARouteCostsTheSame()
        {
            var ctl = NewController();
            var costs = new HashSet<int>();
            for (int k = 0; k <= OblateView.TopStep; k++)
            {
                while (ctl.View.Step < k) ctl.ViewZoom(+1);
                costs.Add(ctl.Walker.Preview(Dest).CostTenths);
                ctl.EndTurn();
                Assert.Equal(OblateWalker.AllowanceTenths, ctl.Walker.RemainingTenths);
            }
            Assert.Single(costs);
            Assert.Contains(64, costs);
        }

        [Fact]
        public void TheStartView_IsReproducible_AndSeesBothEndsOfTheLeg()
        {
            var a = NewController();
            var b = NewController();
            a.View.Pose(out var pa, out var fa, out var ua);
            b.View.Pose(out var pb, out var fb, out var ub);
            Assert.Equal(pa, pb); Assert.Equal(fa, fb); Assert.Equal(ua, ub);
            a.ViewPan(1, 1, 0.5); a.ViewOrbit(20, 5); a.ViewZoom(3);
            a.ViewReset();
            a.View.Pose(out var pr, out var fr, out var ur);
            Assert.Equal(pa, pr); Assert.Equal(fa, fr); Assert.Equal(ua, ur);
            // A 60-degree, 16:9 pinhole from the start pose: both ends in front of the camera and inside the frame.
            foreach (int cell in new[] { Start, Dest })
            {
                var d = G.P[cell] - pa;
                double z = d.Dot(fa);
                double y = d.Dot(ua) / z, x = d.Dot(ua.Cross(fa)) / z; // Unity: right = up x forward
                double tan = Math.Tan(30 * Math.PI / 180);
                Assert.True(z > 0);
                Assert.InRange(y, -tan * 0.95, tan * 0.95);
                Assert.InRange(x, -tan * 16 / 9 * 0.95, tan * 16 / 9 * 0.95);
            }
        }

        [Fact]
        public void TheController_KeepsTheFlatDemosClickRules()
        {
            var ctl = NewController();
            Assert.True(ctl.UnitSelected);
            ctl.Click(Start, false); // the unit's own hex: deselects
            Assert.False(ctl.UnitSelected);
            var none = ctl.Click(Dest, false); // not selected: no order
            Assert.Null(none);
            Assert.Equal(Start, ctl.Walker.Position);
            ctl.Click(-1, true); // on the unit: selects
            Assert.True(ctl.UnitSelected);
            var go = ctl.Click(Dest, false);
            Assert.True(go.Accepted && go.Arrived);
            Assert.Contains("6 steps, 6.4 in all, 1 turn.", ctl.LastMove);
            Assert.True(ctl.Cancel("Esc") == false); // nothing left to drop
        }
    }
}
