using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 36 (the owner: "Let's try to fix those wall issues"): the walls round 35 found standing at the rim at camera levels 21
    /// and 22, put to the body itself. The rings are drawn as the player draws them at those levels (ParentEdge and Skirts, the
    /// round 34 flat trial's lens, the levels and radii the player's probe recorded), centred where its poses stood: the start
    /// view over the north pole, a focus at the rim on the north face, the same on the south face, and one halfway out.
    /// Every side face is attributed to the view that emitted it (VoxelWallAudit) and asked: is its own cube solid, and is the
    /// cube across it air?
    public class VoxelRound36WallTests
    {
        private readonly ITestOutputHelper _out;
        public VoxelRound36WallTests(ITestOutputHelper output) { _out = output; }

        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles34.NewScaled);
        private static VoxelPlanet P => Shared.Value;

        /// (label, centre, rings as (level, rIn km, rOut km)): the radii the round 35 probe recorded at these camera levels.
        public static IEnumerable<(string Label, double X, double Y, double Z, (int L, double In, double Out)[] Rings)> Placements()
        {
            var p = P;
            double R = p.Lens.RimRadius;
            (double, double, double) Surface(double x, double y, double z)
            {
                p.LocalUp(x, y, z, out double ux, out double uy, out double uz, out double h);
                return (x - ux * h, y - uy * h, z - uz * h);
            }
            var pole = Surface(0, p.PolarRadius, 0);
            var rimN = Surface(0.995 * R, p.Lens.HeightAt(0.995 * R), 0);
            var rimS = Surface(0.995 * R, -p.Lens.HeightAt(0.995 * R), 0);
            var half = Surface(0, p.Lens.HeightAt(8569e3), 8569e3);
            var k21Default = new[] { (17, 0.0, 12582.9), (18, 12582.9, 25165.8), (19, 25165.8, 50331.6) };
            var k22Default = new[] { (18, 0.0, 25165.8), (19, 25165.8, 50331.6) };
            var k21Rim = new[] { (17, 0.0, 6291.5), (18, 6291.5, 12582.9), (19, 12582.9, 25165.8), (20, 25165.8, 50331.6) };
            var k22Rim = new[] { (18, 0.0, 12582.9), (19, 12582.9, 25165.8), (20, 25165.8, 50331.6) };
            yield return ("k21 start view (pole)", pole.Item1, pole.Item2, pole.Item3, k21Default);
            yield return ("k22 start view (pole)", pole.Item1, pole.Item2, pole.Item3, k22Default);
            yield return ("k21 rim, north face", rimN.Item1, rimN.Item2, rimN.Item3, k21Rim);
            yield return ("k22 rim, north face", rimN.Item1, rimN.Item2, rimN.Item3, k22Rim);
            yield return ("k21 rim, south face", rimS.Item1, rimS.Item2, rimS.Item3, k21Rim);
            yield return ("k22 halfway out (+z)", half.Item1, half.Item2, half.Item3, k22Default);
        }

        private static List<VoxelFace> Ring(VoxelPlanet p, int L, double x, double y, double z, double rInKm, double rOutKm)
        {
            var faces = new List<VoxelFace>();
            p.CollectFacesRing(L, x, y, z, rInKm * 1000, rOutKm * 1000, null, faces, new RingOptions { ParentEdge = true, Skirts = true });
            return faces;
        }

        private static string Report(string name, string text)
        {
            string dir = Environment.GetEnvironmentVariable("LEDGE_R36_REPORT_DIR");
            if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, name), text.Replace("\r\n", "\n")); }
            return text;
        }

        /// The hypothesis, asked of the faces as drawn: a side face is drawn only on a cube the body contains.
        [Fact]
        public void No_side_face_of_a_drawn_ring_lies_on_a_cube_the_body_does_not_contain()
        {
            var sb = new StringBuilder("| placement | level | faces | side | side on AIR cubes (curtain / floor-skirt) | covered (own solid, neighbour solid) | walls >= 5 (on air) | tallest | top faces on air | side faces with no emitting view |\n|---|---:|---:|---:|---|---:|---|---:|---:|---:|\n");
            var samples = new List<string>();
            int onAir = 0;
            foreach (var pl in Placements())
                foreach (var (L, rin, rout) in pl.Rings)
                {
                    var faces = Ring(P, L, pl.X, pl.Y, pl.Z, rin, rout);
                    var a = VoxelWallAudit.Audit(P, faces, 6);
                    onAir += a.SideOnAir;
                    sb.AppendLine($"| {pl.Label} | {L} | {a.Faces} | {a.SideFaces} | {a.SideOnAir} ({a.SideOnAirCurtain} / {a.SideOnAirFloorOrSkirt}) | {a.SideCovered} | {a.RunsAtLeast5} ({a.TallRunFacesOnAir} of {a.TallRunFaces} faces) | {a.MaxRun} | {a.TopOnAir} | {a.SideUnknownView} |");
                    foreach (var s in a.OnAirSamples.Take(3)) samples.Add($"{pl.Label}: " + VoxelWallAudit.SampleText(s));
                }
            string text = sb + "\nSamples of side faces on air cubes:\n" + string.Join("\n", samples) + "\n";
            _out.WriteLine(Report("r36-walls-hypothesis.md", "# Side faces of the drawn rings against the body (RingOptions: ParentEdge, Skirts)\n\n" + text));
            Assert.Equal(0, onAir);
        }

        /// The fix, measured against the old rule on the same rings: what it removes is exactly the side faces on air cubes; every
        /// other face (tops, real sides, skirts against a solid neighbour) is kept, face for face.
        [Fact]
        public void The_fix_removes_exactly_the_side_faces_on_air_cubes_and_nothing_else()
        {
            var sb = new StringBuilder("| placement | level | faces before | after | removed | removed on air | kept faces identical | walls >= 5 before / after | tallest before / after |\n|---|---:|---:|---:|---:|---:|---|---|---|\n");
            var p = AstronomyFiles34.NewScaled();   // its own instance: the switch is per body
            bool all = true;
            foreach (var pl in Placements())
                foreach (var (L, rin, rout) in pl.Rings)
                {
                    p.LegacyAirSideFaces = true;
                    var before = Ring(p, L, pl.X, pl.Y, pl.Z, rin, rout);
                    p.LegacyAirSideFaces = false;
                    var after = Ring(p, L, pl.X, pl.Y, pl.Z, rin, rout);
                    var setAfter = new HashSet<(int, int, int, int, byte)>(after.Select(f => (f.Level, f.X, f.Y, f.Z, f.Dir)));
                    var removed = before.Where(f => !setAfter.Contains((f.Level, f.X, f.Y, f.Z, f.Dir))).ToList();
                    var setBefore = new HashSet<(int, int, int, int, byte)>(before.Select(f => (f.Level, f.X, f.Y, f.Z, f.Dir)));
                    bool added = after.Any(f => !setBefore.Contains((f.Level, f.X, f.Y, f.Z, f.Dir)));
                    int removedOnAir = removed.Count(f => !p.Solid(f.Level, f.X, f.Y, f.Z));
                    var ab = VoxelWallAudit.Audit(p, before);
                    var aa = VoxelWallAudit.Audit(p, after);
                    // every face of before that is not a side face on an air cube is still there
                    bool keptIdentical = !added && removed.Count == removedOnAir && removedOnAir == ab.SideOnAir && aa.SideOnAir == 0 && aa.TopFaces == ab.TopFaces;
                    all &= keptIdentical;
                    sb.AppendLine($"| {pl.Label} | {L} | {before.Count} | {after.Count} | {removed.Count} | {removedOnAir} | {(keptIdentical ? "yes" : "NO")} | {ab.RunsAtLeast5} / {aa.RunsAtLeast5} | {ab.MaxRun} / {aa.MaxRun} |");
                }
            _out.WriteLine(Report("r36-walls-fix.md", "# The old rule against the fix, same rings\n\n" + sb));
            Assert.True(all);
        }
    }
}
