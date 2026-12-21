using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: the turn labels along a route ("multiple '50' turn indicators along the same path", the owner, 2026-12-19). What the demo
    /// labels is one box per forecast stop (VoxelPlanetDemo.Redraw: P(stop.Cell), stop.Turn). This holds the forecast itself to the real
    /// walker, turn by turn, on ordinary routes - the kind a ground click at camera levels 14, 17 and 20 gives - in travel mode and out of it.
    /// LANE4X_LABEL_RECORD=FILE writes what it found.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelTurnLabelInvestigationTests
    {
        private static VoxelPlanet B => VoxelTravelTestsAccess.Body;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);

        /// The order a click at camera level `camera` on the ground `metres` east of the start gives: the route level's cell there
        /// (VoxelPlanetDemo.OrderTargetOf, for a far target: VoxelRoute.RouteLevel).
        internal static (VoxelWalker w, VoxelPlan plan) ClickOrder(int camera, double metres, long travelSeconds)
        {
            var w = new VoxelWalker(B, B.FromBoardCell(StartBoardCell), 0);
            if (travelSeconds > 0) w.UseTravelSeconds(travelSeconds);
            int R = VoxelRoute.RouteLevel(B, camera);
            VoxelPlanet.FloorPoint(w.Position, out double sx, out double _, out double sz);
            double x = sx + metres, z = sz, ground = B.GroundOver(R, x, z);
            var target = B.NearestCellAt(R, x, ground, z, 4 * VoxelPlanet.CubeEdge(R));
            return (w, w.Plan(target.Value));
        }

        /// The forecast's stops against where the walker really is after each turn: the stop's cell must be the cell it last reached,
        /// and, mid-step, the walker is IntoStepDm along the next step. Returns the per-turn rows, and counts.
        private static string Compare(string title, int camera, double metres, long travelSeconds, int tier, out int stops, out int maxPerCell, out int midStep, out double worstOffM)
        {
            var (w, plan) = ClickOrder(camera, metres, travelSeconds);
            Assert.True(plan.Ok, plan.Refusal);
            if (travelSeconds == 0) w.AdvanceTurn(tier);                                    // the order given at the start of a turn of the zoom's tier
            long allowance = travelSeconds > 0 ? travelSeconds * VoxelWalker.TravelDmPerSecond : VoxelLedger.TurnBudgetDm(tier);
            var forecast = w.Forecast(plan, allowance, out string none);
            Assert.Null(none);
            stops = forecast.Count;
            // the forecast's own consistency: one stop per turn, turns 1..N in order
            Assert.Equal(Enumerable.Range(1, forecast.Count), forecast.Select(s => s.Turn));
            maxPerCell = forecast.GroupBy(s => s.Cell).Max(g => g.Count());
            var sb = new StringBuilder();
            sb.Append($"== {title}: ordered at camera level {camera} (route level {plan.RouteLevel}), {plan.StepCount} steps, {plan.CostDm / 10000.0:0.###} km; " +
                      $"{(travelSeconds > 0 ? $"travel turns of {travelSeconds} s" : $"tier {tier} turns")}; {forecast.Count} turn stops; at most {maxPerCell} stops on one cell\n");
            w.Issue(plan);
            midStep = 0; worstOffM = 0;
            for (int t = 1; t <= forecast.Count; t++)
            {
                if (t > 1) { if (travelSeconds > 0) w.AdvanceTurnSeconds(); else w.AdvanceTurn(tier); }
                var s = forecast[t - 1];
                // where the walker really is at the end of turn t, and how far that is from the labelled cell
                OVec real;
                if (w.TryTravelPoint(out double x, out double y, out double z)) { real = new OVec(x, y, z); midStep++; }
                else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); real = new OVec(x, y, z); }
                VoxelPlanet.FloorPoint(s.Cell, out double lx, out double ly, out double lz);
                double off = (real - new OVec(lx, ly, lz)).Length;
                worstOffM = Math.Max(worstOffM, off);
                Assert.Equal(s.Cell, w.Position);                                            // the stop's cell IS the last cell reached
                if (t <= 3 || (t >= 48 && t <= 52) || (t >= 498 && t <= 511) || t == forecast.Count)
                    sb.Append($"   turn {t}: label '{s.Turn}' on {s.Cell} (path #{s.PathIndex}); the unit really {(w.IntoStepDm > 0 ? $"{w.IntoStepDm / 10.0:#,0.#} m past it, mid-step" : "on it")}; {off / 1000.0:#,0.###} km from the label's cell\n");
            }
            Assert.False(w.HasOrder);
            sb.Append($"   arrived after turn {forecast.Count}; mid-step turn ends {midStep}; the farthest a turn's real end was from its label's cell: {worstOffM / 1000.0:#,0.###} km\n");
            var digits = forecast.GroupBy(s => s.Turn.ToString().Length).OrderBy(g => g.Key).Select(g => $"{g.Count()} labels of {g.Key} digit{(g.Key == 1 ? "" : "s")}");
            sb.Append("   label texts: " + string.Join(", ", digits) + "\n");
            var piles = forecast.GroupBy(s => s.Cell).Where(g => g.Count() > 1).Take(3).Select(g => $"{g.Key}: turns {string.Join(",", g.Select(s => s.Turn))}");
            sb.Append("   cells with more than one label (first three): " + (piles.Any() ? string.Join(" | ", piles) : "none") + "\n");
            return sb.ToString();
        }

        /// THE FIX, in .NET: each stop's label point (VoxelTurnStop.Point on the path the forecast was made on - the plan's for a preview,
        /// the unit's own position and order for the committed order) is exactly where the walker really ends that turn, mid-step or not.
        private static void LabelPointsAreRealEnds(int camera, double metres, long travelSeconds, int tier, out int turns, out int midStep)
        {
            var (w, plan) = ClickOrder(camera, metres, travelSeconds);
            Assert.True(plan.Ok, plan.Refusal);
            if (travelSeconds == 0) w.AdvanceTurn(tier);
            var preview = w.Forecast(plan, travelSeconds > 0 ? travelSeconds * VoxelWalker.TravelDmPerSecond : VoxelLedger.TurnBudgetDm(tier), out _);
            w.Issue(plan);
            var orderPath = new List<VoxelCellId> { w.Position }; orderPath.AddRange(w.Order);
            var order = w.OrderForecast(travelSeconds > 0 ? 0 : VoxelLedger.TurnBudgetDm(tier), out _);
            Assert.Equal(preview.Count, order.Count);
            turns = preview.Count; midStep = 0;
            for (int t = 1; t <= preview.Count; t++)
            {
                if (t > 1) { if (travelSeconds > 0) w.AdvanceTurnSeconds(); else w.AdvanceTurn(tier); }
                OVec real;
                if (w.TryTravelPoint(out double x, out double y, out double z)) { real = new OVec(x, y, z); midStep++; }
                else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); real = new OVec(x, y, z); }
                preview[t - 1].Point(plan.Path, out double px, out double py, out double pz);
                order[t - 1].Point(orderPath, out double ox, out double oy, out double oz);
                Assert.True(real.Equals(new OVec(px, py, pz)), $"turn {t}: the preview's label at {new OVec(px, py, pz)}, the unit at {real}");
                Assert.True(real.Equals(new OVec(ox, oy, oz)), $"turn {t}: the order's label at {new OVec(ox, oy, oz)}, the unit at {real}");
            }
            Assert.False(w.HasOrder);
        }

        [Fact]
        public void Every_label_point_is_exactly_where_the_unit_really_ends_that_turn_in_travel_mode_and_out_of_it()
        {
            LabelPointsAreRealEnds(14, 1_900_000, 3600, 0, out int a, out int aMid);
            LabelPointsAreRealEnds(17, 1_900_000, 3600, 0, out int b, out int bMid);
            LabelPointsAreRealEnds(11, 10_000, 3600, 0, out int c, out int cMid);
            LabelPointsAreRealEnds(17, 1_900_000, 7200, 0, out int d, out int dMid);
            LabelPointsAreRealEnds(14, 1_900_000, 0, VoxelLedger.TierAt(14), out int e, out int eMid);
            LabelPointsAreRealEnds(17, 1_900_000, 0, VoxelLedger.TierAt(17), out int f, out int fMid);
            Assert.True(a > 500 && b > 500 && aMid > 500 && bMid > 500);                  // hundreds of mid-step turn ends, each labelled exactly
            Assert.Equal(3, c); Assert.Equal(2, cMid);
            Assert.Equal(0, eMid); Assert.Equal(0, fMid);                                   // the default rules: every turn ends on a cell, as before
        }

        [Fact]
        public void The_default_rules_stops_keep_their_cells_and_no_fraction()
        {
            var (w, plan) = ClickOrder(14, 1_900_000, 0);
            w.AdvanceTurn(VoxelLedger.TierAt(14));
            var stops = w.Forecast(plan, VoxelLedger.TurnBudgetDm(VoxelLedger.TierAt(14)), out _);
            Assert.All(stops, s => Assert.Equal(0.0, s.Along));
            foreach (var s in stops)
            {
                s.Point(plan.Path, out double x, out double y, out double z);
                VoxelPlanet.FloorPoint(s.Cell, out double cx, out double cy, out double cz);
                Assert.Equal(new OVec(cx, cy, cz), new OVec(x, y, z));
            }
        }

        [Fact]
        public void The_forecast_names_one_stop_per_turn_and_its_cell_is_where_the_walker_really_is_after_that_turn()
        {
            var sb = new StringBuilder();
            sb.Append(Compare("A. travel 1 h, a far order at camera level 14", 14, 1_900_000, 3600, 0, out int a, out int aPile, out int aMid, out double aOff));
            sb.Append(Compare("B. travel 1 h, the same far order at camera level 17", 17, 1_900_000, 3600, 0, out int b, out int bPile, out int bMid, out double bOff));
            sb.Append(Compare("C. travel 1 h, a 10 km order at camera level 11", 11, 10_000, 3600, 0, out int c, out int cPile, out int cMid, out double cOff));
            sb.Append(Compare("D. default rules, the far order at camera level 14 (tier 4 turns)", 14, 1_900_000, 0, VoxelLedger.TierAt(14), out int d, out int dPile, out int dMid, out double dOff));
            string record = Environment.GetEnvironmentVariable("LANE4X_LABEL_RECORD");
            if (!string.IsNullOrEmpty(record)) File.WriteAllText(record, sb.ToString());
            Assert.True(a > 500 && b > 500);                                                    // far travel orders: hundreds of turns
            Assert.Equal(0, dMid);                                                              // the default rules never stop mid-step
        }
    }
}
