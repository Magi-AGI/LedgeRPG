using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 30 section 3: the SCALED body (VoxelPlanet.Scaled, launched with --cube-planet --scaled). Provisional; round 33: the
    /// Astronomical Model's lens, every size read from the astronomy data, in the same octree of real cubes (1 m at level 0, levels 0 to 30 in a 2^31 m box),
    /// nothing stored: every cube's occupancy is computed when asked (the board's box from round 24's cubes, merged exactly). These
    /// tests pin the arithmetic of the scale ladder, the body's shape and occupancy, routes and turns at x32 / x64 distances, the
    /// drawn faces (whole body and rings) against the cube rule, the bounded caches, and the camera ladder. Pure C#, the Editor closed.
    public class VoxelScaledTests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles.NewScaled);
        private static VoxelPlanet S => Shared.Value;
        private readonly ITestOutputHelper _out;
        public VoxelScaledTests(ITestOutputHelper output) { _out = output; }

        private static VoxelCellId Start => S.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2)); // round 24's MarkerStart

        /// Round 33: the lens's pinned occupancy fingerprint (round 30-32's spheroid: "bf71059b63384ddb").
        public const string ExpectedLensDigest = "e622ba4392fd2c7b";

        /// Round 33: the first profile distance where the lens's normal reaches 45 degrees (the top view meets the +X view there on +X).
        internal static double FortyFive(VoxelPlanet p)
        {
            for (int i = 0; i < p.Lens.Rows; i++) if (p.Lens.NR[i] >= p.Lens.NZ[i]) return p.Lens.R[i];
            return p.Lens.RimRadius;
        }

        private static (int, int, int, int) Key(VoxelFace f) => (f.X, f.Y, f.Z, f.Dir);

        private static bool Exposed(VoxelPlanet p, VoxelFace f)
        {
            if (!p.Solid(f.Level, f.X, f.Y, f.Z)) return false;
            int nx = f.X, ny = f.Y, nz = f.Z;
            switch (f.Dir) { case 0: nx++; break; case 1: nx--; break; case 2: ny++; break; case 3: ny--; break; case 4: nz++; break; default: nz--; break; }
            return !p.Solid(f.Level, nx, ny, nz);
        }

        [Fact]
        public void The_scale_table_powers_of_two_against_ten_to_the_seven_and_ten_to_the_nine()
        {
            // 10^7 lies between 2^23 and 2^24; 10^9 between 2^29 and 2^30; 2^27 and 2^28 are in the 10^8s, not 10^9.
            Assert.True(1L << 23 < 10_000_000L && 10_000_000L < 1L << 24);
            Assert.True(1L << 29 < 1_000_000_000L && 1_000_000_000L < 1L << 30);
            Assert.Equal(134_217_728L, 1L << 27);
            Assert.Equal(268_435_456L, 1L << 28);
            // the decimal tier n = floor(log10 2^k) of a turn ended at camera level k
            Assert.Equal(7, VoxelLedger.TierAt(24));
            Assert.Equal(8, VoxelLedger.TierAt(27));
            Assert.Equal(8, VoxelLedger.TierAt(28));
            Assert.Equal(8, VoxelLedger.TierAt(29));
            Assert.Equal(9, VoxelLedger.TierAt(30));
            // a turn of tier 9 is 6 x 10^9 s and 6 x 10^9 m at 1 m/s: 6 x 10^10 decimetres, which needs a 64-bit long
            Assert.Equal(60_000_000_000L, VoxelLedger.TurnBudgetDm(9));
            Assert.True(VoxelLedger.TurnBudgetDm(8) > int.MaxValue);
            Assert.True(VoxelLedger.TurnBudgetDm(7) < int.MaxValue);
        }

        [Fact]
        public void The_scaled_body_is_labelled_provisional_and_keeps_the_box_the_body_and_the_ladder_apart()
        {
            Assert.True(S.Procedural);
            Assert.Equal(30, S.Top);                                  // cube levels 0..30: the octree's box is 2^31 m on a side
            // round 33: the semi-axes from the astronomy data (radii in metres, not diameters), and the enclosing box derived from them
            Assert.Equal(AstronomyFiles.Data.Metres("world.rim_radius_km"), S.EqRadius);
            Assert.Equal(AstronomyFiles.Data.Metres("world.polar_half_height_km"), S.PolarRadius);
            Assert.Equal(VoxelPlanet.SmallestEnclosingExp(2 * Math.Max(S.EqRadius, S.PolarRadius)), S.EnclosingExp);
            Assert.True((double)(1L << (S.EnclosingExp - 1)) < 2 * S.EqRadius && 2 * S.EqRadius <= (double)(1L << S.EnclosingExp)); // the smallest 2^m that holds the body
            Assert.Contains(S.SizeText, S.BodyLabel);                   // the label's sizes are computed from the data
            Assert.Contains("PROVISIONAL", S.BodyLabel);
            Assert.Contains("not canon", S.BodyLabel);
            Assert.Equal(-1, S.SolidCount(0));                         // nothing is stored
            Assert.Equal(24, VoxelZoom.WholeWorldLevel);
            Assert.Equal(20, VoxelZoom.MaxDrawnLevel);
            // the pilot is untouched
            var pilot = new VoxelPlanet();
            Assert.False(pilot.Procedural);
            Assert.Equal("1df14aded9239f59", pilot.Digest());
        }

        [Fact]
        public void The_procedural_rule_is_pinned_by_its_digest_and_the_body_has_its_shape()
        {
            // round 30-32's spheroid pinned "bf71059b63384ddb"; round 33's lens (a new occupancy rule) is pinned here
            Assert.Equal(ExpectedLensDigest, S.Digest());
            Assert.Equal(ExpectedLensDigest, AstronomyFiles.NewScaled().Digest()); // deterministic: a second body built the same
            int pole = (int)Math.Floor(S.PolarRadius + 0.5);
            Assert.True(S.Solid(0, 100, pole - 1, 100));   // the ground at the north pole (off the board)
            Assert.False(S.Solid(0, 100, pole, 100));
            Assert.True(S.Solid(0, 0, 0, 0));              // the centre
            Assert.False(S.Solid(0, 0, pole + 50, 0));     // the sky above the pole
            int eq = (int)S.EqRadius;
            Assert.True(S.Solid(0, eq - 2, 0, 0));
            Assert.False(S.Solid(0, eq + 2, 0, 0));
            Assert.True(S.Solid(0, 0, -pole + 1, 100));    // the south pole
            Assert.False(S.Solid(0, 0, -pole - 2, 100));
        }

        [Fact]
        public void On_the_scaled_body_the_board_at_the_north_pole_is_round_24s_cells_and_links_exactly()
        {
            int cells = 0, links = 0, wrong = 0;
            foreach (var wc in S.BoardGrid.Cells)
            {
                var id = S.FromBoardCell(wc);
                if (!S.IsCell(id)) { wrong++; continue; }
                var mine = S.LinksFrom(id).Where(l => S.IsBoardCell(l.To)).ToDictionary(l => l.To, l => l.CostDm);
                foreach (var l in S.BoardGrid.WalkLinksFrom(wc))
                {
                    links++;
                    if (!mine.TryGetValue(S.FromBoardCell(l.To), out int c) || c != l.CostTenths * 2) wrong++;
                }
                if (mine.Count != S.BoardGrid.WalkLinksFrom(wc).Count) wrong++;
                cells++;
            }
            Assert.Equal(181, cells);
            Assert.Equal(878, links);
            Assert.Equal(0, wrong);
            Assert.Equal((int)Math.Floor(S.PolarRadius + 0.5), S.BoardBase + 3); // the board's open ground (floor 3) is the pole's ground (round 33: from the data)
        }

        [Fact]
        public void Coarse_cubes_are_exact_majority_merges_on_the_board_box_and_the_shape_rule_elsewhere_measured_per_level()
        {
            int samples = 0, wrong = 0;
            foreach (var wc in S.BoardGrid.Cells)
            {
                VoxelPlanet.FloorPoint(S.FromBoardCell(wc), out double fx, out double fy, out double fz);
                for (int k = 1; k <= VoxelPlanet.BoardMergeTopScaled; k++)
                    foreach (double dy in new[] { -0.5, 0.5 })
                    {
                        double s = VoxelPlanet.CubeEdge(k);
                        int x = (int)Math.Floor(fx / s), y = (int)Math.Floor((fy + dy * s) / s), z = (int)Math.Floor(fz / s);
                        samples++;
                        if (S.Solid(k, x, y, z) != (S.SolidChildren(k, x, y, z) >= 4)) wrong++;
                    }
            }
            Assert.True(samples > 1000);
            Assert.Equal(0, wrong);
            // elsewhere: the shape rule at each level's own size; agreement with the children's majority near the surface
            var rng = new Random(30);
            var line = new List<string>();
            for (int k = 1; k <= VoxelZoom.MaxDrawnLevel; k++)
            {
                double s = VoxelPlanet.CubeEdge(k);
                int same = 0, n = 0;
                for (int i = 0; i < 300; i++)
                {
                    double th = rng.NextDouble() * Math.PI, ph = rng.NextDouble() * 2 * Math.PI;
                    double rr = S.EqRadius * Math.Sin(th);   // round 33: a point of the lens (the northern face for th < pi/2)
                    double px = rr * Math.Cos(ph), py = (th < Math.PI / 2 ? 1 : -1) * S.SurfaceHeight(rr), pz = rr * Math.Sin(ph);
                    S.LocalUp(px, py, pz, out double ux, out double uy, out double uz, out double _);
                    double j = (rng.NextDouble() * 6 - 3) * s;
                    int x = (int)Math.Floor((px + ux * j) / s), y = (int)Math.Floor((py + uy * j) / s), z = (int)Math.Floor((pz + uz * j) / s);
                    n++;
                    if (S.Solid(k, x, y, z) == (S.SolidChildren(k, x, y, z) >= 4)) same++;
                }
                int pct = (int)Math.Floor(100.0 * same / n);
                line.Add($"L{k} {pct}%");
                Assert.True(pct >= 85, $"level {k}: {pct}% agree");
            }
            _out.WriteLine("shape rule vs majority of children, 300 near-surface cubes a level: " + string.Join(", ", line));
        }

        [Fact]
        public void Cell_ids_far_from_the_origin_do_not_collide_and_the_floor_cache_keys_hold_them()
        {
            // round 30's hazard: 13-bit column packing collided on a body this size. Rim and pole cells, far apart, distinct keys.
            double rimX = FortyFive(S), rimY = S.SurfaceHeight(rimX); // round 33: where the lens's normal reaches 45 degrees (the top / side seam on +X)
            var rim = S.NearestCell0(rimX, rimY, 0, 8.0);
            Assert.True(rim.HasValue);
            var shifted = new VoxelCellId(rim.Value.Level, rim.Value.View, rim.Value.Column + 8192, rim.Value.Row, rim.Value.Floor);
            Assert.NotEqual(rim.Value, shifted);
            Assert.NotEqual(rim.Value.GetHashCode(), shifted.GetHashCode());
            // the floors the cache returns are the floors computed fresh, for columns 2^13 and 2^20 apart
            foreach (int step in new[] { 1 << 13, 1 << 20 })
            {
                var near = S.FloorsOf(0, VoxelView.Top, 20, 20).ToList();
                var far = S.FloorsOf(0, VoxelView.Top, 20 + step, 20).ToList();
                var fresh = AstronomyFiles.NewScaled();
                Assert.Equal(fresh.FloorsOf(0, VoxelView.Top, 20, 20).ToList(), near);
                Assert.Equal(fresh.FloorsOf(0, VoxelView.Top, 20 + step, 20).ToList(), far);
            }
            // level-0 ids on this body fit 32-bit ints: columns to about 2.5 x 10^6, floors to about 5 x 10^6
            Assert.InRange(rim.Value.Floor, 1, int.MaxValue / 2);
            _out.WriteLine($"rim cell {rim.Value} at ({rimX:0}, {rimY:0}, 0)");
        }

        [Fact]
        public void Routes_and_turns_at_x32_and_x64_distances_cost_the_route_and_the_zoom_grants_nothing()
        {
            VoxelPlanet.FloorPoint(Start, out double sx, out double sy, out double sz);
            foreach (var (metres, tier) in new[] { (100.0, 1), (250.0, 1) })
            {
                var target = S.NearestCell0(sx + metres, sy, sz, 8.0);
                Assert.True(target.HasValue, $"a cell {metres} m out");
                var plan = VoxelRoute.Find(S, Start, target.Value);
                Assert.True(plan.Ok, plan.Refusal);
                Assert.Equal(plan.StepCosts.Sum(c => (long)c), plan.CostDm);
                var w = new VoxelWalker(S, Start, tier);
                var step = w.Issue(target.Value);
                Assert.True(step.Accepted, step.Note);
                int turns = 1;
                while (w.HasOrder && turns < 100) { w.AdvanceTurn(tier); turns++; }
                Assert.False(w.HasOrder);
                Assert.Equal(target.Value, w.Position);
                Assert.Equal(plan.CostDm, w.TotalSpentDm);                   // spent = the route's metres
                long budget = VoxelLedger.TurnBudgetDm(tier);
                int need = (int)Math.Ceiling(plan.CostDm / (double)budget);
                Assert.InRange(turns, need, need + 1);                       // whole steps: one turn more at most
                _out.WriteLine($"{metres} m: {plan.StepCount} steps, {VoxelLedger.Metres(plan.CostDm)}, {turns} turns of {VoxelLedger.Metres(budget)}");
            }
        }

        [Fact]
        public void The_whole_body_at_level_17_is_real_boxes_whose_extent_is_the_spheroid()
        {
            const int k = 17;
            double s = VoxelPlanet.CubeEdge(k);
            int o = (int)Math.Ceiling(S.EqRadius / s) + 2;
            var faces = new List<VoxelFace>();
            S.CollectFacesBox(k, -o, o, -o, o, -o, o, null, null, faces);
            Assert.Equal(faces.Count, faces.Select(Key).Distinct().Count());
            Assert.All(faces, f => Assert.True(Exposed(S, f)));
            Assert.Equal(6, faces.Select(f => f.Dir).Distinct().Count());
            int x0 = faces.Min(f => f.X), x1 = faces.Max(f => f.X), y0 = faces.Min(f => f.Y), y1 = faces.Max(f => f.Y), z0 = faces.Min(f => f.Z), z1 = faces.Max(f => f.Z);
            double ex = (x1 - x0 + 1) * s, ey = (y1 - y0 + 1) * s, ez = (z1 - z0 + 1) * s;
            Assert.InRange(ex, 2 * S.EqRadius - 2 * s, 2 * S.EqRadius + 2 * s);
            Assert.InRange(ez, 2 * S.EqRadius - 2 * s, 2 * S.EqRadius + 2 * s);
            Assert.InRange(ey, 2 * S.PolarRadius - 2 * s, 2 * S.PolarRadius + 2 * s);
            // closed: every solid cube's exposed faces, cube by cube over the whole box, are the ones collected
            var set = new HashSet<(int, int, int, int)>(faces.Select(Key));
            int expected = 0, missing = 0;
            for (int x = -o; x <= o; x++)
                for (int y = -o; y <= o; y++)
                    for (int z = -o; z <= o; z++)
                    {
                        if (!S.Solid(k, x, y, z)) continue;
                        for (byte dir = 0; dir < 6; dir++)
                        {
                            var f = new VoxelFace(k, x, y, z, dir, 0);
                            if (!Exposed(S, f)) continue;
                            expected++;
                            if (!set.Contains(Key(f))) missing++;
                        }
                    }
            Assert.Equal(expected, faces.Count);
            Assert.Equal(0, missing);
            _out.WriteLine($"level {k}: {faces.Count} faces; cubes x {x0}..{x1}, y {y0}..{y1}, z {z0}..{z1}; extent {ex / 1000:0} x {ey / 1000:0} x {ez / 1000:0} km");
        }

        [Theory]
        [InlineData("start, level 0, ring 0 (the board inside)", 0, 0.0, 48.0, 0)]
        [InlineData("start, level 0, ring 48-96 m", 0, 48.0, 96.0, 0)]
        [InlineData("start, level 3, ring 192-384 m", 3, 192.0, 384.0, 0)]
        [InlineData("rim, level 0, ring 0", 0, 0.0, 48.0, 1)]
        [InlineData("rim, level 4, ring 0", 4, 0.0, 768.0, 1)]
        [InlineData("rim, level 8, ring 6-12 km", 8, 6144.0, 12288.0, 1)]
        [InlineData("equator, level 0, ring 0", 0, 0.0, 48.0, 2)]
        public void A_drawn_ring_is_exactly_the_cube_rules_exposed_faces_round_its_centre(string label, int k, double rIn, double rOut, int where)
        {
            double fx, fy, fz;
            if (where == 0) VoxelPlanet.FloorPoint(Start, out fx, out fy, out fz);
            else if (where == 1) { fx = FortyFive(S); fy = S.SurfaceHeight(fx); fz = 0; } // round 33: the lens's 45-degree place on +X
            else { fx = S.EqRadius; fy = 0; fz = 0; }                                        // the rim's edge on the equator plane
            double s = VoxelPlanet.CubeEdge(k);
            var faces = new List<VoxelFace>();
            S.CollectFacesRing(k, fx, fy, fz, rIn, rOut, null, faces);
            var set = new HashSet<(int, int, int, int)>(faces.Select(Key));
            Assert.Equal(faces.Count, set.Count);                       // no face twice (two views' columns can share a cube)
            Assert.All(faces, f => Assert.True(Exposed(S, f)));          // nothing that is not an exposed face of a solid cube
            int r = (int)Math.Ceiling(rOut / s) + 2;
            int cx = (int)Math.Floor(fx / s), cy = (int)Math.Floor(fy / s), cz = (int)Math.Floor(fz / s);
            double inner = rIn > 0 ? rIn + 2 * s : 0, outer = rOut - 2 * s;
            int expected = 0, missing = 0;
            for (int x = cx - r; x <= cx + r; x++)
                for (int z = cz - r; z <= cz + r; z++)
                    for (int y = cy - r; y <= cy + r; y++)
                    {
                        double px = (x + 0.5) * s - fx, py = (y + 0.5) * s - fy, pz = (z + 0.5) * s - fz;
                        double d = Math.Sqrt(px * px + py * py + pz * pz);
                        if (d < inner || d > outer || !S.Solid(k, x, y, z)) continue;
                        for (byte dir = 0; dir < 6; dir++)
                        {
                            var f = new VoxelFace(k, x, y, z, dir, 0);
                            if (!Exposed(S, f)) continue;
                            expected++;
                            if (!set.Contains(Key(f))) missing++;
                        }
                    }
            Assert.True(expected > 1000, $"{label}: {expected} faces expected");
            Assert.Equal(0, missing);
            _out.WriteLine($"{label}: {faces.Count} faces drawn; the cube rule's {expected} inside the annulus (2-cube margin) all present");
        }

        [Fact]
        public void The_demos_ring_set_per_camera_level_is_bounded_and_never_empty()
        {
            var start = Start;
            VoxelPlanet.FloorPoint(start, out double fx, out double fy, out double fz);
            var rows = new List<string>();
            for (int k = 0; k <= 23; k++)
            {
                int L = VoxelZoom.DrawnLevel(S, k);
                double s = VoxelPlanet.CubeEdge(L), d = VoxelZoom.CameraDistance(S, k);
                bool global = VoxelZoom.CentreBlend(S, k) >= 0.999 || 48 * s >= S.EqRadius;
                var faces = new List<VoxelFace>();
                int rings = 0;
                if (global)
                {
                    int o = (int)Math.Ceiling(S.EqRadius / s) + 2;
                    S.CollectFacesBox(L, -o, o, -o, o, -o, o, null, null, faces);
                    rings = 1;
                }
                else
                {
                    double h = Math.Max(1.0, d * Math.Sin(55 * Math.PI / 180)), rc = S.Lens.PoleCurvatureRadius; // round 33: the lens's (from the data)
                    double horizon = Math.Sqrt(2 * rc * h + h * h) + d;
                    for (int j = 0; ; j++)
                    {
                        int Lj = L + j; if (Lj > S.Top) break;
                        double sj = VoxelPlanet.CubeEdge(Lj), rOut = 48 * sj, rIn = j == 0 ? 0 : rOut / 2;
                        if (rIn > horizon) break;
                        S.CollectFacesRing(Lj, fx, fy, fz, rIn, rOut, null, faces);
                        rings++;
                        if (rOut >= 2.2 * S.EqRadius || Lj >= VoxelZoom.MaxDrawnLevel + 2) break;
                    }
                }
                Assert.InRange(faces.Count, 1, 60_000);
                rows.Add($"k{k}: L{L} {(global ? "whole" : rings + " rings")} {faces.Count}");
            }
            _out.WriteLine(string.Join(" | ", rows));
        }

        [Fact]
        public void The_caches_are_bounded_at_their_cap()
        {
            var p = AstronomyFiles.NewScaled();
            int asked = 0;
            for (int c = -330; c < 330 && asked <= VoxelPlanet.CacheBound + 10_000; c++)
                for (int r = -330; r < 330; r++) { p.FloorsOf(6, VoxelView.Top, c, r); asked++; }
            Assert.True(asked > VoxelPlanet.CacheBound);
            Assert.InRange(p.FloorsCached, 1, VoxelPlanet.CacheBound);
            Assert.True(p.CacheClears >= 1);
            _out.WriteLine($"asked {asked} columns: {p.FloorsCached} cached, {p.CacheClears} clears");
        }

        [Fact]
        public void The_camera_ladder_whole_world_at_24_headroom_to_30_and_the_drawn_levels()
        {
            for (int k = 0; k <= 6; k++) Assert.Equal(18.0 * (1 << k), VoxelZoom.CameraDistance(S, k), 6);
            // round 33: the whole-world distance is derived from the data and the field of view (round 30 typed 11,000 km for its body);
            // r2: what it frames is FrameRadius - the body and the Ring, the larger
            double whole = VoxelZoom.WholeWorldDistance(S);
            Assert.Equal(VoxelZoom.WholeWorldFramingMargin * S.FrameRadius / Math.Sin(VoxelZoom.FovDeg * Math.PI / 360.0), whole, 6);
            Assert.Equal(whole, VoxelZoom.CameraDistance(S, 24), 3);
            for (int k = 25; k <= 30; k++) Assert.Equal(whole * (1 << (k - 24)), VoxelZoom.CameraDistance(S, k), 3);
            for (int k = 7; k <= 30; k++) Assert.True(VoxelZoom.CameraDistance(S, k) > VoxelZoom.CameraDistance(S, k - 1));
            // the drawn levels (round 30 pinned them for its body; they follow the camera's distance): the camera level itself to x64,
            // then never coarser than the camera level, never past MaxDrawnLevel, never finer as the camera rises; at the whole-world
            // view the framed sphere some 40 to 120 of its cubes across; above it one level coarser per camera level up to the cap
            for (int k = 0; k <= 6; k++) Assert.Equal(k, VoxelZoom.DrawnLevel(S, k));
            for (int k = 1; k <= 30; k++)
            {
                int d = VoxelZoom.DrawnLevel(S, k);
                Assert.InRange(d, VoxelZoom.DrawnLevel(S, k - 1), Math.Min(k, VoxelZoom.MaxDrawnLevel));
            }
            int d24 = VoxelZoom.DrawnLevel(S, 24);
            Assert.InRange(2 * S.FrameRadius / VoxelPlanet.CubeEdge(d24), 40.0, 120.0); // r2: the framed sphere (body and Ring) across
            for (int k = 25; k <= 30; k++) Assert.Equal(Math.Min(VoxelZoom.MaxDrawnLevel, d24 + (k - 24)), VoxelZoom.DrawnLevel(S, k));
            _out.WriteLine("drawn levels k 0..30: " + string.Join(" ", Enumerable.Range(0, 31).Select(k => VoxelZoom.DrawnLevel(S, k))) + $"; whole-world camera {whole / 1000:#,0} km");
            Assert.Equal(0.0, VoxelZoom.CentreBlend(S, 18), 9);
            Assert.Equal(1.0, VoxelZoom.CentreBlend(S, 23), 9);
            // the pilot's ladder is round 29's
            var pilot = new VoxelPlanet();
            for (int k = 0; k <= 8; k++)
            {
                Assert.Equal(18.0 * (1 << Math.Min(k, 6)), VoxelZoom.CameraDistance(pilot, k), 6);
                Assert.Equal(k, VoxelZoom.DrawnLevel(pilot, k));
            }
        }
    }
}
