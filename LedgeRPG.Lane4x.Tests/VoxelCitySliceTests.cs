using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;

namespace LedgeRPG.BrickChunks.Tests
{
    /// LANE 3 (narrow 4X loop), the FIRST-CITY slice: the city rules added to VoxelLoop, the one place a city's yield is worked out
    /// (VoxelCity.cs) and the city HUD's words (VoxelCityPanel.cs). Pure C#, the Editor closed.
    ///
    /// FOR A PLAYTEST, NOT CANON: the tests hold the mechanism - a settler founds a city on land, the city gathers what its injected
    /// source says times the injected scaling, Grow or Settler once a turn, spacing - and that the yield source is ONE seam a later
    /// source (production sites) can replace. They pin the terrain source's numbers on the scaled body only to catch a silent change.
    public class VoxelCitySliceTests
    {
        private static readonly Lazy<VoxelPlanet> Pilot = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static readonly Lazy<VoxelPlanet> Body = new Lazy<VoxelPlanet>(ScaledAsPlayed);
        private static VoxelPlanet P => Pilot.Value;
        private static VoxelPlanet B => Body.Value;
        private static readonly WalkCell StartBoardCell = new WalkCell(new BrickChunk(1, 0), 2);
        private const int L = CityYields.TerrainLevel;
        private static readonly CityYieldSource Terrain = CityYields.TerrainRing(L);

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

        private static VoxelWalker StartUnit(VoxelPlanet p) => new VoxelWalker(p, p.FromBoardCell(StartBoardCell), 0);

        /// The level-L hex of the planet at a Top view column, as a pointer at the test's zoom picks it (the self-test's CellOf).
        private static VoxelCellId? CellOf(VoxelPlanet p, CityHex h)
        {
            double s = VoxelPlanet.CubeEdge(h.Level);
            h.Centre(out double x, out double z);
            double ground = p.GroundOver(h.Level, x, z);
            if (double.IsNaN(ground)) return null;
            var cell = p.NearestCellAt(h.Level, x, ground, z, 4 * s);
            return cell.HasValue && CityHex.Of(cell.Value, h.Level) == h ? cell : null;
        }

        /// The self-test's rule for its first target (VoxelLoopSelfTestCity.FindLandfall), so the .NET record and the player's run can
        /// be compared: the nearest land hex to the unit's own floor point within 4,000 km on which the source lets a city stand.
        internal static VoxelCellId? Landfall(VoxelPlanet p, VoxelWalker unit, CityYieldSource source)
        {
            double s = VoxelPlanet.CubeEdge(L);
            var home = CityHex.Of(unit.Position, L);
            VoxelPlanet.FloorPoint(unit.Position, out double hx, out double _, out double hz);
            int n = (int)Math.Ceiling(4000e3 / (2 * s)) + 2;
            var found = new List<(double d, CityHex h)>();
            for (int dc = -n; dc <= n; dc++)
                for (int dr = -n; dr <= n; dr++)
                {
                    var h = new CityHex(L, home.Column + dc, home.Row + dr);
                    h.Centre(out double x, out double z);
                    double d = Math.Sqrt((x - hx) * (x - hx) + (z - hz) * (z - hz));
                    if (d <= 4000e3 && !CityYields.Water(CityYields.BiomeOf(p, h, true))) found.Add((d, h));
                }
            foreach (var f in found.OrderBy(f => f.d).ThenBy(f => f.h.Column).ThenBy(f => f.h.Row))
            {
                var cell = CellOf(p, f.h);
                if (cell.HasValue && source(p, cell.Value).Ok) return cell;
            }
            return null;
        }

