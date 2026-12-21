using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: a turn's movement under the scale bars (VoxelWalker.RetimeTurnInProgress, AdvanceTurnSeconds). The owner (2026-12-20):
    /// "when I zoom all the way out and then I zoom back in ... I can move that far in one turn very quickly ... it needs to go back down as
    /// we're going back down, zooming back in, so that we keep the turn length consistent throughout ... when they are locked, the
    /// distance that we can travel in a single turn should be consistent across all visual scales". The scale bar's own Apply is restated
    /// here (VoxelScaleBar.Apply: the next turns' length, then the turn in progress), with the fix and without it.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelTurnBudgetTests
    {
        private static VoxelPlanet B => VoxelTravelTestsAccess.Body;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);
        private const int Cap = 24;

        /// VoxelScaleBar.Apply, restated: travel mode on (the turn in progress keeps its ledger length the first time), the next turns at
        /// TIME, and (the fix) the turn in progress at TIME too.
        private static void Apply(VoxelWalker w, VoxelScales s, int k, bool fixedRule)
        {
            if (!w.TravelMode) w.UseTravelSeconds(VoxelLedger.TurnSeconds(w.TurnTier));
            long want = s.TurnSeconds(k);
            if (w.TravelTurnSeconds != want) w.UseTravelSeconds(want);
            if (fixedRule) w.RetimeTurnInProgress(want);
        }

        private static void Wheel(VoxelWalker w, VoxelScales s, int from, int to, bool fixedRule)
        {
            int step = to > from ? 1 : -1;
            for (int k = from; k != to + step; k += step) Apply(w, s, k, fixedRule);
        }

        private static (VoxelWalker w, VoxelPlan plan) Order(int routeLevel, double metresEast)
        {
            var w = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
            VoxelPlanet.FloorPoint(w.Position, out double sx, out double _, out double sz);
            double x = sx + metresEast, z = sz, ground = B.GroundOver(routeLevel, x, z);
            var target = B.NearestCellAt(routeLevel, x, ground, z, 4 * VoxelPlanet.CubeEdge(routeLevel));
            return (w, w.Plan(target.Value));
        }

        private static int Turns(List<VoxelTurnStop> f) => f.Count > 0 ? f[f.Count - 1].Turn : 0;

        [Fact]
        public void The_turn_in_progress_follows_TIME_both_ways_and_never_under_what_it_walked()
        {
            var (w, plan) = Order(0, 120);
            Assert.True(plan.Ok, plan.Refusal);
            w.UseTravelSeconds(6);
            Assert.Equal((6L, 60L), (w.CurrentTurnSeconds, w.BudgetDm));
            w.RetimeTurnInProgress(60_000_000);
            Assert.Equal((60_000_000L, 600_000_000L), (w.CurrentTurnSeconds, w.BudgetDm));
            w.RetimeTurnInProgress(6);
            Assert.Equal((6L, 60L, 60L), (w.CurrentTurnSeconds, w.BudgetDm, w.RemainingDm));   // back down: no latch
            w.Issue(plan);
            Assert.Equal((60L, 0L), (w.SpentDm, w.RemainingDm));
            var place = (w.Position, w.IntoStepDm, w.TotalSpentDm);
            w.RetimeTurnInProgress(6000);
            Assert.Equal((6000L, 60_000L, 60L, 59_940L), (w.CurrentTurnSeconds, w.BudgetDm, w.SpentDm, w.RemainingDm));
            Assert.Equal(place, (w.Position, w.IntoStepDm, w.TotalSpentDm));                    // it walks nothing
            w.RetimeTurnInProgress(1);
            Assert.Equal((6L, 60L, 0L), (w.CurrentTurnSeconds, w.BudgetDm, w.RemainingDm));     // not under the 6 s it has walked
            Assert.Equal(place, (w.Position, w.IntoStepDm, w.TotalSpentDm));
            Assert.Throws<InvalidOperationException>(() => new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0).RetimeTurnInProgress(6));
        }

        /// Reading A of the owner's example: the same TIME before and after the wheel's round trip gives the same number of turns for the
        /// same fixed start and target as a fresh session. Without the fix it holds when no turn ended out there, and fails when one did.
        [Fact]
        public void The_same_TIME_after_the_wheels_round_trip_gives_a_fresh_sessions_count_with_and_without_an_End_Turn_out_there()
        {
            int top = B.Top;
            // a fresh session at the minimum TIME
            var (w0, plan0) = Order(0, 120);
            Assert.True(plan0.Ok, plan0.Refusal);
            var s0 = new VoxelScales(B, Cap, 0);
            Apply(w0, s0, 0, true);
            int fresh = Turns(w0.Forecast(plan0, 0, out _));
            Assert.True(fresh > 10, $"{fresh} turns: the target must be many turns away at 6 s");
            foreach (bool fixedRule in new[] { false, true })
            {
                // the round trip without an End Turn: the same count, before the fix as after it
                var (w1, plan1) = Order(0, 120);
                var s1 = new VoxelScales(B, Cap, 0);
                Apply(w1, s1, 0, fixedRule);
                Wheel(w1, s1, 0, top, fixedRule);
                Wheel(w1, s1, top, 0, fixedRule);
                Assert.Equal((6L, 60L), (w1.CurrentTurnSeconds, w1.BudgetDm));
                Assert.Equal(fresh, Turns(w1.Forecast(plan1, 0, out _)));
                var walked1 = w1.Issue(plan1);
                Assert.Equal(60, walked1.SpentDm);

                // the same with one End Turn at camera level 24 (TIME 694.4 days)
                var (w2, plan2) = Order(0, 120);
                var s2 = new VoxelScales(B, Cap, 0);
                Apply(w2, s2, 0, fixedRule);
                Wheel(w2, s2, 0, Cap, fixedRule);
                w2.AdvanceTurnSeconds();                                                  // Enter out there: turn 2 begins at 6 x 10^7 s
                Assert.Equal(60_000_000L, w2.CurrentTurnSeconds);
                Wheel(w2, s2, Cap, 0, fixedRule);
                int count = Turns(w2.Forecast(plan2, 0, out _));
                var walk = w2.Issue(plan2);
                if (fixedRule)
                {
                    Assert.Equal((6L, 60L), (w2.CurrentTurnSeconds, w2.BudgetDm));          // the panel's 6 s IS the turn's
                    Assert.Equal(fresh, count);
                    Assert.Equal(60, walk.SpentDm);
                    Assert.True(w2.HasOrder);
                }
                else
                {
                    Assert.Equal(60_000_000L, w2.CurrentTurnSeconds);                         // THE BUG: the turn kept its 694 days
                    Assert.Equal(1, count);
                    Assert.True(walk.Arrived);                                               // the whole route in one turn
                    Assert.Equal(plan2.CostDm, walk.SpentDm);
                }
            }
        }

        [Fact]
        public void Time_a_turn_gains_with_an_order_under_way_is_walked_when_it_ends_exactly_where_the_forecast_put_it()
        {
            // an order 40 km east over level-10 cells, given in a 6 s turn; then TIME goes to 6,000 s (camera level 13) and back to 6 s
            var (w, plan) = Order(10, 40_000);
            Assert.True(plan.Ok, plan.Refusal);
            var s = new VoxelScales(B, Cap, 0);
            Apply(w, s, 0, true);
            w.Issue(plan);
            Assert.Equal((60L, 0L), (w.SpentDm, w.RemainingDm));
            Apply(w, s, 13, true);
            Assert.Equal((6000L, 59_940L), (w.CurrentTurnSeconds, w.RemainingDm));
            var path = new List<VoxelCellId> { w.Position }; path.AddRange(w.Order);
            var forecast = w.OrderForecast(0, out _);
            long total = w.TotalSpentDm, clock = w.SimulatedSeconds;
            var step = w.AdvanceTurnSeconds();                                                // the rest of turn 1, then turn 2
            Assert.Equal(59_940 + 60_000, w.TotalSpentDm - total);
            Assert.Equal(59_940 + 60_000, step.SpentDm);
            Assert.Equal(6000, w.SimulatedSeconds - clock);
            // the unit stands where the forecast made before the end of the turn put turn 2's end
            forecast[1].Point(path, out double fx, out double fy, out double fz);
            if (!w.TryTravelPoint(out double x, out double y, out double z)) VoxelPlanet.FloorPoint(w.Position, out x, out y, out z);
            Assert.True(Math.Sqrt((x - fx) * (x - fx) + (y - fy) * (y - fy) + (z - fz) * (z - fz)) < 1e-6);
            Assert.Equal(forecast[1].Cell, w.Position);
            // the joined walk is one walk: it starts where the unit stood and ends where it stands
            Assert.Equal(path[0], step.Walked[0]);
            Assert.Equal(w.Position, step.Walked[step.Walked.Count - 1]);
            Assert.Same(step, w.LastTravelStep);
            // back to 6 s: the turn in progress (all 6,000 s of it walked) stays at 6,000 s, nothing left
            Apply(w, s, 0, true);
            Assert.Equal((6000L, 0L), (w.CurrentTurnSeconds, w.RemainingDm));
        }

        [Fact]
        public void Every_metre_walked_is_one_second_of_the_clock_at_any_TIME()
        {
            // the same 40 km order: End Turn at TIME 6,000 s, 60,000 s and 6 s, with the wheel between; each turn walks 10 dm a second of
            // its own length, and the clock adds that length
            var (w, plan) = Order(10, 40_000);
            var s = new VoxelScales(B, Cap, 0);
            Apply(w, s, 13, true);
            w.Issue(plan);
            foreach (int k in new[] { 13, 14, 0 })
            {
                Apply(w, s, k, true);
                long left = w.RemainingDm, ending = w.CurrentTurnSeconds, clock = w.SimulatedSeconds, total = w.TotalSpentDm;
                w.AdvanceTurnSeconds();
                Assert.Equal(ending, w.SimulatedSeconds - clock);
                if (w.HasOrder) Assert.Equal(left + 10 * w.CurrentTurnSeconds, w.TotalSpentDm - total);
            }
            Assert.True(w.TotalSpentDm <= 10 * (w.SimulatedSeconds + w.CurrentTurnSeconds));
        }

        [Fact]
        public void With_TIME_unlocked_the_wheel_alone_changes_nothing_of_the_turn()
        {
            var (w, plan) = Order(0, 120);
            var s = new VoxelScales(B, Cap, 0);
            Apply(w, s, 0, true);
            w.Issue(plan);
            s.ToggleTime(0);                                                                  // unlocked, held at 6 s
            string before = w.StateKey();
            Wheel(w, s, 0, B.Top, true);
            Wheel(w, s, B.Top, 0, true);
            Assert.Equal(before, w.StateKey());
        }
    }
}
