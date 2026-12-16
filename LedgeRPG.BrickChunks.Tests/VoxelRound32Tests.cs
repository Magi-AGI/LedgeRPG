using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 32 (the owner: "each cube defines like a local mesh for that cube but they all match up ... we want the cubes to be the
    /// unit of tessellation"; and the hard cut where the fine ring ends): the cube-local mesh rule's invariants on the scaled body's
    /// real level-17 ground (the whole-body view), and the ring seam rule (rings partition the ground). Pure C#, no Editor.
    public class VoxelRound32Tests
    {
        private static readonly Lazy<VoxelPlanet> Shared = new Lazy<VoxelPlanet>(AstronomyFiles.NewScaled);
        private static VoxelPlanet P => Shared.Value;
        private readonly ITestOutputHelper _out;
        public VoxelRound32Tests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void The_corner_rule_leaves_flat_ground_and_concave_corners_alone_and_bevels_a_convex_edge_by_half_a_cube()
        {
            // flat ground: the 4 cubes below the corner solid
            var flat = CubeLocal.At((x, y, z) => y < 0, 0, 0, 0, false);
            Assert.Equal((0.0, 0.0, 0.0), (flat.SX, flat.SY, flat.SZ));
            Assert.True(flat.NY > 0 && flat.NX == 0 && flat.NZ == 0);
            // a convex step edge along z: solid below y = 0 and left of x = 0 only
            var edge = CubeLocal.At((x, y, z) => y < 0 && x < 0, 0, 0, 0, false);
            Assert.Equal((-0.5, -0.5, 0.0), (edge.SX, edge.SY, edge.SZ));
            // the concave edge at the step's foot: 6 of 8 solid - never moved (nothing is added)
            var foot = CubeLocal.At((x, y, z) => y < 0 || x < 0, 0, 0, 0, false);
            Assert.Equal((0.0, 0.0, 0.0), (foot.SX, foot.SY, foot.SZ));
            // a convex corner: one cube
            var corner = CubeLocal.At((x, y, z) => x < 0 && y < 0 && z < 0, 0, 0, 0, false);
            Assert.Equal((-0.25, -0.25, -0.25), (corner.SX, corner.SY, corner.SZ));
            // pinned: no shift whatever the cubes
            var pinned = CubeLocal.At((x, y, z) => y < 0 && x < 0, 0, 0, 0, true);
            Assert.Equal((0.0, 0.0, 0.0), (pinned.SX, pinned.SY, pinned.SZ));
        }

        private static List<VoxelFace> WholeBodyL17()
        {
            int L = 17;
            double s = VoxelPlanet.CubeEdge(L);
            int o = (int)Math.Ceiling(P.EqRadius / s) + 2;
            var faces = new List<VoxelFace>();
            P.CollectFacesBox(L, -o, o, -o, o, -o, o, null, null, faces);
            return faces;
        }

        [Fact]
        public void On_the_whole_level_17_body_every_shifted_corner_stays_inside_every_solid_cube_round_it_and_shared_corners_agree()
        {
            var faces = WholeBodyL17();
            int L = 17;
            Func<int, int, int, bool> solid = (x, y, z) => P.Solid(L, x, y, z);
            var cache = new Dictionary<(int, int, int, int), CubeLocal.Corner>();
            var pos = new List<float>(); var nrm = new List<float>(); var tri = new List<int>();
            long corners = 0, moved = 0, outside = 0;
            double worst = 0;
            var vertexOf = new Dictionary<(int, int, int), (float, float, float)>();
            int disagreements = 0;
            foreach (var f in faces)
            {
                int before = pos.Count;
                VoxelMesh.AppendDeformedFace(f, 0, 0, 0, solid, null, cache, pos, nrm, tri);
                for (int c = 0; c < 4; c++)
                {
                    VoxelMesh.FaceCorner(f, c, out int X, out int Y, out int Z);
                    var cr = cache[(L, X, Y, Z)];
                    corners++;
                    if (cr.SX != 0 || cr.SY != 0 || cr.SZ != 0) moved++;
                    // containment: the moved corner, relative to its own cube (f.X, f.Y, f.Z), within [0, 1]^3 (cube units)
                    double rx = X + cr.SX - f.X, ry = Y + cr.SY - f.Y, rz = Z + cr.SZ - f.Z;
                    double ex = Math.Max(Math.Max(-rx, rx - 1), 0), ey = Math.Max(Math.Max(-ry, ry - 1), 0), ez = Math.Max(Math.Max(-rz, rz - 1), 0);
                    double e = Math.Max(ex, Math.Max(ey, ez));
                    worst = Math.Max(worst, e);
                    if (e > 1e-12) outside++;
                    // subtractive: inside every SOLID cube round the corner too (so it only cuts material away)
                    for (int i = 0; i < 8; i++)
                    {
                        int cxq = X - 1 + (i & 1), cyq = Y - 1 + ((i >> 1) & 1), czq = Z - 1 + ((i >> 2) & 1);
                        if (!solid(cxq, cyq, czq)) continue;
                        double qx = X + cr.SX - cxq, qy = Y + cr.SY - cyq, qz = Z + cr.SZ - czq;
                        if (qx < -1e-12 || qx > 1 + 1e-12 || qy < -1e-12 || qy > 1 + 1e-12 || qz < -1e-12 || qz > 1 + 1e-12) outside++;
                    }
                    // agreement: the vertex this face emitted for the corner equals every other face's for it
                    int vi = before + 3 * c;
                    var vtx = (pos[vi], pos[vi + 1], pos[vi + 2]);
                    if (vertexOf.TryGetValue((X, Y, Z), out var prev)) { if (!prev.Equals(vtx)) disagreements++; }
                    else vertexOf[(X, Y, Z)] = vtx;
                }
            }
            _out.WriteLine($"level 17, whole body: {faces.Count} faces, {corners} corner uses ({vertexOf.Count} distinct corners), {moved} moved; outside a box {outside}; worst excursion {worst} cubes; shared-corner disagreements {disagreements}; triangles {tri.Count / 3} of {2 * faces.Count}");
            Assert.True(faces.Count > 10000);
            Assert.True(moved > corners / 20, "the rule should move a real share of the corners on a staircase body");
            Assert.Equal(0, outside);
            Assert.Equal(0, disagreements);
        }

        [Fact]
        public void A_ray_through_a_bevelled_corner_misses_that_cube_and_a_ray_onto_flat_ground_hits_its_plane()
        {
            // a single step: solid below y = 0 for x < 0, below y = -1 for x >= 0 (level-0 cubes, unit metres)
            Func<int, int, int, bool> step = (x, y, z) => x < 0 ? y < 0 : y < -1;
            // straight down onto the flat top of cube (-3, -1, 0): its plane y = 0
            Assert.True(CubeLocal.RayHitsCube(0, -3, -1, 0, -2.5, 5, 0.5, 0, -1, 0, step, null, out double t, out byte dir));
            Assert.Equal(5.0, t, 9);
            Assert.Equal(2, dir);
            // straight down at x = -0.1, just inside the step's top edge: the bevel has cut it to y = -0.9 there
            Assert.True(CubeLocal.RayHitsCube(0, -1, -1, 0, -0.1, 5, 0.5, 0, -1, 0, step, null, out double t2, out _));
            Assert.Equal(5.9, t2, 9);
            // a ray grazing over the removed corner (y = -0.1 just above the bevel line, heading +x) never meets cube (-1, -1, 0)
            Assert.False(CubeLocal.RayHitsCube(0, -1, -1, 0, -0.2, -0.05, 0.5, 1, 0, 0, step, null, out _, out _));
            // the column surface: over x = -0.25 the bevel (y = -0.75); over x = -2 the plane y = 0
            Assert.True(CubeLocal.ColumnSurface(0, VoxelView.Top, -0.25, 0.5, -1, step, null, out double u1));
            Assert.Equal(-0.75, u1, 9);
            Assert.True(CubeLocal.ColumnSurface(0, VoxelView.Top, -2, 0.5, -1, step, null, out double u2));
            Assert.Equal(0.0, u2, 9);
        }

        [Fact]
        public void With_the_seam_rule_two_consecutive_rings_partition_the_ground_no_hole_and_no_overlap()
        {
            // rings 0 and 1 round a point on the Top view's ground away from the board, at levels 8 and 9
            int L = 8;
            double s = VoxelPlanet.CubeEdge(L);
            double x0 = 900_000, z0 = 300_000, rr = Math.Sqrt(x0 * x0 + z0 * z0);
            double y0 = P.SurfaceHeight(rr); // round 33: the lens's surface (round 32 used the spheroid's)
            double r0 = 48 * s;
            foreach (bool rule in new[] { false, true })
            {
                var fine = new List<VoxelFace>(); var coarse = new List<VoxelFace>();
                var o0 = rule ? new RingOptions { ParentEdge = true } : null;
                var o1 = rule ? new RingOptions { ParentEdge = true } : null;
                P.CollectFacesRing(L, x0, y0, z0, 0, r0, null, fine, o0);
                P.CollectFacesRing(L + 1, x0, y0, z0, r0, 2 * r0, null, coarse, o1);
                // the Top view's top faces, by level-(L+1) cube column
                var coarseCols = new HashSet<(int, int)>(coarse.Where(f => f.Dir == 2).Select(f => (f.X, f.Z)));
                var fineByParent = new Dictionary<(int, int), int>();
                foreach (var f in fine.Where(f => f.Dir == 2))
                {
                    var key = (VoxelViews.FloorDiv(f.X, 2), VoxelViews.FloorDiv(f.Z, 2));
                    fineByParent[key] = fineByParent.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                // look only at parents near the seam (their centre within 3 coarse cubes of r0 in the plane)
                int holes = 0, overlaps = 0, partial = 0, seamParents = 0;
                double sc = 2 * s;
                int lo = (int)Math.Floor((x0 - 2.2 * r0) / sc), hi = (int)Math.Ceiling((x0 + 2.2 * r0) / sc);
                int zlo = (int)Math.Floor((z0 - 2.2 * r0) / sc), zhi = (int)Math.Ceiling((z0 + 2.2 * r0) / sc);
                for (int px = lo; px <= hi; px++)
                    for (int pz = zlo; pz <= zhi; pz++)
                    {
                        double dx = (px + 0.5) * sc - x0, dz = (pz + 0.5) * sc - z0, d = Math.Sqrt(dx * dx + dz * dz);
                        if (Math.Abs(d - r0) > 3 * sc) continue;
                        seamParents++;
                        int nFine = fineByParent.TryGetValue((px, pz), out int nf) ? nf : 0;
                        bool c = coarseCols.Contains((px, pz));
                        if (!c) holes += 4 - nFine;          // fine-column places neither ring draws
                        if (c && nFine > 0) overlaps++;
                        if (!c && nFine > 0 && nFine < 4) partial++;
                    }
                _out.WriteLine($"{(rule ? "round 32 seam rule" : "round 30 annulus")}: {seamParents} seam parents; holes (fine-column places neither ring draws) {holes}, overlaps (both) {overlaps}, parents only partly covered by the fine ring {partial}");
                if (rule) { Assert.True(seamParents > 100); Assert.Equal(0, holes); Assert.Equal(0, overlaps); Assert.Equal(0, partial); }
            }
        }
    }
}
