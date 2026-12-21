using System;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: random play under the scale bars, for the two properties the walk's TIME-paced picture rests on (they were argued from the
    /// code; here they are tested over seeded random sequences of the panel's own moves). The panel itself is a MonoBehaviour; its rule
    /// is VoxelScaleBar.Apply's three lines, repeated here. Display only: nothing here changes a rule.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelPlaybackPropertyTests
    {
        private static VoxelPlanet B => VoxelTravelTestsAccess.Body;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);
        private readonly ITestOutputHelper _out;

        public VoxelPlaybackPropertyTests(ITestOutputHelper output) { _out = output; }

        /// VoxelScaleBar.Apply, as it runs every frame under --lane3-scales.
        private static void Apply(VoxelWalker w, VoxelScales s, int k)
        {
            if (!w.TravelMode) w.UseTravelSeconds(VoxelLedger.TurnSeconds(w.TurnTier));
            long want = s.TurnSeconds(k);
            if (w.TravelTurnSeconds != want) w.UseTravelSeconds(want);
            w.RetimeTurnInProgress(want);
        }

        /// Every walk the demo shows: its picture's data add up to the walk, and the demo's two "did it move" tests (StartWalk after End
        /// Turn: StepsWalked > 0 || PartialDm > 0; live mode's stall: StepsWalked + (PartialDm > 0 ? 1 : 0) == 0) say it moved exactly when
        /// it walked.
        private static void CheckWalk(VoxelStep step, long walkedDm, string where)
        {
            Assert.True(walkedDm == step.SpentDm, $"{where}: walked {walkedDm} dm, the step says {step.SpentDm}");
            long legs = step.Costs.Sum(c => (long)c) + step.PartialDm;
            Assert.True(legs == step.SpentDm, $"{where}: the picture's costs and end part {legs} dm, walked {step.SpentDm} dm");
            Assert.True((step.SpentDm > 0) == (step.StepsWalked > 0 || step.PartialDm > 0), $"{where}: moved {step.SpentDm > 0}, the demo's test says {step.StepsWalked > 0 || step.PartialDm > 0}");
            Assert.True((step.SpentDm > 0) == (step.StepsWalked + (step.PartialDm > 0 ? 1 : 0) != 0), $"{where}: the live stall test disagrees");
        }

        [Fact]
        public void Random_play_under_the_scale_bars_keeps_a_joined_walks_two_turns_equal_and_every_walks_picture_whole()
        {
            var rng = new Random(20261220);                     // a fixed seed: the same sequences on every run
            int sequences = 40, moves = 30;
            int joins = 0, endTurns = 0, orders = 0, arrivals = 0, cancels = 0, wheels = 0, locks = 0, steps = 0, residual = 0;
            for (int q = 0; q < sequences; q++)
            {
                var w = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
                var s = new VoxelScales(B, 24, 0);
                int k = 0;
                Apply(w, s, k);
                for (int m = 0; m < moves; m++)
                {
                    string where = $"sequence {q}, move {m}";
                    int what = rng.Next(10);
                    if (what < 2) { k = rng.Next(0, 18); Apply(w, s, k); wheels++; }
                    else if (what == 2) { s.ToggleTime(k); Apply(w, s, k); locks++; }
                    else if (what == 3) { s.StepTime(k, rng.Next(2) == 0 ? -1 : 1); Apply(w, s, k); steps++; }
                    else if (what == 4 && w.HasOrder && rng.Next(3) == 0) { w.Cancel(); cancels++; }
                    else if (what <= 5)
                    {
                        // an order where a click at camera level k would route: 20-250 m over 1 m cells, else 3-40 hexes of its level
                        int level = s.OrderLevel(k);
                        double reach = level == 0 ? 20 + rng.NextDouble() * 230 : 2 * VoxelPlanet.CubeEdge(level) * (3 + rng.NextDouble() * 37), a = rng.NextDouble() * 2 * Math.PI;
                        VoxelPlanet.FloorPoint(w.Position, out double sx, out double _, out double sz);
                        double x = sx + reach * Math.Cos(a), z = sz + reach * Math.Sin(a), ground = B.GroundOver(level, x, z);
                        if (double.IsNaN(ground)) continue;
                        var target = B.NearestCellAt(level, x, ground, z, 4 * VoxelPlanet.CubeEdge(level));
                        if (!target.HasValue || target.Value == w.Position) continue;
                        var plan = w.Plan(target.Value);
                        if (!plan.Ok) continue;
                        long before = w.TotalSpentDm;
                        var step = w.Issue(plan);
                        Assert.True(step.Accepted, where + ": " + step.Note);
                        CheckWalk(step, w.TotalSpentDm - before, where + " (order)");
                        orders++;
                        if (step.Arrived) arrivals++;
                    }
                    else
                    {
                        bool join = w.HasOrder && w.RemainingDm > 0;
                        long ending = w.CurrentTurnSeconds, next = w.TravelTurnSeconds, before = w.TotalSpentDm;
                        if (w.RemainingDm > 0 && w.RemainingDm < 10 * w.CurrentTurnSeconds && w.CurrentTurnSeconds > next) residual++;
                        var step = w.AdvanceTurnSeconds();
                        CheckWalk(step, w.TotalSpentDm - before, where + " (End Turn)");
                        endTurns++;
                        if (step.Arrived) arrivals++;
                        if (join)
                        {
                            joins++;
                            Assert.True(ending == next, $"{where}: a joined walk across turns of {ending} s and {next} s");
                        }
                    }
                }
            }
            _out.WriteLine($"{sequences} sequences x {moves} moves: {wheels} wheel moves, {locks} padlock clicks, {steps} TIME steps, {orders} orders " +
                           $"({arrivals} arrivals with the End Turns), {cancels} cancels, {endTurns} End Turns, {joins} joined walks; turns held above TIME " +
                           $"with time left at an End Turn: {residual}");
            Assert.True(joins >= 10, $"only {joins} joined walks were reached");
            Assert.True(orders >= 40 && endTurns >= 100, $"only {orders} orders and {endTurns} End Turns were reached");
        }
    }
}