        /// The self-test's rule for its second target (FindSecondSite): the best hex 3 to 6 steps from the first city that the loop's
        /// own check accepts; the most it gathers, then the fewest steps, then column, then row.
        internal static VoxelCellId? SecondSite(VoxelPlanet p, VoxelLoop loop, CityHex first, CityYieldSource source)
        {
            var best = new List<(long y, int steps, CityHex h, VoxelCellId cell)>();
            for (int dc = -8; dc <= 8; dc++)
                for (int dr = -8; dr <= 8; dr++)
                {
                    var h = new CityHex(first.Level, first.Column + dc, first.Row + dr);
                    int steps = h.StepsTo(first);
                    if (steps < 3 || steps > 6 || CityYields.Water(CityYields.BiomeOf(p, h, true))) continue;
                    var cell = CellOf(p, h);
                    if (!cell.HasValue) continue;
                    var check = loop.CityCheck(cell.Value, source, out var y);
                    if (check.Ok && y != null && y.Hex == h) best.Add((y.PerTurn, steps, h, cell.Value));
                }
            if (best.Count == 0) return null;
            return best.OrderByDescending(b => b.y).ThenBy(b => b.steps).ThenBy(b => b.h.Column).ThenBy(b => b.h.Row).First().cell;
        }

        // -----------------------------------------------------------------------------------------------------------
        // 1. The hex grid cities are spaced on: the drawn grid's own adjacency.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void Every_neighbour_of_a_hex_is_one_step_away_on_both_row_parities_and_negative_rows_and_steps_are_symmetric()
        {
            foreach (var (c, r) in new[] { (7, 3), (7, 4), (-3, -8), (-3, -7), (0, -1), (-1, -1), (12, -9) })
            {
                var h = new CityHex(L, c, r);
                var ring = h.Ring();
                Assert.Equal(6, ring.Length);
                Assert.Equal(6, ring.Distinct().Count());
                foreach (var n in ring) { Assert.Equal(1, h.StepsTo(n)); Assert.Equal(1, n.StepsTo(h)); }
                Assert.Equal(0, h.StepsTo(h));
            }
            var a = new CityHex(L, 7, 3);
            Assert.Equal(4, a.StepsTo(new CityHex(L, 10, 5)));
            Assert.Equal(new CityHex(L, 10, 5).StepsTo(a), a.StepsTo(new CityHex(L, 10, 5)));
            Assert.Throws<ArgumentException>(() => a.StepsTo(new CityHex(L + 1, 7, 3)));
        }

        [Fact]
        public void A_cell_maps_to_the_hex_whose_footprint_holds_it_and_a_hex_cell_maps_to_itself()
        {
            var cell = CellOf(B, new CityHex(L, 7, 3));
            Assert.True(cell.HasValue);
            Assert.Equal(new CityHex(L, 7, 3), CityHex.Of(cell.Value, L));
            var start = StartUnit(B).Position;
            Assert.Equal(new CityHex(L, -1, -1), CityHex.Of(start, L)); // the pole's hex: its column holds the start's floor point (-5, -3) m
        }

        // -----------------------------------------------------------------------------------------------------------
        // 2. The terrain source: what the drawn ground round a hex gives, refusals on water, and its table.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void The_start_is_open_sea_so_no_city_stands_there()
        {
            var y = Terrain(B, StartUnit(B).Position);
            Assert.False(y.Ok);
            Assert.Equal("on water (ocean): a city stands on land", y.Refusal);
            Assert.Equal(0, y.PerTurn);
            Assert.Empty(y.Parts);
            Assert.Equal("ocean", y.Here);
        }

        [Fact]
        public void The_first_landfall_gathers_from_its_own_hex_and_the_six_round_it_as_the_table_says()
        {
            var cell = Landfall(B, StartUnit(B), Terrain);
            Assert.True(cell.HasValue);
            var y = Terrain(B, cell.Value);
            Assert.True(y.Ok);
            Assert.Equal(new CityHex(L, 7, 3), y.Hex);
            Assert.Equal("dry", y.Here);
            Assert.Equal("3 dry x1, 3 ocean x1, 1 rock x1", y.Breakdown());
            Assert.Equal(7, y.PerTurn);
            Assert.Equal(7, y.Parts.Sum(p => p.Count));
            Assert.Equal("terrain: the city's hex and the 6 round it, 262 km hexes", y.Source);
        }

