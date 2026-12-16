using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 34 A: the data the player loads now - the supplied files of the second revision of 2026-12-14 ("a flatter world, on
    /// trial": the pole 5,746.4 km from the centre, the Ring's tube 2,917 km), shipped as the round34-* files in Resources/LedgeRPG -
    /// and the body built from them. Round 33's data (AstronomyFiles: b8's lens) stays beside it, unloaded by the player.
    internal static class AstronomyFiles34
    {
        public const string AstronomyCsv = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/round34-astronomy.csv";
        public const string ConstantsJson = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/round34-stellar-system-constants.json";
        public const string ProfileCsv = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/round34-world-profile.csv";
        /// The revision the supplied file declares, its SHA-256 as staged, the shipped copy's (eleven names withheld) and the profile's.
        public const string Revision = "2026-12-14, second: flatter world on trial";
        public const string SuppliedSha256 = "99199f5db73c7522df8c5d4c7863db5c93ebc88bb0f8a7fbe3d2b33690aba9e0";
        public const string ShippedSha256 = "5321800f0fdd9e2119debd43b33329a1f03d1f7ae1465af60914b394b6097b8f";
        public const string ProfileSha256 = "3619bf6e3af54daf75f1fb363ff862e67e3c8eab8851304e5ba02da7ca6d39e9";

        public static VoxelAstronomy.Data Load(string csv = null, string json = null, string profile = null) =>
            VoxelAstronomy.Parse(csv ?? File.ReadAllText(AstronomyFiles.RepoFile(AstronomyCsv)), json ?? File.ReadAllText(AstronomyFiles.RepoFile(ConstantsJson)),
                                 profile ?? File.ReadAllText(AstronomyFiles.RepoFile(ProfileCsv)));

        private static readonly Lazy<VoxelAstronomy.Data> Shared = new Lazy<VoxelAstronomy.Data>(() => Load());
        public static VoxelAstronomy.Data Data => Shared.Value;
        public static VoxelPlanet NewScaled() => VoxelPlanet.Scaled(Data);
    }

    /// Round 34 A (the owner: "Please rebuild the planet and Ring to the values below and change nothing else"): the flatter world
    /// and the thinner Ring, on trial. Pure C#, the Editor closed.
    public class VoxelRound34Tests
    {
        /// The flatter body's procedural digest (the player's self-test pins the same: VoxelPlanetSelfTest.ExpectedScaledDigest).
        public const string ExpectedFlatDigest = "c1b1a6adc0ec5a1f";
        public const string LensDigestB8 = "e622ba4392fd2c7b", SpheroidDigest = "bf71059b63384ddb";

        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles34.NewScaled);
        private static readonly Lazy<VoxelPlanet> SharedB8 = new Lazy<VoxelPlanet>(AstronomyFiles.NewScaled);
        private static VoxelPlanet P => Shared.Value;
        private static VoxelPlanet B8 => SharedB8.Value;
        private static VoxelAstronomy.Data D => AstronomyFiles34.Data;
        private static VoxelAstronomy.Data D8 => AstronomyFiles.Data;
        private readonly ITestOutputHelper _out;
        public VoxelRound34Tests(ITestOutputHelper output) { _out = output; }

        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(File.ReadAllBytes(path)).Select(b => b.ToString("x2")));
        }

        private static int CountOf(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + 1, StringComparison.Ordinal)) n++;
            return n;
        }

        // ------------------------------------------------------------------ 1. the data the player loads

        [Fact]
        public void The_player_loads_the_second_revision_of_2026_12_14_and_it_cross_checks_with_no_mismatch()
        {
            // the three paths the player loads are round 34's, and the data names them
            Assert.Equal("LedgeRPG/round34-astronomy", VoxelAstronomy.ResourcePath);
            Assert.Equal("LedgeRPG/round34-stellar-system-constants", VoxelAstronomy.ConstantsResourcePath);
            Assert.Equal("LedgeRPG/round34-world-profile", VoxelAstronomy.ProfileResourcePath);
            Assert.Equal(VoxelAstronomy.ConstantsResourcePath, D.Text("source.constants_resource"));
            Assert.Equal(VoxelAstronomy.ProfileResourcePath, D.Text("world.profile_resource"));
            // the revision (a string with a comma: the row quotes it) and the identities, recorded and as loaded
            Assert.Equal(AstronomyFiles34.Revision, D.Revision);
            Assert.Equal(AstronomyFiles34.Revision, D.Text("source.revision"));
            Assert.Equal(AstronomyFiles34.SuppliedSha256, D.Text("source.sha256"));
            string json = AstronomyFiles.RepoFile(AstronomyFiles34.ConstantsJson), profile = AstronomyFiles.RepoFile(AstronomyFiles34.ProfileCsv);
            Assert.Equal(AstronomyFiles34.ShippedSha256, Sha256(json));
            Assert.Equal(AstronomyFiles34.ShippedSha256, D.ConstantsSha256);
            Assert.Equal(AstronomyFiles34.ShippedSha256, D.Text("source.constants_sha256"));
            Assert.Equal(AstronomyFiles34.ProfileSha256, Sha256(profile));
            Assert.Equal(AstronomyFiles34.ProfileSha256, D.ProfileSha256);
            Assert.Equal(AstronomyFiles34.ProfileSha256, D.Text("world.profile_sha256"));
            Assert.Empty(VoxelAstronomy.CrossCheck(D));
            // names withheld, nothing else: eleven places (the owner 7, the assistant 4), ASCII, no byte-order mark, no name left
            var bytes = File.ReadAllBytes(json);
            Assert.All(bytes, b => Assert.True(b < 128));
            string text = File.ReadAllText(json);
            Assert.Equal(11.0, D.Number("source.names_withheld"));
            Assert.Equal(11, CountOf(text, "the owner") + CountOf(text, "the assistant's"));
            // that no personal name is left is proven OUTSIDE the repository (this repository is public, so the names are not written
            // here either): evidence/round34/tools/withhold-names-r34.py refuses unless each name occurs exactly as counted, and its
            // report and a name search of the copy are in evidence/round34/data/; the SHA-256 pinned above fixes those bytes
            // the revision's own record of what changed, and what it says the shape is
            Assert.True(D.Find("changed_in_the_second_revision", out var changes) && ((List<object>)changes).Count > 0);
            Assert.Contains("a broad low dome on each face", D.Text("world.shape"));
            // the Track B rows differ from round 33's ONLY in the source's identity (the choices the card leaves open are the same)
            var changed = D.Keys.Where(k => !D8.Entries.ContainsKey(k) || D8.Entries[k].Value != D.Entries[k].Value).OrderBy(k => k).ToList();
            Assert.Equal(new[] { "source.constants_resource", "source.constants_sha256", "source.names_withheld", "source.revision", "source.sha256", "world.profile_resource", "world.profile_sha256" }, changed);
            Assert.Equal(D8.Keys, D.Keys);
            _out.WriteLine($"revision [{D.Revision}]; supplied {D.Text("source.sha256")}; shipped {D.ConstantsSha256} ({bytes.Length} bytes); profile {D.ProfileSha256}; Track B rows changed: {string.Join(", ", changed)}");
        }

        [Fact]
        public void The_second_revision_is_refused_when_it_disagrees_with_its_record()
        {
            string json = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles34.ConstantsJson)), csv = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles34.AstronomyCsv));
            // (1) a record of another revision (the first of 2026-12-14's string)
            var stale = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(csv: csv.Replace("source.revision,\"2026-12-14, second: flatter world on trial\",", "source.revision,2026-12-14,")));
            Assert.Contains(stale, b => b.Contains("revision"));
            // (2) a number of the constants file changed: its hash and its own derived check both object
            var edited = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(json: json.Replace("\"outer_edge_radius_km\": 28857,", "\"outer_edge_radius_km\": 28900,")));
            Assert.Contains(edited, b => b.Contains("hashes to"));
            Assert.Contains(edited, b => b.Contains("outer edge"));
            // (3) width over height mis-stated: checked to the precision the file states it
            var wh = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(json: json.Replace("\"width_over_height\": 2.78,", "\"width_over_height\": 2.79,")));
            Assert.Contains(wh, b => b.Contains("width over height"));
            Assert.Equal(2, VoxelAstronomy.DecimalsOf(2.78));
            Assert.Equal(3, VoxelAstronomy.DecimalsOf(1.589));
            Assert.Equal(0, VoxelAstronomy.DecimalsOf(25.0));
            Assert.Equal(1, VoxelAstronomy.DecimalsOf(5746.4));
            // (4) round 34's rows over round 33's constants file: the revision and both hashes are refused
            var crossed = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(json: File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles.ConstantsJson)), profile: File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles.ProfileCsv))));
            Assert.Contains(crossed, b => b.Contains("revision"));
            Assert.Contains(crossed, b => b.Contains("hashes to"));
            Assert.Contains(crossed, b => b.Contains("profile as loaded"));
            _out.WriteLine($"stale record: [{string.Join("; ", stale)}] | edited number: [{string.Join("; ", edited)}] | width over height 2.79: [{string.Join("; ", wh)}] | crossed files: {crossed.Count} mismatch(es)");
        }

        // ------------------------------------------------------------------ 2. the flatter world

        [Fact]
        public void The_body_is_16000_km_to_the_rim_and_5746_4_km_to_the_pole_with_the_cards_heights_at_20_50_and_85_percent()
        {
            Assert.Equal(16_000.0, D.Number("world.rim_radius_km"));
            Assert.Equal(5_746.4, D.Number("world.polar_half_height_km"));
            Assert.Equal(16_000_000.0, P.EqRadius);
            Assert.Equal(5_746_400.0, P.PolarRadius);
            Assert.Equal(25, P.EnclosingExp);
            // the supplied profile: 401 rows, the first at the pole and the last at the rim, and the surface passes through every row
            var lines = File.ReadAllLines(AstronomyFiles.RepoFile(AstronomyFiles34.ProfileCsv)).Where(l => l.Trim().Length > 0).ToList();
            Assert.Equal(401, lines.Count - 1);
            Assert.Equal("0.0,5746.4,0.00000,1.00000,0.9000", lines[1]);
            Assert.StartsWith("16000.0,0.0,0.70711,0.70711,", lines[401]);
            Assert.Equal(401, P.Lens.Rows);
            for (int i = 1; i < lines.Count; i++)
            {
                var f = lines[i].Split(',').Select(q => double.Parse(q, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                Assert.Equal(f[1] * 1000.0, P.SurfaceHeight(f[0] * 1000.0), 6);
            }
            // the owner's numbers: 5,289 / 3,505 / 1,582 km at 20 / 50 / 85 % of the way out (the profile: 5,288.8 / 3,505.2 / 1,581.5)
            var want = new[] { (0.20, 5_288.8, 5_289.0), (0.50, 3_505.2, 3_505.0), (0.85, 1_581.5, 1_582.0) };
            foreach (var (share, profileKm, cardKm) in want)
            {
                double h = P.SurfaceHeight(share * P.EqRadius) / 1000;
                Assert.Equal(profileKm, h, 1);
                Assert.Equal(cardKm, Math.Round(h), 0);
            }
            // 2.78 times wider than tall (32,000 / 11,492.8 = 2.784); the rim a sharp edge at 45 degrees; the label from the numbers
            Assert.Equal(2.784, Math.Round(2 * P.EqRadius / (2 * P.PolarRadius), 3));
            P.Lens.NormalAt(P.EqRadius, out double nr, out double nz);
            Assert.Equal(45.0, Math.Atan2(nr, nz) * 180 / Math.PI, 3);
            double lastSeg = Math.Atan2(P.Lens.Z[399] - P.Lens.Z[400], P.Lens.R[400] - P.Lens.R[399]) * 180 / Math.PI;
            Assert.InRange(lastSeg, 44.5, 45.0);
            Assert.Contains("32,000 km across the rim and 11,493 km pole to pole", P.BodyLabel);
            // a broad low dome: a rounded cap, long sides at about 20 degrees (17.6 to 21.9 from 30 to 80 % out), steepest at the rim
            double Slope(int i) => Math.Atan2(P.Lens.Z[i] - P.Lens.Z[i + 1], P.Lens.R[i + 1] - P.Lens.R[i]) * 180 / Math.PI;
            var mid = Enumerable.Range(120, 200).Select(Slope).ToList();   // rows 120..319: 30 % to 80 % of the way out
            Assert.InRange(mid.Min(), 17.0, 20.0);
            Assert.InRange(mid.Max(), 20.0, 22.5);
            Assert.InRange(Enumerable.Range(0, 20).Select(Slope).Max(), 0.0, 5.0); // the cap: under 5 degrees for its first 5 % (4.1 at 5 %)
            Assert.Equal(399, Enumerable.Range(0, 400).OrderByDescending(Slope).First());
            // plainly flatter than b8's lens at every one of those places
            foreach (var (share, _, _) in want) Assert.True(P.SurfaceHeight(share * P.EqRadius) < 0.65 * B8.SurfaceHeight(share * B8.EqRadius));
            _out.WriteLine($"rim {P.EqRadius / 1000:#,0} km, pole {P.PolarRadius / 1000:#,0.0} km, width/height {P.EqRadius / P.PolarRadius:0.000}; heights at 20/50/85 %: " +
                           string.Join(" / ", want.Select(w => $"{P.SurfaceHeight(w.Item1 * P.EqRadius) / 1000:#,0.0}")) + " km (b8: " +
                           string.Join(" / ", want.Select(w => $"{B8.SurfaceHeight(w.Item1 * B8.EqRadius) / 1000:#,0.0}")) + $" km); side slopes 30-80 % {mid.Min():0.0}-{mid.Max():0.0} deg; last segment {lastSeg:0.00} deg; the rim's normal 45.000 deg");
        }

        [Fact]
        public void The_faces_mirror_off_the_axis_and_the_cubes_follow_both_faces()
        {
            int n = 0;
            foreach (double rKm in new[] { 1_000.0, 3_200.0, 8_000.0, 11_300.0, 13_600.0, 15_100.0, 15_900.0 })
                foreach (double azDeg in new[] { 17.0, 52.0, 133.0, 241.0, 307.0 })
                {
                    double r = rKm * 1000.0, az = azDeg * Math.PI / 180, x = r * Math.Cos(az), z = r * Math.Sin(az), h = P.SurfaceHeight(r);
                    Assert.True(P.RayHitsBody(x, 3e7, z, 0, -1, 0, out double tDown, out double nx1, out double ny1, out double nz1));
                    Assert.True(P.RayHitsBody(x, -3e7, z, 0, 1, 0, out double tUp, out double nx2, out double ny2, out double nz2));
                    Assert.Equal(h, 3e7 - tDown, 3);
                    Assert.Equal(-h, -3e7 + tUp, 3);
                    Assert.Equal(nx1, nx2, 12); Assert.Equal(ny1, -ny2, 12); Assert.Equal(nz1, nz2, 12);
                    foreach (int k in new[] { 0, 6 })
                    {
                        double s = VoxelPlanet.CubeEdge(k);
                        if (h < 8 * s) continue;
                        int cx = (int)Math.Floor(x / s), cz = (int)Math.Floor(z / s);
                        Assert.True(P.Solid(k, cx, (int)Math.Floor((h - 3 * s) / s), cz), $"north inside, r {rKm} az {azDeg} L{k}");
                        Assert.False(P.Solid(k, cx, (int)Math.Floor((h + 3 * s) / s), cz), $"north outside, r {rKm} az {azDeg} L{k}");
                        Assert.True(P.Solid(k, cx, (int)Math.Floor((-h + 3 * s) / s), cz), $"south inside, r {rKm} az {azDeg} L{k}");
                        Assert.False(P.Solid(k, cx, (int)Math.Floor((-h - 3 * s) / s), cz), $"south outside, r {rKm} az {azDeg} L{k}");
                    }
                    n++;
                }
            // the cube lattice is symmetric too, away from the board (round 24's board sits on the NORTH pole only): level 8..20 cubes
            var rng = new Random(34);
            int checkedCubes = 0;
            for (int i = 0; i < 4000; i++)
            {
                int k = 8 + rng.Next(13);
                double s = VoxelPlanet.CubeEdge(k), r = rng.NextDouble() * 1.02 * P.EqRadius, az = rng.NextDouble() * 2 * Math.PI, y = (rng.NextDouble() * 2 - 1) * 1.1 * P.PolarRadius;
                if (r < 50_000) continue;
                int cx = (int)Math.Floor(r * Math.Cos(az) / s), cy = (int)Math.Floor(y / s), cz = (int)Math.Floor(r * Math.Sin(az) / s);
                Assert.Equal(P.Solid(k, cx, cy, cz), P.Solid(k, cx, -cy - 1, cz));
                checkedCubes++;
            }
            _out.WriteLine($"{n} places off the axis and the cardinal directions: heights mirror to the millimetre, normals to 1e-12, the cubes follow both faces; {checkedCubes} random level 8-20 cubes equal to their mirror images");
        }

        [Fact]
        public void A_ray_from_above_meets_the_cubes_at_the_surface_and_the_ideal_body_agrees_within_a_cube()
        {
            foreach (int k in new[] { 0, 6, 12, 17 })
                foreach (var (rKm, azDeg) in new[] { (300.0, 20.0), (3_200.0, 37.0), (8_000.0, 110.0), (13_600.0, 200.0), (15_990.0, 0.0) })
                {
                    double s = VoxelPlanet.CubeEdge(k), r = rKm * 1000.0, az = azDeg * Math.PI / 180, h = P.SurfaceHeight(r);
                    if (h < 4 * s) continue;
                    double x = r * Math.Cos(az), z = r * Math.Sin(az), y0 = h + 40 * s;
                    Assert.True(P.RaycastBounded(k, x, y0, z, 0, -1, 0, 80 * s, (cx, cy, cz) => P.Solid(k, cx, cy, cz), out var hit, out double wx, out double wy, out double wz));
                    Assert.InRange(wy, h - 4 * s, h + 4 * s);
                    Assert.True(P.RayHitsBody(x, y0, z, 0, -1, 0, out double t, out double _, out double ny, out double _));
                    Assert.Equal(h, y0 - t, 3);
                    P.Lens.NormalAt(r, out double _, out double pnz);
                    Assert.Equal(pnz, ny, 9);
                }
            Assert.True(P.RayHitsBody(-4e7, 0.1, 0, 1, 0, 0, out double tr, out double _, out double _, out double _));
            Assert.Equal(4e7 - P.EqRadius, tr, 0);
            Assert.False(P.RayHitsBody(-4e7, P.PolarRadius + 1000, 0, 1, 0, 0, out double _, out double _, out double _, out double _));
        }

        /// The supplied profile's own inside test (>= 0: inside or on the surface).
        private static double Inside(double x, double y, double z)
        {
            double r = Math.Sqrt(x * x + z * z);
            if (r >= P.Lens.RimRadius) return P.Lens.RimRadius - r - Math.Abs(y);
            return Math.Min(P.Lens.HeightAt(r) - Math.Abs(y), P.Lens.RimRadius - r);
        }

        [Fact]
        public void The_exact_intersection_agrees_with_a_dense_march_on_the_flatter_profile_which_is_not_convex_either()
        {
            // the second revision's sides are not convex: the slope climbs to 21.9 degrees about 60 % out, eases to 17.6 about 75 %, then
            // steepens to 45 at the rim - the exact per-segment intersection (round 33 adjudication) needs no convexity
            int dips = Enumerable.Range(0, 399).Count(i => (P.Lens.Z[i + 1] - P.Lens.Z[i + 2]) < (P.Lens.Z[i] - P.Lens.Z[i + 1]) - 1e-6);
            Assert.True(dips > 0);
            var rng = new Random(34);
            int rays = 0, hits = 0, marchOnlyMisses = 0;
            for (int n = 0; n < 1500; n++)
            {
                OVec o, d;
                if (n % 3 == 0)
                {
                    double az = rng.NextDouble() * 2 * Math.PI, r = 9e6 + 7e6 * rng.NextDouble(), y = (rng.NextDouble() * 2 - 1) * 4e6;
                    var aim = new OVec(r * Math.Cos(az), y, r * Math.Sin(az));
                    var from = new OVec(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1).Normalized() * (2e7 + 2e7 * rng.NextDouble());
                    o = from; d = (aim - from).Normalized();
                }
                else
                {
                    o = new OVec(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1).Normalized() * (1.8e7 + 3e7 * rng.NextDouble());
                    var aim = new OVec((rng.NextDouble() * 2 - 1) * 1.7e7, (rng.NextDouble() * 2 - 1) * 0.7e7, (rng.NextDouble() * 2 - 1) * 1.7e7);
                    d = (aim - o).Normalized();
                }
                rays++;
                bool hit = P.RayHitsBody(o.X, o.Y, o.Z, d.X, d.Y, d.Z, out double t, out _, out _, out _);
                double b = o.Dot(d), c = o.Dot(o) - P.BoundingRadius * P.BoundingRadius, disc = b * b - c, first = double.NaN;
                if (disc >= 0)
                {
                    double t0 = Math.Max(0, -b - Math.Sqrt(disc)), t1 = -b + Math.Sqrt(disc);
                    for (double tt = t0; tt <= t1 && double.IsNaN(first); tt += 1000) if (Inside(o.X + d.X * tt, o.Y + d.Y * tt, o.Z + d.Z * tt) >= 0) first = tt;
                }
                if (!double.IsNaN(first)) Assert.True(hit && t <= first + 1e-6 && t >= first - 1000.001, $"ray {n}: the march enters at {first:0} m, the routine {(hit ? t.ToString("0") : "missed")}");
                if (hit)
                {
                    hits++;
                    Assert.True(Math.Abs(Inside(o.X + d.X * t, o.Y + d.Y * t, o.Z + d.Z * t)) < 1.0, $"ray {n}: the hit is off the surface");
                    if (double.IsNaN(first)) marchOnlyMisses++;
                }
            }
            _out.WriteLine($"{dips} places where the slope eases toward the rim (not convex); {rays} rays ({rays / 3} aimed at the outer faces): {hits} hits, every march entry found, {marchOnlyMisses} grazes too thin for a 1 km march");
        }

        /// The demo's pose (VoxelPlanetDemo.Frame / Pose, the same arithmetic) on a given body.
        internal static void Pose(VoxelPlanet p, OVec focus, double k, double tiltDeg, double headingDeg, out OVec target, out OVec dir, out double ladder)
        {
            p.LocalUp(focus.X, focus.Y, focus.Z, out double ux, out double uy, out double uz, out double _);
            var up = new OVec(ux, uy, uz);
            var reference = Math.Abs(up.Y) > 0.99 ? new OVec(0, 0, 1) : new OVec(0, 1, 0);
            var north = (reference - up * reference.Dot(up)).Normalized();
            var fwd = OVec.Rotate(north, up, headingDeg);
            target = OVec.Lerp(focus, new OVec(0, 0, 0), VoxelZoom.CentreBlend(p, k));
            double tilt = tiltDeg * Math.PI / 180.0;
            dir = (up * Math.Sin(tilt) - fwd * Math.Cos(tilt)).Normalized();
            ladder = VoxelZoom.CameraDistance(p, k);
        }

        private static double AboveBody(OVec p)
        {
            double r = Math.Sqrt(p.X * p.X + p.Z * p.Z);
            if (r >= P.EqRadius) return Math.Sqrt((r - P.EqRadius) * (r - P.EqRadius) + p.Y * p.Y);
            return Math.Abs(p.Y) - P.SurfaceHeight(r);
        }

        [Fact]
        public void The_camera_never_stands_inside_the_flatter_body_at_any_camera_level_tilt_or_heading()
        {
            double rs = P.EqRadius - 2 * VoxelPlanet.CubeEdge(19), rm = 8_000_000;
            var foci = new[]
            {
                ("the pole", new OVec(0, P.PolarRadius, 0)),
                ("mid-face", new OVec(rm * Math.Cos(0.7), P.SurfaceHeight(rm), rm * Math.Sin(0.7))),
                ("the rim's southern side", new OVec(rs, -P.SurfaceHeight(rs), 0)),
            };
            int poses = 0, changed = 0;
            double lowest = double.MaxValue;
            foreach (var (name, focus) in foci)
                foreach (double tilt in new[] { 15.0, 25, 35, 45, 55, 65, 75, 89 })
                    for (int heading = 0; heading < 360; heading += 45)
                    {
                        double previous = 0;
                        for (int i = 0; i <= 120; i++)
                        {
                            double k = i * 0.25;
                            Pose(P, focus, k, tilt, heading, out var target, out var dir, out double ladder);
                            double d = VoxelZoom.ClearDistance(P, target, dir, ladder);
                            double above = AboveBody(target + dir * d);
                            poses++;
                            lowest = Math.Min(lowest, above);
                            Assert.True(above > 0, $"{name}, k {k}, tilt {tilt}, heading {heading}: the camera {above / 1000:0.0} km above the body");
                            Assert.True(d >= ladder);
                            if (d != ladder) { changed++; Assert.True(k > 18 && k < 24, $"{name}, k {k}, tilt {tilt}: moved off the ladder ({ladder:0} -> {d:0} m)"); }
                            Assert.True(d >= previous - 1e-6, $"{name}, tilt {tilt}, heading {heading}: the distance shrank zooming out at k {k}");
                            previous = d;
                        }
                    }
            _out.WriteLine($"{poses} poses: none inside (lowest {lowest:0.0} m above the body); {changed} moved off the ladder, all at camera levels 18 to 24 exclusive");
        }

        // ------------------------------------------------------------------ 3. the thinner Ring, and what stays as it was

        [Fact]
        public void The_Ring_is_the_thinner_tube_from_23023_to_28857_km_and_its_density_is_read_under_its_new_name()
        {
            Assert.Equal(25_940_300.0, D.TorusCentreRadius);
            Assert.Equal(2_917_000.0, D.TorusTubeRadius);
            Assert.Equal(23_023.3, (D.TorusCentreRadius - D.TorusTubeRadius) / 1000, 6);
            Assert.Equal(28_857.3, D.TorusOuterRadius / 1000, 6);
            Assert.Equal(23_023.0, D.Number("ring.inner_face_radius_km"));
            Assert.Equal(28_857.0, D.Number("ring.outer_edge_radius_km"));
            // the frame: the Ring's outer edge is still the larger radius, so the whole-world view frames it (now nearer than b8's)
            Assert.Equal(D.TorusOuterRadius, P.FrameRadius);
            Assert.Equal(1.1 * 28_857_300.0 / 0.5, VoxelZoom.WholeWorldDistance(P), 3);
            Assert.Equal(71_388_240.0, VoxelZoom.WholeWorldDistance(B8), 3);
            // the key rename: the second revision says density_kg_m3, the first said rock_density_kg_m3; both read, both cross-check
            Assert.True(D.Find("ring.density_kg_m3", out _));
            Assert.False(D.Find("ring.rock_density_kg_m3", out _));
            Assert.Equal(16_300.0, D.RingDensity);
            Assert.False(D8.Find("ring.density_kg_m3", out _));
            Assert.Equal(2_500.0, D8.RingDensity);
            Assert.Empty(VoxelAstronomy.CrossCheck(D8));
            string json = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles34.ConstantsJson));
            var both = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(json: json.Replace("\"density_kg_m3\": 16300,", "\"density_kg_m3\": 16300, \"rock_density_kg_m3\": 2500,")));
            Assert.Contains(both, b => b.Contains("under both names"));
            var neither = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(json: json.Replace("\"density_kg_m3\": 16300,", "")));
            Assert.Contains(neither, b => b.Contains("has no density"));
            var wrong = VoxelAstronomy.CrossCheck(AstronomyFiles34.Load(json: json.Replace("\"density_kg_m3\": 16300,", "\"density_kg_m3\": 17000,")));
            Assert.Contains(wrong, b => b.Contains("kg/m3"));
            _out.WriteLine($"Ring: centre line {D.TorusCentreRadius / 1000:#,0.0} km, tube {D.TorusTubeRadius / 1000:#,0.0} km, faces {(D.TorusCentreRadius - D.TorusTubeRadius) / 1000:#,0.0} to {D.TorusOuterRadius / 1000:#,0.0} km; " +
                           $"density {D.RingDensity:#,0} kg/m3 (b8's data {D8.RingDensity:#,0} under the old key); whole-world distance {VoxelZoom.WholeWorldDistance(P) / 1000:#,0.0} km (b8 {VoxelZoom.WholeWorldDistance(B8) / 1000:#,0.0} km)");
        }

        [Fact]
        public void The_tilt_the_Sun_the_Rift_the_Moon_and_the_circuit_are_as_in_the_first_revision_and_the_tilt_and_tube_are_data()
        {
            var same = new[]
            {
                "world.tilt_deg_between_equator_and_sun_rift_orbit", "world.day_hours", "world.spin_period_hours_against_the_stars", "world.rim_radius_km",
                "world.faces_at_rim_deg_from_equator_plane", "ring.centre_line_radius_km", "sun.radius_km", "sun.radius_km_working", "sun.distance_from_world_km",
                "sun.disc_deg_across", "rift.distance_from_world_km", "sun_rift_orbit.radius_km", "sun_rift_orbit.circuit_days", "cycle_of_light.days", "year.days",
                "moon.placeholder_rule.far_point_from_star_km", "moon.placeholder_rule.near_point_from_star_km", "moon.placeholder_rule.loop_days",
            };
            foreach (var k in same) Assert.True(D.Number(k) == D8.Number(k), k);
            Assert.Equal(D8.Text("moon.size"), D.Text("moon.size"));
            Assert.Equal(D8.Text("rift.position"), D.Text("rift.position"));
            Assert.Equal(D8.Text("world.tilt_direction"), D.Text("world.tilt_direction"));
            Assert.Equal(D8.MoonDiameter, D.MoonDiameter);
            // the sky's stand-ins stand exactly where they stood in b8 (their places are the sky's, not the world's)
            var a = LedgeSky.Bodies(D8); var b = LedgeSky.Bodies(D);
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].Name, b[i].Name);
                Assert.Equal(0.0, (a[i].Position - b[i].Position).Length, 6);
                Assert.Equal(a[i].Radius, b[i].Radius);
            }
            // the tilt and the tube are read as data (about 20 degrees is being considered): a copy at 20 degrees moves the Sun, one with
            // a 3,000 km tube changes the Ring; nothing types 25 or 2,917
            string json = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles34.ConstantsJson));
            var tilted = AstronomyFiles34.Load(json: json.Replace("\"tilt_deg_between_equator_and_sun_rift_orbit\": 25.0,", "\"tilt_deg_between_equator_and_sun_rift_orbit\": 20.0,"));
            Assert.Equal(20.0, tilted.TiltDeg);
            var sun25 = b.Single(x => x.Name == "Sun").Position.Normalized(); var sun20 = LedgeSky.Bodies(tilted).Single(x => x.Name == "Sun").Position.Normalized();
            Assert.True(Math.Abs(Math.Asin(sun25.Y) - Math.Asin(sun20.Y)) > 1e-3);
            var tube = AstronomyFiles34.Load(json: json.Replace("\"tube_radius_km\": 2917,", "\"tube_radius_km\": 3000,"));
            Assert.Equal(3_000_000.0, tube.TorusTubeRadius);
            _out.WriteLine($"{same.Length} numbers the same as b8's data; the Sun {Math.Asin(sun25.Y) * 180 / Math.PI:0.00} deg above the equator plane at a 25-degree tilt, {Math.Asin(sun20.Y) * 180 / Math.PI:0.00} at 20");
        }

        [Fact]
        public void The_flatter_body_has_its_own_digest_and_two_builds_agree()
        {
            string digest = P.Digest();
            _out.WriteLine($"digest {digest} (b8's lens {LensDigestB8}; rounds 30 to 32's spheroid {SpheroidDigest})");
            Assert.Equal(ExpectedFlatDigest, digest);
            Assert.Equal(digest, AstronomyFiles34.NewScaled().Digest());
            Assert.NotEqual(LensDigestB8, digest);
            Assert.NotEqual(SpheroidDigest, digest);
            Assert.Equal(LensDigestB8, B8.Digest());
        }

        // ------------------------------------------------------------------ 4. the same-pose comparison (the owner: "show [the owner] the orbital view from the same viewpoint as before")

        [Fact]
        public void B8s_whole_world_pose_rebuilt_from_its_own_data_stands_71388_km_out_and_the_trials_own_ladder_63486_km()
        {
            // b8's frame g4-k24-lens-and-ring: R (the start view), PageDown x4 (tilt 15), Q x5 (heading -75), the wheel to k = 24.
            // The camera then targets the world's centre (CentreBlend 1 from k = 23); its line of sight comes from the local up at
            // the start cell and the heading; its distance is the whole-world ladder. The self-test's comparison frame puts the trial's
            // camera at exactly b8's pose, rebuilt here from round 33's data the same way.
            var start = new WalkCell(new BrickChunk(1, 0), 2);
            OVec FocusOf(VoxelPlanet p) { VoxelPlanet.FloorPoint(p.FromBoardCell(start), out double x, out double y, out double z); return new OVec(x, y, z); }
            foreach (var (k, b8Distance, trialDistance) in new[] { (24, 71_388_240.0, 63_486_060.0), (25, 142_776_480.0, 126_972_120.0) })
            {
                Pose(B8, FocusOf(B8), k, 15, -75, out var t8, out var d8, out double l8);
                Pose(P, FocusOf(P), k, 15, -75, out var t34, out var d34, out double l34);
                Assert.Equal(0.0, t8.Length, 6);
                Assert.Equal(0.0, t34.Length, 6);
                Assert.Equal(b8Distance, VoxelZoom.ClearDistance(B8, t8, d8, l8), 3);
                Assert.Equal(trialDistance, VoxelZoom.ClearDistance(P, t34, d34, l34), 3);
                double angle = Math.Acos(Math.Min(1, d8.Dot(d34)));
                Assert.True(angle < 1e-5, $"k {k}: the two lines of sight differ by {angle:E2} rad");
                _out.WriteLine($"k {k}: b8's camera at ({(d8 * b8Distance).X:0.000}, {(d8 * b8Distance).Y:0.000}, {(d8 * b8Distance).Z:0.000}) m, {b8Distance / 1000:#,0.000} km from the centre; " +
                               $"the trial's own ladder {trialDistance / 1000:#,0.000} km; the lines of sight differ by {angle:E2} rad ({angle * 720 / (Math.PI / 3):0.000000} px at 1280 x 720)");
            }
        }
    }
}
