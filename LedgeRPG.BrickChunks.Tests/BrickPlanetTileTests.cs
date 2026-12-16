using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 24: the planet's tiles, terrain and selection (BrickPlanetTiles.cs), offline. Plan section 5 Stage 2's offline half
    /// (seams: shared edges, face edges and LOD boundaries; topology-neutral) and Stage 3's offline accounting (selection and a
    /// budgeted descent, counted, not timed as frames). Pure arithmetic: not a renderer, not a player.
    public class BrickPlanetTileTests
    {
        private readonly ITestOutputHelper _output;
        public BrickPlanetTileTests(ITestOutputHelper output) { _output = output; }

        private static readonly PlanetPatch Earth = PlanetPatch.Default(PlanetPatch.EarthRadius);
        private static string EvidenceDir => Environment.GetEnvironmentVariable("LEDGERPG_STAGE0_OUT");
        private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        private static PlanetVector[] EdgeVertices(PlanetTileGeometry g, int side)
        {
            int n = PlanetTileGeometry.Side;
            var list = new PlanetVector[n];
            for (int m = 0; m < n; m++)
            {
                int idx = side == 0 ? m : side == 1 ? m * n + (n - 1) : side == 2 ? (n - 1) * n + m : m * n;
                list[m] = g.Positions[idx];
            }
            return list;
        }

        /// The maximum distance from each vertex of `a`'s edge to the nearest vertex of `b`'s edge (0 = the same points).
        private static double EdgeMismatch(PlanetVector[] a, PlanetVector[] b) =>
            a.Max(p => b.Min(q => (p - q).Length));

        [Fact]
        public void T1_SharedEdges_SameLevel_WithinAFace_AndAcrossEveryCubeEdge_NoCrack()
        {
            double worstFace = 0, worstCube = 0;
            int pairs = 0, cubePairs = 0;
            foreach (int level in new[] { 1, 3, 6, 9 })
            {
                long n = 1L << level;
                for (int f = 0; f < 6; f++)
                    foreach (var (i, j) in new[] { (0L, 0L), (n - 1, 0L), (n - 1, n - 1), (0L, n - 1), (n / 2, n / 2 - (n > 1 ? 1 : 0)) })
                    {
                        var id = PlanetCellId.From(f, level, i, j);
                        var g = PlanetTileGeometry.Build(id, Earth);
                        for (int dir = 0; dir < 4; dir++)
                        {
                            var nb = PlanetCells.Neighbour(id, dir);
                            var gn = PlanetTileGeometry.Build(nb, Earth);
                            // The shared edge: the side of g whose vertices are closest to the neighbour's.
                            double best = double.MaxValue;
                            for (int sa = 0; sa < 4; sa++)
                                for (int sb = 0; sb < 4; sb++)
                                    best = Math.Min(best, EdgeMismatch(EdgeVertices(g, sa), EdgeVertices(gn, sb)));
                            if (nb.Face == id.Face) { worstFace = Math.Max(worstFace, best); pairs++; }
                            else { worstCube = Math.Max(worstCube, best); cubePairs++; }
                        }
                    }
            }
            _output.WriteLine(Inv($"same-face shared edges: {pairs}, worst vertex mismatch {worstFace:0.###e0} m; across cube edges: {cubePairs}, worst {worstCube:0.###e0} m"));
            Assert.True(worstFace < 1e-6, $"same-face crack {worstFace} m");
            Assert.True(worstCube < 1e-6, $"cube-edge crack {worstCube} m");
        }

        [Fact]
        public void T2_LodBoundary_TheSkirtsCoverTheWorstGap()
        {
            // A coarse tile next to a tile one level finer: the fine edge's in-between vertices lie off the coarse edge's straight
            // segments. The crack that leaves is at most that offset; the skirts hang deeper than the largest one found.
            double worstGap = 0, worstRatio = 0;
            int boundaries = 0;
            var rng = new Random(24101);
            foreach (int level in new[] { 2, 5, 8, 11, 14, 17 })
                for (int k = 0; k < 24; k++)
                {
                    long n = 1L << level;
                    var coarse = k < 4
                        ? PlanetCells.CellAt(Earth.AnchorDirection, level) // the anchor's patch and blend zone
                        : PlanetCellId.From(rng.Next(6), level, (long)(rng.NextDouble() * n) % n, (long)(rng.NextDouble() * n) % n);
                    int dir = k % 4;
                    var nb = PlanetCells.Neighbour(coarse, dir);
                    var gc = PlanetTileGeometry.Build(coarse, Earth);
                    for (int c = 0; c < 4; c++)
                    {
                        var child = nb.Child(c);
                        var gf = PlanetTileGeometry.Build(child, Earth);
                        if (!SharedSide(coarse, child, out int coarseSide, out int fineSide)) continue;
                        double gap = MaxGap(EdgeVertices(gf, fineSide), EdgeVertices(gc, coarseSide));
                        boundaries++;
                        double skirt = Math.Min(gc.SkirtDepth, gf.SkirtDepth);
                        worstGap = Math.Max(worstGap, gap);
                        if (gap / skirt > worstRatio) _output.WriteLine(Inv($"new worst: coarse {coarse} fine {child} gap {gap:0.###} m skirt {skirt:0.###} m edge {gc.EdgeLength:0.#} m"));
                        worstRatio = Math.Max(worstRatio, gap / skirt);
                    }
                }
            _output.WriteLine(Inv($"LOD boundaries checked: {boundaries}; worst gap {worstGap:0.###} m; worst gap / skirt depth {worstRatio:0.###}"));
            Assert.True(boundaries > 50);
            Assert.True(worstRatio < 1.0, $"a skirt is shallower than its gap: ratio {worstRatio}");
        }

        /// The side of the coarse tile and the side of the finer tile that lie on one line of the cube's surface (exact integer test
        /// on the cells' corners, the coarse tile's scaled to the finer level).
        private static bool SharedSide(PlanetCellId coarse, PlanetCellId fine, out int coarseSide, out int fineSide)
        {
            var cc = PlanetCells.SurfaceCorners(coarse).Select(p => (p.x * 2, p.y * 2, p.z * 2)).ToArray();
            var fc = PlanetCells.SurfaceCorners(fine);
            for (int cs = 0; cs < 4; cs++)
                for (int fs = 0; fs < 4; fs++)
                    if (OnSegment(fc[fs], cc[cs], cc[(cs + 1) % 4]) && OnSegment(fc[(fs + 1) % 4], cc[cs], cc[(cs + 1) % 4]))
                    {
                        coarseSide = cs; fineSide = fs;
                        return true;
                    }
            coarseSide = fineSide = -1;
            return false;
        }

        private static bool OnSegment((long x, long y, long z) p, (long x, long y, long z) a, (long x, long y, long z) b)
        {
            long abx = b.x - a.x, aby = b.y - a.y, abz = b.z - a.z, apx = p.x - a.x, apy = p.y - a.y, apz = p.z - a.z;
            bool collinear = aby * apz - abz * apy == 0 && abz * apx - abx * apz == 0 && abx * apy - aby * apx == 0;
            long dot = abx * apx + aby * apy + abz * apz, len = abx * abx + aby * aby + abz * abz;
            return collinear && dot >= 0 && dot <= len;
        }

        /// The largest distance from a fine edge vertex to the coarse edge as drawn (straight segments between its vertices).
        private static double MaxGap(PlanetVector[] fineEdge, PlanetVector[] coarseEdge)
        {
            double worst = 0;
            foreach (var p in fineEdge)
            {
                double d = double.MaxValue;
                for (int m = 0; m + 1 < coarseEdge.Length; m++) d = Math.Min(d, SegmentDistance(p, coarseEdge[m], coarseEdge[m + 1]));
                worst = Math.Max(worst, d);
            }
            return worst;
        }

        private static double SegmentDistance(PlanetVector p, PlanetVector a, PlanetVector b)
        {
            var v = b - a;
            double t = Math.Max(0, Math.Min(1, (p - a).Dot(v) / v.Dot(v)));
            return (p - (a + v * t)).Length;
        }

        [Fact]
        public void T3_Terrain_IsDeterministic_AndStaysUnderTheFlatWorld_InThePatch()
        {
            var world = new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
            double worstClearance = double.MaxValue;
            int samples = 0;
            for (int c = -BrickWorld.HalfExtentColumns; c <= BrickWorld.HalfExtentColumns; c += 37)
                for (int r = -BrickWorld.HalfExtentColumns; r <= BrickWorld.HalfExtentColumns; r += 41)
                {
                    var column = new BrickChunk(c, r);
                    var cells = world.CellsIn(column);
                    if (cells.Count == 0) continue;
                    int top = cells[cells.Count - 1].Floor;
                    var o = BrickChunkLayout.OriginOf(column);
                    var dir = Earth.ToPlanet(o.X + 1.0, 0, o.Z + 1.0).Normalized();
                    double h = PlanetTerrain.Sample(Earth, dir, 14).Surface;
                    // The planet's surface at the column, in board-local height: its radius minus the tangent plane's drop there.
                    var p = dir * (Earth.Radius + h);
                    double y = Earth.ToBoard(p).y;
                    worstClearance = Math.Min(worstClearance, top - y);
                    samples++;
                }
            _output.WriteLine(Inv($"columns sampled in the +-{BrickWorld.HalfExtentColumns}-column world: {samples}; least clearance (flat top floor minus the planet's surface) {worstClearance:0.###} m"));
            Assert.True(samples > 1500);
            Assert.True(worstClearance >= 2.0, $"the planet pokes through the flat world: clearance {worstClearance}");
            var d = Earth.AnchorDirection;
            Assert.Equal(PlanetTerrain.Sample(Earth, d, 9).Surface, PlanetTerrain.Sample(Earth, d, 9).Surface);
            Assert.True(PlanetTerrain.Sample(Earth, (d + new PlanetVector(0.3, -0.2, 0.1)).Normalized(), 9).Band != PlanetTerrain.Sample(Earth, d, 9).Band);
        }

        [Fact]
        public void T4_Selection_AndABudgetedDescent_CountedNotTimed()
        {
            var sb = new StringBuilder("{\"what\":\"offline selection counts and a budgeted descent (counts, not frame times)\",\"rows\":[\n");
            var rows = new List<string>();
            foreach (var (name, radius) in new[] { ("earth", PlanetPatch.EarthRadius), ("1e9", PlanetPatch.LargeRadius) })
            {
                var patch = PlanetPatch.Default(radius);
                int maxLevel = PlanetTileSelector.LevelForTileEdge(radius, 40.0);
                var sel = new PlanetTileSelector(radius, maxLevel);
                var picked = new List<PlanetCellId>();
                foreach (double h in new[] { 9.0, 940.0, 30000.0, 1.0e6, radius, 3 * radius })
                {
                    var viewer = Viewer(patch, h, 80.0);
                    var watch = Stopwatch.StartNew();
                    sel.Select(viewer, picked);
                    watch.Stop();
                    rows.Add(Inv($"{{\"sphere\":\"{name}\",\"altitudeM\":{h:R},\"selected\":{picked.Count},\"visited\":{sel.LastVisited},\"deepest\":{(picked.Count > 0 ? picked.Max(p => p.Level) : -1)},\"walkMsOffline\":{watch.Elapsed.TotalMilliseconds:0.###}}}"));
                    _output.WriteLine(rows[rows.Count - 1]);
                    Assert.True(picked.Count < 2500, $"{name} at {h} m selected {picked.Count} tiles");
                }
                // A rapid descent with a fixed load budget (8 tiles a frame): no frame loads more; the picture may run coarse.
                var built = new HashSet<ulong>(Enumerable.Range(0, 6).Select(f => PlanetCellId.From(f, 0, 0, 0).Value));
                var drawn = new List<PlanetCellId>();
                var wanted = new HashSet<ulong>();
                int peakQueue = 0, peakLoads = 0, coarseFrames = 0, worstGap = 0;
                for (int frame = 0; frame < 360; frame++)
                {
                    double h = frame < 240 ? 3 * radius * Math.Pow(9.0 / (3 * radius), frame / 239.0) : 9.0;
                    sel.Select(Viewer(patch, h, 80.0), picked);
                    PlanetTileSelector.Resolve(picked, id => built.Contains(id.Value), drawn, wanted, out int fallbacks);
                    var missing = wanted.Where(v => !built.Contains(v)).Select(v => { PlanetCellId.TryFromValue(v, out var id); return id; })
                                        .OrderBy(id => id.Level).ToList();
                    peakQueue = Math.Max(peakQueue, missing.Count);
                    int loads = Math.Min(8, missing.Count);
                    peakLoads = Math.Max(peakLoads, loads);
                    foreach (var id in missing.Take(loads)) built.Add(id.Value);
                    if (fallbacks > 0) coarseFrames++;
                    foreach (var id in picked)
                    {
                        var a = id; int gap = 0;
                        while (!built.Contains(a.Value)) { a = a.Parent; gap++; }
                        worstGap = Math.Max(worstGap, gap);
                    }
                }
                rows.Add(Inv($"{{\"sphere\":\"{name}\",\"descent\":\"3R to 9 m in 240 frames + 120 held, budget 8\",\"peakQueue\":{peakQueue},\"peakLoads\":{peakLoads},\"framesCoarse\":{coarseFrames},\"worstLevelGap\":{worstGap}}}"));
                _output.WriteLine(rows[rows.Count - 1]);
                Assert.True(peakLoads <= 8);
            }
            sb.Append(string.Join(",\n", rows)).Append("\n]}\n");
            if (!string.IsNullOrEmpty(EvidenceDir)) File.WriteAllText(Path.Combine(EvidenceDir, "tiles-selection-offline.json"), sb.ToString());
        }

        /// A camera above the anchor, looking down at `pitch` degrees below the horizon, northwards.
        private static PlanetViewer Viewer(PlanetPatch patch, double altitude, double pitchDeg)
        {
            var pos = patch.ToPlanet(0, altitude, 0);
            double p = pitchDeg * Math.PI / 180;
            var forward = patch.DirectionToPlanet(0, -Math.Sin(p), Math.Cos(p));
            var up = patch.DirectionToPlanet(0, Math.Cos(p), Math.Sin(p));
            return new PlanetViewer(pos, forward, up, Math.PI / 3, 1280.0 / 720.0, 720);
        }

        [Fact]
        public void T5_AnchorBias_IsKeptPerAnchor_TwoPatchesNeverShareIt()
        {
            // Round 24 review (Gemini 1): the anchor's bias was cached by octave count alone, so a second patch with another anchor
            // silently reused the first patch's bias. Every anchor must stand at the same small height, whichever patch came first.
            var a = PlanetPatch.Default(PlanetPatch.EarthRadius);
            var b = new PlanetPatch(PlanetPatch.EarthRadius, new PlanetVector(-0.3, 0.5, 0.81), new PlanetVector(0, 0, 1));
            double expected = PlanetTerrain.GlobalScale * PlanetTerrain.AnchorFbm;
            foreach (int octaves in new[] { 6, 9 })
            {
                double ha = PlanetTerrain.GlobalHeight(a, a.AnchorDirection, octaves);
                double hb = PlanetTerrain.GlobalHeight(b, b.AnchorDirection, octaves);
                double ha2 = PlanetTerrain.GlobalHeight(a, a.AnchorDirection, octaves);
                _output.WriteLine(Inv($"octaves {octaves}: anchor A {ha:0.######} m, anchor B {hb:0.######} m, A again {ha2:0.######} m (expected {expected} m)"));
                Assert.Equal(expected, ha, 6);
                Assert.Equal(expected, hb, 6);
                Assert.Equal(expected, ha2, 6);
            }
        }
    }
}