        [Fact]
        public void A_grass_continent_two_turns_out_gathers_three_times_the_landfall_so_where_to_settle_is_a_real_choice()
        {
            // the source reads only the plan point of a cell's floor (and that it is on the northern face): a Top view hex id at that
            // column stands for it, whichever view's cells a unit would walk there on
            var y = Terrain(B, new VoxelCellId(L, VoxelView.Top, -4, -38, 1));
            Assert.True(y.Ok);
            Assert.Equal("7 grass x3", y.Breakdown());
            Assert.Equal(21, y.PerTurn);
        }

        [Fact]
        public void The_table_is_the_sources_own_copy_settable_per_source_and_checked()
        {
            var cell = Landfall(B, StartUnit(B), Terrain).Value;
            var table = CityYields.TerrainPerBiome();
            table[PlanetGeography.Biome.Dry] = 5;
            var rich = CityYields.TerrainRing(L, table);
            table[PlanetGeography.Biome.Dry] = 100; // changing the caller's array afterwards changes nothing
            Assert.Equal(3 * 5 + 3 + 1, rich(B, cell).PerTurn);
            Assert.Equal(7, Terrain(B, cell).PerTurn);
            Assert.Throws<ArgumentException>(() => CityYields.TerrainRing(L, new long[] { 1, 2, 3 }));
            Assert.Throws<ArgumentException>(() => CityYields.TerrainRing(L, new long[] { 1, 2, 1, 3, 2, -1, 1, 0 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => CityYields.TerrainRing(-1));
        }

        [Fact]
        public void A_body_without_geography_and_the_southern_face_give_no_city()
        {
            var y = Terrain(P, StartUnit(P).Position);
            Assert.False(y.Ok);
            Assert.Equal("no terrain to gather from: this body has no geography", y.Refusal);
            Assert.Equal(PlanetGeography.Biome.Ocean, CityYields.BiomeOf(B, new CityHex(L, 7, 3), false));
        }

        // -----------------------------------------------------------------------------------------------------------
        // 3. The loop's city rules.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void A_settler_founds_a_city_on_land_only_and_the_city_gathers_its_yield_times_the_scaling()
        {
            var unit = StartUnit(B);
            var loop = new VoxelLoop(B, LoopYields.PerTurnFlat, 1);
            Assert.Equal(1, loop.Settlers);

            var atSea = loop.FoundCity(unit.Position, Terrain, out var none);
            Assert.False(atSea.Ok);
            Assert.Null(none);
            Assert.Equal("on water (ocean): a city stands on land", atSea.Note);
            Assert.Equal(1, loop.Settlers);

            var land = Landfall(B, unit, Terrain).Value;
            var ok = loop.FoundCity(land, Terrain, out var city);
            Assert.True(ok.Ok, ok.Note);
            Assert.Equal("City 1 founded on L17 [7,3], gathering 7 a turn", ok.Note);
            Assert.True(city.IsCity);
            Assert.Equal(1, city.CityNumber);
            Assert.Equal(land, city.NamedCell);
            Assert.Equal(B.WalkTargetOf(land), city.Cell);
            Assert.Equal(7, city.YieldPerTurn);
            Assert.Equal(0, loop.Settlers);
            Assert.Equal(1, loop.CitiesFounded);

            Assert.Equal(7, loop.AdvanceTurn(6));
            Assert.Equal(7, city.Stock);

            var timed = new VoxelLoop(B, LoopYields.PerSimulatedSecond, 1);
            Assert.True(timed.FoundCity(land, Terrain, out var c2).Ok);
            Assert.Equal(VoxelLedger.TurnSeconds(6) * 7, timed.AdvanceTurn(6)); // the scaling stays injected: Q-3 is open
            Assert.Equal(6_000_000L * 7, c2.Stock);
        }

        [Fact]
        public void Without_a_settler_no_city_is_founded_and_the_preview_still_says_what_the_spot_is_worth()
        {
            var unit = StartUnit(B);
            var loop = new VoxelLoop(B, LoopYields.PerTurnFlat); // slice 1's constructor: no settler
            var land = Landfall(B, unit, Terrain).Value;
            var check = loop.CityCheck(land, Terrain, out var y);
            Assert.False(check.Ok);
            Assert.Equal("no settler: a city makes one for 30 stock", check.Note);
            Assert.NotNull(y);
            Assert.Equal(7, y.PerTurn);
            Assert.False(loop.FoundCity(land, Terrain, out _).Ok);
            Assert.Empty(loop.Sites);
            Assert.Throws<ArgumentNullException>(() => loop.CityCheck(land, null, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VoxelLoop(B, LoopYields.PerTurnFlat, -1));
        }

        [Fact]
        public void Grow_or_Settler_once_a_turn_and_a_settler_costs_its_stock_and_joins_the_unit()
        {
            var unit = StartUnit(B);
            var loop = new VoxelLoop(B, LoopYields.PerTurnFlat, 1);
            Assert.True(loop.FoundCity(Landfall(B, unit, Terrain).Value, Terrain, out var city).Ok);

            var poor = loop.MakeSettler(city);
            Assert.False(poor.Ok);
            Assert.Equal("needs 30, has 0", poor.Note);
            loop.AdvanceTurn(6); loop.AdvanceTurn(6);                      // 14
            Assert.True(loop.Invest(city).Ok);                              // Grow: size 2, 14 - 12 = 2
            var second = loop.MakeSettler(city);
            Assert.False(second.Ok);
            Assert.Equal("one action a turn: already invest this turn", second.Note);
            Assert.Equal(2, city.Stock);
            loop.AdvanceTurn(6); loop.AdvanceTurn(6);                      // + 14 + 14 = 30
            Assert.Equal(30, city.Stock);
            var made = loop.MakeSettler(city);
            Assert.True(made.Ok, made.Note);
            Assert.Equal(30, made.Amount);
            Assert.Equal("a settler joins the unit", made.Note);
            Assert.Equal(0, city.Stock);
            Assert.Equal(1, loop.Settlers);
            Assert.Equal(1, city.SettlerCount);
            Assert.False(loop.MakeSettler(city).Ok);                       // once a turn
            Assert.Equal(LoopAction.Settler, city.LastAction);
        }

        [Fact]
        public void Cities_stand_at_least_the_spacing_apart_and_standing_in_a_city_reads_too_close()
        {
            var unit = StartUnit(B);
            var loop = new VoxelLoop(B, LoopYields.PerTurnFlat, 3);
            var land = Landfall(B, unit, Terrain).Value;
            Assert.True(loop.FoundCity(land, Terrain, out var c1).Ok);
            var here = loop.CityCheck(land, Terrain, out _);
            Assert.Equal("too close to City 1: 0 hexes apart, at least 3", here.Note);
            var near = CellOf(B, new CityHex(L, 7, 4)).Value;  // a neighbour, dry land
            Assert.Equal("too close to City 1: 1 hex apart, at least 3", loop.CityCheck(near, Terrain, out _).Note);
            var two = CellOf(B, new CityHex(L, 6, 5)).Value;   // two steps
            Assert.Equal("too close to City 1: 2 hexes apart, at least 3", loop.CityCheck(two, Terrain, out _).Note);
            var site = SecondSite(B, loop, c1.Yield.Hex, Terrain);
            Assert.True(site.HasValue);
            Assert.True(loop.FoundCity(site.Value, Terrain, out var c2).Ok);
            Assert.True(c2.Yield.Hex.StepsTo(c1.Yield.Hex) >= 3);
            Assert.Equal(2, c2.CityNumber);
        }

        [Fact]
        public void Slice_one_sites_still_gather_once_the_scaling_and_slice_one_state_keys_are_unchanged()
        {
            var p = P;
            var start = p.FromBoardCell(StartBoardCell);
            var loop = new VoxelLoop(p, LoopYields.PerTurnFlat);
            Assert.True(loop.Found(start, out var site).Ok);
            Assert.False(site.IsCity);
            Assert.Equal(1, site.YieldPerTurn);
            Assert.Equal(1, loop.AdvanceTurn(3));
            Assert.DoesNotContain("settlers", loop.StateKey());
            Assert.DoesNotContain(" city ", loop.StateKey());
            var notCity = loop.MakeSettler(site);
            Assert.False(notCity.Ok);
            Assert.Equal("only a city makes settlers", notCity.Note);
        }

        [Fact]
        public void Gathers_is_exactly_what_a_turn_adds_for_both_placeholders_at_every_tier_the_game_ends_turns_at()
        {
            var land = Landfall(B, StartUnit(B), Terrain).Value;
            foreach (var rule in new LoopYieldRule[] { LoopYields.PerTurnFlat, LoopYields.PerSimulatedSecond })
                for (int tier = 0; tier <= VoxelLedger.TierAt(VoxelPlanetDemoCap); tier++)
                {
                    var loop = new VoxelLoop(B, rule, 1);
                    Assert.True(loop.FoundCity(land, Terrain, out var city).Ok);
                    long want = loop.Gathers(city.YieldPerTurn, city.InvestLevel, tier);
                    Assert.Equal(want, loop.AdvanceTurn(tier));
                    Assert.Equal(want, city.Stock);
                }
        }
        private const int VoxelPlanetDemoCap = 24; // the scaled body's order cap (VoxelPlanetDemo.ScaledMaxOrderLevel; the demo is a Unity file)

        [Fact]
        public void A_different_source_changes_what_a_city_gathers_and_nothing_else_has_to_change()
        {
            // a stand-in for a later playtest's production sites: one quarry worth 5 within reach of anywhere, no terrain read at all
            CityYieldSource quarry = (planet, at) =>
                new CityYield(CityHex.Of(at, 3), "anywhere", "production sites (a test stand-in)", new[] { new CityYieldPart("quarry", 1, 5) }, null);
            var p = P;
            var start = p.FromBoardCell(StartBoardCell);
            var loop = new VoxelLoop(p, LoopYields.PerTurnFlat, 1);
            var ok = loop.FoundCity(start, quarry, out var city);
            Assert.True(ok.Ok, ok.Note);
            Assert.Equal(5, loop.AdvanceTurn(0));
            Assert.Equal("1 quarry x5", city.Yield.Breakdown());
            Assert.Equal("production sites (a test stand-in)", city.Yield.Source);
            var words = VoxelCityPanel.CityLine(loop, city, 0);
            Assert.Equal("City 1 (anywhere) \u00b7 size 1 \u00b7 +5 this turn \u00b7 stock 5", words);
        }

        // -----------------------------------------------------------------------------------------------------------
        // 4. The HUD's words.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void Durations_read_in_a_few_characters()
        {
            Assert.Equal("6 s", VoxelCityPanel.Duration(6));
            Assert.Equal("1 min", VoxelCityPanel.Duration(60));
            Assert.Equal("10 min", VoxelCityPanel.Duration(600));
            Assert.Equal("1.7 h", VoxelCityPanel.Duration(6000));
            Assert.Equal("16.7 h", VoxelCityPanel.Duration(60000));
            Assert.Equal("6.9 days", VoxelCityPanel.Duration(600000));
            Assert.Equal("69 days", VoxelCityPanel.Duration(6000000));
            Assert.Equal("1.9 years", VoxelCityPanel.Duration(60000000));
            Assert.Equal("19 years", VoxelCityPanel.Duration(600000000));
        }

        [Fact]
        public void The_bar_and_buttons_say_what_the_loop_would_do_and_why_not()
        {
            var unit = StartUnit(B);
            var loop = new VoxelLoop(B, LoopYields.PerTurnFlat, 1);
            Assert.Equal("SETTLER \u2014 selected: click the ground to move it", VoxelCityPanel.UnitLine(loop, false));
            Assert.Equal("SETTLER \u2014 selected: click the ground to move it (walking)", VoxelCityPanel.UnitLine(loop, true));

            var sea = loop.CityCheck(unit.Position, Terrain, out var seaY);
            Assert.Equal("Here (ocean, L17 [-1,-1]): no city \u2014 on water (ocean): a city stands on land", VoxelCityPanel.Preview("Here", sea, seaY, 0));
            VoxelCityPanel.FoundButton(sea, false, out bool open, out string why);
            Assert.False(open);
            Assert.Equal("on water (ocean): a city stands on land", why);

            var land = Landfall(B, unit, Terrain).Value;
            var good = loop.CityCheck(land, Terrain, out var y);
            Assert.Equal("Pointer (dry, L17 [7,3]): a city gathers +7 a turn: 3 dry x1, 3 ocean x1, 1 rock x1", VoxelCityPanel.Preview("Pointer", good, y, 7));
            Assert.Equal("Pointer (dry, L17 [7,3]): a city gathers +7 a turn (+42,000,000 this turn's end, by the scaling): 3 dry x1, 3 ocean x1, 1 rock x1",
                         VoxelCityPanel.Preview("Pointer", good, y, 42_000_000));
            VoxelCityPanel.FoundButton(good, true, out open, out why);
            Assert.False(open);
            Assert.Equal("the unit is walking: wait for it to stop", why);
            VoxelCityPanel.FoundButton(good, false, out open, out why);
            Assert.True(open);
            Assert.Equal("", why);

            Assert.True(loop.FoundCity(land, Terrain, out var city).Ok);
            Assert.Equal("UNIT (no settler: a city makes one) \u2014 selected: click the ground to move it", VoxelCityPanel.UnitLine(loop, false));
            var after = loop.CityCheck(land, Terrain, out var y2);
            Assert.Equal("Here (dry, L17 [7,3]): +7 a turn: 3 dry x1, 3 ocean x1, 1 rock x1 \u2014 but no settler: a city makes one for 30 stock",
                         VoxelCityPanel.Preview("Here", after, y2, 7));
            Assert.Equal("City 1 (dry) \u00b7 size 1 \u00b7 +7 this turn \u00b7 stock 0", VoxelCityPanel.CityLine(loop, city, 6));
            VoxelCityPanel.CityButtons(loop, city, out var gl, out bool go, out var gw, out var sl, out bool so, out var sw);
            Assert.Equal(("Grow (12)", false, "needs 12, has 0"), (gl, go, gw));
            Assert.Equal(("Settler (30)", false, "needs 30, has 0"), (sl, so, sw));
            loop.AdvanceTurn(6); loop.AdvanceTurn(6);
            Assert.True(loop.Invest(city).Ok);
            VoxelCityPanel.CityButtons(loop, city, out gl, out go, out gw, out sl, out so, out sw);
            Assert.Equal(("Grow (24)", false, "one action a turn: Grow already"), (gl, go, gw));
            Assert.Equal(("Settler (30)", false, "one action a turn: Grow already"), (sl, so, sw));
            Assert.Equal("City 1 (dry) \u00b7 size 2 \u00b7 +14 this turn \u00b7 stock 2 \u00b7 done this turn (Grow)", VoxelCityPanel.CityLine(loop, city, 6));
        }

        [Fact]
        public void A_city_button_is_open_exactly_when_the_loop_would_take_its_action_over_many_random_games()
        {
            var rng = new Random(20261218);
            CityYieldSource flat = (planet, at) => new CityYield(CityHex.Of(at, 3), "test", "test", new[] { new CityYieldPart("test", 1, 1 + (at.Column & 3)) }, null);
            var p = P;
            var start = p.FromBoardCell(StartBoardCell);
            for (int game = 0; game < 200; game++)
            {
                var loop = new VoxelLoop(p, LoopYields.PerTurnFlat, 1) { InvestCostUnit = 1 + rng.Next(12), SettlerCost = 1 + rng.Next(30), MaxInvestLevel = 1 + rng.Next(4) };
                Assert.True(loop.FoundCity(start, flat, out var city).Ok);
                for (int step = 0; step < 30; step++)
                {
                    VoxelCityPanel.CityButtons(loop, city, out _, out bool growOpen, out _, out _, out bool settlerOpen, out _);
                    int pick = rng.Next(3);
                    if (pick == 0) loop.AdvanceTurn(rng.Next(4));
                    else if (pick == 1) Assert.Equal(growOpen, loop.Invest(city).Ok);
                    else Assert.Equal(settlerOpen, loop.MakeSettler(city).Ok);
                }
            }
        }

        [Fact]
        public void End_turn_turn_news_header_and_clock_words()
        {
            Assert.Equal("Enter \u00b7 next turn 69 days", VoxelCityPanel.EndTurnNote(6, null));
            Assert.Equal("the view is still settling", VoxelCityPanel.EndTurnNote(6, "the view is still settling"));
            Assert.Equal("CITY TEST (prototype) \u00b7 PROVISIONAL \u2014 not canon; gathering from terrain for now \u00b7 scaling PerTurnFlat (a placeholder)",
                         VoxelCityPanel.Header("PerTurnFlat"));
            Assert.Equal("Turn 3 (tier 6, 69 days) \u00b7 camera level 20: the test's scale, 262 km hexes", VoxelCityPanel.ScaleLine(20, L, 3, 6));
            Assert.Equal("Turn 3 (tier 0, 6 s) \u00b7 camera level 0 (the test plays at 20; cities gather from 262 km hexes at any zoom)", VoxelCityPanel.ScaleLine(0, L, 3, 0));
            Assert.Equal("", VoxelCityPanel.ClockLine(6_000_006, 6_000_000, 6));
            Assert.Equal("CLOCKS APART: the unit's 6,000,006 s, the cities' 6,000,000 s", VoxelCityPanel.ClockLine(6_000_006, 6_000_000, 0));

            var unit = StartUnit(B);
            var loop = new VoxelLoop(B, LoopYields.PerTurnFlat, 1);
            Assert.Equal("Turn 1 ended (6 s): no city yet", VoxelCityPanel.TurnNote(1, 0, loop.Sites, new long[0]));
            Assert.True(loop.FoundCity(Landfall(B, unit, Terrain).Value, Terrain, out _).Ok);
            Assert.Equal("Turn 2 ended (69 days): +7 at City 1", VoxelCityPanel.TurnNote(2, 6, loop.Sites, new long[] { 7 }));
        }

        // -----------------------------------------------------------------------------------------------------------
        // 5. The player's path, in .NET: what the self-test's city mode must reproduce, step for step.
        // -----------------------------------------------------------------------------------------------------------

        [Fact]
        public void The_self_tests_city_path_played_in_dotnet()
        {
            var rows = Play(B, LoopYields.PerTurnFlat);
            // LANE4X_CITY_RECORD=FILE writes the path's record (and, beside it with "-pss" added, the same path under the other placeholder,
            // PerSimulatedSecond), for comparison with the player's runs of the same path
            string record = Environment.GetEnvironmentVariable("LANE4X_CITY_RECORD");
            if (!string.IsNullOrEmpty(record))
            {
                File.WriteAllText(record, string.Join("\n", rows) + "\n");
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(record), Path.GetFileNameWithoutExtension(record) + "-pss" + Path.GetExtension(record)),
                                  string.Join("\n", Play(B, LoopYields.PerSimulatedSecond)) + "\n");
            }
            Assert.StartsWith(
                "end turn | unit turn 7 | turns advanced 6 | seconds 30000006 | settlers 0 | cities 2 | settlers made 1 | " +
                "city 1 L17 [7,3] size 2 stock 14 gathers 7 | city 2 L17 [", rows.Last());
            Assert.Contains(rows, r => r.StartsWith("found city 1 on L17 [7,3]"));
            Assert.Contains(rows, r => r.StartsWith("grow city 1: ok"));
            Assert.Contains(rows, r => r.StartsWith("settler city 1 same turn: refused settler: one action a turn: already invest this turn"));
            Assert.Contains(rows, r => r.StartsWith("settler city 1: ok"));
            Assert.Contains(rows, r => r.StartsWith("found city here: refused none: too close to City 1: 0 hexes apart, at least 3"));
            Assert.Contains(rows, r => r.StartsWith("found city 2 on"));
        }

        /// The self-test's path: End Turn at the test's camera level; the nearest land; found; end turns, Grow once when it can (and a
        /// Settler the same turn, refused), a Settler as soon as it can; Found City where City 1 stands (refused); the best second site;
        /// found; one more turn. One line per step, a fixed format.
        internal static List<string> Play(VoxelPlanet p, LoopYieldRule rule)
        {
            var rows = new List<string>();
            var unit = StartUnit(p);
            var loop = new VoxelLoop(p, rule, 1);
            int tierHere = VoxelLedger.TierAt(VoxelCityPanel.TestCameraLevel);
            string Key()
            {
                var sb = new StringBuilder();
                sb.Append("unit turn ").Append(unit.Turn).Append(" | turns advanced ").Append(loop.TurnsAdvanced).Append(" | seconds ").Append(loop.AccruedSeconds)
                  .Append(" | settlers ").Append(loop.Settlers).Append(" | cities ").Append(loop.CitiesFounded).Append(" | settlers made ").Append(loop.SettlersMade);
                foreach (var s in loop.Sites)
                    sb.Append(" | city ").Append(s.CityNumber).Append(' ').Append(s.Yield.Hex).Append(" size ").Append(s.InvestLevel).Append(" stock ").Append(s.Stock).Append(" gathers ").Append(s.YieldPerTurn);
                return sb.ToString();
            }
            void EndTurn()
            {
                int tier = unit.TurnTier;           // the turn about to end began at this tier
                unit.AdvanceTurn(tierHere);         // ended at the test's camera level: the next turn is its tier
                loop.AdvanceTurn(tier);             // what the HUD tells the loop
                rows.Add("end turn | " + Key());
            }
            void Walk(VoxelCellId target)
            {
                var step = unit.Issue(target);
                rows.Add("order " + target + ": " + (step.Accepted ? "accepted" : "refused " + step.Note));
                for (int i = 0; i < 4 && unit.HasOrder; i++) EndTurn();
                rows.Add("arrived " + !unit.HasOrder + " on " + CityHex.Of(unit.Position, L));
            }

            rows.Add("start | " + Key());
            rows.Add("found city at the start: " + loop.FoundCity(unit.Position, Terrain, out _));
            EndTurn();
            var land = Landfall(p, unit, Terrain);
            if (!land.HasValue) { rows.Add("no landfall"); return rows; }
            Walk(land.Value);
            var found1 = loop.FoundCity(unit.Position, Terrain, out var c1);
            rows.Add("found city 1 on " + (c1 != null ? c1.Yield.Hex.ToString() : "-") + ": " + found1 + " | " + Key());
            if (c1 == null) return rows;
            bool grew = false, settler = false;
            for (int t = 0; t < 12 && !settler; t++)
            {
                EndTurn();
                if (!grew && c1.Stock >= loop.InvestCost(c1.InvestLevel))
                {
                    var g = loop.Invest(c1);
                    grew = g.Ok;
                    rows.Add("grow city 1: " + (g.Ok ? "ok" : "refused") + " " + g.Note + " | " + Key());
                    rows.Add("settler city 1 same turn: " + loop.MakeSettler(c1));
                    continue;
                }
                if (grew && c1.Stock >= loop.SettlerCost)
                {
                    var s = loop.MakeSettler(c1);
                    settler = s.Ok;
                    rows.Add("settler city 1: " + (s.Ok ? "ok" : "refused") + " " + s.Note + " | " + Key());
                }
            }
            rows.Add("found city here: " + loop.CityCheck(unit.Position, Terrain, out _));
            var second = SecondSite(p, loop, c1.Yield.Hex, Terrain);
            if (!second.HasValue) { rows.Add("no second site"); return rows; }
            Walk(second.Value);
            var found2 = loop.FoundCity(unit.Position, Terrain, out var c2);
            rows.Add("found city 2 on " + (c2 != null ? c2.Yield.Hex.ToString() : "-") + ": " + found2 + " | " + Key());
            EndTurn();
            return rows;
        }
    }
}
