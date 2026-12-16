using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 29: the cube planet's pure-C# core (VoxelPlanet.cs), with the Editor closed. Every geometry check here is built to
    /// FAIL on an empty world, on a smoothed mesh or on a broken parent rule (round 29's mutation controls run these same tests
    /// against deliberately broken scratch copies).
    public class VoxelPlanetTests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(() => new VoxelPlanet());
        private static VoxelPlanet P => Shared.Value;
        private readonly ITestOutputHelper _out;
        public VoxelPlanetTests(ITestOutputHelper output) { _out = output; }

        private static string RepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
            if (dir == null) throw new FileNotFoundException(relative);
            return Path.Combine(dir.FullName, relative);
        }

        private static VoxelCellId Start => VoxelPlanet.FromBoard(new WalkCell(new BrickChunk(1, 0), 2)); // round 24's MarkerStart

        // ------------------------------------------------------------------ the ledger

        [Fact]
        public void Ledger_tier_rule_is_round_24s_time_tier_and_floor_log10()
        {
            for (int k = 0; k <= 30; k++)
            {
                Assert.Equal(BrickScaleLadder.TimeTierAt(k), VoxelLedger.TierAt(k));
                Assert.Equal((int)Math.Floor(Math.Log10(Math.Pow(2, k)) + 1e-12), VoxelLedger.TierAt(k));
            }
            Assert.Equal(new[] { 0, 4, 7, 10, 14, 17, 20, 24 }, Enumerable.Range(0, 27).Where(k => k == 0 || VoxelLedger.TierAt(k) != VoxelLedger.TierAt(k - 1)).ToArray());
        }

        [Fact]
        public void Ledger_turns_are_six_times_ten_to_the_n_seconds_and_metres_with_a_documented_ceiling()
        {
            Assert.Equal(6, VoxelLedger.TurnSeconds(0));
            Assert.Equal(60, VoxelLedger.TurnSeconds(1));
            Assert.Equal(600, VoxelLedger.TurnSeconds(2));
            Assert.Equal(60, VoxelLedger.TurnBudgetDm(0));     // 6.0 m
            Assert.Equal(600, VoxelLedger.TurnBudgetDm(1));    // 60 m
            Assert.Equal(6000, VoxelLedger.TurnBudgetDm(2));   // 600 m
            Assert.Equal(60L * 1000000000L, VoxelLedger.TurnBudgetDm(9)); // tier 9: 10 x 2^30 tenths overflowed round 24's int; a long holds it
            Assert.Equal(6_000_000_000_000_000_000L, VoxelLedger.TurnBudgetDm(VoxelLedger.MaxTier));
            Assert.Throws<ArgumentOutOfRangeException>(() => VoxelLedger.TurnBudgetDm(VoxelLedger.MaxTier + 1));
            Assert.Equal("6.0 m", VoxelLedger.Metres(60));
            Assert.Equal("60.0 m", VoxelLedger.Metres(600));
            Assert.Equal("600 m", VoxelLedger.Metres(6000));
        }

        [Fact]
        public void Ledger_calendar_labels_are_rounded_honestly()
        {
            Assert.Equal("6 s", VoxelLedger.TurnLabel(6));
            Assert.Equal("1 min", VoxelLedger.TurnLabel(60));
            Assert.Equal("10 min", VoxelLedger.TurnLabel(600));
            Assert.Equal("1 h 40 min", VoxelLedger.TurnLabel(6000));
            Assert.Equal("16 h 40 min (about 17 hours)", VoxelLedger.TurnLabel(60000));
            Assert.Equal("6.9 days (about 1 week)", VoxelLedger.TurnLabel(600000));
            Assert.Equal("69.4 days (about 10 weeks, roughly 2.3 months)", VoxelLedger.TurnLabel(6000000));
            Assert.Equal("694 days (about 1.9 years)", VoxelLedger.TurnLabel(60000000));
        }

        [Fact]
        public void Ledger_csv_shipped_to_the_player_parses_and_every_row_matches_the_codes_arithmetic()
        {
            var rows = VoxelLedger.Parse(File.ReadAllText(RepoFile("LedgeRPG/Assets/_Project/Resources/LedgeRPG/round28-scale-ledger.csv")));
            Assert.Equal(27, rows.Count);
            Assert.Empty(VoxelLedger.CrossCheck(rows));
            Assert.Equal("15/4", rows[4].MoveInCubes);
            Assert.Equal(0.7153, Math.Round(rows[23].MoveInCubesValue, 4));
        }

        // ------------------------------------------------------------------ the lattice: real cubes, merged 8 to 1

        [Fact]
        public void Every_level_holds_cubes_and_the_planet_is_a_ball_of_them()
        {
            for (int k = 0; k < VoxelPlanet.Levels; k++)
            {
                long n = P.SolidCount(k);
                _out.WriteLine($"level {k}: {n} solid cubes of {VoxelPlanet.CubeEdge(k)} m");
                Assert.True(n > 0, $"level {k} has no cubes");
            }
            // Volume: the level-0 count is the ball's volume within a few percent (plus the board on top).
            double ball = 4.0 / 3.0 * Math.PI * Math.Pow(VoxelPlanet.Radius, 3);
            Assert.InRange(P.SolidCount(0) / ball, 0.97, 1.03);
            Assert.Equal(8, P.SolidCount(8)); // the coarsest level: the whole box, one 2 x 2 x 2 chunk of 256 m cubes
        }

        [Fact]
        public void Every_coarse_cube_is_the_majority_of_its_eight_children_exhaustively_from_level_3_and_sampled_below()
        {
            for (int k = 3; k < VoxelPlanet.Levels; k++)
            {
                int o = VoxelPlanet.Offset(k);
                for (int x = -o; x < o; x++)
                    for (int y = -o; y < o; y++)
                        for (int z = -o; z < o; z++)
                            Assert.True(P.Solid(k, x, y, z) == (P.SolidChildren(k, x, y, z) >= 4), $"level {k} cube ({x},{y},{z})");
            }
            var rng = new Random(29);
            for (int k = 1; k <= 2; k++)
            {
                int o = VoxelPlanet.Offset(k), checkedNear = 0;
                for (int i = 0; i < 400000; i++)
                {
                    int x = rng.Next(-o, o), y = rng.Next(-o, o), z = rng.Next(-o, o);
                    Assert.True(P.Solid(k, x, y, z) == (P.SolidChildren(k, x, y, z) >= 4), $"level {k} cube ({x},{y},{z})");
                    double r = Math.Sqrt(x * x + y * y + z * z) * VoxelPlanet.CubeEdge(k);
                    if (Math.Abs(r - VoxelPlanet.Radius) < 8) checkedNear++;
                }
                Assert.True(checkedNear > 100, $"level {k}: only {checkedNear} samples near the surface");
            }
        }

        [Fact]
        public void Parent_and_children_are_exact_inverses_including_negative_indices()
        {
            for (int x = -9; x <= 9; x++)
                for (int y = -9; y <= 9; y++)
                    for (int z = -9; z <= 9; z++)
                    {
                        VoxelPlanet.Parent(x, y, z, out int px, out int py, out int pz);
                        int found = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            VoxelPlanet.Child(px, py, pz, i, out int cx, out int cy, out int cz);
                            if (cx == x && cy == y && cz == z) found++;
                            VoxelPlanet.Parent(cx, cy, cz, out int qx, out int qy, out int qz);
                            Assert.Equal((px, py, pz), (qx, qy, qz));
                        }
                        Assert.Equal(1, found);
                    }
            // The world box nests: a cube at level k covers exactly its 8 children's world box.
            VoxelPlanet.Parent(-1, -1, -1, out int ax, out int ay, out int az);
            Assert.Equal((-1, -1, -1), (ax, ay, az));
        }

        [Fact]
        public void Stored_level_0_equals_the_terrain_rule_and_the_ball_is_solid_inside_and_empty_outside()
        {
            var rng = new Random(2929);
            int band = 0;
            for (int i = 0; i < 300000; i++)
            {
                int x = rng.Next(-256, 256), y = rng.Next(-256, 256), z = rng.Next(-256, 256);
                bool stored = P.Solid(0, x, y, z);
                Assert.True(stored == P.ExactSolid0(x, y, z), $"({x},{y},{z})");
                double r = Math.Sqrt((x + .5) * (x + .5) + (y + .5) * (y + .5) + (z + .5) * (z + .5));
                if (r < VoxelPlanet.Radius - 5) Assert.True(stored, $"inside ({x},{y},{z}) r {r:0.0}");
                else if (r > VoxelPlanet.Radius + 9) Assert.False(stored, $"outside ({x},{y},{z}) r {r:0.0}");
                else band++;
            }
            // and densely across the surface band (where the fast paths do not decide)
            for (int i = 0; i < 200000; i++)
            {
                double th = rng.NextDouble() * Math.PI, ph = rng.NextDouble() * 2 * Math.PI, r = VoxelPlanet.Radius - 6 + rng.NextDouble() * 14;
                int x = (int)Math.Floor(r * Math.Sin(th) * Math.Cos(ph)), y = (int)Math.Floor(r * Math.Cos(th)), z = (int)Math.Floor(r * Math.Sin(th) * Math.Sin(ph));
                Assert.True(P.Solid(0, x, y, z) == P.ExactSolid0(x, y, z), $"band ({x},{y},{z})");
            }
            Assert.True(band > 1000);
        }

        // ------------------------------------------------------------------ the board: round 24's, cube for cube

        [Fact]
        public void The_round_24_board_is_embedded_cube_for_cube_with_its_kinds()
        {
            int cubes = 0;
            foreach (var cube in P.Board.SortedCubes())
            {
                int x = cube.X + VoxelPlanet.BoardShiftX, y = cube.Y + VoxelPlanet.BoardBaseY, z = cube.Z + VoxelPlanet.BoardShiftZ;
                Assert.True(P.Solid(0, x, y, z));
                P.Board.TryGetKind(cube, out var kind);
                Assert.Equal(kind, P.KindOf0(x, y, z));
                cubes++;
            }
            // and the air of the board (the tunnel under the bridge, the sunken road) stays air
            foreach (var column in BrickTerrain.Round10ColumnsList())
                foreach (var cell in BrickChunkLayout.CellsOf(column))
                    for (int by = 0; by <= P.Board.MaxY + 2; by++)
                        Assert.Equal(P.Board.IsSolid(cell.X, by, cell.Z), P.Solid(0, cell.X + VoxelPlanet.BoardShiftX, by + VoxelPlanet.BoardBaseY, cell.Z + VoxelPlanet.BoardShiftZ));
            Assert.True(cubes > 1000);
        }

        [Fact]
        public void Control_the_boards_cells_and_links_are_round_24s_BrickWalkGrid_exactly_in_metres()
        {
            int cells = 0, links = 0;
            foreach (var wc in P.BoardGrid.Cells)
            {
                var id = VoxelPlanet.FromBoard(wc);
                Assert.True(P.IsCell(id), $"{wc} -> {id}");
                var mine = P.LinksFrom(id).Where(l => P.IsBoardCell(l.To)).ToDictionary(l => l.To, l => l.CostDm);
                var theirs = P.BoardGrid.WalkLinksFrom(wc).ToDictionary(l => VoxelPlanet.FromBoard(l.To), l => l.CostTenths * 2);
                Assert.Equal(theirs.Count, mine.Count);
                foreach (var kv in theirs) Assert.Equal(kv.Value, mine[kv.Key]);
                cells++; links += theirs.Count;
            }
            // The bridge: the deck and the road under it are two cells of one column.
            var deckColumn = new BrickChunk(1, 2);
            Assert.Equal(new[] { 1, 5 }, P.BoardGrid.CellsIn(deckColumn).Select(c => c.Floor).ToArray());
            VoxelPlanet.PlanetColumnOf(deckColumn, out int c, out int r);
            Assert.Equal(new[] { VoxelPlanet.BoardBaseY + 1, VoxelPlanet.BoardBaseY + 5 }, P.FloorsOf(0, VoxelView.Top, c, r));
            _out.WriteLine($"board: {cells} cells, {links} links, all equal to round 24's");
        }

        // ------------------------------------------------------------------ the six views, the cells, ownership

        [Fact]
        public void Each_of_the_six_views_has_hexes_and_the_side_views_offset_runs_vertically()
        {
            foreach (var v in VoxelViews.All)
            {
                int found = 0;
                for (int c = -60; c < 60 && found < 50; c++)
                    for (int r = -60; r < 60 && found < 50; r++)
                        found += P.FloorsOf(0, v, c, r).Length;
                Assert.True(found >= 50, $"{v}: {found}");
            }
            // On a side view the in-row axis a is world y: two hexes of neighbouring rows sit half a chunk apart vertically.
            var a = new VoxelCellId(0, VoxelView.XPlus, 0, 0, 0);
            var b = new VoxelCellId(0, VoxelView.XPlus, 0, 1, 0);
            VoxelPlanet.FloorPoint(a, out double ax, out double ay, out double az);
            VoxelPlanet.FloorPoint(b, out double bx, out double by, out double bz);
            Assert.Equal(1.0, by - ay, 9);   // vertical shift of one cube (half a chunk)
            Assert.Equal(2.0, bz - az, 9);   // the next row, two cubes along z
            Assert.Equal(ax, bx, 9);
        }

        private IEnumerable<VoxelCellId> SampleCells(VoxelView v, int count, int seed)
        {
            var rng = new Random(seed);
            int n = 0, tries = 0;
            while (n < count && tries++ < count * 200)
            {
                int c = rng.Next(-90, 90), r = rng.Next(-90, 90);
                foreach (int f in P.FloorsOf(0, v, c, r)) { n++; yield return new VoxelCellId(0, v, c, r, f); }
            }
        }

        [Fact]
        public void A_hexs_chunk_is_eight_whole_solid_cubes_and_each_maps_back_to_its_hex_in_every_view()
        {
            foreach (var v in VoxelViews.All)
            {
                int full = 0, total = 0, roundTrip = 0, seamish = 0;
                foreach (var id in SampleCells(v, 150, 7 + (int)v))
                {
                    if (P.IsBoardCell(id)) continue;
                    var chunk = P.ChunkCubes(id);
                    total++;
                    Assert.Equal(chunk.Count, chunk.Distinct().Count());
                    foreach (var q in chunk) Assert.True(P.Solid(0, q.x, q.y, q.z));
                    if (chunk.Count == 8) full++;
                    bool all = chunk.All(q => P.CellOfCube(0, q.x, q.y, q.z) == id);
                    if (all) roundTrip++;
                    else seamish++;
                }
                _out.WriteLine($"{v}: {total} hexes, {full} with 8 cubes, {roundTrip} whose 8 cubes all map back, {seamish} sharing a cube at a seam");
                Assert.True(total >= 100);
                Assert.True(full >= total * 0.98, $"{v}: {full}/{total}");
                Assert.True(roundTrip >= total * 0.9, $"{v}: {roundTrip}/{total}");
            }
        }

        [Fact]
        public void Pointing_at_a_hexs_floor_face_picks_that_hex_in_every_view_seam_corners_included()
        {
            int total = 0, ok = 0, shared = 0;
            foreach (var v in VoxelViews.All)
                foreach (var id in SampleCells(v, 200, 500 + (int)v))
                {
                    VoxelViews.Up(v, out int ux, out int uy, out int uz);
                    for (int i = 0; i < 4; i++)
                    {
                        VoxelViews.FootprintCube(id.Column, id.Row, i, out int a, out int b);
                        VoxelViews.FromView(v, a, b, id.Floor - 1, out int x, out int y, out int z);
                        total++;
                        if (P.HexOnFace(0, x, y, z, ux, uy, uz) == id) ok++;
                        if (P.CellOfCube(0, x, y, z) != id) shared++;
                    }
                }
            // and the seam corner the player walks: the side hex is picked on its +X faces although its cubes are owned by the top hex
            var b2 = new VoxelCellId(0, VoxelView.XPlus, 85, -1, 167);
            if (P.IsCell(b2))
            {
                VoxelViews.FootprintCube(85, -1, 0, out int a0, out int bb0);
                VoxelViews.FromView(VoxelView.XPlus, a0, bb0, 166, out int x0, out int y0, out int z0);
                Assert.Equal(b2, P.HexOnFace(0, x0, y0, z0, 1, 0, 0));
            }
            _out.WriteLine($"{total} floor faces: {ok} pick their own hex; {shared} of those cubes are owned by another hex (seam corners)");
            Assert.Equal(total, ok);
        }

        [Fact]
        public void Coarse_hexes_have_eight_whole_cubes_of_their_level_at_x2_and_x4()
        {
            for (int k = 1; k <= 2; k++)
                foreach (var v in VoxelViews.All)
                {
                    int total = 0, full = 0;
                    for (int c = -40 >> (k - 1); c < 40 >> (k - 1); c += 3)
                        for (int r = -40 >> (k - 1); r < 40 >> (k - 1); r += 3)
                            foreach (int f in P.FloorsOf(k, v, c, r))
                            {
                                var chunk = P.ChunkCubes(new VoxelCellId(k, v, c, r, f));
                                total++;
                                foreach (var q in chunk) Assert.True(P.Solid(k, q.x, q.y, q.z));
                                if (chunk.Count == 8) full++;
                            }
                    Assert.True(total > 20, $"level {k} {v}: {total}");
                    Assert.True(full >= total * 0.95, $"level {k} {v}: {full}/{total}");
                }
        }

        [Fact]
        public void Across_scales_at_least_97_percent_of_sampled_fine_hexes_have_a_coarse_owner_and_half_straddle_two_coarse_cubes_on_the_plus_a_side()
        {
            int total = 0, owned = 0, straddlers = 0, hexStraddle = 0;
            foreach (var v in VoxelViews.All)
                foreach (var id in SampleCells(v, 120, 100 + (int)v))
                {
                    total++;
                    var owner = P.CoarseOwner(id);
                    if (owner.HasValue) owned++;
                    if (VoxelPlanet.StraddlesCoarseCubes(id)) straddlers++;
                    // Do the fine hex's own cubes' parents fall in two different coarse hexes?
                    var parents = P.ChunkCubes(id).Select(q => { VoxelPlanet.Parent(q.x, q.y, q.z, out int a, out int b, out int c); return P.CellOfCube(1, a, b, c); })
                                   .Where(o => o.HasValue).Select(o => o.Value).Distinct().Count();
                    if (parents > 1) hexStraddle++;
                }
            _out.WriteLine($"{total} fine hexes: {owned} with a coarse owner, {straddlers} straddle two coarse cubes, {hexStraddle} have cubes under two coarse hexes");
            Assert.True(owned >= total * 0.97, $"{owned}/{total}");
            Assert.InRange(straddlers / (double)total, 0.40, 0.60);
            Assert.InRange(hexStraddle / (double)total, 0.10, 0.45);
            // the tie rule: a straddler's centre on the shared face goes to the +a side
            var s = new VoxelCellId(0, VoxelView.Top, -3, -1, 0); // an odd row: centre a = 2(-3) + 1 + 1 = -4, on a level-1 face
            Assert.True(VoxelPlanet.StraddlesCoarseCubes(s));
            VoxelViews.FootprintCentre(s.Column, s.Row, out int ac, out int _);
            Assert.Equal(-2, (int)Math.Floor(ac / 2.0)); // floor division: the level-1 cube starting at the face, on its +a side
        }

        // ------------------------------------------------------------------ walking: links, seams, routes, the walker

        [Fact]
        public void Links_are_reciprocal_everywhere_including_seams()
        {
            int checkedLinks = 0, cross = 0;
            foreach (var v in VoxelViews.All)
                foreach (var id in SampleCells(v, 400, 300 + (int)v))
                    foreach (var l in P.LinksFrom(id))
                    {
                        Assert.Contains(P.LinksFrom(l.To), back => back.To == id);
                        checkedLinks++;
                        if (l.CrossView) cross++;
                    }
            // and every seam cell near the top / +X edge
            for (int c = 60; c < 110; c++)
                for (int r = -8; r <= 8; r++)
                    foreach (int f in P.FloorsOf(0, VoxelView.Top, c, r))
                        foreach (var l in P.LinksFrom(new VoxelCellId(0, VoxelView.Top, c, r, f)))
                        {
                            Assert.Contains(P.LinksFrom(l.To), back => back.To == new VoxelCellId(0, VoxelView.Top, c, r, f));
                            checkedLinks++;
                            if (l.CrossView) cross++;
                        }
            _out.WriteLine($"{checkedLinks} links checked both ways, {cross} across a seam");
            Assert.True(cross > 20);
        }

        [Fact]
        public void From_the_board_routes_reach_every_side_and_the_south_pole_across_the_seams()
        {
            var targets = new List<VoxelCellId>();
            foreach (var v in VoxelViews.All)
            {
                if (v == VoxelView.Top) continue;
                // the view's own centre column (the equator for a side, the south pole for the bottom)
                var id = P.NearestCell0(v == VoxelView.Bottom ? 0 : v == VoxelView.XPlus ? 240 : v == VoxelView.XMinus ? -240 : 0,
                                        v == VoxelView.Bottom ? -240 : 0,
                                        v == VoxelView.ZPlus ? 240 : v == VoxelView.ZMinus ? -240 : 0, 12);
                Assert.True(id.HasValue, $"{v}: no cell at its centre");
                targets.Add(id.Value);
            }
            foreach (var t in targets)
            {
                var plan = VoxelRoute.Find(P, Start, t);
                Assert.True(plan.Ok, $"{Start} -> {t}: {plan.Refusal}");
                int cross = 0;
                for (int i = 1; i < plan.Path.Count; i++)
                {
                    Assert.True(P.CostDm(plan.Path[i - 1], plan.Path[i]) > 0);
                    if (plan.Path[i - 1].View != plan.Path[i].View) cross++;
                }
                Assert.True(cross >= 1);
                _out.WriteLine($"{Start} -> {t}: {plan.StepCount} steps, {VoxelLedger.Metres(plan.CostDm)}, {cross} seam crossings");
            }
        }

        [Fact]
        public void A_seam_crossing_is_reciprocal_there_and_back_to_the_identical_cell()
        {
            // the first top-view cell with a link onto the +X side, nearest the equator line z = 0
            VoxelCellId? a = null, b = null;
            for (int c = 70; c < 110 && !a.HasValue; c++)
                foreach (int f in P.FloorsOf(0, VoxelView.Top, c, 0))
                {
                    var id = new VoxelCellId(0, VoxelView.Top, c, 0, f);
                    foreach (var l in P.LinksFrom(id))
                        if (l.To.View == VoxelView.XPlus) { a = id; b = l.To; break; }
                    if (a.HasValue) break;
                }
            Assert.True(a.HasValue, "no top -> +X seam link near z = 0");
            var w = new VoxelWalker(P, a.Value);
            var there = w.Issue(b.Value);
            Assert.True(there.Arrived);
            Assert.Equal(b.Value, w.Position);
            var back = w.Issue(a.Value);
            Assert.True(back.Arrived);
            Assert.Equal(a.Value, w.Position);
            _out.WriteLine($"seam {a} <-> {b}: there {there.SpentDm} dm, back {back.SpentDm} dm");
        }

        [Fact]
        public void The_walker_walks_turns_in_metres_latches_the_tier_and_cancels_without_refund()
        {
            var w = new VoxelWalker(P, Start);
            Assert.Equal(60, w.BudgetDm);
            var dest = P.NearestCell0(60, Math.Sqrt(240.0 * 240.0 - 60.0 * 60.0), 0, 6).Value; // 60 m from the pole, on the ground
            var plan = w.Plan(dest);
            Assert.True(plan.Ok, plan.Refusal);
            var stops = w.Forecast(plan, VoxelLedger.TurnBudgetDm(0), out var none);
            Assert.Null(none);
            Assert.True(stops.Count >= 5);
            for (int i = 0; i < stops.Count; i++) Assert.Equal(i + 1, stops[i].Turn);
            var step = w.Issue(dest);
            Assert.True(step.Accepted);
            Assert.Equal(stops[0].Cell, w.Position);
            Assert.True(w.SpentDm <= 60);
            var t2 = w.AdvanceTurn(1); // ended at a tier-1 zoom
            Assert.Equal(2, w.Turn);
            Assert.Equal(600, w.BudgetDm);
            Assert.True(t2.StepsWalked > 0);
            string before = w.StateKey();
            Assert.True(w.Cancel());
            Assert.False(w.HasOrder);
            Assert.Equal(before.Split(" order ")[0], w.StateKey().Split(" order ")[0]); // nothing refunded or spent
        }

        // ------------------------------------------------------------------ the drawn boxes

        [Fact]
        public void Drawn_faces_are_true_boxes_axis_aligned_square_flat_shaded_and_wound_outward()
        {
            foreach (int k in new[] { 0, 1, 2, 5, 8 })
            {
                var faces = new List<VoxelFace>();
                int o = VoxelPlanet.Offset(k), span = k == 0 ? 40 : o;
                P.CollectFaces(k, -span, span - 1, -span, span - 1, null, null, faces);
                Assert.True(faces.Count > 0, $"level {k}: no faces");
                var pos = new List<float>(); var nrm = new List<float>(); var tri = new List<int>();
                foreach (var f in faces) VoxelMesh.AppendFace(f, pos, nrm, tri);
                var histogram = new int[6];
                double s = VoxelPlanet.CubeEdge(k);
                for (int fi = 0; fi < faces.Count; fi++)
                {
                    var f = faces[fi];
                    // the face is exposed: its cube solid, the cube beyond it air
                    VoxelMesh.Normal(f.Dir, out int nx, out int ny, out int nz);
                    Assert.True(P.Solid(k, f.X, f.Y, f.Z));
                    Assert.False(P.Solid(k, f.X + nx, f.Y + ny, f.Z + nz));
                    for (int c = 0; c < 4; c++)
                    {
                        int vi = (fi * 4 + c) * 3;
                        Assert.Equal((float)nx, nrm[vi]); Assert.Equal((float)ny, nrm[vi + 1]); Assert.Equal((float)nz, nrm[vi + 2]);
                    }
                    histogram[f.Dir]++;
                    // a square of the level's edge, on the cube's face plane
                    float[] Pt(int c) => new[] { pos[(fi * 4 + c) * 3], pos[(fi * 4 + c) * 3 + 1], pos[(fi * 4 + c) * 3 + 2] };
                    var p0 = Pt(0); var p1 = Pt(1); var p2 = Pt(2); var p3 = Pt(3);
                    double L(float[] a, float[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));
                    Assert.Equal(s, L(p0, p1), 5); Assert.Equal(s, L(p1, p2), 5); Assert.Equal(s, L(p2, p3), 5); Assert.Equal(s, L(p3, p0), 5);
                    Assert.Equal(s * Math.Sqrt(2), L(p0, p2), 4);
                    // wound outward: cross(p1 - p0, p2 - p0) along the normal
                    double ux = p1[0] - p0[0], uy = p1[1] - p0[1], uz = p1[2] - p0[2], wx = p2[0] - p0[0], wy = p2[1] - p0[1], wz = p2[2] - p0[2];
                    double cx = uy * wz - uz * wy, cy = uz * wx - ux * wz, cz = ux * wy - uy * wx;
                    Assert.True(cx * nx + cy * ny + cz * nz > 0);
                }
                _out.WriteLine($"level {k}: {faces.Count} faces; by direction +x {histogram[0]} -x {histogram[1]} +y {histogram[2]} -y {histogram[3]} +z {histogram[4]} -z {histogram[5]}");
            }
        }

        [Fact]
        public void The_lattice_digest_is_stable()
        {
            var again = new VoxelPlanet();
            Assert.Equal(P.Digest(), again.Digest());
            _out.WriteLine($"digest {P.Digest()}, built in {P.BuildMs:0} ms");
        }
    }
}
