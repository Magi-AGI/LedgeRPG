using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3 (narrow 4X loop), slice 2: the panel's words and launch switch (VoxelLoopPanel.cs), and the in-player self-test's
    /// script, recording and verdict (VoxelLoopSelfTestPlan.cs). Pure C#, the Editor closed.
    ///
    /// NONE OF THIS IS A UNITY RUN. The two files that use UnityEngine (VoxelLoopHud.cs, VoxelLoopSelfTest.cs) are not linked here and
    /// are not tested here: these tests cover what they were kept thin for.
    /// The names and numbers are provisional, and no test prefers one placeholder scaling to the other: that is Q-3, and it is open.
    public class VoxelLoopPanelAndPlanTests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static VoxelPlanet P => Shared.Value;

        /// The game's own start: the unit on its start cell, turn 1, tier 0.
        private static VoxelWalker Unit() => new VoxelWalker(P, P.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2)), 0);

        /// One end of turn as the demo makes it, and then the loop told of it: the tier it is told is the one the turn BEGAN at.
        private static void EndTurn(VoxelWalker unit, VoxelLoop loop, int cameraLevel)
        {
            int began = unit.TurnTier;
            unit.AdvanceTurn(VoxelLedger.TierAt(cameraLevel));
            loop.AdvanceTurn(began);
        }

        /// The first n cells walked to from the start, breadth first: real cells, the same ones every time.
        private static List<VoxelCellId> CellsFrom(VoxelCellId start, int n)
        {
            var found = new List<VoxelCellId> { start };
            for (int i = 0; i < found.Count && found.Count < n; i++)
                foreach (var link in P.LinksFrom(found[i]))
                    if (found.Count < n && !found.Contains(link.To)) found.Add(link.To);
            Assert.Equal(n, found.Count);
            return found;
        }

        private static string[] Words(VoxelLoop loop, VoxelWalker unit, string scaling = "PerSimulatedSecond")
        {
            var panel = new VoxelLoopPanel(scaling);
            Assert.True(panel.Refresh(loop, unit));
            Assert.Equal(string.Join("\n", panel.Lines), panel.Text);
            return panel.Lines.ToArray();
        }

        // -----------------------------------------------------------------------------------------------------------
        // 1. The panel's words, exactly.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void The_panel_says_exactly_this_before_any_site_and_through_the_first_turns()
        {
            var unit = Unit();
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.Equal(new[]
            {
                "4X LOOP (prototype)",
                "PROVISIONAL \u2014 not canon, Q-3 open",
                "Scaling: PerSimulatedSecond (a placeholder)",
                "Turn 1: none ended, 0 s simulated",
                "Unit's clock: 0 s, the same",
                "Sites 0: none founded yet",
            }, Words(loop, unit));

            Assert.True(loop.FoundWhereStanding(unit, out var one).Ok);
            Assert.True(loop.Found(LoopPlanRun.NextCell(P, unit.Position).Value, out var two).Ok);
            string second = two.Cell.ToString();
            Assert.Equal(new[]
            {
                "Sites 2: stock 0, banked 0, produced 0",
                "1. T[-3,-2]f239 (unit here): level 1, stock 0, banked 0",
                "   pending: nothing possible yet (Invest needs 12, nothing to Draw)",
                "2. " + second + ": level 1, stock 0, banked 0",
                "   pending: nothing possible yet (Invest needs 12, nothing to Draw)",
            }, Words(loop, unit).Skip(5));

            EndTurn(unit, loop, 0);
            EndTurn(unit, loop, 4);      // ended from x16: the next turn is tier 1
            Assert.True(loop.Draw(two).Ok);
            Assert.Equal(new[]
            {
                "Turn 3: 2 ended, 12 s simulated; the last was tier 0 (6 s)",
                "Unit's clock: 12 s, the same",
                "Sites 2: stock 12, banked 12, produced 24",
                "1. T[-3,-2]f239 (unit here): level 1, stock 12, banked 0",
                "   pending: Invest 12 or Draw 12",
                "2. " + second + ": level 1, stock 0, banked 12",
                "   pending: none, Draw taken this turn",
            }, Words(loop, unit).Skip(3));

            Assert.True(loop.Invest(one).Ok);
            EndTurn(unit, loop, 0);      // the tier-1 turn ends
            Assert.Equal(new[]
            {
                "Turn 4: 3 ended, 72 s simulated; the last was tier 1 (60 s)",
                "Unit's clock: 72 s, the same",
                "Sites 2: stock 180, banked 12, produced 204",
                "1. T[-3,-2]f239 (unit here): level 2, stock 120, banked 0",
                "   pending: Invest 24 or Draw 120",
                "2. " + second + ": level 1, stock 60, banked 12",
                "   pending: Invest 12 or Draw 60",
            }, Words(loop, unit).Skip(3));
        }

        [Fact]
        public void The_panel_says_it_is_not_canon_on_its_second_line_whatever_state_it_is_in()
        {
            void Marked(string[] lines)
            {
                Assert.Equal("4X LOOP (prototype)", lines[0]);
                Assert.Equal("PROVISIONAL \u2014 not canon, Q-3 open", lines[1]);
                Assert.Contains("placeholder", lines[2]);
            }

            var unit = Unit();
            Marked(Words(null, null));
            Marked(Words(null, unit));
            var loop = new VoxelLoop(P, LoopYields.PerTurnFlat);
            Marked(Words(loop, null));
            Marked(Words(loop, unit));
            foreach (var cell in CellsFrom(unit.Position, 9)) Assert.True(loop.Found(cell, out _).Ok);
            for (int i = 0; i < 5; i++) { EndTurn(unit, loop, 3 * i); Marked(Words(loop, unit)); }

            // a caller that does not say which placeholder it runs is shown up, not covered for
            Assert.Equal("Scaling: NOT NAMED (a placeholder)", Words(loop, unit, null)[2]);
            Assert.Equal("Scaling: NOT NAMED (a placeholder)", Words(loop, unit, "")[2]);
        }

        [Fact]
        public void Past_four_sites_the_panel_stops_listing_them_says_how_many_are_left_out_and_still_totals_them_all()
        {
            var unit = Unit();
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            var cells = CellsFrom(unit.Position, 6);
            for (int i = 0; i < 4; i++) Assert.True(loop.Found(cells[i], out _).Ok);
            EndTurn(unit, loop, 0);
            Assert.DoesNotContain(Words(loop, unit), l => l.Contains("not listed"));
            Assert.Equal(6 + 2 * 4, Words(loop, unit).Length);

            for (int i = 4; i < 6; i++) Assert.True(loop.Found(cells[i], out _).Ok);
            EndTurn(unit, loop, 0);
            var lines = Words(loop, unit);
            Assert.Equal("Sites 6: stock 60, banked 0, produced 60", lines[5]);
            Assert.Equal("and 2 more, not listed", lines[lines.Length - 1]);
            Assert.Equal(6 + 2 * VoxelLoopPanel.MaxSiteRows + 1, lines.Length);
        }

        [Fact]
        public void A_site_founded_by_a_coarse_hex_shows_the_walk_cell_it_stands_on_and_the_hex_it_was_named_by()
        {
            var unit = Unit();
            var at = unit.Position;
            var hex = new VoxelCellId(2, at.View, at.Column >> 2, at.Row >> 2, at.Floor >> 2);
            Assert.True(P.WalkTargetOf(hex).HasValue, "this test needs a level-2 hex that stands for a walk cell");
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            Assert.True(loop.Found(hex, out var site).Ok);
            Assert.StartsWith("1. " + site.Cell + ", founded as " + hex, Words(loop, null)[5]);
        }

        [Fact]
        public void The_panel_shows_at_once_when_the_loop_misses_a_turn_or_counts_one_twice()
        {
            var unit = Unit();
            var loop = new VoxelLoop(P, LoopYields.PerTurnFlat);
            EndTurn(unit, loop, 0);
            Assert.Equal("Unit's clock: 6 s, the same", Words(loop, unit)[4]);
            unit.AdvanceTurn(0);                       // a turn the loop was never told about
            Assert.Equal("Unit's clock: 12 s, 6 s APART", Words(loop, unit)[4]);
            loop.AdvanceTurn(0);
            Assert.Equal("Unit's clock: 12 s, the same", Words(loop, unit)[4]);
            loop.AdvanceTurn(0);                       // told twice for one turn
            Assert.Equal("Unit's clock: 12 s, 6 s APART", Words(loop, unit)[4]);
        }

        [Fact]
        public void The_words_are_the_same_under_every_culture()
        {
            string Play()
            {
                var unit = Unit();
                var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
                Assert.True(loop.FoundWhereStanding(unit, out var site).Ok);
                EndTurn(unit, loop, 24);               // from camera level 24: a tier-7 turn follows, 60,000,000 s long
                EndTurn(unit, loop, 24);
                Assert.True(loop.Invest(site).Ok);
                return string.Join("\n", Words(loop, unit)) + "\n" + VoxelLoopSelfTestPlan.SitesText(loop);
            }

            var was = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                string invariant = Play();
                Assert.Contains("60,000,006 s simulated", invariant);
                Assert.Contains("stock 59,999,994", invariant);
                int differ = 0;
                foreach (string name in new[] { "de-DE", "fr-FR", "hi-IN", "sv-SE", "fa-IR", "tr-TR" })
                {
                    CultureInfo.CurrentCulture = new CultureInfo(name);
                    if (60000006L.ToString("#,0") != "60,000,006") differ++;
                    Assert.Equal(invariant, Play());
                }
                Assert.True(differ >= 3, "the cultures must really write such a number differently, or this test shows nothing");
            }
            finally { CultureInfo.CurrentCulture = was; }
        }

        // -----------------------------------------------------------------------------------------------------------
        // 2. The panel beside the rules: it never goes stale, never claims what the rules would refuse, never changes a thing.
        // -----------------------------------------------------------------------------------------------------------

        /// One random event of a game, replayable on another loop.
        private static Action<VoxelLoop, VoxelWalker> RandomEvent(Random rng, IReadOnlyList<VoxelCellId> cells)
        {
            int pick = rng.Next(cells.Count), level = new[] { 0, 0, 0, 4, 7, 12 }[rng.Next(6)];
            switch (rng.Next(9))
            {
                case 0: return (l, u) => l.Found(cells[pick], out _);
                case 1: case 2: case 3: return (l, u) => EndTurn(u, l, level);
                case 4: case 5: return (l, u) => { if (l.Sites.Count > 0) l.Invest(l.Sites[pick % l.Sites.Count]); };
                case 6: return (l, u) => { if (l.Sites.Count > 0) l.Draw(l.Sites[pick % l.Sites.Count]); };
                case 7: long cost = new long[] { 0, 1, 2, 12, 500 }[rng.Next(5)]; return (l, u) => l.InvestCostUnit = cost;
                default: int cap = new[] { 1, 2, 3, 64 }[rng.Next(4)]; return (l, u) => l.MaxInvestLevel = cap;
            }
        }

        [Fact]
        public void A_panel_kept_through_a_whole_game_always_says_what_a_new_one_would_and_reading_changes_nothing()
        {
            var rng = new Random(20261216);
            var cells = CellsFrom(Unit().Position, 7);
            int rebuilt = 0, kept = 0;
            for (int game = 0; game < 60; game++)
            {
                var unit = Unit();
                var loop = new VoxelLoop(P, game % 2 == 0 ? LoopYields.PerSimulatedSecond : new LoopYieldRule(LoopYields.PerTurnFlat));
                var panel = new VoxelLoopPanel("PerTurnFlat");
                for (int i = 0; i < 40; i++)
                {
                    if (rng.Next(8) == 0) unit.Issue(cells[rng.Next(cells.Count)]); // the unit walks: "(unit here)" moves with it
                    else RandomEvent(rng, cells)(loop, unit);
                    string loopBefore = loop.StateKey(), unitBefore = unit.StateKey();
                    if (panel.Refresh(loop, unit)) rebuilt++; else kept++;
                    Assert.Equal(string.Join("\n", Words(loop, unit, "PerTurnFlat")), panel.Text);
                    Assert.Equal(loopBefore, loop.StateKey());
                    Assert.Equal(unitBefore, unit.StateKey());
                }
            }
            Assert.True(rebuilt > 500 && kept > 100, $"both outcomes must be tried often: rebuilt {rebuilt}, kept {kept}");
        }

        [Fact]
        public void An_unchanged_frame_rebuilds_nothing_and_allocates_nothing()
        {
            var unit = Unit();
            var loop = new VoxelLoop(P, LoopYields.PerSimulatedSecond);
            foreach (var cell in CellsFrom(unit.Position, 6)) Assert.True(loop.Found(cell, out _).Ok);
            EndTurn(unit, loop, 0);
            var panel = new VoxelLoopPanel("PerSimulatedSecond");
            Assert.True(panel.Refresh(loop, unit));
            for (int i = 0; i < 1000; i++) panel.Refresh(loop, unit);

            string text = panel.Text;
            bool any = false;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) any |= panel.Refresh(loop, unit);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.False(any);
            Assert.Equal(0, bytes);
            Assert.Equal(1, panel.Rebuilds);
            Assert.Same(text, panel.Text);

            EndTurn(unit, loop, 0);
            Assert.True(panel.Refresh(loop, unit));
            Assert.Equal(2, panel.Rebuilds);
        }

        [Fact]
        public void What_the_panel_says_is_pending_is_what_the_rules_would_take()
        {
            var cells = CellsFrom(Unit().Position, 3);
            var seen = new Dictionary<string, int> { ["both"] = 0, ["invest only"] = 0, ["draw only"] = 0, ["neither"] = 0, ["acted"] = 0 };
            for (int game = 0; game < 40; game++)
            {
                var rng = new Random(400 + game);
                var rule = game % 2 == 0 ? LoopYields.PerSimulatedSecond : new LoopYieldRule(LoopYields.PerTurnFlat);
                var events = new List<Action<VoxelLoop, VoxelWalker>>();
                VoxelLoop Replayed()
                {
                    var l = new VoxelLoop(P, rule); var u = Unit();
                    foreach (var e in events) e(l, u);
                    return l;
                }
                for (int i = 0; i < 25; i++)
                {
                    events.Add(RandomEvent(rng, cells));
                    var loop = Replayed();
                    for (int s = 0; s < loop.Sites.Count; s++)
                    {
                        VoxelLoopPanel.Open(loop, loop.Sites[s], out bool invest, out bool draw);
                        string words = VoxelLoopPanel.Pending(loop, loop.Sites[s]);
                        // the same game, replayed twice more: one tries Invest there, the other Draw
                        var a = Replayed(); var b = Replayed();
                        Assert.Equal(a.Invest(a.Sites[s]).Ok, invest);
                        Assert.Equal(b.Draw(b.Sites[s]).Ok, draw);

                        bool acted = loop.Sites[s].LastActionTurn == loop.Turn;
                        seen[acted ? "acted" : invest && draw ? "both" : invest ? "invest only" : draw ? "draw only" : "neither"]++;
                        Assert.Equal(invest && draw, words.Contains(" or Draw "));
                        Assert.Equal(acted, words.StartsWith("none, "));
                        Assert.Equal(!acted && !invest && !draw, words.StartsWith("nothing possible yet"));
                    }
                }
            }
            Assert.All(seen, kind => Assert.True(kind.Value >= 10, $"'{kind.Key}' was reached only {kind.Value} times"));
        }

        // -----------------------------------------------------------------------------------------------------------
        // 3. The launch switch: off by default, and it never picks a scaling.
        // -----------------------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("game.exe")]
        [InlineData("game.exe --cube-planet --scaled")]
        [InlineData("game.exe --cube-planet --lane3-loop-selftest --lane3-loop-selftest-out out.json")] // the self-test's own switch is not this one
        [InlineData("game.exe PerTurnFlat")]
        public void The_panel_is_off_unless_the_launch_asks_for_it(string launch)
        {
            Assert.False(VoxelLoopPanel.Asked(launch.Split(' '), out string scaling, out var rule, out string why));
            Assert.Null(scaling);
            Assert.Null(rule);
            Assert.Equal("", why);      // nothing was asked, so there is nothing to say
            Assert.False(VoxelLoopPanel.Asked(null, out _, out _, out _));
        }

        [Theory]
        [InlineData("game.exe --cube-planet --lane3-loop")]
        [InlineData("game.exe --lane3-loop --cube-planet --scaled")]
        [InlineData("game.exe --lane3-loop perturnflat")]
        [InlineData("game.exe --lane3-loop PerTurn")]
        public void Asked_for_without_an_exact_placeholder_name_it_stays_off_and_says_why_because_there_is_no_default(string launch)
        {
            Assert.False(VoxelLoopPanel.Asked(launch.Split(' '), out string scaling, out var rule, out string why));
            Assert.Null(scaling);
            Assert.Null(rule);          // and no loop can be built from that: VoxelLoop refuses a missing scaling
            Assert.Throws<ArgumentNullException>(() => new VoxelLoop(P, rule));
            Assert.Contains("PerSimulatedSecond", why);
            Assert.Contains("PerTurnFlat", why);
            Assert.Contains("no default", why);
        }

        [Fact]
        public void Asked_for_by_name_it_hands_back_that_placeholder_and_no_other()
        {
            foreach (var plan in VoxelLoopSelfTestPlan.Cases)
            {
                Assert.True(VoxelLoopPanel.Asked(new[] { "game.exe", "--cube-planet", VoxelLoopPanel.FlagArg, plan.Scaling }, out string scaling, out var rule, out string why), why);
                Assert.Equal(plan.Scaling, scaling);
                Assert.Equal(plan.Rule, rule);
            }
            Assert.Equal("--lane3-loop", VoxelLoopPanel.FlagArg);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 4. The self-test's script, played here exactly as the player's driver plays it, the Enter key aside.
        // -----------------------------------------------------------------------------------------------------------

        private static LoopPlanCase Case(string scaling) => VoxelLoopSelfTestPlan.Cases.Single(c => c.Scaling == scaling);

        private static LoopPlanRun Play(LoopPlanCase plan, VoxelWalker unit, VoxelPlanet body = null)
        {
            var run = new LoopPlanRun(plan, body ?? P, unit);
            Assert.Null(run.Problem);
            while (run.Next(out var input))
            {
                if (input.Kind != LoopInputKind.EndTurn) { Assert.NotNull(run.PlayAction()); continue; }
                int began = unit.TurnTier;
                unit.AdvanceTurn(VoxelLedger.TierAt(input.CameraLevel));
                Assert.NotNull(run.TurnEnded(began));
            }
            return run;
        }

        private static string Failed(LoopPlanCase plan, IReadOnlyList<LoopPlanRow> rows) =>
            string.Join("\n", VoxelLoopSelfTestPlan.Evaluate(plan, rows).Where(c => !c.pass).Select(c => c.name + " :: " + c.detail));

        [Theory]
        [InlineData("PerSimulatedSecond")]
        [InlineData("PerTurnFlat")]
        public void VoxelLoop_does_what_is_written_beside_every_input_of_the_script(string scaling)
        {
            var plan = Case(scaling);
            var run = Play(plan, Unit());
            Assert.Equal("", Failed(plan, run.Rows));
            Assert.Equal(6, VoxelLoopSelfTestPlan.Evaluate(plan, run.Rows).Count);

            // and once more without the verdict's help: the written outcomes against the rows, one by one
            Assert.Equal(plan.Expected.Select(e => e.Sites), run.Rows.Select(r => r.sites));
            Assert.Equal(plan.Expected.Select(e => e.Amount), run.Rows.Select(r => r.amount));
            Assert.Equal(plan.Expected.Select(e => e.Refusal == null), run.Rows.Select(r => r.taken));

            // nothing appears or vanishes: what was produced is banked, spent, or still standing
            long spent = run.Rows.Where(r => r.taken && r.input.StartsWith("invest")).Sum(r => r.amount);
            Assert.Equal(run.Loop.TotalProduced, run.Loop.TotalBanked() + spent + run.Loop.Sites.Sum(s => s.Stock));
        }

        [Fact]
        public void Both_placeholders_get_the_same_inputs_and_the_same_time_and_end_in_different_games()
        {
            Assert.Equal(new[] { "PerSimulatedSecond", "PerTurnFlat" }, VoxelLoopSelfTestPlan.Cases.Select(c => c.Scaling));
            var unit = Unit();
            var a = Play(VoxelLoopSelfTestPlan.Cases[0], unit);
            var b = Play(VoxelLoopSelfTestPlan.Cases[1], unit);      // one after the other beside one unit, as the player will
            Assert.Equal(0, unit.TurnTier);
            Assert.Equal("", Failed(VoxelLoopSelfTestPlan.Cases[1], b.Rows));
            Assert.Equal(a.Rows.Select(r => r.input), b.Rows.Select(r => r.input));
            Assert.Equal(a.Loop.AccruedSeconds, b.Loop.AccruedSeconds);
            Assert.NotEqual(a.Loop.TotalBanked(), b.Loop.TotalBanked());
            int eleventh = 10;                                       // the same Invest: affordable under one, too dear under the other
            Assert.True(a.Rows[eleventh].taken);
            Assert.False(b.Rows[eleventh].taken);
        }

        /// The scaled body as the game loads it: the astronomy data shipped in Resources, with its geography.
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

        [Fact]
        public void The_script_passes_on_the_scaled_body_too_which_is_the_one_the_game_is_played_on()
        {
            var body = ScaledAsPlayed();
            Assert.True(body.Procedural);
            var unit = new VoxelWalker(body, body.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2)), 0);
            var start = unit.Position;
            foreach (var plan in VoxelLoopSelfTestPlan.Cases)
            {
                var run = Play(plan, unit, body);
                Assert.Equal("", Failed(plan, run.Rows));
                Assert.Equal(start, run.Loop.Sites[0].Cell);
                Assert.Contains(body.LinksFrom(start), l => l.To == run.Loop.Sites[1].Cell);
            }
            Assert.Equal(start, unit.Position);
            Assert.Equal(1 + 2 * 5, unit.Turn);
            Assert.Equal(2 * 138, unit.SimulatedSeconds);
        }

        [Fact]
        public void The_queue_drains_in_order_looking_takes_nothing_and_the_wrong_kind_of_call_touches_nothing()
        {
            var plan = Case("PerTurnFlat");
            var unit = Unit();
            var run = new LoopPlanRun(plan, P, unit);
            for (int i = 0; i < plan.Script.Count; i++)
            {
                Assert.Equal(plan.Script.Count - i, run.Waiting);
                Assert.True(run.Next(out var first));
                Assert.True(run.Next(out var again));                // looking twice gives the same input: it is still queued
                Assert.Equal(plan.Script[i].ToString(), first.ToString());
                Assert.Equal(first.ToString(), again.ToString());
                Assert.Equal(plan.Script.Count - i, run.Waiting);

                string before = run.Loop.StateKey();
                bool turn = first.Kind == LoopInputKind.EndTurn;
                Assert.Null(turn ? run.PlayAction() : run.TurnEnded(0)); // not what is next: refused, not skipped past
                Assert.Equal(before, run.Loop.StateKey());
                Assert.Equal(i, run.Rows.Count);

                LoopPlanRow row;
                if (turn) { int began = unit.TurnTier; unit.AdvanceTurn(VoxelLedger.TierAt(first.CameraLevel)); row = run.TurnEnded(began); }
                else row = run.PlayAction();
                Assert.Equal(first.ToString(), row.input);
                Assert.Equal(i + 1, row.step);
            }
            Assert.Equal(0, run.Waiting);
        }

        private static LoopPlanCase Custom(params LoopInput[] script) =>
            new LoopPlanCase("PerSimulatedSecond", LoopYields.PerSimulatedSecond, 12, script, script.Select(_ => LoopExpected.Taken(0, "")).ToArray());

        [Fact]
        public void An_empty_queue_does_nothing_at_all()
        {
            var unit = Unit();
            var run = new LoopPlanRun(Custom(), P, unit);
            string loop = run.Loop.StateKey(), walker = unit.StateKey();
            for (int i = 0; i < 3; i++)
            {
                Assert.False(run.Next(out _));
                Assert.Null(run.PlayAction());
                Assert.Null(run.TurnEnded(0));                       // above all: no turn is counted that nobody queued
            }
            Assert.Equal(loop, run.Loop.StateKey());
            Assert.Equal(walker, unit.StateKey());
            Assert.Empty(run.Rows);
            Assert.Equal(0, run.Waiting);
            // and nothing played is not a pass
            Assert.DoesNotContain(VoxelLoopSelfTestPlan.Evaluate(Case("PerTurnFlat"), run.Rows), c => c.pass);
        }

        [Fact]
        public void A_refused_Invest_is_recorded_with_its_reason_and_what_is_queued_behind_it_still_plays()
        {
            var unit = Unit();
            var run = Play(Custom(LoopInput.Invest(1), LoopInput.EndTurn(0), LoopInput.Invest(1), LoopInput.Draw(1), LoopInput.Invest(7)), unit);
            Assert.Equal(5, run.Rows.Count);

            Assert.False(run.Rows[0].taken);
            Assert.Equal("invest at site 1", run.Rows[0].input);
            Assert.Equal("needs 12, has 0", run.Rows[0].note);
            Assert.Equal("1/0/0 1/0/0", run.Rows[0].sites);

            Assert.False(run.Rows[2].taken);
            Assert.Equal("needs 12, has 6", run.Rows[2].note);
            Assert.True(run.Rows[3].taken);                          // the refusal before it used nothing up
            Assert.Equal(6, run.Rows[3].amount);

            Assert.False(run.Rows[4].taken);                         // a site that does not exist is refused too, not thrown on
            Assert.Equal("no site", run.Rows[4].note);
        }

        [Fact]
        public void One_action_a_site_a_turn_however_many_are_queued_and_each_site_has_its_own()
        {
            var unit = Unit();
            var run = Play(Custom(LoopInput.EndTurn(0), LoopInput.EndTurn(0),
                                  LoopInput.Draw(1), LoopInput.Draw(1), LoopInput.Invest(1), LoopInput.Invest(2), LoopInput.Draw(2),
                                  LoopInput.EndTurn(0), LoopInput.Draw(1)), unit);
            Assert.Equal(new[] { true, true, true, false, false, true, false, true, true }, run.Rows.Select(r => r.taken));
            foreach (var r in run.Rows.Where(r => !r.taken)) Assert.Contains("one action a turn", r.note);
            foreach (var one in run.Rows.Where(r => r.site > 0 && r.taken).GroupBy(r => (r.turn, r.site))) Assert.Single(one);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 5. The verdict itself: it fails what it should. A check that cannot fail proves nothing.
        // -----------------------------------------------------------------------------------------------------------

        private static List<LoopPlanRow> Copy(IEnumerable<LoopPlanRow> rows) => rows.Select(r => new LoopPlanRow
        {
            step = r.step, input = r.input, turn = r.turn, site = r.site, endedTier = r.endedTier, taken = r.taken, amount = r.amount, note = r.note,
            sites = r.sites, loopSeconds = r.loopSeconds, unitSeconds = r.unitSeconds, changedUnit = r.changedUnit,
        }).ToList();

        [Fact]
        public void The_verdict_fails_every_kind_of_tampered_record_on_the_check_that_is_about_it()
        {
            var tampers = new (string what, Action<List<LoopPlanRow>> edit, string check)[]
            {
                ("a row dropped", r => r.RemoveAt(4), "played once, in the order"),
                ("the last row dropped", r => r.RemoveAt(r.Count - 1), "played once, in the order"),
                ("a row repeated", r => r.Insert(3, r[2]), "played once, in the order"),
                ("two rows swapped", r => { var x = r[1]; r[1] = r[2]; r[2] = x; }, "played once, in the order"),
                ("an amount off by one", r => r[6].amount++, "did what the script says"),
                ("a site's stock altered", r => r[8].sites = r[8].sites.Replace("/", "/1"), "did what the script says"),
                ("a refusal written up as taken", r => r[1].taken = true, "did what the script says"),
                ("a refusal's reason lost", r => r[1].note = "", "in the record with its reason"),
                ("a refusal's reason changed", r => r[5].note = "needs 12, has 0", "in the record with its reason"),
                ("a second action in one turn let through", r => r[5].taken = true, "one action a site a turn"),
                ("a turn charged at another tier", r => r[9].endedTier = 0, "counted once, at the tier it began at"),
                ("the loop's clock behind", r => r[12].loopSeconds -= 6, "counted once, at the tier it began at"),
                ("the unit's clock ahead", r => r[2].unitSeconds += 6, "counted once, at the tier it began at"),
                ("an action that moved the unit", r => r[8].changedUnit = true, "no action changed the unit"),
            };
            foreach (var plan in VoxelLoopSelfTestPlan.Cases)
            {
                var good = Play(plan, Unit()).Rows;
                Assert.Equal("", Failed(plan, Copy(good)));
                foreach (var t in tampers)
                {
                    var rows = Copy(good);
                    t.edit(rows);
                    Assert.True(Failed(plan, rows).Contains(t.check), $"{plan.Scaling}, {t.what}: expected the check '... {t.check} ...' to fail; failed: [{Failed(plan, rows)}]");
                }
            }
        }

        [Fact]
        public void The_script_catches_the_ways_a_turn_end_could_be_wired_up_wrongly()
        {
            // `end` ends the unit's turn and tells the loop, as the line in the demo will have to; each of these gets it wrong
            List<LoopPlanRow> Wired(LoopPlanCase plan, Action<LoopPlanRun, VoxelWalker, int> end)
            {
                var unit = Unit();
                var run = new LoopPlanRun(plan, P, unit);
                while (run.Next(out var input))
                    if (input.Kind == LoopInputKind.EndTurn) end(run, unit, VoxelLedger.TierAt(input.CameraLevel)); else run.PlayAction();
                return run.Rows.ToList();
            }

            foreach (var plan in VoxelLoopSelfTestPlan.Cases)
            {
                Assert.Equal("", Failed(plan, Wired(plan, (run, unit, next) => { int began = unit.TurnTier; unit.AdvanceTurn(next); run.TurnEnded(began); })));

                // the tier read AFTER the turn ended is the new turn's: the easiest mistake to make there
                Assert.Contains("the turn that ended began at tier", Failed(plan, Wired(plan, (run, unit, next) => { unit.AdvanceTurn(next); run.TurnEnded(unit.TurnTier); })));
                // the loop told twice for one turn
                Assert.Contains("s have passed", Failed(plan, Wired(plan, (run, unit, next) => { int began = unit.TurnTier; unit.AdvanceTurn(next); run.TurnEnded(began); run.Loop.AdvanceTurn(began); })));
                // one key press ending two turns
                Assert.Contains("s have passed", Failed(plan, Wired(plan, (run, unit, next) => { int began = unit.TurnTier; unit.AdvanceTurn(next); unit.AdvanceTurn(next); run.TurnEnded(began); })));
                // the loop told, the unit's turn never ended
                Assert.Contains("s have passed", Failed(plan, Wired(plan, (run, unit, next) => run.TurnEnded(unit.TurnTier))));
            }
        }

        [Fact]
        public void A_run_started_in_a_coarse_turn_fails_instead_of_passing_on_the_wrong_numbers()
        {
            foreach (var plan in VoxelLoopSelfTestPlan.Cases)
            {
                var unit = Unit();
                unit.AdvanceTurn(1);
                Assert.Contains("began at tier 0, the loop was told tier 1", Failed(plan, Play(plan, unit).Rows));
            }
        }

        [Fact]
        public void A_unit_with_an_order_walks_the_same_way_with_the_script_played_beside_it()
        {
            string Walked(bool withScript)
            {
                var unit = Unit();
                var far = CellsFrom(unit.Position, 40).Last();
                Assert.True(unit.Issue(far).Accepted);
                var record = new List<string> { unit.StateKey() };
                var run = new LoopPlanRun(VoxelLoopSelfTestPlan.BySimulatedSecond, P, unit);
                foreach (var input in VoxelLoopSelfTestPlan.Script)
                {
                    if (input.Kind != LoopInputKind.EndTurn) { if (withScript) Assert.False(run.PlayAction().changedUnit); continue; }
                    int began = unit.TurnTier;
                    unit.AdvanceTurn(VoxelLedger.TierAt(input.CameraLevel));
                    if (withScript) run.TurnEnded(began);
                    record.Add(unit.StateKey());
                }
                return string.Join("\n", record);
            }
            Assert.Equal(Walked(false), Walked(true));
        }
    }
}
