using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LedgeRPG.Wheel;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 37 (the owner: "a water world as a default ... continents in those 12 locations ... extra land proportionate to their
    /// earth or Metal values. Metal might go more tall, Earth might go more wide ... a landmass that also has an Ela color ... wetter ...
    /// an inland lake ... clouds ... an overall smoother surface"): the Wheel-driven geography (PlanetGeography) and its place in the
    /// cube planet (occupancy, the drawn faces, the hits, the hex ground, the shaped meshes). Reports go to LEDGE_R37_REPORT_DIR.
    public class PlanetGeographyTests
    {
        private readonly ITestOutputHelper _out;
        public PlanetGeographyTests(ITestOutputHelper output) { _out = output; }

        private static readonly Lazy<VoxelPlanet> GeoPlanet = new Lazy<VoxelPlanet>(() => VoxelPlanet.Scaled(AstronomyFiles34.Data, true));
        private static readonly Lazy<VoxelPlanet> PlainPlanet = new Lazy<VoxelPlanet>(() => VoxelPlanet.Scaled(AstronomyFiles34.Data, false));
        private const double L17 = 131072.0, L20 = 1048576.0;

        private static string Report(string name, string text)
        {
            string dir = Environment.GetEnvironmentVariable("LEDGE_R37_REPORT_DIR");
            if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, name), text.Replace("\r\n", "\n")); }
            return text;
        }

        /// Per first-tier wheel (its world sector's colour): the share of its disc that is land, that is lake, the land's mean and 90th
        /// percentile heights (km), the mean Air share; sampled on a polar grid inside the disc at the given cell.
        public sealed class AnchorStats { public string Name; public double X, Y, Land, Lake, MeanKm, P90Km, Air, LakeOfLand; }

        public static List<AnchorStats> Anchors(PlanetGeography g, double cell)
        {
            var list = new List<AnchorStats>();
            for (int j = 0; j < 12; j++)
            {
                g.AnchorCentre(j, out double cx, out double cy);
                int n = 0, land = 0, lake = 0; double air = 0; var hs = new List<double>();
                for (int a = 0; a < 36; a++)
                    for (int b = 1; b <= 12; b++)
                    {
                        double rr = g.FirstTierRadius * b / 12.5, th = 2 * Math.PI * a / 36;
                        g.At(cx + rr * Math.Cos(th), cy + rr * Math.Sin(th), cell, out var s);
                        n++; air += s.Air;
                        if (s.Biome == PlanetGeography.Biome.Lake) lake++;
                        if (s.Land) { land++; hs.Add(s.Height / 1000); }
                    }
                hs.Sort();
                list.Add(new AnchorStats
                {
                    Name = g.AnchorName(j), X = cx / 1000, Y = cy / 1000, Land = (double)land / n, Lake = (double)lake / n, Air = air / n,
                    MeanKm = hs.Count > 0 ? hs.Average() : 0, P90Km = hs.Count > 0 ? hs[(int)(0.9 * (hs.Count - 1))] : 0,
                    LakeOfLand = land + lake > 0 ? (double)lake / (land + lake) : 0,
                });
            }
            return list;
        }

        public static double WaterFraction(PlanetGeography g, double cell, int n, out int samples)
        {
            int water = 0; samples = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double x = -g.Rim + (i + 0.5) * 2 * g.Rim / n, y = -g.Rim + (j + 0.5) * 2 * g.Rim / n;
                    if (x * x + y * y > g.Rim * g.Rim) continue;
                    samples++;
                    g.At(x, y, cell, out var s);
                    if (!s.Land) water++;
                }
            return (double)water / samples;
        }

        [Fact]
        public void The_geography_is_deterministic()
        {
            var a = new PlanetGeography(); var b = new PlanetGeography();
            ulong h = 1469598103934665603UL;
            int land = 0;
            for (int i = 0; i < 4000; i++)
            {
                double x = ((i * 7919) % 3200 - 1600) * 10e3, y = ((i * 104729) % 3200 - 1600) * 10e3, cell = 1 << (8 + i % 13);
                a.At(x, y, cell, out var s1); b.At(x, y, cell, out var s2);
                Assert.Equal(s1.Height, s2.Height); Assert.Equal(s1.Biome, s2.Biome); Assert.Equal(s1.Air, s2.Air); Assert.Equal(s1.Potential, s2.Potential);
                if (s1.Land) land++;
                h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(s1.Height) ^ s1.Biome) * 1099511628211UL;
            }
            _out.WriteLine(Report("r37-determinism.txt", $"4,000 places at cells 256 m to 1,048,576 m: two instances agree on every field; {land} on land; digest {h:x16}\n"));
        }

        [Fact]
        public void A_water_world_with_twelve_continents_and_the_elements_doing_what_they_say()
        {
            var g = new PlanetGeography();
            double water = WaterFraction(g, L17, 240, out int samples);
            var st = Anchors(g, L17);
            double Median(Func<AnchorStats, double> f, params string[] except) { var v = st.Where(a => !except.Contains(a.Name)).Select(f).OrderBy(t => t).ToList(); return v[v.Count / 2]; }
            AnchorStats A(string name) => st.First(a => a.Name == name);
            var sb = new StringBuilder();
            sb.AppendLine($"Water fraction of the northern face (inside the rim), {samples} places on a grid, at 131 km cubes (level 17): {water:0.000}");
            sb.AppendLine("| first-tier wheel (its world sector) | centre (km) | land | lake | lake share of its water+land | mean land height (km) | 90th pct (km) | mean Air share | came out |");
            sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---|");
            foreach (var a in st)
            {
                string kind = a.Land < 0.15 ? "sea (no continent)" : a.LakeOfLand >= 0.2 ? "land with a large inland lake" : a.Lake > 0 ? "land with lakes" : "land";
                sb.AppendLine($"| {a.Name} | ({a.X:#,0}, {a.Y:#,0}) | {a.Land:0.00} | {a.Lake:0.00} | {a.LakeOfLand:0.00} | {a.MeanKm:0} | {a.P90Km:0} | {a.Air:0.000} | {kind} |");
            }
            int continents = st.Count(a => a.Land >= 0.15);
            double earthWide = A("Yun").Land, earthMedian = Median(a => a.Land, "Yun");
            double metalTall = A("Wim").MeanKm, metalMedian = Median(a => a.MeanKm, "Wim");
            double wetEla = A("Ela").LakeOfLand, wetBiz = A("Biz").LakeOfLand, wetMedian = Median(a => a.LakeOfLand, "Ela", "Biz");
            double airPfi = A("Pfi").Air, airQuae = A("Quae").Air, airMedian = Median(a => a.Air, "Pfi", "Quae");
            sb.AppendLine($"Continents (land >= 0.15 of the disc): {continents} of 12");
            sb.AppendLine($"Earth -> wider: the Yun (Earth) wheel's land {earthWide:0.00} against the others' median {earthMedian:0.00}");
            sb.AppendLine($"Metal -> taller: the Wim (Metal) wheel's mean land height {metalTall:0} km against the others' median {metalMedian:0} km");
            sb.AppendLine($"Water -> wetter: the Ela and Biz (Water) wheels' lake share {wetEla:0.00} and {wetBiz:0.00} against the others' median {wetMedian:0.00}");
            sb.AppendLine($"Air -> clouds: the Pfi and Quae (Air) wheels' Air share {airPfi:0.000} and {airQuae:0.000} against the others' median {airMedian:0.000}");
            // controls: places that must show none of it
            int controlLand = 0, controlN = 0;
            // round 37 review: the between-continents control was at 14,708 km, past the Wheel's reach; now midway between the Ela and
            // Biz wheels at 12,500 km, inside it (the full sea-between-continents check is The_continents_carry_across_levels...)
            g.AnchorCentre(0, out double g0x, out double g0y); g.AnchorCentre(1, out double g1x, out double g1y);
            double gl = Math.Sqrt((g0x + g1x) * (g0x + g1x) + (g0y + g1y) * (g0y + g1y));
            foreach (var (x, y) in new[] { (0.0, 0.0), (900e3, 400e3), (-600e3, -800e3), (14800e3, 0.0), (0.0, -15500e3), ((g0x + g1x) / gl * 12500e3, (g0y + g1y) / gl * 12500e3) })
            {
                g.At(x, y, L17, out var s); controlN++;
                if (s.Land || s.Biome == PlanetGeography.Biome.Lake) controlLand++;
            }
            var p = GeoPlanet.Value;
            double southLift = p.GeoLift(17, 9907e3, -1000e3, 5720e3);
            sb.AppendLine($"Controls (the calm sea round the pole, the sea band past the wheels' reach, between two continents): {controlLand} of {controlN} show land or lake; the southern face's lift under the Yun wheel: {southLift} m");
            _out.WriteLine(Report("r37-geography.md", sb.ToString()));
            Assert.InRange(water, 0.65, 0.92);
            Assert.Equal(12, continents);
            Assert.True(earthWide > earthMedian + 0.03, "Earth should widen");
            Assert.True(metalTall > 1.15 * metalMedian, "Metal should raise");
            Assert.True(wetBiz > wetMedian && wetEla > wetMedian, "Water should wet");
            Assert.True(airPfi > airMedian && airQuae > airMedian, "Air should be where the Air wheels are");
            Assert.Equal(0, controlLand);
            Assert.Equal(0.0, southLift);
        }

        [Fact]
        public void The_geography_body_has_its_own_pinned_digest_and_the_plain_lens_keeps_its_own()
        {
            string geo = GeoPlanet.Value.Digest(), plain = PlainPlanet.Value.Digest();
            _out.WriteLine(Report("r37-digests.txt", $"the scaled body with the geography: {geo}; without (round 36's lens): {plain}\n"));
            Assert.Equal("7235629ce6b2c01b", geo);
            Assert.Equal(VoxelRound34Tests.ExpectedFlatDigest, plain);
        }

        /// Round 37 review (both reviewers: an enclosed hole through the body on the default planet): every drawn face stands on a cube
        /// the body contains, and every wall down to a lower neighbour is drawn all the way down (no band missing). Rings drawn as the
        /// player draws them (ParentEdge, Skirts) at levels 15-17 over a Yun-chain island (where b6's k21 pan frame showed the hole), a
        /// lake edge on the Biz wheel, the Wim mountain and the Yun coast.
        [Fact]
        public void The_drawn_ground_has_no_face_on_air_and_no_gap_in_its_walls()
        {
            var p = GeoPlanet.Value; var g = p.Geo;
            var sites = new List<(string name, double x, double z)>();
            double ang = Math.PI / 6, rIsl = LedgeWheel.ChildDist * Math.Pow(LedgeWheel.RingStep, 2) * g.Reach;
            sites.Add(("Yun-chain island (ring 2)", rIsl * Math.Cos(ang), rIsl * Math.Sin(ang)));
            g.AnchorCentre(1, out double bx, out double bz); sites.Add(("Biz (lakes)", bx, bz));
            g.AnchorCentre(8, out double wx, out double wz); sites.Add(("Wim (mountains)", wx, wz));
            g.AnchorCentre(2, out double yx, out double yz); sites.Add(("Yun (outer coast)", yx * 1.18, yz * 1.18));
            // round 37 review (b7 ran out of memory at the finer levels): levels 3, 9 and 12 too, each ring round the DRAWN ground over the
            // site, its faces against round 36's body's same ring (the finer levels must not draw walls thousands of cubes tall)
            var sb = new StringBuilder("| site | level | faces (round 36's body, same ring) | top faces on air: inside the rim band / within 2 cubes of the rim (round 36's body) | side on air | wall gaps (a solid cube in a wall's range with no face) | tallest wall (cubes) |\n|---|---:|---:|---|---:|---:|---:|\n");
            var q = PlainPlanet.Value;
            int bad = 0; double worstRatio = 0; int worstWall = 0;
            foreach (var (name, x, z) in sites)
                foreach (int L in new[] { 3, 9, 12, 15, 16, 17 })
                {
                    double s = VoxelPlanet.CubeEdge(L), r = Math.Sqrt(x * x + z * z);
                    double bare = p.SurfaceHeight(Math.Min(r, p.Lens.RimRadius)), ground = p.GroundOver(L, x, z);
                    double y = double.IsNaN(ground) ? bare : ground;
                    var faces = new List<VoxelFace>();
                    p.CollectFacesRing(L, x, y, z, 0, 40 * s, null, faces, new RingOptions { ParentEdge = true, Skirts = true });
                    var a = VoxelWallAudit.Audit(p, faces, 4);
                    // top faces on an air cube, split: inside, or within 2 cubes of the rim (round 36's known one-cube rim ledges)
                    int topAirIn = 0, topAirRim = 0;
                    foreach (var f in faces)
                    {
                        if (f.Dir != 2 || p.Solid(L, f.X, f.Y, f.Z)) continue;
                        double fr = Math.Sqrt(((f.X + 0.5) * s) * ((f.X + 0.5) * s) + ((f.Z + 0.5) * s) * ((f.Z + 0.5) * s));
                        if (fr > p.Lens.RimRadius - 2 * s) topAirRim++; else topAirIn++;
                    }
                    var plainFaces = new List<VoxelFace>();
                    q.CollectFacesRing(L, x, bare, z, 0, 40 * s, null, plainFaces, new RingOptions { ParentEdge = true, Skirts = true });
                    int plainTopAir = plainFaces.Count(f => f.Dir == 2 && !q.Solid(L, f.X, f.Y, f.Z));
                    // wall continuity: for each drawn Top-view top face, toward each lower neighbour, every solid cube of the wall has its face
                    var set = new HashSet<(int, int, int, byte)>(faces.Select(f => (f.X, f.Y, f.Z, f.Dir)));
                    int gaps = 0, tallest = 0;
                    foreach (var f in faces)
                    {
                        if (f.Dir != 2) continue;
                        int fl = f.Y + 1;
                        foreach (var (dx, dz, dir) in new[] { (1, 0, (byte)0), (-1, 0, (byte)1), (0, 1, (byte)4), (0, -1, (byte)5) })
                        {
                            VoxelViews.ToView(VoxelView.Top, f.X + dx, 0, f.Z + dz, out int na, out int nb, out int _);
                            VoxelViews.ColumnOf(na, nb, out int nc, out int nr);
                            int fn = p.ShapeFloor(L, VoxelView.Top, nc, nr);
                            if (fn == VoxelPlanet.NoColumn || fn >= fl) continue;
                            tallest = Math.Max(tallest, fl - fn);
                            for (int u = fn; u <= fl - 1; u++)
                                if (p.Solid(L, f.X, u, f.Z) && !p.Solid(L, f.X + dx, u, f.Z + dz) && !set.Contains((f.X, u, f.Z, dir))) gaps++;
                        }
                    }
                    bad += topAirIn + a.SideOnAir + gaps + Math.Max(0, topAirRim - plainTopAir);
                    worstRatio = Math.Max(worstRatio, (double)faces.Count / Math.Max(1, plainFaces.Count)); worstWall = Math.Max(worstWall, tallest);
                    sb.AppendLine($"| {name} | {L} | {a.Faces} ({plainFaces.Count}) | {topAirIn} / {topAirRim} ({plainTopAir}) | {a.SideOnAir} | {gaps} | {tallest} |");
                }
            sb.AppendLine($"\nthe most faces against round 36's body's same ring: {worstRatio:0.00} times; the tallest wall {worstWall} cubes");
            _out.WriteLine(Report("r37-closure.md", sb.ToString()));
            Assert.Equal(0, bad);
            Assert.True(worstRatio <= 4.0 && worstWall <= 64, "the finer levels draw no walls thousands of cubes tall (b7 ran out of memory)");
        }

        [Fact]
        public void More_Earth_or_Metal_in_the_card_makes_more_land_or_more_height()
        {
            // monotone through the card's own editable settings: earth_width and metal's at_world_size raised by half
            var baseCfg = WheelConfig.Reference();
            Assert.Null(baseCfg.TrySet("FEATURES.earth_width.at_world_size", "4500", out var moreEarth));
            Assert.Null(baseCfg.TrySet("FEATURES.metal.at_world_size", "0.45", out var moreMetal));
            var g0 = new PlanetGeography(baseCfg); var gE = new PlanetGeography(moreEarth); var gM = new PlanetGeography(moreMetal);
            double w0 = WaterFraction(g0, L17, 160, out _), wE = WaterFraction(gE, L17, 160, out _);
            var a0 = Anchors(g0, L17); var aM = Anchors(gM, L17);
            double h0 = a0.Average(a => a.MeanKm), hM = aM.Average(a => a.MeanKm);
            _out.WriteLine(Report("r37-monotone.txt", $"earth_width at_world_size 3000 -> 4500: water fraction {w0:0.000} -> {wE:0.000}\nmetal at_world_size 0.30 -> 0.45: mean land height over the 12 wheels {h0:0.0} km -> {hM:0.0} km\n"));
            Assert.True(wE < w0, "more Earth, more land");
            Assert.True(hM > h0, "more Metal, more height");
        }

        [Fact]
        public void Coarse_shapes_hold_and_finer_cubes_add_detail()
        {
            var g = new PlanetGeography();
            int n = 0, agree = 0, coarseEdges = 0, fineEdges = 0;
            for (int j = -60; j <= 60; j++)
            {
                bool prevC = false, prevF = false;
                for (int i = -60; i <= 60; i++)
                {
                    double x = i * 120e3 + 9900e3 * 0, y = j * 120e3;
                    if (x * x + y * y > g.Reach * g.Reach) continue;
                    g.At(x, y, L20, out var c); g.At(x, y, L17, out var f);
                    n++; if (c.Land == f.Land) agree++;
                    if (i > -60 && c.Land != prevC) coarseEdges++;
                    if (i > -60 && f.Land != prevF) fineEdges++;
                    prevC = c.Land; prevF = f.Land;
                }
            }
            double share = (double)agree / n;
            _out.WriteLine(Report("r37-multiscale.txt", $"{n} places: land/sea the same at 1,049 km cubes (level 20) and 131 km cubes (level 17) at {share:0.000}; coastline crossings along rows: {coarseEdges} coarse, {fineEdges} fine\n"));
            Assert.True(share >= 0.85, "the coarse view keeps the large shapes");
            Assert.True(fineEdges >= coarseEdges, "the finer view adds coastline detail");
        }

        /// Round 37 review: the multiscale measure covered only a central square (no continent's centre) and no level boundary, and the
        /// open-ocean control sat in the calm sea round the pole (where the sampler returns before the Wheel runs). Here: every first-tier
        /// wheel's disc, land/sea and height compared between levels 17, 18, 19 and 20 (the regional to orbital views), the drawn floor's
        /// step where a ring of one level meets the next (15/16, 17/18, 19/20) against the plain lens's own step there, and the open sea
        /// between the continents inside the Wheel's reach, where the Wheel runs and finds no continent.
        [Fact]
        public void The_continents_carry_across_levels_and_the_sea_between_them_comes_from_the_wheel()
        {
            var g = new PlanetGeography();
            var sb = new StringBuilder();
            double[] cells = { L17, 2 * L17, 4 * L17, L20 };
            var pairs = new[] { (0, 1), (1, 2), (2, 3), (0, 3) };
            int n = 0; var agree = new int[pairs.Length]; var diffs = new List<double>[pairs.Length];
            for (int q = 0; q < pairs.Length; q++) diffs[q] = new List<double>();
            for (int j = 0; j < 12; j++)
            {
                g.AnchorCentre(j, out double cx, out double cy);
                int nj = 0; var aj = new int[pairs.Length];
                for (int a = 0; a < 36; a++)
                    for (int b = 0; b <= 12; b++)
                    {
                        if (b == 0 && a > 0) continue;
                        double rr = g.FirstTierRadius * b / 12.5, th = 2 * Math.PI * a / 36;
                        double x = cx + rr * Math.Cos(th), y = cy + rr * Math.Sin(th);
                        var smp = new PlanetGeography.Sample[cells.Length];
                        for (int c = 0; c < cells.Length; c++) g.At(x, y, cells[c], out smp[c]);
                        n++; nj++;
                        for (int q = 0; q < pairs.Length; q++)
                        {
                            var f = smp[pairs[q].Item1]; var co = smp[pairs[q].Item2];
                            if (f.Land == co.Land) { agree[q]++; aj[q]++; }
                            diffs[q].Add(Math.Abs(f.Height - co.Height) / cells[pairs[q].Item2]);
                        }
                    }
                sb.Append($"{g.AnchorName(j),-5} {nj} places: land/sea the same at L17/L18 {(double)aj[0] / nj:0.000}, L18/L19 {(double)aj[1] / nj:0.000}, L19/L20 {(double)aj[2] / nj:0.000}, L17/L20 {(double)aj[3] / nj:0.000}\n");
            }
            string[] names = { "L17/L18", "L18/L19", "L19/L20", "L17/L20" };
            var share = new double[pairs.Length];
            for (int q = 0; q < pairs.Length; q++)
            {
                share[q] = (double)agree[q] / n;
                var d = diffs[q]; d.Sort();
                sb.Append($"all twelve discs, {names[q]}: land/sea the same at {share[q]:0.000}; height difference in the coarser level's cubes mean {d.Average():0.000}, p95 {d[(int)(0.95 * (d.Count - 1))]:0.000}, max {d[d.Count - 1]:0.000}\n");
            }
            // the drawn floor's step at a ring boundary: a level-k column's floor against the level-(k+1) column holding its footprint centre
            var p = GeoPlanet.Value; var plain = PlainPlanet.Value;
            foreach (int k in new[] { 15, 17, 19 })
            {
                double s = VoxelPlanet.CubeEdge(k), s1 = VoxelPlanet.CubeEdge(k + 1);
                var geoSteps = new List<double>(); var plainSteps = new List<double>();
                for (int j = 0; j < 12; j++)
                {
                    g.AnchorCentre(j, out double cx, out double cy);
                    for (int a = 0; a < 36; a++)
                        for (int b = 1; b <= 6; b++)
                        {
                            double rr = g.FirstTierRadius * b / 6.5, th = 2 * Math.PI * a / 36;
                            double x = cx + rr * Math.Cos(th), y = cy + rr * Math.Sin(th);
                            VoxelViews.ToView(VoxelView.Top, (int)Math.Floor(x / s), 0, (int)Math.Floor(y / s), out int ta, out int tb, out int _);
                            VoxelViews.ColumnOf(ta, tb, out int c, out int r);
                            VoxelViews.FootprintCentre(c, r, out int fa, out int fb);
                            VoxelViews.ToView(VoxelView.Top, (int)Math.Floor(fa * s / s1), 0, (int)Math.Floor(fb * s / s1), out int pa, out int pb, out int _);
                            VoxelViews.ColumnOf(pa, pb, out int c1, out int r1);
                            geoSteps.Add(Math.Abs(p.ShapeFloor(k, VoxelView.Top, c, r) * s - p.ShapeFloor(k + 1, VoxelView.Top, c1, r1) * s1) / s1);
                            plainSteps.Add(Math.Abs(plain.ShapeFloor(k, VoxelView.Top, c, r) * s - plain.ShapeFloor(k + 1, VoxelView.Top, c1, r1) * s1) / s1);
                        }
                }
                geoSteps.Sort(); plainSteps.Sort();
                sb.Append($"level {k}/{k + 1} ring boundary over the twelve discs ({geoSteps.Count} columns): the floor's step in level-{k + 1} cubes mean {geoSteps.Average():0.00}, p95 {geoSteps[(int)(0.95 * (geoSteps.Count - 1))]:0.00}, max {geoSteps[geoSteps.Count - 1]:0.00} with the geography; the plain lens mean {plainSteps.Average():0.00}, p95 {plainSteps[(int)(0.95 * (plainSteps.Count - 1))]:0.00}, max {plainSteps[plainSteps.Count - 1]:0.00}\n");
            }
            // the open sea between the continents, inside the Wheel's reach and outside the calm sea round the pole
            var buf = new LedgeWheel.WheelBuffer();
            int gaps = 0, gapSea = 0, gapRan = 0, gapFirstTier = 0;
            for (int j = 0; j < 12; j++)
            {
                g.AnchorCentre(j, out double ax, out double ay); g.AnchorCentre((j + 1) % 12, out double bx, out double by);
                double mx = ax + bx, my = ay + by, ml = Math.Sqrt(mx * mx + my * my);
                foreach (double d in new[] { 9000e3, 12500e3 })
                {
                    double x = mx / ml * d, y = my / ml * d;
                    var zone = LedgeWheel.WheelsAt(x, y, L17, g.Config, buf);
                    bool firstTier = false;
                    for (int i = 1; i < buf.Count; i++) if (Math.Abs(buf[i].Radius - g.FirstTierRadius) < 1.0) firstTier = true;
                    g.At(x, y, L17, out var smp);
                    gaps++;
                    if (zone == LedgeWheel.Zone.Wheels && buf.Count >= 1) gapRan++;
                    if (firstTier) gapFirstTier++;
                    if (!smp.Land && smp.Biome != PlanetGeography.Biome.Lake && smp.Height == 0) gapSea++;
                }
            }
            sb.Append($"the sea between the continents: {gaps} places midway between neighbouring first-tier wheels at 9,000 and 12,500 km from the pole (inside the Wheel's reach of {g.Reach / 1000:0} km, beyond the calm sea's {(PlanetGeography.PoleCalmM + PlanetGeography.PoleFadeM) / 1000:0} km): the Wheel runs at {gapRan}, a first-tier wheel holds {gapFirstTier}, open sea at {gapSea}\n");
            _out.WriteLine(Report("r37-continuity.txt", sb.ToString()));
            Assert.True(share[0] >= 0.90 && share[1] >= 0.90 && share[2] >= 0.85, "neighbouring levels keep the continents' land and sea");
            Assert.True(share[3] >= 0.80, "the orbital level keeps the regional level's large shapes at every continent");
            Assert.True(gapRan == gaps && gapFirstTier == 0 && gapSea == gaps, "the sea between the continents comes from the Wheel finding no continent there");
        }

        [Fact]
        public void The_cubes_the_hits_and_the_hex_ground_agree_with_the_geography()
        {
            var p = GeoPlanet.Value; var q = PlainPlanet.Value; var g = p.Geo;
            // the highest top-view footprint centre on the Wim (Metal) wheel at level 17 (the floors are set at footprint centres)
            const int k = 17;
            double s = VoxelPlanet.CubeEdge(k);
            g.AnchorCentre(8, out double cx, out double cy);
            double best = -1, bx = 0, by = 0;
            for (int i = -26; i <= 26; i++)
                for (int j = -26; j <= 26; j++)
                {
                    double x = cx + i * s, y = cy + j * s;
                    VoxelViews.ToView(VoxelView.Top, (int)Math.Floor(x / s), 0, (int)Math.Floor(y / s), out int ta, out int tb, out int _);
                    VoxelViews.ColumnOf(ta, tb, out int tc, out int tr);
                    VoxelViews.FootprintCentre(tc, tr, out int fa, out int fb);
                    double h = p.GeoLift(k, fa * s, 1, fb * s);
                    if (h > best) { best = h; bx = fa * s + 0.5 * s; by = fb * s + 0.5 * s; }
                }
            int x0 = (int)Math.Floor(bx / s), z0 = (int)Math.Floor(by / s);
            VoxelViews.ToView(VoxelView.Top, x0, 0, z0, out int va, out int vb, out int _);
            VoxelViews.ColumnOf(va, vb, out int c, out int r);
            int fGeo = p.ShapeFloor(k, VoxelView.Top, c, r), fPlain = q.ShapeFloor(k, VoxelView.Top, c, r);
            VoxelViews.FootprintCentre(c, r, out int ac, out int bc);
            double lift = p.GeoLift(k, ac * s, 1, bc * s);
            var floors = p.FloorsOf(k, VoxelView.Top, c, r);
            // a straight-down ray over the footprint's centre, through the cubes as drawn
            double ox = ac * s + 0.25 * s, oz = bc * s + 0.25 * s, oy = (fGeo + 40) * s;
            bool hitGeo = p.RaycastBounded(k, ox, oy, oz, 0, -1, 0, 120 * s, (x, y, z) => p.Solid(k, x, y, z), out var hg, out double _, out double wyG, out double _);
            bool hitPlain = q.RaycastBounded(k, ox, oy, oz, 0, -1, 0, 120 * s, (x, y, z) => q.Solid(k, x, y, z), out var hp, out double _, out double wyP, out double _);
            // the drawn faces round it (the ring the player draws at camera level 20, round 36's options)
            var faces = new List<VoxelFace>();
            p.CollectFacesRing(k, ac * s, fGeo * s, bc * s, 0, 900e3, null, faces, new RingOptions { ParentEdge = true, Skirts = true });
            bool topDrawn = faces.Any(f => f.Dir == 2 && f.Y == fGeo - 1 && Math.Abs(f.X - x0) <= 2 && Math.Abs(f.Z - z0) <= 2);
            string text = $"The highest level-17 top-view footprint centre on the Wim (Metal) wheel: plan ({bx / 1000:#,0}, {by / 1000:#,0}) km, lifted {best / 1000:0} km\n" +
                          $"footprint ({c}, {r}) of the top view: the domain column's floor {fGeo} cubes with the geography, {fPlain} without (lift there {lift / 1000:0} km = {lift / s:0.0} cubes)\n" +
                          $"walk-cell floors there {string.Join(",", floors)}; solid just under the floor {p.Solid(k, x0, fGeo - 1, z0)}, above it {p.Solid(k, x0, fGeo, z0)}\n" +
                          $"a straight-down ray: hits cube y {(hitGeo ? hg.Cube.Y.ToString() : "none")} at {wyG / 1000:#,0.0} km with the geography, cube y {(hitPlain ? hp.Cube.Y.ToString() : "none")} at {wyP / 1000:#,0.0} km without ({(wyG - wyP) / 1000:0.0} km higher)\n" +
                          $"a drawn top face on the lifted floor within 2 cubes: {topDrawn} ({faces.Count} faces in the ring)\n";
            _out.WriteLine(Report("r37-agreement.txt", text));
            Assert.True(best > 3 * s, "a mountain several cubes tall");
            Assert.True(fGeo - fPlain >= (int)Math.Floor(lift / s) - 1, "the occupancy carries the lift");
            Assert.Contains(fGeo, floors);
            Assert.True(p.Solid(k, x0, fGeo - 1, z0) && !p.Solid(k, x0, fGeo, z0));
            Assert.True(hitGeo && hitPlain && hg.Cube.Y == fGeo - 1, "the hit lands on the lifted cubes");
            Assert.True(wyG - wyP > lift - 2 * s, "the hit is higher by the lift");
            Assert.True(topDrawn, "the drawn faces stand on the lifted floor");
        }

        /// The whole body as the player draws it at camera level 24 (level 20, every cube's own mesh shaped): the area-weighted mean angle
        /// between each drawn triangle and the true surface's normal under it, and the RMS distance of the shaped vertices from the true
        /// surface (cubes). Round 36 b5's body and rule (no geography, round 32's gains), the geography with round 32's gains, and the
        /// geography with round 37's surface-guided rule.
        [Fact]
        public void The_shaped_meshes_follow_the_true_surface_more_closely()
        {
            var rows = new List<string>();
            (double angle, double rms, int faces) Measure(VoxelPlanet p, bool guided)
            {
                const int L = 20;
                double s = VoxelPlanet.CubeEdge(L);
                CubeLocal.TrueDepth = guided ? (k, x, y, z) => p.Depth(x, y, z, out double _, out double _, out double _) + p.GeoLift(k, x, y, z) : (Func<int, double, double, double, double>)null;
                try
                {
                    var faces = new List<VoxelFace>();
                    p.CollectFacesRing(L, 0, p.PolarRadius, 0, 0, 3 * p.BoundingRadius, null, faces, new RingOptions { ParentEdge = true, Skirts = true });
                    var cache = new Dictionary<(int, int, int, int), CubeLocal.Corner>();
                    var pos = new List<float>(); var nrm = new List<float>(); var tri = new List<int>();
                    foreach (var f in faces) VoxelMesh.AppendDeformedFace(f, 0, 0, 0, (x, y, z) => p.Solid(L, x, y, z), null, cache, pos, nrm, tri);
                    double wsum = 0, asum = 0, d2 = 0; int nv = pos.Count / 3;
                    for (int t = 0; t + 2 < tri.Count; t += 3)
                    {
                        int i0 = tri[t] * 3, i1 = tri[t + 1] * 3, i2 = tri[t + 2] * 3;
                        double ax = pos[i1] - pos[i0], ay = pos[i1 + 1] - pos[i0 + 1], az = pos[i1 + 2] - pos[i0 + 2];
                        double bx = pos[i2] - pos[i0], by = pos[i2 + 1] - pos[i0 + 1], bz = pos[i2 + 2] - pos[i0 + 2];
                        double nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx, area = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (area < 1e-6) continue;
                        double cxm = (pos[i0] + pos[i1] + pos[i2]) / 3.0, cym = (pos[i0 + 1] + pos[i1 + 1] + pos[i2 + 1]) / 3.0, czm = (pos[i0 + 2] + pos[i1 + 2] + pos[i2 + 2]) / 3.0;
                        p.SurfaceNormal(cxm, cym, czm, out double sx, out double sy, out double sz);
                        double cos = (nx * sx + ny * sy + nz * sz) / area;
                        asum += area * Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180 / Math.PI; wsum += area;
                    }
                    for (int i = 0; i < nv; i++)
                    {
                        double d = (p.Depth(pos[3 * i], pos[3 * i + 1], pos[3 * i + 2], out double _, out double _, out double _) + p.GeoLift(L, pos[3 * i], pos[3 * i + 1], pos[3 * i + 2])) / s;
                        d2 += d * d;
                    }
                    return (asum / wsum, Math.Sqrt(d2 / nv), faces.Count);
                }
                finally { CubeLocal.TrueDepth = null; }
            }
            var b5 = Measure(PlainPlanet.Value, false);
            var geoOld = Measure(GeoPlanet.Value, false);
            var geoNew = Measure(GeoPlanet.Value, true);
            var plainNew = Measure(PlainPlanet.Value, true);
            string text = "| body and corner rule (level 20, the whole body) | faces | area-weighted mean angle to the true surface (deg) | RMS distance of the shaped vertices from the true surface (cubes) |\n|---|---:|---:|---:|\n" +
                          $"| round 36 b5: the lens alone, round 32's fixed gains | {b5.faces} | {b5.angle:0.00} | {b5.rms:0.000} |\n" +
                          $"| the lens alone, round 37's surface-guided rule | {plainNew.faces} | {plainNew.angle:0.00} | {plainNew.rms:0.000} |\n" +
                          $"| the geography, round 32's fixed gains | {geoOld.faces} | {geoOld.angle:0.00} | {geoOld.rms:0.000} |\n" +
                          $"| the geography, round 37's surface-guided rule (delivered) | {geoNew.faces} | {geoNew.angle:0.00} | {geoNew.rms:0.000} |\n";
            _out.WriteLine(Report("r37-smoothing.md", text));
            Assert.True(geoNew.angle < geoOld.angle, "the surface-guided rule tilts the shaped faces toward the true surface");
            Assert.True(plainNew.angle < b5.angle, "on round 36's body too");
            Assert.True(geoNew.rms < geoOld.rms, "and brings the shaped vertices nearer it");
        }
    }
}
