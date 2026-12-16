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
    /// Round 33 r2: the astronomy data as the tests read it - the very files the player ships (Resources/LedgeRPG: Track B's rows, the
    /// supplied constants file with names withheld, the supplied profile), read off disk as VoxelPlanetTests reads the scale ledger -
    /// and the scaled body built from them.
    /// Round 34: these are round 33 r2's files (the first revision of 2026-12-14: b8's lens, pole 10,070.7 km). They stay in Resources
    /// beside round 34's, which the player now loads (AstronomyFiles34, VoxelRound34Tests); the round 30 to 33 tests keep testing the
    /// code on this data, whose numbers they pin.
    internal static class AstronomyFiles
    {
        public const string AstronomyCsv = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/round33-astronomy.csv";
        public const string ConstantsJson = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/round33-stellar-system-constants.json";
        public const string ProfileCsv = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/round33-world-profile.csv";
        /// The revision of the Astronomical Model this round conforms to, and the supplied constants file's SHA-256 (as staged).
        public const string Revision = "2026-12-14";
        public const string SuppliedSha256 = "0a49060de8c04fc97690efd65f380b2a707e2994e4914b5ad52425a832317e74";

        public static VoxelAstronomy.Data Load(string csv = null, string json = null, string profile = null) =>
            VoxelAstronomy.Parse(csv ?? File.ReadAllText(RepoFile(AstronomyCsv)), json ?? File.ReadAllText(RepoFile(ConstantsJson)), profile ?? File.ReadAllText(RepoFile(ProfileCsv)));

        public static string RepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
            if (dir == null) throw new FileNotFoundException(relative);
            return Path.Combine(dir.FullName, relative);
        }

        private static readonly Lazy<VoxelAstronomy.Data> Shared = new Lazy<VoxelAstronomy.Data>(() => Load());

        public static VoxelAstronomy.Data Data => Shared.Value;
        public static VoxelPlanet NewScaled() => VoxelPlanet.Scaled(Data);
    }

    /// Round 33 (the owner's handoff: the planet "is a lens, 16,000 km from axis to rim and 10,071 km from centre to pole. It is not
    /// a sphere"; stand-ins for the Sun, the Rift and the Moon; every number as data in one place). Pure C#, the Editor closed.
    public class VoxelRound33Tests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles.NewScaled);
        private static VoxelPlanet P => Shared.Value;
        private static VoxelAstronomy.Data D => AstronomyFiles.Data;
        private readonly ITestOutputHelper _out;
        public VoxelRound33Tests(ITestOutputHelper output) { _out = output; }

        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(File.ReadAllBytes(path)).Select(b => b.ToString("x2")));
        }

        // ------------------------------------------------------------------ 1. the data, and the profile's fidelity

        [Fact]
        public void The_shipped_profile_is_the_supplied_file_byte_for_byte_and_every_one_of_its_401_rows_is_the_lens()
        {
            string path = AstronomyFiles.RepoFile(AstronomyFiles.ProfileCsv);
            // the supplied ledge_world_profile.csv hashes to this (the round-33 pre-change report records it)
            const string supplied = "1a54a66d8fa453dd6ff07a20d2f30f415352e2bfc0d5a40bcec2bdabe40f1cd9";
            Assert.Equal(supplied, Sha256(path));
            Assert.Equal(supplied, D.Text("world.profile_sha256"));
            Assert.Equal(supplied, D.ProfileSha256);
            // every row, read here independently, is the profile the body is built from (both coordinates and both normal parts)
            var lines = File.ReadAllLines(path).Where(l => l.Trim().Length > 0).ToList();
            Assert.Equal("r_km,z_km,normal_r,normal_z,weight_g", lines[0]);
            Assert.Equal(401, lines.Count - 1);
            var lens = P.Lens;
            Assert.Equal(401, lens.Rows);
            for (int i = 1; i < lines.Count; i++)
            {
                var f = lines[i].Split(',').Select(q => double.Parse(q, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                Assert.Equal(f[0] * 1000.0, lens.R[i - 1]);
                Assert.Equal(f[1] * 1000.0, lens.Z[i - 1]);
                Assert.Equal(f[2], lens.NR[i - 1]);
                Assert.Equal(f[3], lens.NZ[i - 1]);
                Assert.Equal(f[1] * 1000.0, P.SurfaceHeight(f[0] * 1000.0), 6); // and the surface passes through every row
            }
            Assert.Empty(VoxelAstronomy.CrossCheck(D));
            _out.WriteLine($"profile: {lens.Rows} rows, r 0 to {lens.RimRadius / 1000:#,0} km in {lens.Step / 1000:0} km steps, pole {lens.PoleHeight / 1000:#,0.0} km; sha256 {D.ProfileSha256}");
        }

        [Fact]
        public void The_astronomy_data_is_one_key_per_value_each_with_a_source_marked_provisional_and_it_cross_checks()
        {
            Assert.Contains("PROVISIONAL", D.Status);
            Assert.Contains("not canon", D.Status);
            // the card's caveat lines as the card words them, only the personal names withheld (public repository; adjudication: b3
            // carried paraphrases and its cross-check took any two non-empty strings)
            Assert.Equal("AI-drafted 2026-12-13 by [the assistant] from a working session with [the owner]. Not reviewed by the owner.", D.Caveat);
            Assert.Equal("Updated 2026-12-14 by [the assistant], at [the owner]'s direction, for a Sun\u2013Rift circuit of exactly 28 days.", D.CaveatUpdate);
            var paraphrase = VoxelAstronomy.CrossCheck(AstronomyFiles.Load(csv: File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles.AstronomyCsv)).Replace("exactly 28 days.\"", "28 days\"")));
            Assert.Contains(paraphrase, b => b.Contains("caveat's update"));
            Assert.All(D.Keys, k => Assert.False(string.IsNullOrEmpty(D.Entries[k].Source), k + " has no source"));
            Assert.Equal(D.Keys.Count, D.Keys.Distinct().Count());
            // ONE place: no row of Track B's re-types a value of the constants file
            Assert.All(D.Keys, k => Assert.False(D.Find(k, out _), k + " re-types a value of the constants file"));
            Assert.Empty(VoxelAstronomy.CrossCheck(D));
            // the semi-axis convention: radii in metres, not diameters (so nothing doubles)
            Assert.Equal(D.Metres("world.rim_radius_km"), P.EqRadius);
            Assert.Equal(D.Metres("world.polar_half_height_km"), P.PolarRadius);
            Assert.Equal(16_000_000.0, P.EqRadius);   // the card: 16,000 km from axis to rim
            Assert.Equal(10_070_700.0, P.PolarRadius); // the card: 10,071 km from centre to pole (10,070.7 in the data)
            // the checks can fail, LOUDLY: (1) a number of the constants file changed - its own cross-check and its hash both object
            string json = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles.ConstantsJson));
            var broken = AstronomyFiles.Load(json: json.Replace("\"inner_face_radius_km\": 19431,", "\"inner_face_radius_km\": 19500,"));
            var bad = VoxelAstronomy.CrossCheck(broken);
            Assert.Equal(2, bad.Count);
            Assert.Contains(bad, b => b.Contains("hashes to"));
            Assert.Contains(bad, b => b.Contains("inner face"));
            // (2) a row of Track B's that re-types a value of the constants file
            string csv = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles.AstronomyCsv));
            var shadow = VoxelAstronomy.CrossCheck(AstronomyFiles.Load(csv: csv + "\nsun.radius_km_working,87001,km,a re-typed copy,must be refused\n"));
            Assert.Contains(shadow, b => b.Contains("sun.radius_km_working: re-types"));
            // (3) data that records another revision than the constants file's own
            var stale = VoxelAstronomy.CrossCheck(AstronomyFiles.Load(csv: csv.Replace("source.revision,2026-12-14,", "source.revision,2026-12-13,")));
            Assert.Contains(stale, b => b.Contains("revision"));
            _out.WriteLine($"{D.Keys.Count} Track B rows; broken constants: [{string.Join("; ", bad)}]; shadowing row: [{string.Join("; ", shadow)}]; stale revision: [{string.Join("; ", stale)}]");
        }

        [Fact]
        // Round 33 adjudication: what this test shows is the RECORDED identity (the revision, the supplied file's hash, the shipped copy's
        // hash as loaded, the five withheld places). That the shipped copy is the supplied file with exactly five name tokens replaced is
        // proven OUTSIDE the repository (the supplied file is not in it): evidence/round33r2/tools/withhold-names.py and its diff.
        public void The_shipped_data_records_revision_2026_12_14_and_the_supplied_files_identity_and_the_loaded_copy_is_the_recorded_one()
        {
            string path = AstronomyFiles.RepoFile(AstronomyFiles.ConstantsJson);
            // the data records the revision and the supplied file's identity; the shipped copy's own revision field and hash agree
            Assert.Equal(AstronomyFiles.Revision, D.Text("source.revision"));
            Assert.Equal(AstronomyFiles.Revision, D.Revision);
            Assert.Equal(AstronomyFiles.SuppliedSha256, D.Text("source.sha256"));
            Assert.Equal(Sha256(path), D.ConstantsSha256);
            Assert.Equal(D.Text("source.constants_sha256"), D.ConstantsSha256);
            // round 34: the player now loads round 34's files (VoxelRound34Tests); this data names its own copy, which stays in Resources
            Assert.Equal("LedgeRPG/round33-stellar-system-constants", D.Text("source.constants_resource"));
            Assert.NotEqual(VoxelAstronomy.ConstantsResourcePath, D.Text("source.constants_resource"));
            // the revision's own discriminators, in the shipped copy: its list of changes since 13 December, and the Moon table's first
            // row as the file states it (13 December's began at y +68000.0)
            Assert.True(D.Find("changed_since_2026-12-13", out var changes) && ((List<object>)changes).Count > 0);
            Assert.Contains("its first data row is day 0.00 at x 0.0, y -68000.0", D.Text("moon.note"));
            // the revision's numbers, read from the shipped copy (never re-typed in the data)
            Assert.Equal(8_295_400.0, D.Number("sun_rift_orbit.radius_km"));
            Assert.Equal(87_000.0, D.Number("sun.radius_km_working"));
            Assert.Equal(1.201, D.Number("sun.disc_deg_across"));
            Assert.Equal(28.0, D.Number("sun_rift_orbit.circuit_days"));
            Assert.Equal(23.1724, D.Number("world.spin_period_hours_against_the_stars"));
            Assert.True(D.IsNull("world.tilt_direction_drifts_round_in_days"));
            Assert.Equal("none", D.Text("world.tilt_drift_sense"));
            Assert.Equal(6_300_000.0, D.Number("moon.placeholder_rule.far_point_from_star_km"));
            // names withheld, nothing else: five places, as Track B's row records; ASCII, no byte-order mark
            var bytes = File.ReadAllBytes(path);
            Assert.All(bytes, b => Assert.True(b < 128));
            Assert.Equal(5.0, D.Number("source.names_withheld"));
            string text = File.ReadAllText(path);
            Assert.Equal(5, CountOf(text, "the owner") + CountOf(text, "the assistant's"));
            _out.WriteLine($"revision {D.Revision}; the supplied file {D.Text("source.sha256")}; the shipped copy {D.ConstantsSha256} ({bytes.Length} bytes)");
        }

        private static int CountOf(string text, string what)
        {
            int n = 0;
            for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        [Fact]
        public void The_body_is_labelled_from_the_data_and_its_four_scale_numbers_stay_apart()
        {
            Assert.Contains("PROVISIONAL", P.BodyLabel);
            Assert.Contains("not canon", P.BodyLabel);
            Assert.Contains("a lens 32,000 km across the rim and 20,141 km pole to pole", P.BodyLabel); // computed, not typed in the code
            Assert.Equal("a lens 32,000 km across the rim and 20,141 km pole to pole", P.SizeText);
            // 1. the octree box (levels 0..30, 2^31 m) and the body-enclosing box, derived from the data: the smallest 2^m >= 32,000 km
            Assert.Equal(30, P.Top);
            Assert.Equal(VoxelPlanet.SmallestEnclosingExp(2 * Math.Max(P.EqRadius, P.PolarRadius)), P.EnclosingExp);
            Assert.True((double)(1L << (P.EnclosingExp - 1)) < 2 * P.EqRadius && 2 * P.EqRadius <= (double)(1L << P.EnclosingExp));
            // 2. the drawn level and 3. the camera level: the whole-world distance is the framed sphere (r2: the Ring's outer edge, the
            //    larger of it and the body's bounding radius) over sin(half the field of view), with the margin
            Assert.Equal(P.BoundingRadius, P.EqRadius, 6); // the rim is the lens's farthest point
            Assert.Equal(Math.Max(P.BoundingRadius, D.TorusOuterRadius), P.FrameRadius);
            Assert.Equal(D.TorusOuterRadius, P.FrameRadius);
            double w = VoxelZoom.WholeWorldDistance(P);
            Assert.Equal(VoxelZoom.WholeWorldFramingMargin * P.FrameRadius / Math.Sin(VoxelZoom.FovDeg * Math.PI / 360.0), w, 6);
            Assert.Equal(w, VoxelZoom.CameraDistance(P, VoxelZoom.WholeWorldLevel), 6);
            // the framed sphere - the body and the Ring - fits the view's height at the whole-world level, with the margin to spare
            Assert.True(Math.Asin(P.FrameRadius / w) < VoxelZoom.FovDeg * Math.PI / 360.0);
            // 4. the turn tier is the ledger's, untouched by the body
            Assert.Equal(7, VoxelLedger.TierAt(24));
            _out.WriteLine($"{P.BodyLabel}; enclosing 2^{P.EnclosingExp} m; whole-world camera {w / 1000:#,0} km; drawn level at k = 24: {VoxelZoom.DrawnLevel(P, 24)}");
        }

        // ------------------------------------------------------------------ 2. the card's own heights

        [Theory]
        [InlineData(0.20, 3200.0, 9686.0)]
        [InlineData(0.50, 8000.0, 7570.0)]
        [InlineData(0.85, 13600.0, 2538.0)]
        public void The_surface_height_at_the_cards_quoted_places_is_the_cards(double share, double rKm, double cardKm)
        {
            Assert.Equal(rKm * 1000.0, share * P.EqRadius, 6);
            double h = P.SurfaceHeight(rKm * 1000.0);
            Assert.Equal(cardKm, Math.Round(h / 1000.0));
            // and the constants file's own row for that share says the same
            var row = D.List("world.profile_every_5_percent.rows").Cast<List<object>>().Single(q => Math.Abs((double)q[0] - share) < 1e-9);
            Assert.Equal(rKm, (double)row[1]);
            Assert.Equal(cardKm, (double)row[2]);
            // and the cubes follow it: at a NON-AXIS place (azimuth 37 degrees), the level-0 cube just under the surface is solid and the one
            // just over it is air, on both faces
            double phi = 37 * Math.PI / 180, x = rKm * 1000.0 * Math.Cos(phi), z = rKm * 1000.0 * Math.Sin(phi);
            int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z);
            Assert.True(P.Solid(0, cx, (int)Math.Floor(h) - 3, cz));
            Assert.False(P.Solid(0, cx, (int)Math.Floor(h) + 3, cz));
            Assert.True(P.Solid(0, cx, -(int)Math.Floor(h) + 2, cz));
            Assert.False(P.Solid(0, cx, -(int)Math.Floor(h) - 4, cz));
            _out.WriteLine($"{share * 100:0} percent of the way out (r {rKm:#,0} km): {h / 1000:#,0.0} km (the card: {cardKm:#,0})");
        }

        // ------------------------------------------------------------------ 3. the rim

        [Fact]
        public void The_rim_is_sharp_its_faces_meet_the_equator_plane_at_45_degrees_and_it_is_solid_inside_and_empty_outside()
        {
            double R = P.EqRadius, rimDeg = D.Number("world.faces_at_rim_deg_from_equator_plane");
            Assert.Equal(0.0, P.SurfaceHeight(R));
            Assert.True(double.IsNaN(P.SurfaceHeight(R + 1)));
            // the faces' slope at the rim: the last 40 km fall at 45 degrees (to the data's 0.1 km), and the normal there is 45 degrees
            double drop = P.SurfaceHeight(R - P.Lens.Step) - P.SurfaceHeight(R);
            Assert.Equal(rimDeg, Math.Atan2(drop, P.Lens.Step) * 180 / Math.PI, 0);
            P.Lens.NormalAt(R, out double nr, out double nz);
            Assert.Equal(rimDeg, Math.Atan2(nr, nz) * 180 / Math.PI, 0);
            // the two faces meet at a right angle: the northern rim normal against the southern (its mirror)
            P.SurfaceNormal(R, 1, 0, out double ax, out double ay, out double az);
            P.SurfaceNormal(R, -1, 0, out double bx, out double by, out double bz);
            double crease = Math.Acos(ax * bx + ay * by + az * bz) * 180 / Math.PI;
            Assert.InRange(crease, 89.0, 91.0);
            // occupancy at level 0 across the rim on the equator plane (cube y 0 spans 0..1 m) and just above and below it
            int r0 = (int)R;
            Assert.True(P.Solid(0, r0 - 3, 0, 0));
            Assert.True(P.Solid(0, r0 - 3, -1, 0));
            Assert.False(P.Solid(0, r0 + 2, 0, 0));
            Assert.False(P.Solid(0, r0 + 2, -1, 0));
            // 100 m in from the rim the lens is about 100 m thick either side (45 degrees): solid at 50 m, air at 150 m
            Assert.True(P.Solid(0, r0 - 100, 50, 0));
            Assert.True(P.Solid(0, r0 - 100, -51, 0));
            Assert.False(P.Solid(0, r0 - 100, 150, 0));
            Assert.False(P.Solid(0, r0 - 100, -151, 0));
            // at level 12 (4 km cubes) the rim is a sharp edge of cubes: along +X astride the equator plane the last solid cube stands
            // within two cubes of the true rim and nothing is solid past it. (A side view's column is flat across its 2 x 2 footprint,
            // its height taken at the footprint's centre a cube off the equator plane, so at the 45-degree rim the outermost cube is
            // one short of the true edge: measured 1.25 cubes, 5.1 km.)
            int k = 12;
            double s = VoxelPlanet.CubeEdge(k);
            int rk = (int)Math.Floor(R / s), last = int.MinValue;
            for (int x = rk - 6; x <= rk + 4; x++) if (P.Solid(k, x, 0, 0) || P.Solid(k, x, -1, 0)) last = x;
            Assert.InRange(last, rk - 2, rk);
            Assert.True(P.Solid(k, last, 0, 0) && P.Solid(k, last, -1, 0));
            for (int x = rk + 1; x <= rk + 4; x++) Assert.False(P.Solid(k, x, 0, 0) || P.Solid(k, x, -1, 0) || P.Solid(k, x, 1, 0) || P.Solid(k, x, -2, 0));
            _out.WriteLine($"rim: last segment {Math.Atan2(drop, P.Lens.Step) * 180 / Math.PI:0.000} deg, rim normal {Math.Atan2(nr, nz) * 180 / Math.PI:0.000} deg, crease {crease:0.000} deg; level 12: last solid cube {last} ends {(R - (last + 1) * s) / 1000:0.0} km inside the rim");
        }

        // ------------------------------------------------------------------ 4. the normals, and LocalUp everywhere

        [Fact]
        public void The_normals_are_the_profiles_on_both_faces_and_defined_documented_values_at_and_beyond_the_rim()
        {
            double phi = 37 * Math.PI / 180, c = Math.Cos(phi), sn = Math.Sin(phi);
            var lens = P.Lens;
            for (int i = 0; i < lens.Rows; i++)
            {
                double r = lens.R[i], h = lens.Z[i], l = Math.Sqrt(lens.NR[i] * lens.NR[i] + lens.NZ[i] * lens.NZ[i]);
                double er = lens.NR[i] / l, ez = lens.NZ[i] / l;
                if (h == 0) continue; // the rim row: its own case below
                P.SurfaceNormal(r * c, h, r * sn, out double nx, out double ny, out double nz);   // the northern face
                Assert.Equal(er * c, nx, 9); Assert.Equal(ez, ny, 9); Assert.Equal(er * sn, nz, 9);
                P.SurfaceNormal(r * c, -h, r * sn, out nx, out ny, out nz);                      // the southern face: the mirror
                Assert.Equal(er * c, nx, 9); Assert.Equal(-ez, ny, 9); Assert.Equal(er * sn, nz, 9);
            }
            double R = P.EqRadius;
            lens.NormalAt(R, out double nrR, out double nzR);
            // either side of the rim: each face's own rim normal
            P.SurfaceNormal(R, 0.001, 0, out double a1, out double a2, out double a3);
            Assert.Equal((nrR, nzR, 0.0), (Math.Round(a1, 9), Math.Round(a2, 9), Math.Round(a3, 9)), new TupleTolerance(1e-9));
            P.SurfaceNormal(R, -0.001, 0, out a1, out a2, out a3);
            Assert.Equal((nrR, -nzR, 0.0), (Math.Round(a1, 9), Math.Round(a2, 9), Math.Round(a3, 9)), new TupleTolerance(1e-9));
            // exactly on the rim (and anywhere on the equator plane): the outward radial, the faces' bisector; the centre: +Y
            P.SurfaceNormal(R, 0, 0, out a1, out a2, out a3);
            Assert.Equal((1.0, 0.0, 0.0), (a1, a2, a3));
            P.SurfaceNormal(0, 0, 0, out a1, out a2, out a3);
            Assert.Equal((0.0, 1.0, 0.0), (a1, a2, a3));
            // beyond the rim: in the wedge, from the rim edge to the point; outside it, that face's rim normal
            P.SurfaceNormal(R + 10_000, 5_000, 0, out a1, out a2, out a3);
            Assert.Equal(10_000 / Math.Sqrt(1.25e8), a1, 12); Assert.Equal(5_000 / Math.Sqrt(1.25e8), a2, 12);
            P.SurfaceNormal(R + 10_000, 50_000, 0, out a1, out a2, out a3);
            Assert.Equal(nrR, a1, 12); Assert.Equal(nzR, a2, 12);
            // LocalUp - the unit's and the camera's up - is never NaN and never zero on a grid through the rim, the axis and the centre
            int n = 0;
            foreach (double r in new[] { 0.0, 1.0, 1e6, 8e6, 11.92e6, R - 1000, R - 1, R, R + 1, R + 1000, R + 1e6, 4e7 })
                foreach (double y in new[] { -2e7, -1e7, -1e5, -1, -1e-6, 0.0, 1e-6, 1, 1e5, 1e7, 2e7 })
                    foreach (double az in new[] { 0.0, 0.3, 1.7, Math.PI })
                    {
                        P.LocalUp(r * Math.Cos(az), y, r * Math.Sin(az), out double ux, out double uy, out double uz, out double height);
                        Assert.False(double.IsNaN(ux) || double.IsNaN(uy) || double.IsNaN(uz) || double.IsNaN(height), $"NaN at r {r}, y {y}");
                        Assert.Equal(1.0, Math.Sqrt(ux * ux + uy * uy + uz * uz), 12);
                        n++;
                    }
            _out.WriteLine($"normals: {2 * (lens.Rows - 1)} profile points on both faces match; LocalUp unit at {n} points through the rim, the axis and the centre; rim normals ({nrR:0.00000}, +-{nzR:0.00000})");
        }

        private sealed class TupleTolerance : IEqualityComparer<(double, double, double)>
        {
            private readonly double _tol;
            public TupleTolerance(double tol) { _tol = tol; }
            public bool Equals((double, double, double) a, (double, double, double) b) => Math.Abs(a.Item1 - b.Item1) <= _tol && Math.Abs(a.Item2 - b.Item2) <= _tol && Math.Abs(a.Item3 - b.Item3) <= _tol;
            public int GetHashCode((double, double, double) t) => 0;
        }

        // ------------------------------------------------------------------ 5. not an ellipsoid

        [Fact]
        public void The_lens_is_not_a_resized_ellipsoid_through_its_pole_and_rim()
        {
            double a = P.EqRadius, cc = P.PolarRadius, r = 8_000_000.0;
            double ellipsoid = cc * Math.Sqrt(1 - (r / a) * (r / a)), lens = P.SurfaceHeight(r);
            Assert.InRange(ellipsoid, 8_721_000.0, 8_722_000.0); // 10,070.7 km x sqrt(1 - 0.25) = 8,721.5 km
            Assert.Equal(7_569_800.0, lens, 6);            // the profile's row at 8,000 km
            double gap = ellipsoid - lens;
            Assert.InRange(gap, 1_100_000.0, 1_200_000.0); // about 1,150 km, against the data's 0.1 km precision
            // a NON-AXIS place (azimuth 30 degrees, 8,000 km out): a 1 km cube halfway between the two surfaces is air on the lens,
            // though the ellipsoid holds it
            double phi = Math.PI / 6, mid = 0.5 * (ellipsoid + lens);
            int k = 10;
            double s = VoxelPlanet.CubeEdge(k);
            int cx = (int)Math.Floor(r * Math.Cos(phi) / s), cy = (int)Math.Floor(mid / s), cz = (int)Math.Floor(r * Math.Sin(phi) / s);
            double ex = (cx + 0.5) * s, ey = (cy + 0.5) * s, ez = (cz + 0.5) * s;
            Assert.True((ex * ex + ez * ez) / (a * a) + ey * ey / (cc * cc) < 1);
            Assert.False(P.Solid(k, cx, cy, cz));
            // across the whole face the lens lies inside the ellipsoid between pole and rim (to the data's rounding near the pole); the
            // widest gap, some 2,774 km, is at 13,840 km out, where the ellipsoid still stands steep and the lens has reached 45 degrees
            double worst = 0;
            for (int i = 1; i < P.Lens.Rows - 1; i++)
            {
                double ri = P.Lens.R[i], ze = cc * Math.Sqrt(1 - (ri / a) * (ri / a));
                Assert.True(P.Lens.Z[i] <= ze + 100, $"row {i}");
                worst = Math.Max(worst, ze - P.Lens.Z[i]);
            }
            Assert.InRange(worst, 2_700_000.0, 2_850_000.0);
            _out.WriteLine($"r 8,000 km: ellipsoid {ellipsoid / 1000:#,0.0} km, lens {lens / 1000:#,0.0} km, gap {gap / 1000:#,0.0} km; largest gap over the profile {worst / 1000:#,0.0} km");
        }

        // ------------------------------------------------------------------ 6. the equatorial torus (the card's Ring)

        [Fact]
        public void The_equatorial_torus_has_the_cards_centre_line_and_tube_lies_in_the_equator_plane_and_clears_the_rim()
        {
            double rc = D.TorusCentreRadius, rt = D.TorusTubeRadius;
            Assert.Equal("EquatorialTorus", D.TorusIdentifier);
            Assert.Equal(25_940_300.0, rc, 3);
            Assert.Equal(6_508_900.0, rt, 3);
            Assert.Equal(19_431.0, Math.Round((rc - rt) / 1000));
            Assert.Equal(32_449.0, Math.Round((rc + rt) / 1000));
            Assert.Equal(3_431.0, Math.Round((rc - rt - P.EqRadius) / 1000));
            Assert.Equal(D.Number("ring.inner_face_radius_km") - D.Number("world.rim_radius_km"), Math.Round((rc - rt - P.EqRadius) / 1000));
            Assert.Equal(D.Number("ring.inner_face_radius_km"), Math.Round((rc - rt) / 1000));
            Assert.Equal(D.Number("ring.outer_edge_radius_km"), Math.Round((rc + rt) / 1000));
            // the very mesh the player draws (LedgeSky.TorusMesh, as VoxelPlanetDemo builds it)
            var pos = new List<OVec>(); var nrm = new List<OVec>(); var tri = new List<int>();
            LedgeSky.TorusMesh(rc, rt, 192, 48, pos, nrm, tri);
            double minR = double.MaxValue, maxR = 0, maxY = 0, worstTube = 0;
            foreach (var p in pos)
            {
                double h = Math.Sqrt(p.X * p.X + p.Z * p.Z);
                minR = Math.Min(minR, h); maxR = Math.Max(maxR, h); maxY = Math.Max(maxY, Math.Abs(p.Y));
                worstTube = Math.Max(worstTube, Math.Abs(Math.Sqrt((h - rc) * (h - rc) + p.Y * p.Y) - rt));
            }
            Assert.True(worstTube < 1e-6);                        // every vertex on the tube
            Assert.Equal(rc - rt, minR, 3);                        // the inner face
            Assert.Equal(rc + rt, maxR, 3);                        // the outer edge
            Assert.Equal(rt, maxY, 3);                             // symmetric about the equator plane
            Assert.Equal(0.0, pos.Average(p => p.Y), 3);
            Assert.True(minR - P.EqRadius > 3_400_000.0);         // it clears the rim
            int inward = 0;
            for (int i = 0; i < tri.Count; i += 3)
            {
                var a = pos[tri[i]]; var b = pos[tri[i + 1]]; var c = pos[tri[i + 2]];
                var n = nrm[tri[i]] + nrm[tri[i + 1]] + nrm[tri[i + 2]];
                if ((b - a).Cross(c - a).Dot(n) <= 0) inward++;
            }
            Assert.Equal(0, inward);
            // and no cube of the body reaches it: the body's widest point is the rim
            Assert.True(P.BoundingRadius < rc - rt);
            _out.WriteLine($"torus: centre line {rc / 1000:#,0.0} km, tube {rt / 1000:#,0.0} km; spans {minR / 1000:#,0.0} to {maxR / 1000:#,0.0} km; {pos.Count} vertices, {tri.Count / 3} triangles, wound outward");
        }

        // ------------------------------------------------------------------ 7. the Sun, the Rift and the Moon

        [Fact]
        public void The_Sun_and_the_Rift_are_exactly_opposite_at_the_cards_distance_on_an_orbit_tilted_25_degrees_and_the_Moon_stands_where_documented()
        {
            var bodies = LedgeSky.Bodies(D);
            var sun = bodies.Single(b => b.Name == "Sun"); var rift = bodies.Single(b => b.Name == "Rift"); var moon = bodies.Single(b => b.Name == "Moon");
            var us = sun.Position.Normalized(); var ur = rift.Position.Normalized();
            Assert.Equal(-1.0, us.Dot(ur), 12);
            Assert.Equal(8_295_400_000.0, sun.Position.Length, 0);   // revision 2026-12-14
            Assert.Equal(8_295_400_000.0, rift.Position.Length, 0);
            Assert.Equal(D.OrbitDistance, sun.Position.Length, 0);
            LedgeSky.OrbitFrame(D, out var node, out var high, out var normal);
            Assert.Equal(25.0, OVec.AngleDeg(normal, new OVec(0, 1, 0)), 9);   // the orbit plane against the equator plane
            Assert.Equal(0.0, sun.Position.Dot(normal) / sun.Position.Length, 12);
            Assert.Equal(0.0, rift.Position.Dot(normal) / rift.Position.Length, 12);
            Assert.Equal(0.0, node.Y, 12);                                       // the node lies in the equator plane
            // the tilt's direction is held still (revision 2026-12-14): no drift in the data, and nothing here depends on time
            Assert.True(D.IsNull("world.tilt_direction_drifts_round_in_days"));
            Assert.Equal("none", D.Text("world.tilt_drift_sense"));
            // the Sun's height above the equator plane: asin(sin 25 sin(phase)) (the cycle-of-light rule of the constants file)
            double elev = Math.Asin(us.Y) * 180 / Math.PI, phase = D.Number("orbit.sun_phase_deg");
            Assert.Equal(Math.Asin(Math.Sin(25 * Math.PI / 180) * Math.Sin(phase * Math.PI / 180)) * 180 / Math.PI, elev, 9);
            // sizes: the Sun's working radius; the Rift a disc of the Sun's width in the orbit plane (edge-on from the world)
            Assert.Equal(87_000_000.0, sun.Radius);
            Assert.Equal(sun.Radius, rift.Radius);
            Assert.Equal(0.0, OVec.AngleDeg(rift.ThinAxis, normal), 9);
            // the disc: 1.2018 degrees from the world with the working radius (the card: 1.2); the file's 1.201 is the precise radius's
            Assert.Equal(1.2018, Math.Round(2 * Math.Atan(sun.Radius / sun.Position.Length) * 180 / Math.PI, 4));
            Assert.Equal(D.Number("sun.disc_deg_across"), Math.Round(2 * Math.Atan(D.Metres("sun.radius_km") / sun.Position.Length) * 180 / Math.PI, 3));
            // the Moon (standing still): by its star at its loop's far point (the placeholder rule's 6,300,000 km), in the orbit plane,
            // the yardstick's 3,475 km wide; the rule's near pass (the far end at the world) lies within the file's OWN near-pass
            // table, which is the bound asserted here: the file's stated range starts at 1,991,000 km, 97 km above its own table's
            // nearest pass (1,990,903 km) - a known defect of the supplied data, reported, not resolved
            Assert.Equal(6_300_000_000.0, (moon.Position - sun.Position).Length, 0);
            var passes = D.List("moon.near_passes.rows").Cast<List<object>>().Select(q => (double)q[2]).ToList();
            double nearPass = D.Number("sun_rift_orbit.radius_km") - D.Number("moon.placeholder_rule.far_point_from_star_km");
            Assert.InRange(nearPass, passes.Min(), passes.Max());
            Assert.Equal(1_990_903.0, passes.Min());
            Assert.Equal(1_991_000.0, (double)D.List("moon.placeholder_rule.near_pass_km_from_world_range")[0]);
            Assert.Equal(0.0, moon.Position.Dot(normal) / moon.Position.Length, 12);
            Assert.Equal(1_737_500.0, moon.Radius);
            double moonFromSun = OVec.AngleDeg(moon.Position, sun.Position);
            Assert.True(moonFromSun > 5, "the Moon is off the Sun's line of sight from the world");
            _out.WriteLine($"sun {sun.Position}, rift {rift.Position} (dot of directions {us.Dot(ur):0.000000000000}); orbit normal {normal}; sun {elev:0.000} deg above the equator plane; moon {moon.Position} ({moon.Position.Length / 1e9:0.000} Mkm from the world, {moonFromSun:0.0} deg from the Sun)");
        }

        [Fact]
        public void A_stand_in_drawn_nearer_keeps_its_true_direction_and_its_true_width_from_the_camera()
        {
            foreach (var body in LedgeSky.Bodies(D))
                foreach (var cam in new[] { new OVec(0, 10_070_700, 0), new OVec(2e7, 3e7, -1e7), new OVec(-3e9, 1e9, 2e9) })
                {
                    double maxDraw = LedgeSky.DrawDistance(D, P.BoundingRadius, cam.Length);
                    LedgeSky.DrawPlacement(body.Position, body.Radius, cam, maxDraw, out var at, out double radius);
                    var trueDir = body.Position - cam; var drawDir = at - cam;
                    double sinOff = trueDir.Cross(drawDir).Length / (trueDir.Length * drawDir.Length); // well conditioned (acos is not, near 1)
                    Assert.True(sinOff < 1e-12 && trueDir.Dot(drawDir) > 0, $"{body.Name}: direction off by {sinOff}");
                    double trueAng = Math.Asin(body.Radius / trueDir.Length), drawAng = Math.Asin(radius / drawDir.Length);
                    Assert.Equal(trueAng, drawAng, 12);
                    // its NEAR side at the rule's distance (or the true place where that is nearer), so WHOLLY beyond the scene - past
                    // the body and the torus (the scene's far bound: the camera's distance from the centre plus the scene's radius)
                    double near = drawDir.Length - radius, trueNear = trueDir.Length - body.Radius;
                    Assert.True(Math.Abs(near - Math.Min(maxDraw, trueNear)) < 1e-3, $"{body.Name}: near side {near} vs {Math.Min(maxDraw, trueNear)}");
                    if (trueNear > maxDraw) Assert.True(near > cam.Length + D.TorusOuterRadius, $"{body.Name}: its near side {near} inside the scene's far bound");
                }
            // far out (camera level 30, on the Sun's side of the world): the scaled Sun is the largest stand-in; its near side still clears the
            // scene (b1 centred it at the rule's distance and its near side came 9,000 km inside)
            foreach (var body in LedgeSky.Bodies(D))
                foreach (var dirn in new[] { new OVec(1, 0, 0), new OVec(0, 0.3, 1).Normalized(), body.Position.Normalized(), -body.Position.Normalized() })
                {
                    var cam = dirn * VoxelZoom.CameraDistance(P, P.Top);
                    double maxDraw = LedgeSky.DrawDistance(D, P.BoundingRadius, cam.Length);
                    LedgeSky.DrawPlacement(body.Position, body.Radius, cam, maxDraw, out var at, out double radius);
                    double near = (at - cam).Length - radius;
                    if ((body.Position - cam).Length - body.Radius > maxDraw) Assert.True(near > cam.Length + D.TorusOuterRadius, $"{body.Name} at k = 30: near side {near / 1000:#,0} km inside the scene's far bound {(cam.Length + D.TorusOuterRadius) / 1000:#,0} km");
                }
        }

        // ------------------------------------------------------------------ 8. the gameplay the shape touches

        [Fact]
        public void A_ray_from_above_meets_the_cubes_at_the_lens_surface_and_the_ideal_lens_agrees_within_a_cube()
        {
            foreach (int k in new[] { 0, 6, 12, 17 })
                foreach (var (rKm, azDeg) in new[] { (300.0, 20.0), (8000.0, 37.0), (13600.0, 200.0), (15990.0, 0.0) })
                {
                    double s = VoxelPlanet.CubeEdge(k), r = rKm * 1000.0, az = azDeg * Math.PI / 180, h = P.SurfaceHeight(r);
                    if (h < 4 * s) continue; // a ray straight down at the rim's thin edge: nothing to meet at a coarse level
                    double x = r * Math.Cos(az), z = r * Math.Sin(az), y0 = h + 40 * s;
                    Assert.True(P.RaycastBounded(k, x, y0, z, 0, -1, 0, 80 * s, (cx, cy, cz) => P.Solid(k, cx, cy, cz), out var hit, out double wx, out double wy, out double wz));
                    Assert.InRange(wy, h - 4 * s, h + 4 * s);
                    Assert.True(P.RayHitsBody(x, y0, z, 0, -1, 0, out double t, out double _, out double ny, out double _));
                    Assert.Equal(h, y0 - t, 3);
                    P.Lens.NormalAt(r, out double _, out double pnz);
                    Assert.Equal(pnz, ny, 9); // the profile's own normal there (its faces reach 47.2 degrees: n_y 0.679)
                }
            // a ray along the equator plane meets the rim at the rim radius; one above the rim's edge misses the ideal lens
            Assert.True(P.RayHitsBody(-4e7, 0.1, 0, 1, 0, 0, out double tr, out double _, out double _, out double _));
            Assert.Equal(4e7 - P.EqRadius, tr, 0);
            Assert.False(P.RayHitsBody(-4e7, P.PolarRadius + 1000, 0, 1, 0, 0, out double _, out double _, out double _, out double _));
        }

        [Fact]
        public void Walk_links_and_local_up_near_the_pole_are_round_24s_board_and_a_coarse_route_to_mid_face_is_walked_exactly()
        {
            // the board at the north pole (round 24's cells and links, its costs) sits on the lens's flat cap
            Assert.Equal((int)Math.Floor(P.PolarRadius + 0.5), P.BoardBase + 3);
            var start = P.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2));
            Assert.True(P.IsCell(start));
            Assert.Equal(P.BoardGrid.WalkLinksFrom(new WalkCell(new BrickChunk(1, 0), 2)).Count, P.LinksFrom(start).Count(l => P.IsBoardCell(l.To)));
            // a coarse order at camera level 16 to a non-axis place 300 km out: every step fits a turn; the walk spends exactly the cost
            int k = 16, R = VoxelRoute.RouteLevel(P, k), n = VoxelLedger.TierAt(k);
            double rr = 300_000, az = 0.6;
            var target = P.NearestCellAt(R, rr * Math.Cos(az), P.SurfaceHeight(rr), rr * Math.Sin(az), 4 * VoxelPlanet.CubeEdge(R));
            Assert.True(target.HasValue);
            var plan = VoxelRoute.FindCoarse(P, start, target.Value);
            Assert.True(plan.Ok, plan.Refusal);
            var w = new VoxelWalker(P, start, n);
            Assert.True(w.Issue(plan).Accepted);
            int turns = 1;
            while (w.HasOrder && turns < 1000) { w.AdvanceTurn(n); turns++; }
            Assert.Equal(plan.Path[plan.Path.Count - 1], w.Position);
            Assert.Equal(plan.CostDm, w.TotalSpentDm);
            // the unit's up there is the lens's normal (LocalUp), unit length
            VoxelPlanet.FloorPoint(w.Position, out double fx, out double fy, out double fz);
            P.LocalUp(fx, fy, fz, out double ux, out double uy, out double uz, out double _);
            P.SurfaceNormal(fx, fy, fz, out double sx, out double sy, out double sz);
            Assert.Equal(0.0, OVec.AngleDeg(new OVec(ux, uy, uz), new OVec(sx, sy, sz)), 9);
            _out.WriteLine($"k {k}: route level {R}, {plan.StepCount} steps, {VoxelLedger.Metres(plan.CostDm)}, {turns} turns at tier {n}; up there {OVec.AngleDeg(new OVec(ux, uy, uz), new OVec(0, 1, 0)):0.000} deg from the axis");
        }

        // ---- the camera kept out of the lens (VoxelZoom.ClearDistance)

        /// The demo's pose (VoxelPlanetDemo.Frame / Pose) for a focus, a gliding camera level, a tilt and a heading: the target blends
        /// from the focus to the centre, the line of sight leaves it at the tilt above the focus's horizontal.
        private static void Pose(OVec focus, double k, double tiltDeg, double headingDeg, out OVec target, out OVec dir, out double ladder)
        {
            P.LocalUp(focus.X, focus.Y, focus.Z, out double ux, out double uy, out double uz, out double _);
            var up = new OVec(ux, uy, uz);
            var reference = Math.Abs(up.Y) > 0.99 ? new OVec(0, 0, 1) : new OVec(0, 1, 0);
            var north = (reference - up * reference.Dot(up)).Normalized();
            var fwd = OVec.Rotate(north, up, headingDeg);
            target = OVec.Lerp(focus, new OVec(0, 0, 0), VoxelZoom.CentreBlend(P, k));
            double tilt = tiltDeg * Math.PI / 180.0;
            dir = (up * Math.Sin(tilt) - fwd * Math.Cos(tilt)).Normalized();
            ladder = VoxelZoom.CameraDistance(P, k);
        }

        /// A point's height above the ideal lens (negative inside): the vertical gap to the nearer face within the rim's cylinder.
        private static double AboveLens(OVec p)
        {
            double r = Math.Sqrt(p.X * p.X + p.Z * p.Z);
            if (r >= P.EqRadius) return Math.Sqrt((r - P.EqRadius) * (r - P.EqRadius) + p.Y * p.Y);
            return Math.Abs(p.Y) - P.SurfaceHeight(r);
        }

        [Fact]
        public void The_camera_never_stands_inside_the_lens_and_every_ladder_pose_that_was_clear_is_unchanged()
        {
            double rs = P.EqRadius - 2 * VoxelPlanet.CubeEdge(19), rm = 8_000_000;
            var foci = new[]
            {
                ("the pole", new OVec(0, P.PolarRadius, 0)),
                ("mid-face", new OVec(rm * Math.Cos(0.7), P.SurfaceHeight(rm), rm * Math.Sin(0.7))),
                ("the rim's southern side", new OVec(rs, -P.SurfaceHeight(rs), 0)),
            };
            // the red case, synthetic (r2: framing the Ring lengthens the ladder enough that its own poses rarely enter the lens): a
            // target at the world's centre with a ladder distance half the pole's height - the rule stands the camera outside, by its share
            var up = new OVec(0, 1, 0);
            double shortLadder = 0.5 * P.PolarRadius, pushed = VoxelZoom.ClearDistance(P, new OVec(0, 0, 0), up, shortLadder);
            Assert.True(AboveLens(up * shortLadder) < 0);
            Assert.Equal(P.PolarRadius + VoxelZoom.BodyClearanceShare * shortLadder, pushed, 0);
            int poses = 0, changed = 0, ladderInside = 0;
            double lowest = double.MaxValue, deepestLadder = double.MaxValue;
            foreach (var (name, focus) in foci)
                foreach (double tilt in new[] { 15.0, 25, 35, 45, 55, 65, 75, 89 })
                    for (int heading = 0; heading < 360; heading += 45)
                    {
                        double previous = 0;
                        for (int i = 0; i <= 120; i++)
                        {
                            double k = i * 0.25;
                            Pose(focus, k, tilt, heading, out var target, out var dir, out double ladder);
                            double d = VoxelZoom.ClearDistance(P, target, dir, ladder);
                            var cam = target + dir * d;
                            double above = AboveLens(cam), aboveLadder = AboveLens(target + dir * ladder);
                            poses++;
                            lowest = Math.Min(lowest, above);
                            deepestLadder = Math.Min(deepestLadder, aboveLadder);
                            if (aboveLadder <= 0) ladderInside++;
                            Assert.True(above > 0, $"{name}, k {k}, tilt {tilt}, heading {heading}: the camera {above / 1000:0.0} km above the lens");
                            Assert.True(d >= ladder);
                            if (d != ladder)
                            {
                                changed++;
                                Assert.True(k > 18 && k < 24, $"{name}, k {k}, tilt {tilt}: moved off the ladder ({ladder:0} -> {d:0} m)");
                                // just beyond the body along the line of sight: the share of the ladder's distance clear of the surface
                                var o = target + dir * (d - VoxelZoom.BodyClearanceShare * ladder);
                                Assert.True(Math.Abs(AboveLens(o)) < 1_000, $"{name}, k {k}: the clearance does not start at the surface ({AboveLens(o):0} m)");
                            }
                            Assert.True(d >= previous - 1e-6, $"{name}, tilt {tilt}, heading {heading}: the distance shrank zooming out at k {k}");
                            previous = d;
                        }
                    }
            // the pilot is untouched
            var pilot = new VoxelPlanet();
            Assert.Equal(1234.5, VoxelZoom.ClearDistance(pilot, new OVec(0, 240, 0), new OVec(0, 1, 0), 1234.5));
            _out.WriteLine($"{poses} poses: none inside (lowest {lowest:0.0} m above the lens); the ladder alone inside at {ladderInside} (deepest {deepestLadder / 1000:0.0} km), {changed} moved off the ladder, all at camera levels 18 to 24 exclusive; synthetic red case: {shortLadder / 1000:#,0} km from the centre -> {pushed / 1000:#,0} km");
        }

        // ---- round 33 r2: the remaining nonvisual checks of the packet

        [Fact]
        public void The_southern_face_mirrors_the_northern_off_the_axis_and_off_the_cardinal_directions()
        {
            int n = 0;
            foreach (double rKm in new[] { 1_000.0, 4_700.0, 8_000.0, 11_300.0, 13_600.0, 15_100.0, 15_900.0 })
                foreach (double azDeg in new[] { 17.0, 52.0, 133.0, 241.0, 307.0 })
                {
                    double r = rKm * 1000.0, az = azDeg * Math.PI / 180, x = r * Math.Cos(az), z = r * Math.Sin(az), h = P.SurfaceHeight(r);
                    // the ideal lens: straight down from above meets the northern face at +h, straight up from below the southern at -h
                    Assert.True(P.RayHitsBody(x, 3e7, z, 0, -1, 0, out double tDown, out double nx1, out double ny1, out double nz1));
                    Assert.True(P.RayHitsBody(x, -3e7, z, 0, 1, 0, out double tUp, out double nx2, out double ny2, out double nz2));
                    Assert.Equal(h, 3e7 - tDown, 3);
                    Assert.Equal(-h, -3e7 + tUp, 3);
                    Assert.Equal(nx1, nx2, 12); Assert.Equal(ny1, -ny2, 12); Assert.Equal(nz1, nz2, 12);
                    // the cubes: three cubes inside either face solid, three outside air, at level 0 and level 6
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
            _out.WriteLine($"{n} places off the axis and the cardinal directions: the faces mirror (heights to the millimetre, normals to 1e-12), the cubes follow both faces");
        }

        [Fact]
        public void The_spin_is_one_turn_more_than_the_days_of_a_circuit_and_the_circuit_is_the_cycle_of_light()
        {
            double circuit = D.CircuitDays, day = D.DayHours, spin = D.SpinHoursAgainstTheStars;
            Assert.Equal(28.0, circuit);
            Assert.Equal(24.0, day);
            Assert.Equal(D.Number("cycle_of_light.days"), circuit);
            // re-derived here, not copied: 28 days of 24 hours hold 29 turns against the stars (prograde)
            double turns = circuit * 24.0 / day + 1;
            Assert.Equal(29.0, turns);
            Assert.Equal(23.1724, Math.Round(circuit * 24.0 / turns, 4));
            Assert.Equal(spin, Math.Round(circuit * 24.0 / turns, 4));
            Assert.Equal(D.Number("world.spin_period_hours_measured_from_the_tilt_node"), spin);   // the tilt held still: the same
            Assert.Equal(D.Number("sun_rift_orbit.sun_moves_against_the_stars_deg_per_day"), Math.Round(360.0 / circuit, 3));
            _out.WriteLine($"circuit {circuit} d = cycle of light {D.Number("cycle_of_light.days")} d; spin {spin} h = {circuit} x 24 / {turns} = {circuit * 24.0 / turns:0.000000} h; day {day} h (stored, not shown: nothing in the player turns)");
        }

        [Fact]
        public void The_Moon_stands_still_its_place_the_same_at_two_times_and_from_two_loads()
        {
            var first = LedgeSky.Bodies(D).Single(b => b.Name == "Moon");
            System.Threading.Thread.Sleep(50);
            var second = LedgeSky.Bodies(D).Single(b => b.Name == "Moon");
            var reloaded = LedgeSky.Bodies(AstronomyFiles.Load()).Single(b => b.Name == "Moon");
            Assert.Equal(first.Position, second.Position);
            Assert.Equal(first.Position, reloaded.Position);
            Assert.Equal(first.Radius, second.Radius);
            // where it stands, documented: at its loop's far point from its star, the loop turned by Track B's PROVISIONAL angle
            var sun = LedgeSky.Bodies(D).Single(b => b.Name == "Sun").Position;
            Assert.Equal(D.MoonFarPoint, (first.Position - sun).Length, 0);
            double turn = OVec.AngleDeg(first.Position - sun, -sun);   // from the Sun's line toward the world
            Assert.Equal(D.Number("moon.axis_turn_deg"), turn, 6);
            _out.WriteLine($"Moon {first.Position} at both times and from a second load; {D.MoonFarPoint / 1000:#,0} km from the Sun, its loop turned {turn:0.000} deg; {first.Position.Length / 1000:#,0} km from the world");
        }

        [Fact]
        public void The_whole_world_framing_holds_the_body_and_the_Ring_in_the_camera_frame_and_the_drawn_level_reads_the_same_field_of_view()
        {
            double w = VoxelZoom.WholeWorldDistance(P), half = VoxelZoom.FovDeg * Math.PI / 360.0, aspect = 16.0 / 9.0;
            double halfH = Math.Atan(Math.Tan(half) * aspect);
            // the whole-world pose at every tilt and heading the camera allows (target the centre), the 16:9 frame the players use:
            // every extreme point of the body and 48 points of the torus project inside the frame
            var pts = new List<OVec> { new OVec(P.EqRadius, 0, 0), new OVec(-P.EqRadius, 0, 0), new OVec(0, 0, P.EqRadius), new OVec(0, 0, -P.EqRadius), new OVec(0, P.PolarRadius, 0), new OVec(0, -P.PolarRadius, 0) };
            for (int i = 0; i < 16; i++)
            {
                double th = 2 * Math.PI * i / 16;
                pts.Add(new OVec(D.TorusOuterRadius * Math.Cos(th), 0, D.TorusOuterRadius * Math.Sin(th)));
                pts.Add(new OVec(D.TorusCentreRadius * Math.Cos(th), D.TorusTubeRadius, D.TorusCentreRadius * Math.Sin(th)));
                pts.Add(new OVec(D.TorusCentreRadius * Math.Cos(th), -D.TorusTubeRadius, D.TorusCentreRadius * Math.Sin(th)));
            }
            double worstV = 0, worstH = 0;
            foreach (double tilt in new[] { 15.0, 35, 55, 75, 89 })
                for (int heading = 0; heading < 360; heading += 30)
                {
                    Pose(new OVec(0, P.PolarRadius, 0), VoxelZoom.WholeWorldLevel, tilt, heading, out var target, out var dir, out double ladder);
                    Assert.Equal(w, ladder, 3);
                    Assert.Equal(0.0, target.Length, 3);                          // the target is the world's centre
                    var cam = target + dir * VoxelZoom.ClearDistance(P, target, dir, ladder);
                    var fwd = (target - cam).Normalized();
                    var right = new OVec(0, 1, 0).Cross(fwd).Normalized();
                    if (right.Length < 0.5) right = new OVec(1, 0, 0);
                    var upv = fwd.Cross(right).Normalized();
                    foreach (var q in pts)
                    {
                        var v = q - cam;
                        double f = v.Dot(fwd);
                        Assert.True(f > 0);
                        double av = Math.Abs(Math.Atan(v.Dot(upv) / f)), ah = Math.Abs(Math.Atan(v.Dot(right) / f));
                        worstV = Math.Max(worstV, av); worstH = Math.Max(worstH, ah);
                    }
                }
            Assert.True(worstV < half && worstH < halfH, $"vertical {worstV * 180 / Math.PI:0.0} of {half * 180 / Math.PI:0.0} deg, horizontal {worstH * 180 / Math.PI:0.0} of {halfH * 180 / Math.PI:0.0}");
            // the drawn level (the LOD) reads the camera's own field of view: recomputed here from FovDeg and the documented rule
            for (int k = VoxelZoom.LocalTop + 1; k <= VoxelZoom.WholeWorldLevel; k++)
            {
                double nCubes = 21.0 * Math.Pow(4.0, (k - VoxelZoom.LocalTop) / (double)(VoxelZoom.WholeWorldLevel - VoxelZoom.LocalTop));
                double viewHeight = 2.0 * Math.Tan(VoxelZoom.FovDeg * Math.PI / 360.0) * VoxelZoom.CameraDistance(P, k);
                int want = Math.Max(0, Math.Min(VoxelZoom.MaxDrawnLevel, Math.Min(k, (int)Math.Round(Math.Log(viewHeight / nCubes, 2.0)))));
                Assert.Equal(want, VoxelZoom.DrawnLevel(P, k));
            }
            _out.WriteLine($"whole-world distance {w / 1000:#,0} km frames {P.FrameRadius / 1000:#,0} km: worst point {worstV * 180 / Math.PI:0.0} deg of {half * 180 / Math.PI:0.0} vertically, {worstH * 180 / Math.PI:0.0} of {halfH * 180 / Math.PI:0.0} horizontally; drawn levels k 0..30: {string.Join(" ", Enumerable.Range(0, 31).Select(k => VoxelZoom.DrawnLevel(P, k)))}");
        }

        [Fact]
        public void At_x1_over_the_start_the_camera_stands_inside_a_solid_level_4_cube_of_the_coarse_lattice_the_far_ground_probe_uses()
        {
            // round 33 r2, the sky probe found no sky at x1 (b1): the far-ground fallback marches the level k + 4 lattice from the
            // camera, and on the lens the board's floor lies 11 m into a 16 m level-4 cube, so the camera 4.7 m above the floor stands
            // INSIDE a solid cube and every ray - the sky's too - met ground at once. The player now skips the camera's own coarse cube.
            var start = P.FromBoardCell(new WalkCell(new BrickChunk(1, 0), 2));
            VoxelPlanet.FloorPoint(start, out double fx, out double fy, out double fz);
            var focus = new OVec(fx, fy, fz);
            int solidAtCamera = 0;
            for (int heading = 0; heading < 360; heading += 45)
            {
                Pose(focus, 0, 15, heading, out var target, out var dir, out double ladder);
                var cam = target + dir * VoxelZoom.ClearDistance(P, target, dir, ladder);
                double s4 = VoxelPlanet.CubeEdge(4);
                int cx = (int)Math.Floor(cam.X / s4), cy = (int)Math.Floor(cam.Y / s4), cz = (int)Math.Floor(cam.Z / s4);
                if (P.Solid(4, cx, cy, cz)) solidAtCamera++;
                // a ray up the sky from the camera, its own cube skipped (the fix), meets nothing
                var sky = (dir + new OVec(0, 1, 0)).Normalized();
                Assert.False(P.RaycastBounded(4, cam.X, cam.Y, cam.Z, sky.X, sky.Y, sky.Z, 12_000, (x, y, z) => !(x == cx && y == cy && z == cz) && P.Solid(4, x, y, z), out _, out _, out _, out _));
            }
            Assert.Equal(8, solidAtCamera);
            _out.WriteLine($"floor at {fy:0} m ({fy % 16:0} m into its level-4 cube); the camera's own level-4 cube solid at {solidAtCamera} of 8 headings; with it skipped the sky ray meets nothing");
        }

        // ---- round 33 adjudication

        /// The supplied profile's own inside test (G >= 0: inside or on the surface), the predicate the exact intersection must agree with.
        private static double Inside(double x, double y, double z)
        {
            double r = Math.Sqrt(x * x + z * z);
            if (r >= P.Lens.RimRadius) return P.Lens.RimRadius - r - Math.Abs(y);
            return Math.Min(P.Lens.HeightAt(r) - Math.Abs(y), P.Lens.RimRadius - r);
        }

        [Fact]
        public void A_ray_through_the_flattening_zone_near_the_rim_is_not_reported_as_a_miss()
        {
            // the reviewer's ray (b3's convex search returned a miss): from (17,000, -1,078, 0) km toward (-1, 1.07, 0)
            double l = Math.Sqrt(1 + 1.07 * 1.07), ox = 17_000_000, oy = -1_078_000, dx = -1 / l, dy = 1.07 / l;
            Assert.True(P.RayHitsBody(ox, oy, 0, dx, dy, 0, out double t, out double nx, out double ny, out double nz));
            double first = double.NaN;
            for (int i = 0; i <= 400_000 && double.IsNaN(first); i++) { double tt = i * 10.0; if (Inside(ox + dx * tt, oy + dy * tt, 0) >= 0) first = tt; }
            Assert.InRange(t, first - 10.001, first + 1e-6);              // the exact entry lies within the march step before its first inside sample
            Assert.Equal(1_470.2, t / 1000, 1);
            Assert.True(Math.Abs(Inside(ox + dx * t, oy + dy * t, 0)) < 1.0); // on the surface
            Assert.Equal(1.0, Math.Sqrt(nx * nx + ny * ny + nz * nz), 9);
            _out.WriteLine($"the reviewer's ray: entry at {t / 1000:0.000} km (a 10 m march: first inside at {first / 1000:0.000} km)");
        }

        [Fact]
        public void The_exact_lens_intersection_agrees_with_a_dense_march_on_random_and_rim_grazing_rays()
        {
            var rng = new Random(33);
            int rays = 0, hits = 0, marchOnlyMisses = 0;
            for (int n = 0; n < 1500; n++)
            {
                OVec o, d;
                if (n % 3 == 0)
                {
                    // aimed at the rim zone (r 12,000..16,000 km, |y| under 3,000 km), from 20,000-40,000 km out, many of them grazing
                    double az = rng.NextDouble() * 2 * Math.PI, r = 12e6 + 4e6 * rng.NextDouble(), y = (rng.NextDouble() * 2 - 1) * 3e6;
                    var aim = new OVec(r * Math.Cos(az), y, r * Math.Sin(az));
                    var from = new OVec(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1).Normalized() * (2e7 + 2e7 * rng.NextDouble());
                    o = from; d = (aim - from).Normalized();
                }
                else
                {
                    o = new OVec(rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1, rng.NextDouble() * 2 - 1).Normalized() * (1.8e7 + 3e7 * rng.NextDouble());
                    var aim = new OVec((rng.NextDouble() * 2 - 1) * 1.7e7, (rng.NextDouble() * 2 - 1) * 1.1e7, (rng.NextDouble() * 2 - 1) * 1.7e7);
                    d = (aim - o).Normalized();
                }
                rays++;
                bool hit = P.RayHitsBody(o.X, o.Y, o.Z, d.X, d.Y, d.Z, out double t, out _, out _, out _);
                // a dense march over the bounding sphere's chord, 1 km steps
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
                    if (double.IsNaN(first)) marchOnlyMisses++; // a graze thinner than the march's step: the exact routine still finds it
                }
            }
            _out.WriteLine($"{rays} rays ({rays / 3} aimed at the rim zone): {hits} hits, every march entry found, {marchOnlyMisses} grazes too thin for a 1 km march");
        }

        [Fact]
        public void At_the_reviewers_whole_world_pose_the_Ring_stands_in_front_of_the_lens_and_the_torus_ray_finds_it_first()
        {
            // k = 24, tilt 15, heading 0 over the north pole; the pointer ray through (640, 327) of 1280 x 720
            var focus = new OVec(0, P.PolarRadius, 0);
            Pose(focus, 24, 15, 0, out var target, out var dir, out double ladder);
            var cam = target + dir * VoxelZoom.ClearDistance(P, target, dir, ladder);
            var f = (target - cam).Normalized(); var right = new OVec(0, 1, 0).Cross(f).Normalized(); var upv = f.Cross(right).Normalized();
            double tf = Math.Tan(VoxelZoom.FovDeg * Math.PI / 360.0), ny = 327.0 / 720 * 2 - 1;
            var ray = (f + upv * (ny * tf)).Normalized();
            Assert.True(LedgeSky.RayHitsTorus(D.TorusCentreRadius, D.TorusTubeRadius, cam, ray, double.PositiveInfinity, out double tRing));
            Assert.True(P.RayHitsBody(cam.X, cam.Y, cam.Z, ray.X, ray.Y, ray.Z, out double tLens, out _, out _, out _));
            Assert.Equal(41_697, tRing / 1000, 0);
            Assert.Equal(56_652, tLens / 1000, 0);
            // the torus ray stops at a given distance: ground nearer than the Ring hides it
            Assert.False(LedgeSky.RayHitsTorus(D.TorusCentreRadius, D.TorusTubeRadius, cam, ray, tRing - 1000, out _));
            // a ray through the torus's hole meets no torus
            Assert.False(LedgeSky.RayHitsTorus(D.TorusCentreRadius, D.TorusTubeRadius, new OVec(0, 4e7, 0), new OVec(0, -1, 0), double.PositiveInfinity, out _));
            _out.WriteLine($"the reviewer's pixel: the torus at {tRing / 1000:#,0.0} km, the lens behind it at {tLens / 1000:#,0.0} km");
        }

        [Fact]
        public void The_Moons_size_is_the_cards_yardstick_read_whole_from_the_constants_file()
        {
            Assert.Equal("not decided; yardstick 3,475 km wide", D.Text("moon.size"));
            Assert.Equal(3_475_000.0, D.MoonDiameter);
            Assert.Equal("yardstick", D.Text("moon.size_choice"));
            Assert.False(D.Entries.ContainsKey("moon.diameter_km"));                  // no copy of the number in Track B's rows
            Assert.Equal(1_737_500.0, LedgeSky.Bodies(D).Single(b => b.Name == "Moon").Radius);
            // read whole, not by substring: a different number is read as written; none, or two, is an error the cross-check reports
            Assert.Equal(475.0, VoxelAstronomy.YardstickKm("not decided; yardstick 475 km wide"));
            Assert.Equal(12_345.0, VoxelAstronomy.YardstickKm("yardstick 12,345 km wide"));
            Assert.Throws<FormatException>(() => VoxelAstronomy.YardstickKm("not decided"));
            Assert.Throws<FormatException>(() => VoxelAstronomy.YardstickKm("yardstick 3,475 km or yardstick 4,000 km"));
            string json = File.ReadAllText(AstronomyFiles.RepoFile(AstronomyFiles.ConstantsJson));
            var noYardstick = VoxelAstronomy.CrossCheck(AstronomyFiles.Load(json: json.Replace("yardstick 3,475 km wide", "size to come")));
            Assert.Contains(noYardstick, b => b.Contains("moon.size") || b.Contains("yardstick"));
        }

        /// VoxelPlanetDemo.StartTiltDeg (the demo is a MonoBehaviour, not in the .NET tests' build).
        private const double DefaultTiltDeg = 55.0;
    }
}
