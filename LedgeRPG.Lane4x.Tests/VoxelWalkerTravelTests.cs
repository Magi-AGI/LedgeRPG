using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: the REAL walker (VoxelWalker, VoxelPlanet.cs) in its opt-in travel mode, held turn by turn to the pure rule (VoxelTravel.cs)
    /// on the same real plans. .NET only: the player's runs are VoxelTravelSelfTest's.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelWalkerTravelTests
    {
        private static VoxelPlanet B => VoxelTravelTestsAccess.Body;
        private static readonly Lazy<VoxelPlanet> Pilot = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);

        /// The walker against the rule after one turn: the distance walked since the order, the step it is on, how far into it, and the
        /// world point (the walker's travel point mid-step, or its cell's floor centre).
        private static void Same(VoxelWalker w, long spentBefore, int stepsBefore, TravelOrder rule, TravelTurn t, string where)
        {
            Assert.True(w.TotalSpentDm - spentBefore == t.DoneDm, $"{where}: walked {w.TotalSpentDm - spentBefore} dm, the rule {t.DoneDm}");
            int stepsDone = w.Steps - stepsBefore;
            if (t.Arrived) { Assert.Equal(rule.Route.Steps, stepsDone); Assert.Equal(0, w.IntoStepDm); Assert.False(w.HasOrder); }
            else
            {
                // the rule names the step it stopped in; at a step's very start the walker stands on the cell that begins it
                Assert.Equal(t.Step, stepsDone);
                Assert.Equal(t.IntoStepDm, w.IntoStepDm);
            }
            var p = rule.Route.PointAt(t.DoneDm);
            if (w.TryTravelPoint(out double x, out double y, out double z)) Assert.Equal(p, new OVec(x, y, z));
            else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); Assert.Equal(p, new OVec(x, y, z)); }
        }

        /// The 10 km order, the turn length set as the order begins; every turn then ended by `end` (the travel turn, or the old call with
        /// a zoom's tier). Returns one line per turn.
        private static List<string> TenKmTrip(long seconds, Func<VoxelWalker, int, VoxelStep> end)
        {
            var (w, plan) = VoxelTravelTests.RealTenKmOrder(B);
            w.UseTravelSeconds(seconds);
            var rule = new TravelOrder(TravelRoute.FromPlan(plan));
            var lines = new List<string>();
            long spent0 = w.TotalSpentDm; int steps0 = w.Steps;
            var first = w.Issue(plan);                                       // the click: turn 1's time walks at once
            var t = rule.AdvanceTurn(seconds);
            Same(w, spent0, steps0, rule, t, "turn 1");
            Assert.Equal(t.MovedDm, first.SpentDm);
            Assert.Equal(seconds * VoxelWalker.TravelDmPerSecond, w.BudgetDm);
            lines.Add($"turn {w.Turn}: spent {w.SpentDm} of {w.BudgetDm}, into {w.IntoStepDm}, clock {w.SimulatedSeconds} | {w.StateKey()}");
            for (int i = 2; w.HasOrder && i < 20; i++)
            {
                long clockBefore = w.SimulatedSeconds;
                var s = end(w, i);
                t = rule.AdvanceTurn(seconds);
                Same(w, spent0, steps0, rule, t, "turn " + i);
                Assert.Equal(clockBefore + seconds, w.SimulatedSeconds);       // the clock adds the ending turn's own seconds
                Assert.Equal(t.MovedDm, s.SpentDm);                              // the turn's budget, all of it unless it arrived
                Assert.Equal(seconds * VoxelWalker.TravelDmPerSecond, w.BudgetDm);
                if (w.HasOrder) Assert.Equal(w.BudgetDm, w.SpentDm);
                lines.Add($"turn {w.Turn}: spent {w.SpentDm} of {w.BudgetDm}, into {w.IntoStepDm}, clock {w.SimulatedSeconds} | {w.StateKey()}");
            }
            Assert.False(w.HasOrder);
            Assert.True(rule.Arrived);
            Assert.Equal(plan.CostDm, w.TotalSpentDm);
            VoxelPlanet.FloorPoint(plan.Path[plan.Path.Count - 1], out double ex, out double ey, out double ez);
            VoxelPlanet.FloorPoint(w.Position, out double px, out double py, out double pz);
            Assert.Equal(new OVec(ex, ey, ez), new OVec(px, py, pz));             // exactly the destination
            lines.Add($"arrived: total {w.TotalSpentDm} dm, unused this turn {w.RemainingDm} dm = {w.RemainingDm / 10.0} s");
            return lines;
        }

        [Fact]
        public void One_hour_turns_on_the_real_10km_plan_walk_3_turns_stop_mid_leg_and_arrive_with_314_7_s_unused()
        {
            var lines = TenKmTrip(3600, (w, i) => w.AdvanceTurnSeconds());
            Assert.Equal(4, lines.Count);                                         // turns 1-3, then the arrival line
            Assert.StartsWith("turn 1: spent 36000 of 36000, into 13067,", lines[0]);
            Assert.StartsWith("turn 2: spent 36000 of 36000, into 8107,", lines[1]);
            Assert.StartsWith("turn 3: spent 32853 of 36000, into 0,", lines[2]);
            Assert.Equal("arrived: total 104853 dm, unused this turn 3147 dm = 314.7 s", lines[3]);
        }

        [Fact]
        public void Two_hour_turns_walk_the_same_plan_in_2_turns_with_3914_7_s_unused()
        {
            var lines = TenKmTrip(7200, (w, i) => w.AdvanceTurnSeconds());
            Assert.Equal(3, lines.Count);
            Assert.StartsWith("turn 1: spent 72000 of 72000, into 8107,", lines[0]);
            Assert.StartsWith("turn 2: spent 32853 of 72000, into 0,", lines[1]);
            Assert.Equal("arrived: total 104853 dm, unused this turn 39147 dm = 3914.7 s", lines[2]);
        }

        [Fact]
        public void In_travel_mode_the_zoom_a_turn_is_ended_at_changes_nothing()
        {
            // the old end of turn takes a zoom's tier; in travel mode the walker ignores it. Camera levels 11, 14, 20 and 0 give four tiers.
            var steady = TenKmTrip(3600, (w, i) => w.AdvanceTurnSeconds());
            var zoomed = TenKmTrip(3600, (w, i) => w.AdvanceTurn(VoxelLedger.TierAt(new[] { 11, 14, 20, 0 }[i % 4])));
            Assert.Equal(steady, zoomed);
        }

        [Fact]
        public void The_travel_forecast_counts_the_turns_the_walk_takes_whatever_allowance_a_zoom_passes()
        {
            var (w, plan) = VoxelTravelTests.RealTenKmOrder(B);
            w.UseTravelSeconds(3600);
            var a = w.Forecast(plan, VoxelLedger.TurnBudgetDm(3), out string n1);
            var b = w.Forecast(plan, VoxelLedger.TurnBudgetDm(6), out string n2);
            Assert.Null(n1); Assert.Null(n2);
            Assert.Equal(3, a.Count);
            Assert.Equal(a.Select(s => (s.Turn, s.PathIndex, s.Cell, s.SpentDm, s.LeftDm, s.BudgetDm)), b.Select(s => (s.Turn, s.PathIndex, s.Cell, s.SpentDm, s.LeftDm, s.BudgetDm)));
            Assert.Equal(3, a[a.Count - 1].Turn);
            Assert.Equal(3147, a[a.Count - 1].LeftDm);
            // the committed order's forecast from mid-leg agrees with what is left
            w.Issue(plan);
            var c = w.OrderForecast(VoxelLedger.TurnBudgetDm(4), out string n3);
            Assert.Null(n3);
            Assert.Equal(3, c[c.Count - 1].Turn);                                 // this turn (spent) and two more
        }

        [Fact]
        public void A_cancel_or_a_new_order_mid_leg_leaves_the_unit_on_the_cell_it_last_reached_and_the_metres_spent()
        {
            var (w, plan) = VoxelTravelTests.RealTenKmOrder(B);
            w.UseTravelSeconds(3600);
            w.Issue(plan);
            var at = w.Position;
            Assert.Equal(13067, w.IntoStepDm);
            Assert.True(w.Cancel());
            Assert.Equal(0, w.IntoStepDm);
            Assert.Equal(at, w.Position);
            Assert.Equal(36000, w.TotalSpentDm);
            Assert.False(w.TryTravelPoint(out _, out _, out _));
            // a fresh order from that cell, in the same turn: nothing left of this turn, so it waits
            var again = w.Issue(w.Plan(plan.To));                                  // the order's own level-10 target, as a click would give
            Assert.True(again.Accepted);
            Assert.Equal(0, again.SpentDm);
            Assert.Equal(0, w.IntoStepDm);
        }

        [Fact]
        public void A_new_turn_length_applies_from_the_next_turn_and_the_clock_adds_each_turn_its_own()
        {
            var (w, plan) = VoxelTravelTests.RealTenKmOrder(B);
            w.UseTravelSeconds(3600);
            w.Issue(plan);
            w.UseTravelSeconds(7200);                                             // set mid-turn
            Assert.Equal(36000, w.BudgetDm);                                       // this turn keeps its hour
            Assert.Equal(3600, w.CurrentTurnSeconds);
            var s = w.AdvanceTurnSeconds();
            Assert.Equal(3600, w.SimulatedSeconds);
            Assert.Equal(72000, w.BudgetDm);
            Assert.True(s.Arrived);                                                 // 36,000 + 72,000 > 104,853
            Assert.Equal(104853 - 36000, s.SpentDm);
            w.AdvanceTurnSeconds();
            Assert.Equal(3600 + 7200, w.SimulatedSeconds);
            Assert.Equal(1, VoxelWalker.TravelTier(60));                           // the tier a travel turn's picture is paced at
            Assert.Equal(2, VoxelWalker.TravelTier(3600));
            Assert.Equal(3, VoxelWalker.TravelTier(7200));
        }

        [Fact]
        public void On_random_walks_of_the_pilot_ball_the_walker_and_the_rule_agree_every_turn()
        {
            var p = Pilot.Value;
            var rng = new Random(20261219);
            for (int game = 0; game < 60; game++)
            {
                var w = new VoxelWalker(p, p.FromBoardCell(StartBoardCell), 0);
                var at = w.Position;
                for (int h = 0, hops = 3 + rng.Next(25); h < hops; h++) { var links = p.LinksFrom(at); at = links[rng.Next(links.Count)].To; }
                var plan = w.Plan(at);
                if (!plan.Ok || plan.StepCount == 0) continue;
                long seconds = 1 + rng.Next(12);
                w.UseTravelSeconds(seconds);
                var rule = new TravelOrder(TravelRoute.FromPlan(plan));
                w.Issue(plan);
                var t = rule.AdvanceTurn(seconds);
                Same(w, 0, 0, rule, t, $"game {game} turn 1");
                for (int i = 2; w.HasOrder && i < 500; i++) { w.AdvanceTurnSeconds(); t = rule.AdvanceTurn(seconds); Same(w, 0, 0, rule, t, $"game {game} turn {i}"); }
                Assert.False(w.HasOrder);
                Assert.True(rule.Arrived);
                Assert.Equal(plan.CostDm, w.TotalSpentDm);
            }
        }

        /// The level-10 cell nearest the ground `metres` east of the start's floor point: the self-test's targets (the 10 km order's too).
        internal static VoxelCellId TargetEast(VoxelPlanet p, VoxelCellId start, double metres)
        {
            VoxelPlanet.FloorPoint(start, out double sx, out double _, out double sz);
            const int R = 10;
            double x = sx + metres, z = sz;
            return p.NearestCellAt(R, x, p.GroundOver(R, x, z), z, 4 * VoxelPlanet.CubeEdge(R)).Value;
        }

        /// The in-player self-test's sequence (VoxelTravelSelfTest), in .NET: a label and the walker's state key per line. The player's run
        /// writes the same labels; the two are compared line by line.
        internal static List<string> SelfTestSequence(VoxelPlanet p)
        {
            var start = p.FromBoardCell(StartBoardCell);
            var w = new VoxelWalker(p, start, 0);
            w.UseTravelSeconds(3600);
            var lines = new List<string> { "travel on | " + w.StateKey() };
            w.Issue(w.Plan(TargetEast(p, start, 10_000)));
            lines.Add("order 1 | " + w.StateKey());
            for (int i = 1; w.HasOrder && i < 10; i++) { w.AdvanceTurnSeconds(); lines.Add($"order 1, turn end {i} | " + w.StateKey()); }
            w.UseTravelSeconds(7200);
            w.AdvanceTurnSeconds();
            lines.Add("two-hour setting, turn end | " + w.StateKey());
            w.Issue(w.Plan(TargetEast(p, start, 20_000)));
            lines.Add("order 2 | " + w.StateKey());
            for (int i = 1; w.HasOrder && i < 10; i++) { w.AdvanceTurnSeconds(); lines.Add($"order 2, turn end {i} | " + w.StateKey()); }
            return lines;
        }

        [Fact]
        public void The_self_tests_sequence_in_dotnet_arrives_in_3_one_hour_turns_then_2_two_hour_turns()
        {
            var lines = SelfTestSequence(B);
            Assert.Equal(TargetEast(B, B.FromBoardCell(StartBoardCell), 10_000), VoxelTravelTests.RealTenKmOrder(B).plan.To);
            Assert.Equal(2, lines.Count(l => l.StartsWith("order 1, turn end")));     // the order's turn and two more: 3 turns
            Assert.Contains("order 0 ", lines.First(l => l.StartsWith("order 1, turn end 2")));
            Assert.Equal(1, lines.Count(l => l.StartsWith("order 2, turn end")));     // the order's two-hour turn and one more: 2 turns
            Assert.Contains("order 0 ", lines.Last());
            string record = Environment.GetEnvironmentVariable("LANE4X_TRAVEL_SEQUENCE_RECORD");
            if (!string.IsNullOrEmpty(record)) File.WriteAllText(record, string.Join("\n", lines) + "\n");
        }

        /// LANE4X_TRAVEL_WALKER_RECORD=FILE: the real walker's travel turns on the 10 km plan, for the evidence folder and the player's run.
        [Fact]
        public void The_record_of_the_real_walker_in_travel_mode()
        {
            var sb = new StringBuilder();
            sb.Append("== REAL WALKER, .NET, travel mode, one-hour turns, the 10 km plan\n");
            foreach (var l in TenKmTrip(3600, (w, i) => w.AdvanceTurnSeconds())) sb.Append(l).Append('\n');
            sb.Append("== REAL WALKER, .NET, travel mode, two-hour turns\n");
            foreach (var l in TenKmTrip(7200, (w, i) => w.AdvanceTurnSeconds())) sb.Append(l).Append('\n');
            sb.Append("== REAL WALKER, .NET, travel mode, one-hour turns ended through the old call at camera levels 11, 14, 20, 0 in turn\n");
            foreach (var l in TenKmTrip(3600, (w, i) => w.AdvanceTurn(VoxelLedger.TierAt(new[] { 11, 14, 20, 0 }[i % 4])))) sb.Append(l).Append('\n');
            string record = Environment.GetEnvironmentVariable("LANE4X_TRAVEL_WALKER_RECORD");
            if (!string.IsNullOrEmpty(record)) File.WriteAllText(record, sb.ToString());
            Assert.Contains("arrived: total 104853 dm", sb.ToString());
        }
    }
}
