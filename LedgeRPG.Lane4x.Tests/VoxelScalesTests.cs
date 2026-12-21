using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3: the three scales (VoxelScales.cs) and the travel forecast's cap (VoxelWalker.MaxTravelStops). The owner (2026-12-19): the wheel
    /// sets the VISUAL scale, which by default sets the GAME and TIME scales on set intervals; pressing their buttons unlocks them; a lock
    /// above each shows and sets that. Corrected the same day: GAME is a power of ten, in step with TIME's at every power of ten and
    /// independent of the hexes, which follow VISUAL alone; VISUAL shows the wheel's progress between levels. The rules: a follower follows
    /// the view at today's bands by default; changing one detaches only it; unlocking freezes its value; locking re-syncs it to the view;
    /// a launch override is told apart from a fresh start.
    [Collection(VoxelTravelTestsAccess.Collection)] // one shared VoxelPlanet, whose caches are not thread-safe: never in parallel
    public class VoxelScalesTests
    {
        private static VoxelPlanet B => VoxelTravelTestsAccess.Body;
        /// VoxelPlanetDemo.ScaledMaxOrderLevel (the demo is Unity-only, so its constant is restated here).
        private const int Cap = 24;

        private static long ViewSeconds(int k) => VoxelLedger.TurnSeconds(VoxelLedger.TierAt(Math.Min(k, Cap)));
        private static int ViewN(int k) => VoxelLedger.TierAt(Math.Min(k, Cap));

        /// The decimal boundaries the zoom crosses up to the order cap: k -> k + 1 where the tier (the power of ten) changes.
        internal static List<int> DecimalBoundaries(int cap) => Enumerable.Range(0, cap).Where(k => VoxelLedger.TierAt(k) != VoxelLedger.TierAt(k + 1)).ToList();

        [Fact]
        public void A_fresh_start_has_both_followers_locked_and_GAME_is_the_power_of_ten_of_TIMEs_turn_at_every_camera_level()
        {
            var s = new VoxelScales(B, Cap, 0);
            Assert.True(s.Game.Locked);
            Assert.True(s.Time.Locked);
            Assert.Equal(ScaleSource.View, s.Game.Source);
            Assert.Equal(ScaleSource.View, s.Time.Source);
            Assert.Equal(0, s.LaunchSeconds);
            for (int k = 0; k <= B.Top; k++)
            {
                Assert.Equal(ViewN(k), s.GameScale(k));
                Assert.Equal(ViewSeconds(k), s.TurnSeconds(k));
                Assert.Equal(6 * VoxelLedger.Pow10(s.GameScale(k)), s.TurnSeconds(k));   // TIME = 6 x 10^GAME s, exactly
            }
            // today's bands, spelled out at the boundaries the owner's table used
            Assert.Equal((0, 6L), (s.GameScale(3), s.TurnSeconds(3)));
            Assert.Equal((1, 60L), (s.GameScale(4), s.TurnSeconds(4)));
            Assert.Equal((3, 6000L), (s.GameScale(13), s.TurnSeconds(13)));
            Assert.Equal((4, 60000L), (s.GameScale(14), s.TurnSeconds(14)));
            Assert.Equal((5, 600000L), (s.GameScale(17), s.TurnSeconds(17)));
            Assert.Equal((7, 60000000L), (s.GameScale(24), s.TurnSeconds(24)));
            Assert.Equal("follows the view", VoxelScales.SourceText(s.Time));
        }

        [Fact]
        public void Both_locked_GAME_and_TIME_step_by_exactly_one_power_of_ten_at_every_decimal_boundary_out_and_back_and_never_between()
        {
            var s = new VoxelScales(B, Cap, 0);
            var edges = DecimalBoundaries(Cap);
            Assert.Equal(new[] { 3, 6, 9, 13, 16, 19, 23 }, edges);
            for (int k = 0; k < Cap; k++)
            {
                int dn = s.GameScale(k + 1) - s.GameScale(k);
                double dt = Math.Log10(s.TurnSeconds(k + 1) / (double)s.TurnSeconds(k));
                if (edges.Contains(k)) { Assert.Equal(1, dn); Assert.Equal(1.0, dt, 12); }   // out across it: both +1
                else { Assert.Equal(0, dn); Assert.Equal(0.0, dt, 12); }                    // within a band: neither moves
                // and back in across the same boundary: both -1
                Assert.Equal(-dn, s.GameScale(k) - s.GameScale(k + 1));
            }
        }

        [Fact]
        public void A_launch_override_starts_time_unlocked_at_its_seconds_and_marked_as_the_launchs_while_GAME_follows_the_view()
        {
            var s = new VoxelScales(B, Cap, 3600);
            Assert.False(s.Time.Locked);
            Assert.Equal(ScaleSource.Launch, s.Time.Source);
            Assert.True(s.Game.Locked);
            Assert.Equal(3600, s.LaunchSeconds);
            for (int k = 0; k <= B.Top; k++) { Assert.Equal(3600, s.TurnSeconds(k)); Assert.Equal(ViewN(k), s.GameScale(k)); }
            Assert.Equal("set at launch (--lane3-travel)", VoxelScales.SourceText(s.Time));
            // locking hands it to the view; unlocking again holds the view's value, now the player's
            s.ToggleTime(14);
            Assert.True(s.Time.Locked);
            Assert.Equal(60000, s.TurnSeconds(14));
            s.ToggleTime(14);
            Assert.False(s.Time.Locked);
            Assert.Equal(ScaleSource.Player, s.Time.Source);
            Assert.Equal(60000, s.TurnSeconds(20));
        }

        [Fact]
        public void Pressing_minus_or_plus_unlocks_only_that_follower_and_steps_it_from_the_value_it_showed()
        {
            var s = new VoxelScales(B, Cap, 0);
            const int k = 14;
            s.StepTime(k, +1);
            Assert.False(s.Time.Locked);
            Assert.True(s.Game.Locked);
            Assert.Equal(ScaleSource.Player, s.Time.Source);
            Assert.Equal(86400, s.TurnSeconds(k));                 // 16 h 40 min, the view's, steps up to 1 d
            Assert.Equal(4, s.GameScale(k));
            s.StepGame(k, +1);
            Assert.False(s.Game.Locked);
            Assert.Equal(5, s.GameScale(k));
            Assert.Equal(86400, s.TurnSeconds(k));                 // GAME's step moved nothing of TIME's
            // a zoom moves neither now
            Assert.Equal(5, s.GameScale(20));
            Assert.Equal(86400, s.TurnSeconds(20));
            Assert.Equal(5, s.GameScale(5));
            Assert.Equal(86400, s.TurnSeconds(5));
            Assert.Equal(2, s.Changes);
        }

        [Fact]
        public void Unlocking_freezes_the_value_shown_and_locking_resyncs_to_the_view_now()
        {
            var s = new VoxelScales(B, Cap, 0);
            s.ToggleGame(14);
            s.ToggleTime(14);
            Assert.Equal(ScaleSource.Player, s.Game.Source);
            Assert.Equal(4, s.GameScale(17));                      // held across the zoom
            Assert.Equal(60000, s.TurnSeconds(17));
            Assert.Equal(5, ViewN(17));                            // (the view's own did move)
            s.ToggleGame(17);
            Assert.True(s.Game.Locked);
            Assert.Equal(5, s.GameScale(17));
            Assert.Equal(60000, s.TurnSeconds(17));                // the other one stays held
            s.ToggleTime(17);
            Assert.True(s.Time.Locked);
            Assert.Equal(600000, s.TurnSeconds(17));
        }

        [Fact]
        public void Across_a_decimal_boundary_a_locked_follower_moves_with_the_view_and_an_unlocked_one_stays()
        {
            const int k = 13;                                      // 13 -> 14: n 3 -> 4, 1 h 40 min -> 16 h 40 min
            Assert.Contains(k, DecimalBoundaries(Cap));
            // GAME locked, TIME unlocked: GAME moves with the view, TIME stays
            var a = new VoxelScales(B, Cap, 0);
            a.ToggleTime(k);
            Assert.Equal(3, a.GameScale(k));
            Assert.Equal(4, a.GameScale(k + 1));
            Assert.Equal(6000, a.TurnSeconds(k + 1));
            // GAME unlocked, TIME locked: TIME moves with the view, GAME stays
            var b = new VoxelScales(B, Cap, 0);
            b.ToggleGame(k + 1);
            Assert.Equal(4, b.GameScale(k));
            Assert.Equal(6000, b.TurnSeconds(k));
            Assert.Equal(60000, b.TurnSeconds(k + 1));
        }

        [Fact]
        public void GAME_never_moves_what_VISUAL_drives_the_hexes_drawn_and_ordered_nor_TIME()
        {
            var s = new VoxelScales(B, Cap, 0);
            for (int k = 0; k <= B.Top; k++)
            {
                Assert.Equal(VoxelZoom.DrawnLevel(B, k), s.DrawnLevel(k));
                Assert.Equal(VoxelRoute.RouteLevel(B, k), s.OrderLevel(k));
            }
            var before = Enumerable.Range(0, B.Top + 1).Select(k => (s.DrawnLevel(k), s.OrderLevel(k), s.TurnSeconds(k))).ToList();
            s.StepGame(13, +1); s.StepGame(13, +1); s.StepGame(13, -1); s.ToggleGame(13); s.ToggleGame(13); s.StepGame(13, -1);
            var after = Enumerable.Range(0, B.Top + 1).Select(k => (s.DrawnLevel(k), s.OrderLevel(k), s.TurnSeconds(k))).ToList();
            Assert.Equal(before, after);
        }

        [Fact]
        public void The_wheel_tape_moves_a_quarter_level_a_detent_switches_exactly_where_it_marks_and_never_jumps()
        {
            // the demo's own wheel arithmetic (VoxelDollyBand), out from camera level 0 to the top and back, one detent at a time
            int top = B.Top, k = 0;
            double z = 0;
            int crossings = 0;
            var path = new List<(double z, int k)>();
            for (int dir = +1; dir >= -1; dir -= 2)
                for (int guard = 0; guard < 4 * (top + 2); guard++)
                {
                    if (dir > 0 && z >= top) break;
                    if (dir < 0 && z <= 0) break;
                    int up = VoxelScales.StepsUp(k, z, VoxelDollyBand.DetentsPerLevel), down = VoxelScales.StepsDown(k, z, VoxelDollyBand.DetentsPerLevel);
                    double z2 = VoxelDollyBand.Detent(z, dir, VoxelDollyBand.DetentsPerLevel, top);
                    int k2 = VoxelDollyBand.LevelOf(z2, k, VoxelDollyBand.Hysteresis, top);
                    Assert.Equal(dir * 0.25, z2 - z, 12);                                  // a quarter level a detent, each way
                    // the switch comes exactly when the panel's count said one step was left, and where its mark is
                    if (k2 != k)
                    {
                        crossings++;
                        Assert.Equal(k + dir, k2);
                        Assert.Equal(1, dir > 0 ? up : down);
                        Assert.True(dir > 0 ? z2 >= VoxelScales.SwitchUp(k) : z2 <= VoxelScales.SwitchDown(k));
                    }
                    else if (k < top && k > 0) Assert.True(dir > 0 ? up > 1 : down > 1);
                    // every tick on the tape moves by the same quarter of a level whatever the level does: no jump at a switch
                    for (int L = Math.Max(0, k - 3); L <= Math.Min(top, k + 3); L++)
                        Assert.Equal(-dir * 0.25 / VoxelScales.TapeLevels, VoxelScales.TapeAt(L, z2) - VoxelScales.TapeAt(L, z), 12);
                    z = z2; k = k2;
                    path.Add((z, k));
                }
            Assert.Equal(2 * top, crossings);
            Assert.Equal(0, k);
            Assert.Equal(0.0, z, 12);
        }

        /// LANE4X_SCALES_RECORD=FILE writes the view's bands: per camera level, what VISUAL drives (the drawn hexes and the order cells),
        /// and GAME's and TIME's values while locked.
        [Fact]
        public void The_record_of_the_views_bands()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("camera level | VISUAL drives: drawn level (hex width), order level | GAME n (x10^n) | TIME turn length\n");
            for (int k = 0; k <= B.Top; k++)
            {
                int drawn = VoxelZoom.DrawnLevel(B, k), order = VoxelRoute.RouteLevel(B, k);
                sb.Append($"{k,3} | drawn L{drawn,-2} ({VoxelLedger.Metres(VoxelLedger.HexWidthM(drawn) * 10)}), orders L{order,-2} | {VoxelScales.GameText(ViewN(k))} | {VoxelScales.Duration(ViewSeconds(k))}" +
                          (k > Cap ? " (above the order cap: the cap's)" : "") + "\n");
            }
            sb.Append("decimal boundaries crossed (k -> k+1, GAME and TIME both +1): " + string.Join(", ", DecimalBoundaries(Cap).Select(k => $"{k}->{k + 1}")) + "\n");
            string file = Environment.GetEnvironmentVariable("LANE4X_SCALES_RECORD");
            if (!string.IsNullOrEmpty(file)) System.IO.File.WriteAllText(file, sb.ToString());
            Assert.Contains("decimal boundaries", sb.ToString());
        }

        [Fact]
        public void The_time_ladder_steps_to_the_nearest_value_each_way_and_stays_at_its_ends()
        {
            for (int i = 1; i < VoxelScales.TimeSteps.Length; i++) Assert.True(VoxelScales.TimeSteps[i] > VoxelScales.TimeSteps[i - 1]);
            Assert.Equal(7200, VoxelScales.NextTime(3600, +1));
            Assert.Equal(1800, VoxelScales.NextTime(3600, -1));
            Assert.Equal(7200, VoxelScales.NextTime(6000, +1));      // the view's 1 h 40 min is off the ladder
            Assert.Equal(3600, VoxelScales.NextTime(6000, -1));
            Assert.Equal(86400, VoxelScales.NextTime(60000, +1));
            Assert.Equal(43200, VoxelScales.NextTime(60000, -1));
            Assert.Equal(6, VoxelScales.NextTime(6, -1));
            Assert.Equal(63072000, VoxelScales.NextTime(63072000, +1));
            Assert.Equal(2, VoxelScales.NextTime(2, -1));            // a launch length under the ladder stays put going down
            Assert.Equal(6, VoxelScales.NextTime(2, +1));
            Assert.Equal(1_000_000_000L, VoxelScales.NextTime(1_000_000_000L, +1));
            Assert.Equal(63072000, VoxelScales.NextTime(1_000_000_000L, -1));
            Assert.Equal(3600, VoxelScales.NextTime(3600, 0));
        }

        [Fact]
        public void The_game_scale_stays_within_its_ten_powers()
        {
            var s = new VoxelScales(B, Cap, 0);
            Assert.Equal(0, s.GameScale(0));
            s.StepGame(0, -1);
            Assert.Equal(0, s.GameScale(0));
            for (int i = 0; i < 40; i++) s.StepGame(0, +1);
            Assert.Equal(9, s.GameScale(0));
            Assert.Equal((0, 9), (VoxelScales.MinGameScale, VoxelScales.MaxGameScale));
        }

        [Fact]
        public void The_panel_shows_actual_values_with_units()
        {
            Assert.Equal("6 s", VoxelScales.Duration(6));
            Assert.Equal("10 min", VoxelScales.Duration(600));
            Assert.Equal("1 h", VoxelScales.Duration(3600));
            Assert.Equal("1 h 40 min", VoxelScales.Duration(6000));
            Assert.Equal("16 h 40 min", VoxelScales.Duration(60000));
            Assert.Equal("1 d", VoxelScales.Duration(86400));
            Assert.Equal("6.9 d", VoxelScales.Duration(600000));
            Assert.Equal("1 h a turn  ·  3,600 m", VoxelScales.TimeText(3600));
            Assert.Equal("16 h 40 min a turn  ·  60 km", VoxelScales.TimeText(60000));
            Assert.Equal("n 0  ·  x1 (10^0)", VoxelScales.GameText(0));
            Assert.Equal("n 4  ·  x10,000 (10^4)", VoxelScales.GameText(4));
            Assert.Equal("n 9  ·  x1,000,000,000 (10^9)", VoxelScales.GameText(9));
            Assert.Equal("for unit power and energy (unused yet)", VoxelScales.GameGoverns);
            Assert.Equal("level 13  ·  x8,192  ·  wheel 13.50", VoxelScales.VisualText(13, 13.5));
            Assert.Equal("hexes 4,096 m (312 shown), orders 2,048 m", VoxelScales.HexesText(11, 312, 10));
            Assert.Equal("hexes 128 m (1,024 shown), orders 1 m cells", VoxelScales.HexesText(6, 1024, 0));
            Assert.Equal("to 14: 1 wheel step  ·  to 12: 5", VoxelScales.NextText(13, 13.5, 30, 4));
            Assert.Equal("to 14: 3 wheel steps  ·  to 12: 3", VoxelScales.NextText(13, 13.0, 30, 4));
            Assert.Equal("to 1: 3 wheel steps", VoxelScales.NextText(0, 0.0, 30, 4));
            Assert.Equal(0.5, VoxelScales.TapeAt(13.25, 13.25), 12);
            Assert.Equal(0.75, VoxelScales.TapeAt(14.0, 13.0), 12);
            Assert.Equal(0f, VoxelScales.TimeAt(6));
            Assert.Equal(1f, VoxelScales.TimeAt(63072000));
            Assert.Equal(1f, VoxelScales.GameAt(VoxelScales.MaxGameScale));
        }

        // ------------------------------------------------------------------ the travel forecast's cap

        /// VoxelWalker.TravelSplit as it was at lane3-travel-c (before the cap), restated: every turn listed.
        private static List<VoxelTurnStop> Uncapped(IReadOnlyList<VoxelCellId> path, IReadOnlyList<int> costs, long firstIntoDm, long remainingDm, long allowanceDm)
        {
            var stops = new List<VoxelTurnStop>();
            int turn = 1;
            long budget = remainingDm, left = remainingDm, spent = 0;
            for (int i = 0; i < costs.Count; i++)
            {
                long need = costs[i] - (i == 0 ? firstIntoDm : 0);
                while (need > left)
                {
                    need -= left; spent += left;
                    stops.Add(new VoxelTurnStop(turn, i, path[i], spent, 0, budget, (costs[i] - need) / (double)costs[i]));
                    turn++;
                    budget = left = allowanceDm;
                    spent = 0;
                }
                left -= need;
                spent += need;
            }
            stops.Add(new VoxelTurnStop(turn, path.Count - 1, path[path.Count - 1], spent, left, budget));
            return stops;
        }

        private static void Same(VoxelTurnStop a, VoxelTurnStop b)
        {
            Assert.Equal(a.Turn, b.Turn);
            Assert.Equal(a.PathIndex, b.PathIndex);
            Assert.Equal(a.Cell, b.Cell);
            Assert.Equal(a.SpentDm, b.SpentDm);
            Assert.Equal(a.LeftDm, b.LeftDm);
            Assert.Equal(a.BudgetDm, b.BudgetDm);
            Assert.Equal(a.Along, b.Along);
        }

        [Fact]
        public void Below_the_cap_the_travel_forecast_is_unchanged_turn_for_turn()
        {
            // the label tests' 1,900 km order at camera level 17 in one-hour turns: hundreds of turns, under the cap
            var (w, plan) = VoxelTurnLabelInvestigationTests.ClickOrder(17, 1_900_000, 3600);
            Assert.True(plan.Ok, plan.Refusal);
            var now = w.Forecast(plan, 0, out string none);
            Assert.Null(none);
            var before = Uncapped(plan.Path, plan.StepCosts, 0, w.RemainingDm, 3600 * VoxelWalker.TravelDmPerSecond);
            Assert.True(before.Count > 100 && before.Count < VoxelWalker.MaxTravelStops, $"{before.Count} turns");
            Assert.Equal(before.Count, now.Count);
            for (int i = 0; i < now.Count; i++) Same(before[i], now[i]);
        }

        [Fact]
        public void Past_the_cap_the_travel_forecast_lists_the_first_turns_exactly_and_ends_on_the_true_arrival_turn()
        {
            // the same order in one-minute turns: tens of thousands of turns
            var (w, plan) = VoxelTurnLabelInvestigationTests.ClickOrder(17, 1_900_000, 60);
            Assert.True(plan.Ok, plan.Refusal);
            const long a = 60 * VoxelWalker.TravelDmPerSecond;
            var now = w.Forecast(plan, 0, out string none);
            Assert.Null(none);
            var before = Uncapped(plan.Path, plan.StepCosts, 0, w.RemainingDm, a);
            Assert.True(before.Count > 10 * VoxelWalker.MaxTravelStops, $"{before.Count} turns");
            Assert.Equal(VoxelWalker.MaxTravelStops, now.Count);
            for (int i = 0; i < now.Count - 1; i++) Same(before[i], now[i]);
            Same(before[before.Count - 1], now[now.Count - 1]);
            long cost = plan.StepCosts.Sum(c => (long)c), first = w.RemainingDm;
            Assert.Equal(1 + (cost - first + a - 1) / a, now[now.Count - 1].Turn);

            // the committed order, part-way along a step: the order's forecast past the cap still ends on the true turn, counted from now
            w.Issue(plan);
            for (int t = 0; t < 1234; t++) w.AdvanceTurnSeconds();
            Assert.True(w.HasOrder);
            var rest = w.OrderForecast(0, out none);
            Assert.Null(none);
            var path = new List<VoxelCellId> { w.Position };
            path.AddRange(w.Order);
            var orderCosts = plan.StepCosts.Skip(plan.StepCosts.Count - w.Order.Count).ToList(); // what is left of the order is the plan's tail
            var restBefore = Uncapped(path, orderCosts, w.IntoStepDm, w.RemainingDm, a);
            Assert.Equal(VoxelWalker.MaxTravelStops, rest.Count);
            for (int i = 0; i < rest.Count - 1; i++) Same(restBefore[i], rest[i]);
            Same(restBefore[restBefore.Count - 1], rest[rest.Count - 1]);
            Assert.Equal(before.Count, 1234 + rest[rest.Count - 1].Turn);
        }

    }
}
