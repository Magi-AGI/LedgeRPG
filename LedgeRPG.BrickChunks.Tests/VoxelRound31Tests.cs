using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// The round-31 overlay test switches VoxelPlanet.LegacyB6Overlay (a static evidence switch), so its class runs on its own.
    [CollectionDefinition("Round 31, sequential (static evidence switch)", DisableParallelization = true)]
    public class Round31SequentialCollection { }

    /// Round 31 on the scaled body (the owner: the hex grid floats "one block higher" at k = 6, 9 and 10; "you still can't
    /// navigate at level 7 or above ... move all the way up to like level 23 or level 24"): the grid on the DRAWN ground, with
    /// b6's rule as the control (VoxelPlanet.LegacyB6Overlay, evidence only); the route level per camera level; the bounded 1 m
    /// search; coarse orders paid in real metres and walked exactly; a distant route over a face boundary. Pure C#, no Editor.
    [Collection("Round 31, sequential (static evidence switch)")]
    public class VoxelRound31Tests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles.NewScaled);
        private static VoxelPlanet P => Shared.Value;
        private readonly ITestOutputHelper _out;
        public VoxelRound31Tests(ITestOutputHelper output) { _out = output; }

        private static VoxelCellId Start => P.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2)); // round 24's MarkerStart
        private static OVec Pt(VoxelCellId id) { VoxelPlanet.FloorPoint(id, out double x, out double y, out double z); return new OVec(x, y, z); }
        private static int Dir(VoxelView v) { VoxelViews.Up(v, out int x, out int y, out int z); return x > 0 ? 0 : x < 0 ? 1 : y > 0 ? 2 : y < 0 ? 3 : z > 0 ? 4 : 5; }

        [Fact]
        public void The_route_level_is_the_drawn_level_or_the_coarsest_whose_step_fits_a_turn_of_the_zooms_tier()
        {
            var rows = new List<string>();
            for (int k = 0; k <= 24; k++)
            {
                int n = VoxelLedger.TierAt(k), d = VoxelZoom.DrawnLevel(P, k), r = VoxelRoute.RouteLevel(P, k);
                rows.Add($"k{k}: tier {n}, drawn L{d}, route L{r}");
                if (k <= 6) { Assert.Equal(0, r); continue; }
                Assert.InRange(r, 1, d);
                Assert.True(3.6 * VoxelPlanet.CubeEdge(r) <= VoxelLedger.TurnSeconds(n), $"k {k}: a level-{r} step can exceed a tier-{n} turn");
                Assert.True(r == d || 3.6 * VoxelPlanet.CubeEdge(r + 1) > VoxelLedger.TurnSeconds(n), $"k {k}: level {r} is not the coarsest that fits");
            }
            // round 31 pinned the levels for its body; they follow the drawn level, which follows the camera's distance (round 33:
            // framed from the body's size), so the rule is the pin: the drawn level, or the coarsest whose step fits the zoom's turn
            for (int k = 7; k <= 24; k++) Assert.Equal(Math.Min(VoxelZoom.DrawnLevel(P, k), VoxelRoute.CoarsestFitting(VoxelLedger.TierAt(k))), VoxelRoute.RouteLevel(P, k));
            Assert.Equal(new[] { 0, 4, 7, 10, 14, 17, 20, 23 }, Enumerable.Range(0, 8).Select(VoxelRoute.CoarsestFitting).ToArray());
            // x1..x64: 1 m cells up to FineReachMetres; beyond it x16..x64 step between level-4 cells and x1..x8 keep 1 m cells (refused)
            for (int k = 0; k <= 6; k++)
            {
                Assert.Equal(0, VoxelRoute.RouteLevelFor(P, k, VoxelRoute.FineReachMetres));
                Assert.Equal(k >= 4 ? 4 : 0, VoxelRoute.RouteLevelFor(P, k, VoxelRoute.FineReachMetres + 1));
            }
            _out.WriteLine(string.Join("\n", rows));
        }

        [Fact]
        public void The_1_m_search_on_the_scaled_body_refuses_at_once_past_one_and_a_half_times_its_reach_and_plans_a_nearer_route_inside_its_bound()
        {
            var sp = Pt(Start);
            var far = P.NearestCell0(sp.X + 700, sp.Y, sp.Z + 40, 8.0);
            var near = P.NearestCell0(sp.X + 150, sp.Y, sp.Z + 40, 8.0);
            Assert.True(far.HasValue && near.HasValue);
            var refused = VoxelRoute.Find(P, Start, far.Value);
            Assert.False(refused.Ok);
            Assert.StartsWith("too far to plan in 1 m steps", refused.Refusal);
            Assert.Equal(0, refused.Expanded);
            var plan = VoxelRoute.Find(P, Start, near.Value);
            Assert.True(plan.Ok, plan.Refusal);
            Assert.InRange(plan.Expanded, 1, VoxelRoute.MaxExpandedScaled);
            Assert.Equal(plan.StepCosts.Sum(c => (long)c), plan.CostDm);
            Assert.True(700 > 1.5 * VoxelRoute.FineReachMetres && 150 < VoxelRoute.FineReachMetres);
            _out.WriteLine($"700 m: refused [{refused.Refusal}] after {refused.Expanded} cells; 150 m: {plan.StepCount} steps, {VoxelLedger.Metres(plan.CostDm)}, {plan.Expanded} cells expanded (bound {VoxelRoute.MaxExpandedScaled}; reach {VoxelRoute.FineReachMetres} m)");
        }

        [Fact]
        public void With_the_cutaway_the_roads_hex_lies_on_the_tops_left_shown_never_on_a_hidden_cube()
        {
            var road = P.FromBoardCell(new WalkCell(new BrickChunk(1, 2), 1));
            var deck = P.FromBoardCell(new WalkCell(new BrickChunk(1, 2), 5));
            int cut = road.Floor + 2; // the demo's Hidden at level 0: the board's cubes (|x|, |z| within 40 m) from row `cut` up
            Func<int, int, int, bool> hidden = (x, y, z) => y >= cut && y > 0 && Math.Abs(x + 0.5) <= 40 && Math.Abs(z + 0.5) <= 40;
            (int x, int y, int z) TopCube(VoxelCellId id, VoxelOutlinePiece q, int up)
            {
                VoxelViews.FromView(id.View, (int)Math.Floor(0.5 * (q.A0 + q.A1)), (int)Math.Floor(0.5 * (q.B0 + q.B1)), q.Top + up, out int x, out int y, out int z);
                return (x, y, z);
            }
            // red: b1's rule (no cutaway in the outline) laid part of the road's hex on cubes the cutaway hides
            var plain = new List<VoxelOutlinePiece>();
            P.HexOutlinePieces(road, plain);
            int onHidden = plain.Count(q => { var c = TopCube(road, q, 0); return hidden(c.x, c.y, c.z); });
            Assert.True(onHidden > 0, "without the cutaway in the rule, some piece should sit on a hidden cube (the b1 failure)");
            foreach (var (id, h) in new[] { (road, hidden), (deck, (Func<int, int, int, bool>)null) })
            {
                var pieces = new List<VoxelOutlinePiece>();
                P.HexOutlinePieces(id, pieces, h);
                Assert.NotEmpty(pieces);
                foreach (var q in pieces)
                {
                    var c = TopCube(id, q, 0); var above = TopCube(id, q, 1);
                    Assert.True(P.Solid(0, c.x, c.y, c.z) && (h == null || !h(c.x, c.y, c.z)), $"{id}: a piece on a cube not shown");
                    Assert.True(!P.Solid(0, above.x, above.y, above.z) || (h != null && h(above.x, above.y, above.z)), $"{id}: a piece under a shown cube");
                }
            }
            _out.WriteLine($"road {road}, deck {deck}, cut at row {cut}: without the cutaway in the rule {onHidden} of {plain.Count} road pieces sat on hidden cubes; with it none");
        }

        [Theory]
        [InlineData(7, 1400.0)]
        [InlineData(9, 1400.0)]
        [InlineData(10, 4000.0)]
        [InlineData(23, 2000000.0)]
        [InlineData(24, 2500000.0)]
        public void A_coarse_order_costs_its_real_metres_every_step_fits_a_turn_and_the_walk_spends_exactly_that(int k, double metres)
        {
            int R = VoxelRoute.RouteLevel(P, k), n = VoxelLedger.TierAt(k);
            double x = metres * Math.Cos(Math.PI / 6), z = metres * Math.Sin(Math.PI / 6);
            double rr = Math.Sqrt(x * x + z * z), y = P.SurfaceHeight(rr); // round 33: the lens's surface (round 31 used the spheroid's)
            var target = P.NearestCellAt(R, x, y, z, 4 * VoxelPlanet.CubeEdge(R));
            Assert.True(target.HasValue, $"no level-{R} cell near ({x:0}, {y:0}, {z:0})");
            var plan = VoxelRoute.FindCoarse(P, Start, target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            Assert.Equal(R, plan.RouteLevel);
            Assert.Equal(Start, plan.Path[0]);
            Assert.Equal(target.Value, plan.CoarsePath[plan.CoarsePath.Count - 1]);
            Assert.Equal(P.AnchorOf(target.Value), plan.Path[plan.Path.Count - 1]);
            Assert.All(plan.Path, q => Assert.True(q.Level == 0 && P.IsCell(q)));
            double chord = 0;
            for (int i = 0; i + 1 < plan.Path.Count; i++)
            {
                double d = (Pt(plan.Path[i + 1]) - Pt(plan.Path[i])).Length;
                chord += d;
                Assert.Equal((int)Math.Max(1, Math.Round(10.0 * d)), plan.StepCosts[i]);
                Assert.True(plan.StepCosts[i] <= VoxelLedger.TurnBudgetDm(n), $"step {i} costs {plan.StepCosts[i]} dm, more than a tier-{n} turn");
            }
            Assert.Equal(plan.StepCosts.Sum(q => (long)q), plan.CostDm);
            Assert.True(plan.CostDm >= (long)Math.Floor(10 * (Pt(plan.Path[plan.Path.Count - 1]) - Pt(Start)).Length) - plan.StepCount);
            // walked at the zoom's tier: turn by turn, exactly the forecast, exactly the cost
            var w = new VoxelWalker(P, Start, n);
            var stops = VoxelForecast.Split(plan.Path, plan.StepCosts, w.RemainingDm, VoxelLedger.TurnBudgetDm(n), out string none);
            Assert.Null(none);
            var first = w.Issue(plan);
            Assert.True(first.Accepted, first.Note);
            Assert.Equal(stops[0].Cell, w.Position);
            int turns = 1;
            while (w.HasOrder && turns < 1000)
            {
                w.AdvanceTurn(n);
                Assert.Equal(stops[turns].Cell, w.Position);
                turns++;
            }
            Assert.False(w.HasOrder);
            Assert.Equal(stops.Count, turns);
            Assert.Equal(plan.Path[plan.Path.Count - 1], w.Position);
            Assert.Equal(plan.CostDm, w.TotalSpentDm);
            _out.WriteLine($"k {k}: tier {n}, route level {R}; {plan.CoarsePath.Count} cells, {plan.StepCount} steps, {VoxelLedger.Metres(plan.CostDm)} ({chord / 1000:0.###} km of steps); {turns} turns of {VoxelLedger.Metres(VoxelLedger.TurnBudgetDm(n))}; {plan.Expanded} cells expanded");
        }

        [Fact]
        public void A_distant_route_crosses_from_the_top_views_ground_over_a_view_seam_to_the_rims_southern_side_and_is_walked_exactly()
        {
            // Round 33, the lens: the top view owns the northern face almost to the rim; a side view owns only a sliver about its axis
            // from about 74 percent of the way out (where the faces reach 45 degrees), on both faces. Round 31's target - a side view's
            // hex 5 degrees south of the spheroid's equator - becomes one just south of the rim's edge on +X.
            int k = 24, R = VoxelRoute.RouteLevel(P, k), n = VoxelLedger.TierAt(k);
            double s = VoxelPlanet.CubeEdge(R), rr = P.EqRadius - 2 * s;
            var target = P.NearestCellAt(R, rr, -P.SurfaceHeight(rr), 0, 4 * s);
            Assert.True(target.HasValue, $"no level-{R} cell near the rim's southern side on +X");
            var plan = VoxelRoute.FindCoarse(P, Start, target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            var views = plan.CoarsePath.Select(q => q.View).Distinct().ToList();
            Assert.Contains(VoxelView.Top, views);
            Assert.True(views.Count >= 2, string.Join(" ", views));
            var goal = plan.Path[plan.Path.Count - 1];
            Assert.NotEqual(VoxelView.Top, goal.View);
            Assert.True(Pt(goal).Y < 0, $"the unit would stand at y {Pt(goal).Y:0} m");
            var w = new VoxelWalker(P, Start, n);
            Assert.True(w.Issue(plan).Accepted);
            int turns = 1;
            while (w.HasOrder && turns < 1000) { w.AdvanceTurn(n); turns++; }
            Assert.Equal(goal, w.Position);
            Assert.Equal(plan.CostDm, w.TotalSpentDm);
            _out.WriteLine($"{Start} -> {target.Value} (stands on {goal}, y {Pt(goal).Y / 1000:0.0} km): {plan.CoarsePath.Count} cells over views [{string.Join(" ", views)}], {VoxelLedger.Metres(plan.CostDm)}, {turns} turn(s) at tier {n}, {plan.Expanded} cells expanded");
        }

        [Fact]
        public void The_walker_commits_exactly_the_previewed_plan_and_refuses_one_that_does_not_start_where_it_stands()
        {
            var sp = Pt(Start);
            var target = P.NearestCellAt(7, sp.X + 1000, sp.Y, sp.Z + 300, 4 * VoxelPlanet.CubeEdge(7));
            Assert.True(target.HasValue);
            var w = new VoxelWalker(P, Start, 2);
            var plan = w.Plan(target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            var elsewhere = new VoxelWalker(P, plan.Path[1], 2);
            Assert.False(elsewhere.Issue(plan).Accepted);
            var stops = w.Forecast(plan, VoxelLedger.TurnBudgetDm(2), out _);
            var step = w.Issue(plan);
            Assert.True(step.Accepted, step.Note);
            Assert.Equal(stops[0].Cell, w.Position);
            Assert.Equal(stops[0].SpentDm, w.SpentDm);
            Assert.Equal(plan.StepCosts.Take(step.StepsWalked).Select(q => (int)q), step.Costs);
        }

        // ---- the hex grid on the DRAWN ground (the .NET probe's measurement, kept as a test)

        private static void B6Pieces(VoxelCellId id, List<VoxelOutlinePiece> pieces)
        {
            VoxelViews.FootprintCentre(id.Column, id.Row, out int ac, out int bc);
            double[] da = VoxelViews.HexCornerA, db = VoxelViews.HexCornerB;
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                if (id.Level == 0) { pieces.Add(new VoxelOutlinePiece(ac + da[i], bc + db[i], ac + da[j], bc + db[j], id.Floor - 1)); continue; }
                for (int p = 0; p < 6; p++)
                {
                    double t0 = p / 6.0, t1 = (p + 1) / 6.0, tm = (t0 + t1) / 2;
                    double am = ac + da[i] + (da[j] - da[i]) * tm, bm = bc + db[i] + (db[j] - db[i]) * tm;
                    int top = P.ColumnTop(id.Level, id.View, (int)Math.Floor(am), (int)Math.Floor(bm), id.Floor - 6, id.Floor + 2);
                    if (top == int.MinValue) continue;
                    pieces.Add(new VoxelOutlinePiece(ac + da[i] + (da[j] - da[i]) * t0, bc + db[i] + (db[j] - db[i]) * t0, ac + da[i] + (da[j] - da[i]) * t1, bc + db[i] + (db[j] - db[i]) * t1, top));
                }
            }
        }

        /// The player's grid round the start (22 columns, within 44 cubes; round 31 also inside the finest ring) laid by one rule,
        /// against ring 0 of the drawn ground (CollectFacesRing at the level, centred on the start): at 72 fixed points a hex, the
        /// outline's height minus the drawn top nearest it there (cubes). Returns (points, on, floating, buried, gaps, no ground).
        private static (int samples, int on, int floating, int buried, int gaps, int none) Audit(int L, bool b6)
        {
            double s = VoxelPlanet.CubeEdge(L);
            var f = Pt(Start);
            var faces = new List<VoxelFace>();
            P.CollectFacesRing(L, f.X, f.Y, f.Z, 0, 48 * s, null, faces);
            var tops = new Dictionary<(int dir, int a, int b), List<int>>();
            foreach (var face in faces)
                foreach (var v in VoxelViews.All)
                {
                    if (face.Dir != Dir(v)) continue;
                    VoxelViews.ToView(v, face.X, face.Y, face.Z, out int a, out int b, out int u);
                    if (!tops.TryGetValue((face.Dir, a, b), out var list)) tops[(face.Dir, a, b)] = list = new List<int>();
                    list.Add(u);
                }
            int samples = 0, on = 0, fl = 0, bu = 0, gaps = 0, none = 0;
            var pieces = new List<VoxelOutlinePiece>();
            double[] da = VoxelViews.HexCornerA, db = VoxelViews.HexCornerB;
            foreach (var view in VoxelViews.All)
            {
                VoxelViews.PointToView(view, f.X, f.Y, f.Z, out double A, out double B, out double U);
                if (U < -44 * s) continue;
                VoxelViews.ColumnOf((int)Math.Floor(A / s), (int)Math.Floor(B / s), out int c0, out int r0);
                for (int c = c0 - 22; c <= c0 + 22; c++)
                    for (int r = r0 - 22; r <= r0 + 22; r++)
                        foreach (int fl0 in P.FloorsOf(L, view, c, r))
                        {
                            var id = new VoxelCellId(L, view, c, r, fl0);
                            if ((Pt(id) - f).Length > 44 * s) continue;
                            if (!b6 && !P.HexInRing(id, f.X, f.Y, f.Z, 48)) continue;
                            pieces.Clear();
                            if (b6) B6Pieces(id, pieces); else P.HexOutlinePieces(id, pieces);
                            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
                            for (int i = 0; i < 6; i++)
                            {
                                int j = (i + 1) % 6;
                                double ea = da[j] - da[i], eb = db[j] - db[i], len = Math.Sqrt(ea * ea + eb * eb);
                                for (int m = 0; m < 12; m++)
                                {
                                    double t = m / 12.0 + 1e-6, pa = ac + da[i] + ea * t, pb = bc + db[i] + eb * t;
                                    double h = double.NaN;
                                    foreach (var q in pieces)
                                    {
                                        double qa0 = q.A0 - ac - da[i], qb0 = q.B0 - bc - db[i], qa1 = q.A1 - ac - da[i], qb1 = q.B1 - bc - db[i];
                                        if (Math.Abs(qa0 * eb - qb0 * ea) > 1e-6 * len || Math.Abs(qa1 * eb - qb1 * ea) > 1e-6 * len) continue;
                                        double t0 = (qa0 * ea + qb0 * eb) / (len * len), t1 = (qa1 * ea + qb1 * eb) / (len * len);
                                        if (t < Math.Min(t0, t1) - 1e-9 || t > Math.Max(t0, t1) + 1e-9) continue;
                                        if (double.IsNaN(h) || q.Top + 1 > h) h = q.Top + 1;
                                    }
                                    samples++;
                                    if (double.IsNaN(h)) { gaps++; continue; }
                                    if (!tops.TryGetValue((Dir(view), (int)Math.Floor(pa), (int)Math.Floor(pb)), out var us)) { none++; continue; }
                                    double near = us.OrderBy(u => Math.Abs(u + 1 - h)).First() + 1;
                                    double diff = h - near;
                                    if (Math.Abs(diff) < 0.5) on++; else if (diff > 0) fl++; else bu++;
                                }
                            }
                        }
            }
            return (samples, on, fl, bu, gaps, none);
        }

        [Fact]
        public void The_hex_grid_lies_on_the_drawn_ground_at_the_north_pole_where_b6s_rule_floated_a_cube_at_levels_6_and_8()
        {
            var rows = new List<string>();
            try
            {
                foreach (bool b6 in new[] { true, false })
                {
                    VoxelPlanet.LegacyB6Overlay = b6; // b6's board test in the drawn ground, with b6's pieces (evidence only)
                    // round 33: the board now sits at the lens's pole, so where the board's box falls against each level's cubes - and so
                    // which levels b6's rule floats at - moved (round 31 found levels 6 and 8 at the spheroid's pole); every level 1 to
                    // 12 is audited, b6's rule must float at one at least (the red case: the audit can see it) and round 31's at none
                    int b6Floating = 0;
                    for (int L = 1; L <= 12; L++)
                    {
                        var r = Audit(L, b6);
                        rows.Add($"{(b6 ? "b6 rule" : "round 31")} L{L}: {r.samples} points, on {r.on}, floating {r.floating}, buried {r.buried}, gaps {r.gaps}, over no drawn ground {r.none}");
                        if (!b6)
                        {
                            Assert.True(r.samples > 1000);
                            Assert.Equal(0, r.floating);
                            Assert.Equal(0, r.buried);
                            Assert.Equal(0, r.gaps);
                            Assert.Equal(0, r.none);
                        }
                        else if (r.floating > 0) b6Floating++;
                    }
                    if (b6) Assert.True(b6Floating > 0, "b6's rule floats at no level 1 to 12 on this body (the red case is gone): " + string.Join(" | ", rows));
                }
            }
            finally { VoxelPlanet.LegacyB6Overlay = false; }
            _out.WriteLine(string.Join("\n", rows));
        }
    }
}
