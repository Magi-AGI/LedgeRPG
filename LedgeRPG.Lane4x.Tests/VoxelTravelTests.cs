using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: distance-invariant travel, slice 1 (VoxelTravel.cs). Pure C#, the Editor closed.
    ///
    /// TARGET (the rule this slice adds, opt-in, called by nothing in the game yet): a route's length is fixed when the order is given;
    /// a turn is a number of simulated seconds; a unit covers speed x seconds of its route a turn, stopping mid-step where the time runs
    /// out and exactly at the end when it arrives; the camera, the drawn level, the render origin and the playback rate are not inputs.
    /// CURRENT (VoxelWalker, untouched): measured here on the same real route, for contrast only - nothing asserts it should stay so,
    /// except where a claim of this slice depends on it.
    public class VoxelTravelTests
    {
        private static readonly Lazy<VoxelPlanet> Body = new Lazy<VoxelPlanet>(ScaledAsPlayed);
        private static VoxelPlanet B => Body.Value;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);
        private const long Hour = 3600, TwoHours = 7200, V = TravelOrder.WalkDmPerSecond;

        private static VoxelPlanet ScaledAsPlayed()
        {
            string Resource(string path)
            {
                for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                {
                    string file = Path.Combine(dir.FullName, "LedgeRPG", "Assets", "_Project", "Resources", path);
                    if (File.Exists(file)) return File.ReadAllText(file);
                }
                throw new FileNotFoundException(path);
            }
            var data = VoxelAstronomy.Parse(Resource(VoxelAstronomy.ResourcePath + ".csv"), Resource(VoxelAstronomy.ConstantsResourcePath + ".json"), Resource(VoxelAstronomy.ProfileResourcePath + ".csv"));
            Assert.Empty(VoxelAstronomy.CrossCheck(data));
            return VoxelPlanet.Scaled(data, true);
        }

        /// The acceptance route: exactly 10 km in five uneven, bent steps (2,000 / 2,500 / 1,500 / 3,000 / 1,000 m), so that turn ends
        /// fall inside steps. The points are laid out so each step's straight length is its length.
        internal static TravelRoute TenKm() => new TravelRoute(
            new[] { new OVec(0, 0, 0), new OVec(2000, 0, 0), new OVec(2000, 0, 2500), new OVec(3500, 0, 2500), new OVec(3500, 0, 5500), new OVec(4500, 0, 5500) },
            new long[] { 20_000, 25_000, 15_000, 30_000, 10_000 });

        private static List<TravelTurn> Walk(TravelOrder order, IEnumerable<long> turnSeconds)
        {
            var turns = new List<TravelTurn>();
            foreach (long s in turnSeconds) { if (order.Arrived) break; turns.Add(order.AdvanceTurn(s)); }
            return turns;
        }

        private static IEnumerable<long> Every(long s) { while (true) yield return s; }

        // -----------------------------------------------------------------------------------------------------------
        // 1. The acceptance example, on the rule alone (PURE-RULE RESULTS).
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void Ten_km_in_one_hour_turns_takes_three_turns_stops_mid_step_twice_and_arrives_with_800_s_unused()
        {
            var route = TenKm();
            Assert.Equal(100_000, route.LengthDm);
            var order = new TravelOrder(route);
            Assert.Equal(3, order.TurnsToArrive(Hour));
            var t = Walk(order, Every(Hour));
            Assert.Equal(3, t.Count);
            Assert.Equal(new long[] { 36_000, 36_000, 28_000 }, t.Select(x => x.MovedDm));
            Assert.Equal(new long[] { 36_000, 72_000, 100_000 }, t.Select(x => x.DoneDm));
            // turn 1 stops 1,600 m into the 2,500 m step; turn 2 stops 1,200 m into the 3,000 m step: mid-step, nothing rounded
            Assert.Equal((1, 16_000L), (t[0].Step, t[0].IntoStepDm));
            Assert.Equal((3, 12_000L), (t[1].Step, t[1].IntoStepDm));
            Assert.True(t[0].MidStep(route) && t[1].MidStep(route));
            Assert.Equal(new OVec(2000, 0, 1600), route.PointAt(t[0].DoneDm));
            Assert.Equal(new OVec(3500, 0, 3700), route.PointAt(t[1].DoneDm));
            // arrival: exactly the end, 2,800 s of the third hour moving, 800 s unused; the whole trip 10,000 s
            Assert.True(t[2].Arrived);
            Assert.Equal(new OVec(4500, 0, 5500), order.Point);
            Assert.Equal(2800.0, t[2].SecondsMoving);
            Assert.Equal(800.0, t[2].SecondsUnused);
            Assert.Equal(new[] { 0.0, 0.0 }, t.Take(2).Select(x => x.SecondsUnused));
            Assert.Equal(10_000.0, order.SecondsTravelled);
            // a turn after arrival moves nothing and is not counted
            var after = order.AdvanceTurn(Hour);
            Assert.Equal((0L, 3, true), (after.MovedDm, order.Turns, after.Arrived));
        }

        [Fact]
        public void Ten_km_in_two_hour_turns_takes_two_turns_and_the_same_10000_s_with_4400_s_unused()
        {
            var route = TenKm();
            var order = new TravelOrder(route);
            Assert.Equal(2, order.TurnsToArrive(TwoHours));
            var t = Walk(order, Every(TwoHours));
            Assert.Equal(2, t.Count);
            Assert.Equal(new long[] { 72_000, 28_000 }, t.Select(x => x.MovedDm));
            Assert.Equal((3, 12_000L), (t[0].Step, t[0].IntoStepDm));
            Assert.True(t[0].MidStep(route));
            Assert.Equal(2800.0, t[1].SecondsMoving);
            Assert.Equal(4400.0, t[1].SecondsUnused);
            Assert.Equal(10_000.0, order.SecondsTravelled);
            Assert.Equal(new OVec(4500, 0, 5500), order.Point);
        }

        /// One view between turns: a camera level (which sets the drawn level, so the hexes the turn spans), a playback rate (simulated
        /// seconds per wall second) and a floating render origin. The rules never see any of it.
        private sealed class ViewSample { public int Camera; public double Rate; public OVec Origin; }

        private static string RulesTrace(TravelOrder order, List<TravelTurn> turns) =>
            string.Join("\n", turns.Select(t => t.ToString())) + "\n" + order.StateKey();

        [Fact]
        public void A_mid_route_zoom_and_playback_change_alter_only_what_the_view_shows()
        {
            var plain = new TravelOrder(TenKm());
            var plainTurns = Walk(plain, Every(Hour));

            var views = new[]
            {
                new ViewSample { Camera = 11, Rate = 6_000, Origin = new OVec(0, 0, 0) },        // tier 3's own pace: a turn of 6,000 s in about 1 s
                new ViewSample { Camera = 20, Rate = 6_000_000, Origin = new OVec(3000, 0, 2000) }, // zoomed far out mid-route, far faster playback
                new ViewSample { Camera = 0, Rate = 6, Origin = new OVec(4400, 0, 5400) },        // zoomed right in: real-time-ish playback
            };
            var zoomed = new TravelOrder(TenKm());
            var zoomedTurns = new List<TravelTurn>();
            var shown = new List<(double hexes, double wall, float ux, float uz)>();
            for (int i = 0; !zoomed.Arrived; i++)
            {
                var v = views[i % views.Length];
                var turn = zoomed.AdvanceTurn(Hour);                         // the same call: the view is not an argument
                zoomedTurns.Add(turn);
                int drawn = VoxelZoom.DrawnLevel(B, v.Camera);
                TravelView.ToUnits(zoomed.Point, v.Origin, out float ux, out float _, out float uz);
                shown.Add((TravelView.HexesSpanned(turn.MovedDm, drawn), TravelView.WallSeconds(turn.SecondsMoving, v.Rate), ux, uz));
            }
            Assert.Equal(RulesTrace(plain, plainTurns), RulesTrace(zoomed, zoomedTurns));      // the rules: identical, field for field
            Assert.Equal(3, shown.Select(s => s.hexes).Distinct().Count());                    // the view: three different pictures
            Assert.Equal(3, shown.Select(s => s.wall).Distinct().Count());
            // turn 1's 3.6 km is about 1.76 hexes of 2,048 m at camera level 11 (drawn level 10); turn 2's 3.6 km about 0.014 hexes of
            // 262 km at camera level 20 (drawn 17); turn 3's 2.8 km 1,400 hexes of 2 m at camera level 0
            Assert.Equal(3600.0 / 2048, shown[0].hexes, 9);
            Assert.Equal(3600.0 / 262_144, shown[1].hexes, 9);
            Assert.Equal(1400.0, shown[2].hexes, 9);
        }

        [Fact]
        public void A_turn_length_changed_mid_route_changes_the_turn_count_and_nothing_about_the_trip()
        {
            var order = new TravelOrder(TenKm());
            var t = Walk(order, new[] { Hour, TwoHours, TwoHours });
            Assert.Equal(2, t.Count);
            Assert.Equal(new long[] { 36_000, 64_000 }, t.Select(x => x.MovedDm));
            Assert.Equal(6400.0, t[1].SecondsMoving);
            Assert.Equal(800.0, t[1].SecondsUnused);
            Assert.Equal(10_000.0, order.SecondsTravelled);   // the trip still takes 10,000 simulated seconds
            Assert.Equal(new OVec(4500, 0, 5500), order.Point);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 2. The invariants, for any route, speed, turn lengths and view (PURE-RULE RESULTS).
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void For_any_route_speed_and_turn_lengths_distance_is_conserved_turns_are_full_and_the_end_is_exact()
        {
            var rng = new Random(20261219);
            for (int game = 0; game < 600; game++)
            {
                int steps = 1 + rng.Next(20);
                var pts = new List<OVec> { new OVec(rng.Next(-1_000_000, 1_000_000), rng.Next(-1_000_000, 1_000_000), rng.Next(-1_000_000, 1_000_000)) };
                var dm = new List<long>();
                for (int i = 0; i < steps; i++)
                {
                    long len = 1 + rng.Next(60_000);
                    var dir = new OVec(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized();
                    pts.Add(pts[pts.Count - 1] + dir * (len / 10.0));
                    dm.Add(len);
                }
                var route = new TravelRoute(pts, dm);
                long speed = 1 + rng.Next(40);
                bool constant = game % 2 == 0;
                long T = 60 + rng.Next(20_000);
                var order = new TravelOrder(route, speed);
                long expectTurns = order.TurnsToArrive(T);
                long before = 0, sum = 0;
                int count = 0;
                while (!order.Arrived)
                {
                    long s = constant ? T : 60 + rng.Next(20_000);
                    var turn = order.AdvanceTurn(s);
                    count++;
                    sum += turn.MovedDm;
                    Assert.True(turn.DoneDm >= before && turn.DoneDm <= route.LengthDm);      // forward only, never past the end
                    if (!turn.Arrived) Assert.Equal(turn.BudgetDm, turn.MovedDm);             // a turn short of the end uses all its time
                    else { Assert.Equal(route.LengthDm - before, turn.MovedDm); Assert.True(turn.MovedDm <= turn.BudgetDm); }
                    // the point is on the step the turn ended in, at that fraction of it
                    var p = route.PointAt(turn.DoneDm);
                    OVec a = route.Points[turn.Step], b = route.Points[turn.Step + 1];
                    double seg = (b - a).Length, along = (p - a).Length, rest = (b - p).Length;
                    Assert.True(Math.Abs(along + rest - seg) <= 1e-6 * Math.Max(1, seg));
                    before = turn.DoneDm;
                    Assert.True(count <= 100_000);
                }
                Assert.Equal(route.LengthDm, sum);
                Assert.Equal(route.Points[route.Points.Count - 1], order.Point);              // exactly the end: no overshoot, no drift
                Assert.Equal(route.LengthDm / (double)speed, order.SecondsTravelled);         // the trip's time is length / speed
                if (constant) Assert.Equal(expectTurns, count);                               // and its turns ceil(length / (speed x T))
            }
        }

        [Fact]
        public void Rendering_is_a_one_way_conversion_from_world_metres_and_a_near_origin_keeps_it_exact_enough_to_draw()
        {
            var unit = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
            VoxelPlanet.FloorPoint(unit.Position, out double x, out double y, out double z);
            var world = new OVec(x + 1234.5678, y + 0.4321, z - 765.4321);                     // near the pole, 5,746 km from the centre
            TravelView.ToUnits(world, new OVec(0, 0, 0), out float fx, out float fy, out float fz);
            double far = (TravelView.FromUnits(fx, fy, fz, new OVec(0, 0, 0)) - world).Length;
            var origin = new OVec(x, y, z);                                                     // the demo keeps a floating origin near the view
            TravelView.ToUnits(world, origin, out float nx, out float ny, out float nz);
            double near = (TravelView.FromUnits(nx, ny, nz, origin) - world).Length;
            Assert.True(far <= 0.25, "single precision at 5,746 km rounds to half a metre at most: " + far);
            Assert.True(near <= 1e-3, "from a near origin, under a millimetre: " + near);
            Assert.True(far > near);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 3. A real route from the real planner on the shipped body (the rule on the real order path's route), and today's walker on it.
        // -----------------------------------------------------------------------------------------------------------

        /// The plan the demo would commit for an order about 10 km east of the start, given at camera level 11 (orders there step between
        /// level-10 cells: VoxelRoute.RouteLevel): the level-10 cell nearest the ground 10 km out, planned by the real walker (FindCoarse).
        internal static (VoxelWalker unit, VoxelPlan plan) RealTenKmOrder(VoxelPlanet p)
        {
            var unit = new VoxelWalker(p, p.FromBoardCell(StartBoardCell), 0);
            int R = VoxelRoute.RouteLevel(p, 11);
            Assert.Equal(10, R);
            VoxelPlanet.FloorPoint(unit.Position, out double sx, out double _, out double sz);
            double x = sx + 10_000, z = sz, ground = p.GroundOver(R, x, z);
            Assert.False(double.IsNaN(ground));
            var target = p.NearestCellAt(R, x, ground, z, 4 * VoxelPlanet.CubeEdge(R));
            Assert.True(target.HasValue);
            var plan = unit.Plan(target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            return (unit, plan);
        }

        [Fact]
        public void On_a_real_planned_route_the_length_is_the_planners_and_the_same_rules_hold()
        {
            var (_, plan) = RealTenKmOrder(B);
            var route = TravelRoute.FromPlan(plan);
            Assert.Equal(plan.CostDm, route.LengthDm);                                          // the planner's own metres, kept
            Assert.Equal(plan.StepCosts.Sum(c => (long)c), route.LengthDm);
            Assert.InRange(route.LengthDm, 90_000, 130_000);                                    // about 10 km (hex-centre zig-zag, the nearest cell)
            VoxelPlanet.FloorPoint(plan.Path[plan.Path.Count - 1], out double ex, out double ey, out double ez);
            foreach (long T in new[] { Hour, TwoHours })
            {
                var order = new TravelOrder(route);
                long expect = (route.LengthDm + V * T - 1) / (V * T);
                var turns = Walk(order, Every(T));
                Assert.Equal(expect, turns.Count);
                Assert.All(turns.Take(turns.Count - 1), t => Assert.Equal(V * T, t.MovedDm));
                Assert.Equal(new OVec(ex, ey, ez), order.Point);                                // exactly the destination's floor point
                Assert.Equal(route.LengthDm / 10.0, order.SecondsTravelled);
                Assert.Equal(T - (route.LengthDm - V * T * (turns.Count - 1)) / 10.0, turns[turns.Count - 1].SecondsUnused);
            }
            // with the view changing every turn: the same trace
            var a = new TravelOrder(route); var ta = Walk(a, Every(Hour));
            var b = new TravelOrder(route); var tb = new List<TravelTurn>();
            for (int k = 24; !b.Arrived; k -= 7) { _ = VoxelZoom.DrawnLevel(B, Math.Max(0, k)); tb.Add(b.AdvanceTurn(Hour)); }
            Assert.Equal(RulesTrace(a, ta), RulesTrace(b, tb));
        }

        /// CURRENT behaviour on the same plan, with the real walker (nothing here changes it). The slice's claims about today rest on these.
        [Fact]
        public void Today_the_real_walker_moves_whole_steps_takes_its_turn_from_the_camera_and_has_no_one_hour_turn()
        {
            // no tier of the ledger is one or two hours: the acceptance example cannot be expressed in today's table (and the table is kept)
            for (int n = 0; n <= VoxelLedger.MaxTier; n++) { Assert.NotEqual(Hour, VoxelLedger.TurnSeconds(n)); Assert.NotEqual(TwoHours, VoxelLedger.TurnSeconds(n)); }

            var (unit, plan) = RealTenKmOrder(B);
            var first = unit.Issue(plan);                                                       // turn 1 is the start's tier 0: 6 m
            Assert.True(first.Accepted);
            Assert.Equal(0, first.StepsWalked);
            var spent = new List<long>();
            int turns = 0;
            while (unit.HasOrder && turns < 50)
            {
                var step = unit.AdvanceTurn(VoxelLedger.TierAt(11));                            // every turn ended at camera level 11
                turns++;
                spent.Add(step.SpentDm);
                if (unit.HasOrder) Assert.True(step.SpentDm < unit.BudgetDm);                   // whole steps: some of the turn is left over
            }
            Assert.False(unit.HasOrder);
            Assert.Equal(plan.CostDm, spent.Sum());

            // the same plan, the camera moved to level 14 after the first walking turn: the next turn is a tier-4 turn (60 km), and the
            // trip takes fewer turns - today the zoom a turn is ended at decides how far the unit goes
            var (unit2, plan2) = RealTenKmOrder(B);
            unit2.Issue(plan2);
            unit2.AdvanceTurn(VoxelLedger.TierAt(11));
            int turns2 = 1;
            while (unit2.HasOrder && turns2 < 50) { unit2.AdvanceTurn(VoxelLedger.TierAt(14)); turns2++; }
            Assert.True(turns2 < turns, $"camera 11 throughout: {turns} turns; 11 then 14: {turns2}");
        }

        // -----------------------------------------------------------------------------------------------------------
        // 4. The record for the evidence folder: LANE4X_TRAVEL_RECORD=FILE writes every trace above, both kinds labelled.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void The_record_of_the_acceptance_example_the_real_route_and_todays_walker()
        {
            var sb = new StringBuilder();
            void Section(string title) => sb.Append("\n== ").Append(title).Append('\n');
            Section("PURE RULE: the 10 km acceptance route (2,000 / 2,500 / 1,500 / 3,000 / 1,000 m), 1 m/s, one-hour turns");
            var o1 = new TravelOrder(TenKm()); foreach (var t in Walk(o1, Every(Hour))) sb.Append(t).Append(" | at ").Append(o1.Route.PointAt(t.DoneDm)).Append('\n');
            sb.Append("trip: ").Append(o1.SecondsTravelled).Append(" s travelled in ").Append(o1.Turns).Append(" turns\n");
            Section("PURE RULE: the same route, two-hour turns");
            var o2 = new TravelOrder(TenKm()); foreach (var t in Walk(o2, Every(TwoHours))) sb.Append(t).Append(" | at ").Append(o2.Route.PointAt(t.DoneDm)).Append('\n');
            sb.Append("trip: ").Append(o2.SecondsTravelled).Append(" s travelled in ").Append(o2.Turns).Append(" turns\n");
            Section("PURE RULE: one-hour turns, the view changing between turns (camera level, playback rate, render origin): rules | view");
            var o3 = new TravelOrder(TenKm());
            var cams = new[] { 11, 20, 0 }; var rates = new[] { 6_000.0, 6_000_000.0, 6.0 };
            for (int i = 0; !o3.Arrived; i++)
            {
                var t = o3.AdvanceTurn(Hour);
                int drawn = VoxelZoom.DrawnLevel(B, cams[i % 3]);
                TravelView.ToUnits(o3.Point, new OVec(1000 * i, 0, 0), out float ux, out float uy, out float uz);
                sb.Append(t).Append(" | camera ").Append(cams[i % 3]).Append(" (drawn ").Append(drawn).Append("): ")
                  .Append(TravelView.HexesSpanned(t.MovedDm, drawn).ToString("0.####")).Append(" hexes; playback ")
                  .Append(TravelView.WallSeconds(t.SecondsMoving, rates[i % 3]).ToString("0.####")).Append(" wall s; units (")
                  .Append(ux).Append(", ").Append(uy).Append(", ").Append(uz).Append(")\n");
            }
            sb.Append("rules state: ").Append(o3.StateKey()).Append("\nsame as without the view changes: ").Append(o3.StateKey() == o1.StateKey()).Append('\n');
            Section("PURE RULE: one hour, then two-hour turns (a turn-length setting changed mid-route)");
            var o4 = new TravelOrder(TenKm()); foreach (var t in Walk(o4, new[] { Hour, TwoHours, TwoHours })) sb.Append(t).Append('\n');
            sb.Append("trip: ").Append(o4.SecondsTravelled).Append(" s travelled in ").Append(o4.Turns).Append(" turns\n");

            var (unit, plan) = RealTenKmOrder(B);
            var route = TravelRoute.FromPlan(plan);
            Section($"REAL PLANNER, .NET (not the player): {plan.Path.Count - 1} steps from {plan.Path[0]} to {plan.Path[plan.Path.Count - 1]} (ordered at camera level 11, route level {plan.RouteLevel}), {route.LengthDm} dm");
            sb.Append("step costs dm: ").Append(string.Join(", ", plan.StepCosts)).Append('\n');
            foreach (long T in new[] { Hour, TwoHours })
            {
                var o = new TravelOrder(route);
                foreach (var t in Walk(o, Every(T))) sb.Append(t).Append('\n');
                sb.Append($"trip at {T} s turns: {o.SecondsTravelled} s travelled in {o.Turns} turns; ends at {o.Point}\n");
            }
            Section("CURRENT WALKER, .NET (VoxelWalker unchanged), same plan: turn 1 at tier 0, then every turn ended at camera level 11 (tier 3)");
            var s0 = unit.Issue(plan);
            sb.Append($"issue: walked {s0.StepsWalked} steps; {s0.Note}\n");
            for (int i = 0; unit.HasOrder && i < 50; i++)
            {
                long budget = VoxelLedger.TurnBudgetDm(VoxelLedger.TierAt(11));
                var s = unit.AdvanceTurn(VoxelLedger.TierAt(11));
                sb.Append($"turn {unit.Turn - 1} ended at camera 11 -> turn {unit.Turn}: budget {budget} dm, walked {s.StepsWalked} whole steps, {s.SpentDm} dm, left over {budget - s.SpentDm} dm; {s.Note}\n");
            }
            sb.Append($"clock {unit.SimulatedSeconds} s (whole turns), turn {unit.Turn}\n");
            Section("CURRENT WALKER, .NET, same plan: zoomed to camera level 14 after the first walking turn");
            var (u2, p2) = RealTenKmOrder(B);
            u2.Issue(p2);
            int[] levels = { 11, 14, 14, 14 };
            for (int i = 0; u2.HasOrder && i < levels.Length; i++)
            {
                var s = u2.AdvanceTurn(VoxelLedger.TierAt(levels[i]));
                sb.Append($"turn ended at camera {levels[i]} (tier {VoxelLedger.TierAt(levels[i])}, budget {VoxelLedger.TurnBudgetDm(VoxelLedger.TierAt(levels[i]))} dm): walked {s.StepsWalked} steps, {s.SpentDm} dm; {s.Note}\n");
            }
            sb.Append($"clock {u2.SimulatedSeconds} s, turn {u2.Turn}\n");

            string record = Environment.GetEnvironmentVariable("LANE4X_TRAVEL_RECORD");
            if (!string.IsNullOrEmpty(record)) File.WriteAllText(record, sb.ToString().TrimStart('\n'));
            Assert.Contains("ARRIVED", sb.ToString());
        }
    }
}
