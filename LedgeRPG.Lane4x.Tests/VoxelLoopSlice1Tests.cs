using System;
using System.Collections.Generic;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3 (narrow 4X loop) — slice 1 of the loop rules (VoxelLoop.cs). Pure C#, the Editor closed.
    ///
    /// EVERYTHING UNDER TEST IS PROVISIONAL. Q-3, the owner's open question (how per-turn change scales with turn tier and simulated
    /// time; what the 4X entities are in canon) is OPEN. These tests are written so that they assert the MECHANISM and the
    /// safety contract, and deliberately do NOT assert any particular answer to Q-3: the scaling is injected, and one test
    /// exists purely to prove that swapping the injected rule changes the numbers (i.e. no shape is baked in).
    public class VoxelLoopSlice1Tests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static VoxelPlanet P => Shared.Value;

        /// The same start cell the existing round-34 time tests use, built the same way.
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);

        /// A real walk cell of the pilot planet's start board, reached the same way the existing round-34 tests reach one.
        private static VoxelCellId StartCell()
        {
            var w = new VoxelWalker(P, P.FromBoardCell(StartBoardCell), 0);
            return w.Position;
        }

        // -----------------------------------------------------------------------------------------------------------
        // 1. The mechanic sits on REAL map cells, and refuses anything that is not one.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void A_site_is_founded_only_on_a_real_walk_cell_and_a_hex_resolves_to_the_same_cell_an_order_would_reach()
        {
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);

            // a cell the planet does not have: refused, with a reason, no throw
            var nowhere = new VoxelCellId(0, VoxelView.Top, 3000, 3000, 3000);
            var bad = loop.Found(nowhere, out var none);
            Assert.False(bad.Ok);
            Assert.Null(none);
            Assert.Empty(loop.Sites);

            // a real walk cell: accepted, and it is the cell the loop records
            var start = StartCell();
            var ok = loop.Found(start, out var site);
            Assert.True(ok.Ok, ok.Note);
            Assert.NotNull(site);
            Assert.Equal(start, site.Cell);
            Assert.True(P.IsCell(site.Cell));
            Assert.Same(site, loop.SiteAt(start));

            // the same cell twice: refused, still one site
            Assert.False(loop.Found(start, out _).Ok);
            Assert.Single(loop.Sites);
        }

        [Fact]
        public void A_site_founded_on_a_coarse_hex_lands_exactly_where_VoxelPlanet_sends_an_order_to_that_hex()
        {
            var start = StartCell();
            // the level-2 hex over the start cell's column, resolved by the planet itself
            var hex = new VoxelCellId(2, start.View, start.Column >> 2, start.Row >> 2, start.Floor >> 2);
            var target = P.WalkTargetOf(hex);
            if (!target.HasValue) return; // the pilot has no walk cell under that hex: nothing to assert, not a failure

            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            var ok = loop.Found(hex, out var site);
            Assert.True(ok.Ok, ok.Note);
            // the loop and movement agree about where a hex IS — the loop never invents its own geography
            Assert.Equal(target.Value, site.Cell);
            Assert.Equal(hex, site.NamedCell);
        }

        [Fact]
        public void A_site_can_be_founded_where_a_unit_actually_stands_without_the_loop_touching_the_unit()
        {
            var w = new VoxelWalker(P, StartCell(), 0);
            string before = w.StateKey();

            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.FoundWhereStanding(w, out var site).Ok);
            Assert.Equal(w.Position, site.Cell);

            // movement, routes and the turn ledger are untouched by founding
            Assert.Equal(before, w.StateKey());
        }

        // -----------------------------------------------------------------------------------------------------------
        // 2. State changes over turns, and the turn's LENGTH comes from the ledger, never from this lane.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void Stock_grows_each_turn_and_the_loop_accrues_exactly_the_ledgers_seconds_for_the_tier_that_ended()
        {
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.Found(StartCell(), out var site).Ok);

            Assert.Equal(0, site.Stock);
            Assert.Equal(0, loop.AccruedSeconds);
            Assert.Equal(1, loop.Turn);

            loop.AdvanceTurn(0);
            long afterOne = site.Stock;
            Assert.True(afterOne > 0, "a turn must change something");
            Assert.Equal(VoxelLedger.TurnSeconds(0), loop.AccruedSeconds);
            Assert.Equal(2, loop.Turn);

            loop.AdvanceTurn(0);
            Assert.True(site.Stock > afterOne, "state must keep changing over turns");
            Assert.Equal(2 * VoxelLedger.TurnSeconds(0), loop.AccruedSeconds);
            Assert.Equal(3, loop.Turn);
            Assert.Equal(2, loop.TurnsAdvanced);
            Assert.Equal(site.Stock, loop.TotalProduced);
        }

        [Fact]
        public void The_loops_accrued_seconds_track_the_walkers_own_clock_turn_for_turn()
        {
            var w = new VoxelWalker(P, StartCell(), 0);
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.Found(w.Position, out _).Ok);

            // the walker remains the only clock: the loop is told the tier that ended and must land on the same total
            int[] tiers = { 0, 1, 2, 0, 3 };
            foreach (int next in tiers)
            {
                int ending = w.TurnTier;   // the tier of the turn that is about to end
                w.AdvanceTurn(next);       // the ONE place a turn ends — unchanged by this lane
                loop.AdvanceTurn(ending);
                Assert.Equal(w.SimulatedSeconds, loop.AccruedSeconds);
            }
            Assert.Equal(tiers.Length + 1, w.Turn);
            Assert.Equal(w.Turn, loop.Turn);
        }

        [Fact]
        public void A_tier_outside_the_ledgers_ceiling_is_refused_rather_than_silently_accrued()
        {
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.Throws<ArgumentOutOfRangeException>(() => loop.AdvanceTurn(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => loop.AdvanceTurn(VoxelLedger.MaxTier + 1));
            Assert.Equal(0, loop.AccruedSeconds);
            Assert.Equal(0, loop.TurnsAdvanced);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 3. Q-3 IS NOT DECIDED HERE: the scaling is injected, and the rules object is agnostic to the answer.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void The_per_turn_scaling_must_be_injected_because_it_is_an_open_design_question()
        {
            // no default scaling exists: a caller cannot get a loop without stating which answer to Q-3 it is using
            Assert.Throws<ArgumentNullException>(() => new VoxelLoop(P, null));
            Assert.Throws<ArgumentNullException>(() => new VoxelLoop(null, LoopYields.PerSimulatedSecond));
        }

        [Fact]
        public void Swapping_the_injected_rule_changes_the_numbers_so_no_scaling_shape_is_baked_into_the_rules()
        {
            var start = StartCell();

            // PLACEHOLDER A: production scales with the turn's simulated seconds -> a coarse turn produces far more
            var byTime = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(byTime.Found(start, out var a).Ok);
            byTime.AdvanceTurn(0);
            long timeTier0 = a.Stock;
            byTime.AdvanceTurn(3);
            long timeTier3 = a.Stock - timeTier0;

            // PLACEHOLDER B: a turn is a turn -> identical at every tier
            var byTurn = new VoxelLoop(P, LoopYields.PerTurnFlat);
            Assert.True(byTurn.Found(start, out var b).Ok);
            byTurn.AdvanceTurn(0);
            long flatTier0 = b.Stock;
            byTurn.AdvanceTurn(3);
            long flatTier3 = b.Stock - flatTier0;

            // the two injected answers disagree, and the rules object served both without change
            Assert.Equal(flatTier0, flatTier3);
            Assert.True(timeTier3 > timeTier0, "the time-scaled placeholder must make the tier load-bearing");
            Assert.Equal(VoxelLedger.TurnSeconds(3) / VoxelLedger.TurnSeconds(0), timeTier3 / timeTier0);
            Assert.NotEqual(timeTier3, flatTier3);

            // and both accrued the SAME simulated time: the clock is the ledger's, not the scaling rule's
            Assert.Equal(byTime.AccruedSeconds, byTurn.AccruedSeconds);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 4. ONE REAL DECISION: Invest xor Draw, once a turn, with a genuine trade-off (neither option dominates).
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void Invest_and_Draw_are_mutually_exclusive_in_a_turn_which_is_what_makes_it_a_choice()
        {
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.Found(StartCell(), out var site).Ok);
            loop.AdvanceTurn(2);                       // plenty of stock

            var drew = loop.Draw(site);
            Assert.True(drew.Ok, drew.Note);
            Assert.True(drew.Amount > 0);

            // the other half of the choice is now closed for this turn
            var invest = loop.Invest(site);
            Assert.False(invest.Ok);
            Assert.Contains("one action a turn", invest.Note);

            // and so is repeating the same one
            Assert.False(loop.Draw(site).Ok);

            // a new turn re-opens it
            loop.AdvanceTurn(2);
            Assert.True(loop.Invest(site).Ok);
            Assert.False(loop.Draw(site).Ok);
        }

        [Fact]
        public void Invest_spends_stock_now_and_raises_later_production_while_Draw_banks_it_instead()
        {
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.Found(StartCell(), out var site).Ok);
            loop.AdvanceTurn(2);

            int level = site.InvestLevel;
            long stock = site.Stock;
            long cost = loop.InvestCost(level);
            Assert.True(stock >= cost, "the provisional numbers must let a first invest happen");

            var inv = loop.Invest(site);
            Assert.True(inv.Ok, inv.Note);
            Assert.Equal(cost, inv.Amount);
            Assert.Equal(level + 1, site.InvestLevel);
            Assert.Equal(stock - cost, site.Stock);
            Assert.Equal(0, site.Banked);            // invest banks nothing

            // the next turn now produces more than the one before the invest did
            long beforeTurn = site.Stock;
            loop.AdvanceTurn(2);
            long producedAfter = site.Stock - beforeTurn;
            Assert.True(producedAfter > stock, "investing must raise later production");

            // Draw takes everything STANDING at the site — the invest's leftover as well as this turn's production,
            // not merely the last turn's yield.
            long standing = site.Stock;
            Assert.Equal(stock - cost + producedAfter, standing);
            var drew = loop.Draw(site);
            Assert.True(drew.Ok, drew.Note);
            Assert.Equal(standing, drew.Amount);
            Assert.Equal(0, site.Stock);             // draw takes everything standing
            Assert.Equal(standing, site.Banked);
            Assert.Equal(standing, loop.TotalBanked());
        }

        [Fact]
        public void Draw_is_refused_with_nothing_standing_and_Invest_is_refused_when_the_stock_is_short()
        {
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.Found(StartCell(), out var site).Ok);

            // before any turn has ended there is nothing to take and nothing to spend
            var drew = loop.Draw(site);
            Assert.False(drew.Ok);
            Assert.Contains("nothing to draw", drew.Note);

            var inv = loop.Invest(site);
            Assert.False(inv.Ok);
            Assert.Contains("needs", inv.Note);
            Assert.Equal(1, site.InvestLevel);

            // a refusal is not an action: the turn's choice is still open
            loop.AdvanceTurn(2);
            Assert.True(loop.Invest(site).Ok);
        }

        [Fact]
        public void Neither_option_dominates_drawing_wins_over_a_short_horizon_and_investing_wins_over_a_long_one()
        {
            // The trade-off is the point of the decision. Rather than pin provisional constants, this asserts the SHAPE:
            // there is a horizon at which patience pays and a shorter one at which it does not.
            // "patient" must SAVE until it can afford the invest: with the placeholder numbers a single turn's stock
            // does not cover the cost, so a strategy that draws every turn can never invest at all.
            long BankedAfter(int turns, bool patient)
            {
                var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
                loop.Found(StartCell(), out var site);
                bool invested = false;
                for (int t = 0; t < turns; t++)
                {
                    loop.AdvanceTurn(0);
                    if (patient && !invested)
                    {
                        if (loop.Invest(site).Ok) invested = true;
                        continue;   // invested, or still saving for it — either way bank nothing this turn
                    }
                    loop.Draw(site);
                }
                return loop.TotalBanked();
            }

            long shortGreedy = BankedAfter(3, false);
            long shortPatient = BankedAfter(3, true);
            Assert.True(shortGreedy > shortPatient,
                $"over 3 turns drawing should beat investing (greedy {shortGreedy}, patient {shortPatient})");

            long longGreedy = BankedAfter(30, false);
            long longPatient = BankedAfter(30, true);
            Assert.True(longPatient > longGreedy,
                $"over 30 turns investing should beat drawing (greedy {longGreedy}, patient {longPatient})");
        }

        // -----------------------------------------------------------------------------------------------------------
        // 5. The lane's hard safety contract: the loop must not break movement, routes or the turn ledger.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void No_loop_operation_changes_anything_the_walker_owns()
        {
            var w = new VoxelWalker(P, StartCell(), 0);
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.FoundWhereStanding(w, out var site).Ok);

            string before = w.StateKey();
            long clock = w.SimulatedSeconds;
            long budget = w.BudgetDm, spent = w.SpentDm;
            int turn = w.Turn, tier = w.TurnTier, steps = w.Steps;

            // run the whole loop vocabulary without touching the walker
            loop.AdvanceTurn(0);
            loop.AdvanceTurn(2);
            loop.Invest(site);
            loop.AdvanceTurn(2);
            loop.Draw(site);
            loop.Found(StartCell(), out _);

            Assert.Equal(before, w.StateKey());
            Assert.Equal(clock, w.SimulatedSeconds);
            Assert.Equal(budget, w.BudgetDm);
            Assert.Equal(spent, w.SpentDm);
            Assert.Equal(turn, w.Turn);
            Assert.Equal(tier, w.TurnTier);
            Assert.Equal(steps, w.Steps);
        }

        [Fact]
        public void A_unit_still_walks_and_still_ends_turns_exactly_as_it_did_with_a_loop_running_alongside()
        {
            // the same walk, once bare and once with a loop advanced beside it: identical movement
            string WalkRecord(VoxelLoop loop)
            {
                var w = new VoxelWalker(P, P.FromBoardCell(StartBoardCell), 0);
                if (loop != null) loop.Found(w.Position, out _);
                var sb = new StringBuilder();
                for (int t = 0; t < 4; t++)
                {
                    int ending = w.TurnTier;
                    var step = w.AdvanceTurn(0);
                    sb.Append(w.StateKey()).Append(" / ").Append(step.Note).Append('\n');
                    if (loop != null) loop.AdvanceTurn(ending);
                }
                return sb.ToString();
            }

            string bare = WalkRecord(null);
            string beside = WalkRecord(new VoxelLoop(P, LoopYields.PerSimulatedSecond));
            Assert.Equal(bare, beside);
        }

        [Fact]
        public void A_site_from_another_loop_is_refused_so_two_loops_can_never_cross_wires()
        {
            var one = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            var two = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(one.Found(StartCell(), out var site).Ok);
            one.AdvanceTurn(2);

            var bad = two.Draw(site);
            Assert.False(bad.Ok);
            Assert.Contains("not in this loop", bad.Note);
            Assert.True(site.Stock > 0, "the refusal must not have taken anything");
        }

        // -----------------------------------------------------------------------------------------------------------
        // 6. Replayability — the record a self-test would produce is deterministic (the self-test itself is a Unity run, not
        //    part of this suite, so only the rules half is exercised here).
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void The_same_turns_and_actions_produce_the_same_record_every_time()
        {
            string Play()
            {
                var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
                loop.Found(StartCell(), out var site);
                var sb = new StringBuilder();
                for (int t = 0; t < 8; t++)
                {
                    loop.AdvanceTurn(t % 3);
                    var act = (t % 2 == 0) ? loop.Invest(site) : loop.Draw(site);
                    sb.Append("turn ").Append(loop.Turn).Append(": ").Append(act).Append(" | ")
                      .Append(loop.StateKey()).Append('\n');
                }
                return sb.ToString();
            }

            string first = Play();
            Assert.Equal(first, Play());
            Assert.Contains("ok invest", first);
            Assert.Contains("ok draw", first);
            Assert.Contains("banked", first);
        }
    }
}
