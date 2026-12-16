using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 34 B (the owner: "we scale the time up when we zoom out ... but then we don't scale down as we zoom back in, so the
    /// character is still super fast / instant when moving low-scale distances"; "a separate time indicator along with a scale
    /// indicator"; "distinguish, in the code if not in the UI, the difference between the visual scale (powers of 2) and the game scale
    /// (powers of 10)"). The rules and the presentation, kept apart; one simulation clock; one turn a frame. Pure C#, the Editor closed.
    public class VoxelRound34TimeTests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles34.NewScaled);
        private static VoxelPlanet P => Shared.Value;
        private readonly ITestOutputHelper _out;
        public VoxelRound34TimeTests(ITestOutputHelper output) { _out = output; }

        private static readonly WalkCell Start = new WalkCell(new BrickChunk(1, 0), 2);

        /// A coarse order 300 km out over the flatter body, planned at camera level 16 (its steps are whole level-RouteLevel cells).
        private static VoxelPlan CoarsePlan(VoxelCellId from)
        {
            int R = VoxelRoute.RouteLevel(P, 16);
            double rr = 300_000, az = 0.6;
            var target = P.NearestCellAt(R, rr * Math.Cos(az), P.SurfaceHeight(rr), rr * Math.Sin(az), 4 * VoxelPlanet.CubeEdge(R));
            Assert.True(target.HasValue);
            var plan = VoxelRoute.FindCoarse(P, from, target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            return plan;
        }

        // ------------------------------------------------------------------ the stale picture rate (red first: round 31's rule)

        [Fact]
        public void A_new_walk_after_zooming_back_in_plays_at_the_scale_on_screen_not_at_the_far_out_turns_rate()
        {
            // round 34's measured case: x1 (k = 0) inside a turn begun at k = 24 (tier 7, 60,000 km): the picture plays at x1's rate
            int turnTier = VoxelLedger.TierAt(24);
            Assert.Equal(7, turnTier);
            Assert.Equal(0, VoxelPace.PictureTier(turnTier, 0));
            Assert.Equal(VoxelPace.MetresPerWallSecond(VoxelPace.PictureTier(0, 0)), VoxelPace.MetresPerWallSecond(VoxelPace.PictureTier(turnTier, 0)));
            double seconds = 4.5 / VoxelPace.MetresPerWallSecond(VoxelPace.PictureTier(turnTier, 0)); // a 4.5 m local walk
            Assert.InRange(seconds, 0.70, 0.80);                                                     // round 31's rule: 7.5e-8 s
            // the look-alike that is NOT the bug: far out, a turn begun far out plays its far-out walk at its own rate
            Assert.Equal(6, VoxelPace.PictureTier(6, 20));
            // and a turn ended at x1 shows its 6 m at x1's rate though the order was given far out
            Assert.Equal(0, VoxelPace.PictureTier(0, 20));
            // every turn tier the scaled body can begin (camera levels 0 to 24: tiers 0 to 7) against every camera level 0 to 30:
            // never faster than the scale on screen, never faster than the turn's own scale, and one of the two
            for (int n = 0; n <= 7; n++)
                for (int k = 0; k <= 30; k++)
                {
                    int p = VoxelPace.PictureTier(n, k);
                    Assert.True(p <= n && p <= VoxelLedger.TierAt(k) && (p == n || p == VoxelLedger.TierAt(k)), $"turn tier {n}, camera level {k}: picture tier {p}");
                }
            _out.WriteLine($"a 4.5 m walk at x1 in a tier-7 turn: {seconds:0.000} s (round 31's rule: {4.5 / VoxelPace.MetresPerWallSecond(turnTier):E1} s); a whole tier-n turn plays in about {VoxelPace.TurnPlaySeconds} s");
        }

        [Fact]
        public void The_picture_rate_changes_nothing_a_walk_costs_or_where_it_goes()
        {
            // the walker has no input for the picture at all: the same route walked in one tier-7 turn and in tier-0 turns ends on the
            // same cell, through the same cells in the same order, at the same total cost - only the number of turns differs (rules)
            var from = P.FromBoardCell(Start);
            var to = from;                                        // a walk cell six links out (round 24's board at the pole)
            var seen = new HashSet<VoxelCellId> { from };
            for (int i = 0; i < 6; i++)
            {
                var next = P.LinksFrom(to).Select(l => l.To).Where(c => !seen.Contains(c)).OrderBy(c => c.ToString(), StringComparer.Ordinal).ToList();
                if (next.Count == 0) break;
                to = next[0]; seen.Add(to);
            }
            var plan = VoxelRoute.Find(P, from, to);
            Assert.True(plan.Ok, plan.Refusal);
            var big = new VoxelWalker(P, from, 7);
            var small = new VoxelWalker(P, from, 0);
            var cellsBig = new List<VoxelCellId>(); var cellsSmall = new List<VoxelCellId>();
            var s1 = big.Issue(plan); cellsBig.AddRange(s1.Walked.Skip(1));
            var s2 = small.Issue(plan); cellsSmall.AddRange(s2.Walked.Skip(1));
            int turns = 1;
            while (small.HasOrder && turns < 1000) { cellsSmall.AddRange(small.AdvanceTurn(0).Walked.Skip(1)); turns++; }
            Assert.False(big.HasOrder);
            Assert.Equal(plan.Path.Skip(1), cellsBig);
            Assert.Equal(cellsBig, cellsSmall);                   // no jump: every step one link of the plan, in order
            Assert.Equal(plan.CostDm, big.TotalSpentDm);
            Assert.Equal(plan.CostDm, small.TotalSpentDm);
            Assert.Equal(VoxelLedger.TurnBudgetDm(7), big.BudgetDm); // the far-out turn's movement: committed, kept
            Assert.Equal(1, big.Turn);
            Assert.True(turns > 1);
            _out.WriteLine($"{plan.StepCount} steps, {VoxelLedger.Metres(plan.CostDm)}: one tier-7 turn, or {turns} tier-0 turns; the same cells, the same cost");
        }

        // ------------------------------------------------------------------ one simulation clock

        [Fact]
        public void The_clock_adds_each_ended_turns_whole_length_once_and_nothing_else_moves_it()
        {
            var w = new VoxelWalker(P, P.FromBoardCell(Start), 0);
            Assert.Equal(0L, w.SimulatedSeconds);
            Assert.Equal(1, w.Turn);
            // orders, plans, forecasts and cancels pass no time
            var plan = CoarsePlan(w.Position);
            w.Issue(plan);
            w.Forecast(plan, VoxelLedger.TurnBudgetDm(3), out _);
            w.OrderForecast(VoxelLedger.TurnBudgetDm(3), out _);
            w.Cancel();
            Assert.Equal(0L, w.SimulatedSeconds);
            // each end of turn adds the whole length of the turn that ENDS (its tier, set when it began), once
            w.AdvanceTurn(7);                                  // turn 1 (tier 0) ends: 6 s
            Assert.Equal(6L, w.SimulatedSeconds);
            w.AdvanceTurn(0);                                  // turn 2 (tier 7) ends: 6 x 10^7 s
            Assert.Equal(6L + 60_000_000L, w.SimulatedSeconds);
            // a thousand random ends of turn: strictly increasing, the exact sum of the ended turns' lengths
            var rng = new Random(34);
            long want = w.SimulatedSeconds, last = w.SimulatedSeconds;
            for (int i = 0; i < 1000; i++)
            {
                want += VoxelLedger.TurnSeconds(w.TurnTier);
                w.AdvanceTurn(rng.Next(8));
                Assert.True(w.SimulatedSeconds > last);
                last = w.SimulatedSeconds;
            }
            Assert.Equal(want, w.SimulatedSeconds);
            // units: seconds; the data's day (24 h) and circuit (28 days) read it directly - what a later sky would use
            var d = AstronomyFiles34.Data;
            double days = w.SimulatedSeconds / (d.DayHours * 3600.0), circuits = days / d.CircuitDays;
            Assert.Equal(w.SimulatedSeconds / 86_400.0, days, 9);
            Assert.True(circuits > 0);
            // the clock is in the walker's state (the zoom-invariance checks compare it)
            Assert.Contains($"clock {w.SimulatedSeconds} s", w.StateKey());
            _out.WriteLine($"after {w.Turn - 1} turns: {w.SimulatedSeconds:#,0} s = {days:#,0.0} days of {d.DayHours} h = {circuits:#,0.00} circuits of {d.CircuitDays} days (a quantity a sky could read; nothing in the sky moves yet)");
        }

        // ------------------------------------------------------------------ one turn a frame (red first: Enter and L in one frame)

        [Fact]
        public void Enter_and_L_in_one_frame_end_one_turn_and_time_is_integrated_once()
        {
            // the demo's frame, in its order (VoxelPlanetDemo.Update): Enter ends a turn; L switches to live (live mode re-armed, not
            // stalled); live mode's own end of turn - VoxelTurns.AutoAdvance, the demo's very rule
            var w = new VoxelWalker(P, P.FromBoardCell(Start), 0);
            w.Issue(CoarsePlan(w.Position));                        // walks what turn 1's 6 m pay; the next coarse step waits
            Assert.True(w.HasOrder);
            int turn0 = w.Turn;
            long clock0 = w.SimulatedSeconds;
            bool endedThisFrame = false;
            var step = w.AdvanceTurn(0); endedThisFrame = true;     // Enter at x1: a tier-0 turn, which pays no coarse step
            Assert.Equal(0, step.StepsWalked);
            var mode = MoveMode.Live; bool stalled = false;         // L in the same frame
            if (VoxelTurns.AutoAdvance(mode, w.HasOrder, false, stalled, endedThisFrame)) w.AdvanceTurn(0);
            Assert.Equal(turn0 + 1, w.Turn);
            Assert.Equal(clock0 + 6, w.SimulatedSeconds);
            // the next frame live mode may end a turn (it walks nothing: live mode then waits, stalled)
            Assert.True(VoxelTurns.AutoAdvance(MoveMode.Live, true, false, false, false));
            Assert.False(VoxelTurns.AutoAdvance(MoveMode.Live, true, true, false, false));   // a walk still playing
            Assert.False(VoxelTurns.AutoAdvance(MoveMode.Live, true, false, true, false));   // stalled
            Assert.False(VoxelTurns.AutoAdvance(MoveMode.TurnBased, true, false, false, false));
            Assert.False(VoxelTurns.AutoAdvance(MoveMode.Live, false, false, false, false));  // no order
            _out.WriteLine($"Enter and L in one frame: turn {turn0} -> {w.Turn}, the clock {clock0} -> {w.SimulatedSeconds} s");
        }

        /// The demo's end of turn and frame, in order (VoxelPlanetDemo.EndTurn and Update), on a walker: the stall and the guard.
        private sealed class Frames
        {
            public readonly VoxelWalker W; public MoveMode Mode; public bool Stalled, Walking; private bool _ended;
            public Frames(VoxelWalker w, MoveMode mode) { W = w; Mode = mode; }
            private void EndTurn(bool byLiveMode)
            {
                var step = W.AdvanceTurn(0);                       // ended at x1: a tier-0 turn
                _ended = true;
                if (Mode == MoveMode.Live) Stalled = VoxelTurns.StallsAfter(Mode, byLiveMode, W.HasOrder, step.StepsWalked);
            }
            /// One frame: the player's Enter (if pressed), then live mode's own end of turn.
            public void Frame(bool enter)
            {
                _ended = false;
                if (enter) EndTurn(false);
                if (VoxelTurns.AutoAdvance(Mode, W.HasOrder, Walking, Stalled, _ended)) EndTurn(true);
            }
        }

        [Fact]
        public void Enter_pressed_in_live_mode_with_live_mode_armed_ends_one_turn_and_live_mode_then_waits()
        {
            // the packet's shape: live mode armed (not stalled: an order it has not yet tried at this tier), a step no tier-0 turn pays,
            // the player presses Enter. That turn walks nothing; live mode must then WAIT (stalled), not end a turn of its own after it
            var w = new VoxelWalker(P, P.FromBoardCell(Start), 0);
            w.Issue(CoarsePlan(w.Position));
            var f = new Frames(w, MoveMode.Live) { Stalled = false };
            int turn0 = w.Turn;
            long clock0 = w.SimulatedSeconds;
            f.Frame(enter: true);
            int inFrame = w.Turn - turn0;
            for (int i = 0; i < 10; i++) f.Frame(enter: false);
            Assert.Equal(1, inFrame);
            Assert.Equal(turn0 + 1, w.Turn);                        // one Enter: one turn, in its frame and in the ten after it
            Assert.Equal(clock0 + 6, w.SimulatedSeconds);           // its 6 s, integrated once
            Assert.True(f.Stalled);
            // live mode's OWN end of turn that walks nothing stalls as before (round 19's rule, unchanged)
            Assert.True(VoxelTurns.StallsAfter(MoveMode.Live, true, true, 0));
            Assert.False(VoxelTurns.StallsAfter(MoveMode.Live, false, true, 3));   // it walked: live mode walks on
            Assert.False(VoxelTurns.StallsAfter(MoveMode.Live, false, false, 0));  // no order left: nothing to wait for
            _out.WriteLine($"Enter in live mode, armed, a step no tier-0 turn pays: {inFrame} turn in its frame, {w.Turn - turn0} over eleven frames; the clock {clock0} -> {w.SimulatedSeconds} s; live mode then waits: {f.Stalled}");
        }

        // ------------------------------------------------------------------ the visual level and the gameplay tier, apart

        [Fact]
        public void The_visual_level_and_the_gameplay_tier_are_different_numbers_and_the_walker_never_reads_the_view()
        {
            // k (powers of two) and n (powers of ten) differ above x8; the drawn level is a third number
            var rows = Enumerable.Range(0, 31).Select(k => (k, n: VoxelLedger.TierAt(k), drawn: VoxelZoom.DrawnLevel(P, k))).ToList();
            Assert.Equal(new[] { 0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 5, 5, 5, 6, 6, 6, 6, 7, 7, 7, 8, 8, 8, 9 }, rows.Select(r => r.n));
            Assert.All(rows.Where(r => r.k >= 4), r => Assert.NotEqual(r.k, r.n));
            // the walker has no member that takes a camera level or a zoom: the view cannot reach the rules (round 28: the tier is set
            // only when a turn begins, from the level it is ended at - the caller's TierAt(k), an integer n)
            var names = typeof(VoxelWalker).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .SelectMany(m => m.GetParameters().Select(p => p.Name.ToLowerInvariant())).Distinct().ToList();
            Assert.DoesNotContain(names, p => p.Contains("zoom") || p.Contains("level") || p == "k" || p.Contains("camera"));
            Assert.Contains("tier", names);
            // the picture's tier is the presentation's, from both: never the walker's
            Assert.DoesNotContain(typeof(VoxelWalker).GetMembers().Select(m => m.Name), n => n.Contains("Picture") || n.Contains("Pace"));
            _out.WriteLine("k -> (n, drawn level): " + string.Join(" ", rows.Select(r => $"{r.k}:({r.n},{r.drawn})")));
        }
    }
}
