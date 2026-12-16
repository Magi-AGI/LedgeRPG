using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Magi.LedgeRPG;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.BrickChunks.Tests
{
    /// Round 24, STAGE 0 of the round-23 plan (plan.md section 5): the planet address core (BrickPlanet.cs), offline arithmetic.
    /// These are pure C# tests of addressing math. They are not a player, a renderer or anything playable.
    ///   (a) the id encoding is pinned first: unsigned 64-bit, 3 face bits + 2L position bits + a 1-bit level marker, exactly 64 bits
    ///       at L = 30; it round-trips at every level 0..30.
    ///   (b) deterministic edge cases BEFORE random sampling: every shared cube edge and every cube corner, approached from each
    ///       adjoining face, gives one agreed address and consistent (reciprocal) neighbours; cube corners are where 3 cells meet.
    ///   (c) random points at every level 0..30 on the EQUAL-ANGLE mapping: float64 0 wrong; camera-relative float32 misses are each
    ///       reported with their distance from the nearest cell edge and any miss farther than 1 mm (illustrative) fails;
    ///       planet-centred float32 is shown FAILING that gate (negative control).
    ///   (d) a forced-rebase replay of picking probes with the ray built as Unity gives it (float32 Vector3 origin and direction)
    ///       returns the same cells as the float64 reference; planet-centred float32 is shown failing it.
    /// Checkers that can fail: the reciprocity, round-trip and pick checkers are also run against deliberately broken variants and
    /// must report failures (a checker that cannot fail is not evidence).
    /// Evidence: with LEDGERPG_STAGE0_OUT set to a folder, the per-level tables are written there as JSON.
    public class BrickPlanetStage0Tests
    {
        private readonly ITestOutputHelper _output;
        public BrickPlanetStage0Tests(ITestOutputHelper output) { _output = output; }

        /// The plan's illustrative threshold: a camera-relative float32 miss farther than this from a cell edge fails.
        private const double EdgeThreshold = 0.001; // metres
        /// The plan's illustrative camera-relative bound B: the render origin stays within this of the camera.
        private const double RebaseBound = 1000.0; // metres
        private static readonly PlanetVector Pole = new PlanetVector(0, 0, 1);

        private static string EvidenceDir => Environment.GetEnvironmentVariable("LEDGERPG_STAGE0_OUT");

        private void Evidence(string name, string json)
        {
            var dir = EvidenceDir;
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, name), json);
        }

        private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------ (a) the encoding, pinned first

        [Fact]
        public void A1_Encoding_IsPinned_Unsigned64_ExactlyFull_AtLevel30()
        {
            Assert.Equal(64, PlanetCellId.BitsWithMarker(30));
            Assert.Equal(68, PlanetCellId.BitsWithLevelField(30)); // an explicit 5-bit level field does not fit 64 bits at L = 30
            Assert.True(PlanetCellId.BitsWithLevelField(28) <= 64 && PlanetCellId.BitsWithLevelField(29) > 64);
            for (int level = 0; level <= 30; level++) Assert.True(PlanetCellId.BitsWithMarker(level) <= 64);

            long last = (1L << 30) - 1;
            var id = PlanetCellId.From(5, 30, last, last);
            Assert.Equal(1UL, id.Value & 1UL);                 // the marker is bit 0
            Assert.Equal(1UL, id.Value >> 63);                 // the top bit is a face bit (face 5 = 101b)
            Assert.True(unchecked((long)id.Value) < 0);        // read as a signed long it would be negative: hence ulong
            Assert.Equal((5UL << 61) | ((1UL << 61) - 1), id.Value); // face bits 101, then 60 Morton ones and the marker
            Assert.Equal(5, id.Face);
            Assert.Equal(30, id.Level);
            Assert.Equal(last, id.I);
            Assert.Equal(last, id.J);
            var face0 = PlanetCellId.From(0, 0, 0, 0);
            Assert.Equal(1UL << 60, face0.Value);              // level 0: the marker straight under the face bits
        }

        [Fact]
        public void A2_Encoding_RoundTrips_AtEveryLevel_0_to_30()
        {
            var rng = new Random(24001);
            int checkedIds = 0;
            for (int level = 0; level <= 30; level++)
            {
                long n = 1L << level;
                var samples = new List<(long, long)> { (0, 0), (n - 1, n - 1), (0, n - 1), (n - 1, 0), (n / 2, n / 2) };
                for (int k = 0; k < 200; k++) samples.Add((NextLong(rng, n), NextLong(rng, n)));
                for (int face = 0; face < 6; face++)
                    foreach (var (i, j) in samples)
                    {
                        var id = PlanetCellId.From(face, level, i, j);
                        Assert.Equal(face, id.Face);
                        Assert.Equal(level, id.Level);
                        Assert.Equal(i, id.I);
                        Assert.Equal(j, id.J);
                        Assert.True(PlanetCellId.TryFromValue(id.Value, out var back) && back == id);
                        checkedIds++;
                    }
            }
            _output.WriteLine($"ids round-tripped: {checkedIds} (levels 0..30, 6 faces)");
        }

        [Fact]
        public void A3_Encoding_IsInjective_AndNests()
        {
            var rng = new Random(24002);
            var seen = new Dictionary<ulong, (int, int, long, long)>();
            for (int level = 0; level <= 30; level++)
            {
                long n = 1L << level;
                for (int face = 0; face < 6; face++)
                    for (int k = 0; k < 60; k++)
                    {
                        long i = NextLong(rng, n), j = NextLong(rng, n);
                        var id = PlanetCellId.From(face, level, i, j);
                        if (seen.TryGetValue(id.Value, out var other)) Assert.Equal(other, (face, level, i, j));
                        else seen[id.Value] = (face, level, i, j);
                        if (level > 0)
                        {
                            var parent = id.Parent;
                            Assert.Equal(level - 1, parent.Level);
                            Assert.True(parent.Contains(id));
                            Assert.Contains(id, Enumerable.Range(0, 4).Select(c => parent.Child(c)));
                        }
                        if (level < 30)
                        {
                            var children = Enumerable.Range(0, 4).Select(c => id.Child(c)).ToArray();
                            Assert.Equal(4, children.Distinct().Count());
                            for (int c = 0; c < 4; c++)
                            {
                                Assert.True(id.Contains(children[c]));
                                Assert.Equal(id, children[c].Parent);
                                if (c > 0) Assert.True(children[c - 1].RangeMax < children[c].RangeMin); // disjoint, Morton order
                            }
                        }
                    }
            }
            Assert.False(PlanetCellId.TryFromValue(0UL, out _));                 // no marker
            Assert.False(PlanetCellId.TryFromValue(2UL, out _));                 // marker at an odd position
            Assert.False(PlanetCellId.TryFromValue((6UL << 61) | 1UL, out _));   // face 6
            Assert.False(PlanetCellId.TryFromValue((7UL << 61) | 1UL, out _));   // face 7
        }

        // ------------------------------------------------------------------ (b) edges and corners first, deterministic ownership

        [Fact]
        public void B1_Ownership_TieRule_IsDeterministic()
        {
            Assert.Equal(0, PlanetMapping.OwningFace(new PlanetVector(1, 1, 0)));     // X before Y
            Assert.Equal(0, PlanetMapping.OwningFace(new PlanetVector(1, 0, 1)));     // X before Z
            Assert.Equal(1, PlanetMapping.OwningFace(new PlanetVector(0, 1, 1)));     // Y before Z
            Assert.Equal(0, PlanetMapping.OwningFace(new PlanetVector(1, 1, 1)));     // a corner: X
            Assert.Equal(3, PlanetMapping.OwningFace(new PlanetVector(-1, 1, 0)));    // -X
            Assert.Equal(3, PlanetMapping.OwningFace(new PlanetVector(-1, -1, -1)));  // a corner: -X
            Assert.Equal(4, PlanetMapping.OwningFace(new PlanetVector(0, -1, 1)));    // -Y before Z
            Assert.Equal(5, PlanetMapping.OwningFace(new PlanetVector(0.2, 0.3, -0.9)));
        }

        [Fact]
        public void B2_EveryCubeEdge_FromBothFaces_OneAgreedAddress_AndReciprocalNeighbours()
        {
            int edges = 0, points = 0, bitIdentical = 0;
            var levels = new[] { 0, 1, 2, 5, 12, 20, 29, 30 };
            for (int f = 0; f < 6; f++)
                for (int side = 0; side < 4; side++) // s = +1, s = -1, t = +1, t = -1
                {
                    bool alongS = side < 2;
                    double edgeParam = side % 2 == 0 ? 1.0 : -1.0;
                    var nf = PlanetCube.NormalV(f);
                    var crossAxis = alongS ? PlanetCube.AxisAV(f) : PlanetCube.AxisBV(f);
                    int g = PlanetMapping.OwningFace(crossAxis * edgeParam); // the adjoining face
                    if (g < f) continue; // each of the 12 edges once (the other face's turn covers it)
                    edges++;
                    foreach (int level in levels)
                    {
                        long n = 1L << level;
                        for (long k = 0; k < Math.Min(n, 9); k++)
                        {
                            long cell = n <= 9 ? k : k * (n / 9) + n / 18;
                            double along = -1.0 + (2.0 * cell + 1.0) / n; // the centre of a cell along the edge: never on a grid line
                            double s = alongS ? edgeParam : along, t = alongS ? along : edgeParam;
                            var fromF = PlanetMapping.Direction(f, s, t);
                            // The same point approached from face g: its parameters computed exactly from the unnormalised edge point.
                            var raw = nf + PlanetCube.AxisAV(f) * PlanetMapping.ParamToTangent(s) + PlanetCube.AxisBV(f) * PlanetMapping.ParamToTangent(t);
                            double dn = raw.Dot(PlanetCube.NormalV(g));
                            double sg = PlanetMapping.TangentToParam(raw.Dot(PlanetCube.AxisAV(g)) / dn);
                            double tg = PlanetMapping.TangentToParam(raw.Dot(PlanetCube.AxisBV(g)) / dn);
                            var fromG = PlanetMapping.Direction(g, sg, tg);
                            if (fromF.Equals(fromG)) bitIdentical++;
                            var a = PlanetCells.CellAt(fromF, level);
                            var b = PlanetCells.CellAt(fromG, level);
                            Assert.Equal(a, b); // one agreed address
                            Assert.Equal(Math.Min(PlanetCube.AxisOf(f), PlanetCube.AxisOf(g)), PlanetCube.AxisOf(a.Face)); // the tie rule
                            // Just across the edge on the face that does not own it (the same edge point, half a cell inwards
                            // there): a reciprocal neighbour of the owner's cell.
                            var nonOwner = a.Face == f ? (face: g, s: sg, t: tg) : (face: f, s: s, t: t);
                            var inside = Inward(nonOwner.face, nonOwner.s, nonOwner.t, level);
                            Assert.Contains(inside, PlanetCells.Neighbours(a));
                            Assert.Contains(a, PlanetCells.Neighbours(inside));
                            points++;
                        }
                    }
                }
            Assert.Equal(12, edges);
            _output.WriteLine($"12 cube edges, {points} edge points at levels {string.Join(",", levels)}; bit-identical from both faces: {bitIdentical}");
        }

        /// The cell holding an edge point's twin half a cell inside face `face`: the edge parameter (exactly +-1) moved inwards by
        /// 1/2^L, the along-edge parameter kept.
        private static PlanetCellId Inward(int face, double s, double t, int level)
        {
            double half = 1.0 / (1L << level);
            if (Math.Abs(s) == 1.0) s -= Math.Sign(s) * half;
            if (Math.Abs(t) == 1.0) t -= Math.Sign(t) * half;
            return PlanetCells.CellAt(PlanetMapping.Direction(face, s, t), level);
        }

        [Fact]
        public void B3_EveryCubeCorner_FromAllThreeFaces_OneAgreedAddress_ThreeMutualNeighbours()
        {
            int corners = 0;
            foreach (var sx in new[] { -1, 1 })
                foreach (var sy in new[] { -1, 1 })
                    foreach (var sz in new[] { -1, 1 })
                    {
                        var corner = new PlanetVector(sx, sy, sz);
                        var faces = new[] { PlanetCube.FaceOf(0, sx > 0), PlanetCube.FaceOf(1, sy > 0), PlanetCube.FaceOf(2, sz > 0) };
                        for (int level = 0; level <= 30; level++)
                        {
                            var ids = new List<PlanetCellId>();
                            PlanetVector? first = null;
                            foreach (int f in faces)
                            {
                                double s = corner.Dot(PlanetCube.AxisAV(f)), t = corner.Dot(PlanetCube.AxisBV(f));
                                var dir = PlanetMapping.Direction(f, s, t); // params exactly +-1: the corner itself
                                if (first.HasValue) Assert.Equal(first.Value, dir); // the same vector from every face
                                first = dir;
                                ids.Add(PlanetCells.CellAt(dir, level));
                            }
                            Assert.Single(ids.Distinct());                    // one agreed address
                            Assert.Equal(faces[0], ids[0].Face);              // owned by the X face (the tie rule)
                            // The three cells meeting at the corner, one per face, are mutual neighbours.
                            var cornerCells = faces.Select(f => CornerCell(f, corner, level)).ToArray();
                            if (level >= 1)
                                for (int x = 0; x < 3; x++)
                                    for (int y = 0; y < 3; y++)
                                        if (x != y) Assert.Contains(cornerCells[y], PlanetCells.Neighbours(cornerCells[x]));
                        }
                        corners++;
                    }
            Assert.Equal(8, corners);
        }

        private static PlanetCellId CornerCell(int face, PlanetVector corner, int level)
        {
            long n = 1L << level;
            long i = corner.Dot(PlanetCube.AxisAV(face)) > 0 ? n - 1 : 0;
            long j = corner.Dot(PlanetCube.AxisBV(face)) > 0 ? n - 1 : 0;
            return PlanetCellId.From(face, level, i, j);
        }

        [Fact]
        public void B4_Neighbours_AreReciprocal_AndShareAnEdge_EveryCell_Levels0to5()
        {
            for (int level = 0; level <= 5; level++)
            {
                int failures = ReciprocityFailures(PlanetCells.Neighbour, level, out int cells);
                Assert.Equal(0, failures);
                Assert.Equal(6 * (1 << (2 * level)), cells);
            }
        }

        [Fact]
        public void B5_VertexValence_CubeCornersThree_ElsewhereFour_EulerHolds()
        {
            for (int level = 0; level <= 6; level++)
            {
                long n = 1L << level;
                var valence = new Dictionary<(long, long, long), int>();
                foreach (var id in AllCells(level))
                    foreach (var v in PlanetCells.SurfaceCorners(id))
                        valence[v] = valence.TryGetValue(v, out int c) ? c + 1 : 1;
                int faces = 6 * (int)(n * n);
                int vertices = valence.Count;
                int edgesCount = 12 * (int)(n * n);
                Assert.Equal(2, vertices - edgesCount + faces); // Euler: V - E + F = 2
                foreach (var pair in valence)
                {
                    bool cubeCorner = Math.Abs(pair.Key.Item1) == n && Math.Abs(pair.Key.Item2) == n && Math.Abs(pair.Key.Item3) == n;
                    Assert.Equal(cubeCorner ? 3 : 4, pair.Value);
                }
                Assert.Equal(8, valence.Count(p => p.Value == 3));
            }
        }

        [Fact]
        public void B6_NegativeControl_ReciprocityChecker_CatchesABrokenNeighbour()
        {
            // A plausible bug: no fold at a face edge (the step is clamped, so an edge cell is its own neighbour there).
            PlanetCellId Clamped(PlanetCellId id, int dir)
            {
                long n = 1L << id.Level;
                long i = id.I + (dir == 0 ? 1 : dir == 1 ? -1 : 0), j = id.J + (dir == 2 ? 1 : dir == 3 ? -1 : 0);
                return PlanetCellId.From(id.Face, id.Level, Math.Max(0, Math.Min(n - 1, i)), Math.Max(0, Math.Min(n - 1, j)));
            }
            Assert.True(ReciprocityFailures(Clamped, 3, out _) > 0);
            // And a subtler one: folding to the wrong row of the next face (off by one across the edge).
            PlanetCellId OffByOne(PlanetCellId id, int dir)
            {
                var good = PlanetCells.Neighbour(id, dir);
                if (good.Face == id.Face) return good;
                long n = 1L << id.Level;
                return PlanetCellId.From(good.Face, good.Level, Math.Min(n - 1, good.I + 1), good.J);
            }
            Assert.True(ReciprocityFailures(OffByOne, 3, out _) > 0);
        }

        /// Reciprocity and edge sharing for every cell at a level: each of the 4 neighbours is distinct, is not the cell, shares
        /// exactly 2 corners (an edge) with it, and has the cell among its own 4 neighbours.
        private static int ReciprocityFailures(Func<PlanetCellId, int, PlanetCellId> neighbour, int level, out int cells)
        {
            int failures = 0;
            cells = 0;
            foreach (var id in AllCells(level))
            {
                cells++;
                var mine = Enumerable.Range(0, 4).Select(d => neighbour(id, d)).ToArray();
                if (mine.Distinct().Count() != 4 || mine.Contains(id)) { failures++; continue; }
                var corners = new HashSet<(long, long, long)>(PlanetCells.SurfaceCorners(id));
                foreach (var nb in mine)
                {
                    if (PlanetCells.SurfaceCorners(nb).Count(corners.Contains) != 2) failures++;
                    if (!Enumerable.Range(0, 4).Select(d => neighbour(nb, d)).Contains(id)) failures++;
                }
            }
            return failures;
        }

        private static IEnumerable<PlanetCellId> AllCells(int level)
        {
            long n = 1L << level;
            for (int f = 0; f < 6; f++)
                for (long i = 0; i < n; i++)
                    for (long j = 0; j < n; j++)
                        yield return PlanetCellId.From(f, level, i, j);
        }

        [Fact]
        public void B7_EqualAngle_CentreLineCellsSubtendEqualAngles()
        {
            // The equal-angle mapping's defining property (plan section 3): along a face's centre line every cell spans the same angle.
            int level = 7;
            long n = 1L << level;
            double expected = Math.PI / 2 / n, worst = 0;
            for (long k = 0; k < n; k++)
            {
                var a = PlanetMapping.Direction(2, -1.0 + 2.0 * k / n, 0);
                var b = PlanetMapping.Direction(2, -1.0 + 2.0 * (k + 1) / n, 0);
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, a.Dot(b))));
                worst = Math.Max(worst, Math.Abs(angle - expected));
            }
            Assert.True(worst < 1e-9, $"worst deviation {worst} rad");
        }

        // ------------------------------------------------------------------ (c) projection, precision, rebase (random points)

        private sealed class LevelRow
        {
            public string sphere;
            public double radius;
            public int level;
            public double cellWidthCentreLineM;
            public int points;
            public int wrongFloat64;
            public int wrongCameraRelative;
            public double maxEdgeDistanceOfCameraRelativeMissM;
            public int cameraRelativeMissesBeyondThreshold;
            public int wrongPlanetCentred;
            public double maxEdgeDistanceOfPlanetCentredMissM;
            public int planetCentredMissesBeyondThreshold;
            public int wrongAfterForcedRebase;
            public double maxEdgeDistanceOfRebaseMissM;
            // Round 24 review (Codex 2): plan section 5 (c) asks for EACH miss with its distance from the nearest cell edge.
            public List<double> cameraRelativeMissEdgeDistancesM = new List<double>();
            public List<double> rebaseMissEdgeDistancesM = new List<double>();
        }

        private static List<LevelRow> RunPrecision(int pointsPerLevel, int seed, Func<double, PlanetVector> forward = null,
                                                   Func<PlanetVector, double, int, PlanetCellId> address = null)
        {
            var rows = new List<LevelRow>();
            var rng = new Random(seed);
            foreach (var (sphere, radius) in new[] { ("earth", PlanetPatch.EarthRadius), ("1e9", PlanetPatch.LargeRadius) })
                for (int level = 0; level <= 30; level++)
                {
                    var row = new LevelRow
                    {
                        sphere = sphere, radius = radius, level = level, points = pointsPerLevel,
                        cellWidthCentreLineM = Math.PI / 2 * radius / (1L << level),
                    };
                    long n = 1L << level;
                    for (int k = 0; k < pointsPerLevel; k++)
                    {
                        int face = rng.Next(6);
                        long i = NextLong(rng, n), j = NextLong(rng, n);
                        double s = -1.0 + 2.0 * (i + rng.NextDouble()) / n, t = -1.0 + 2.0 * (j + rng.NextDouble()) / n;
                        var want = PlanetCellId.From(face, level, i, j);
                        var dir = PlanetMapping.Direction(face, s, t);
                        var p = dir * radius;
                        PlanetCellId Addr(PlanetVector q) => address != null ? address(q, radius, level) : PlanetCells.CellAt(q, level);
                        if (Addr(p) != want) row.wrongFloat64++;
                        double edge = PlanetCells.EdgeDistance(p, want);
                        // Camera-relative: a render origin within the bound B of the point (a camera near it), on the sphere.
                        var frame = PlanetFrame.Tangent(NearbyOrigin(rng, p, radius), Pole);
                        if (Addr(frame.Float32RoundTrip(p)) != want)
                        {
                            row.wrongCameraRelative++;
                            row.cameraRelativeMissEdgeDistancesM.Add(edge);
                            row.maxEdgeDistanceOfCameraRelativeMissM = Math.Max(row.maxEdgeDistanceOfCameraRelativeMissM, edge);
                            if (edge > EdgeThreshold) row.cameraRelativeMissesBeyondThreshold++;
                        }
                        // A forced rebase: the origin moved 600 m along the surface; the same point is held again.
                        var rebased = frame.RebasedTo(Move(frame.Origin, frame.East * 600.0, radius), Pole);
                        if (Addr(rebased.Float32RoundTrip(p)) != want)
                        {
                            row.wrongAfterForcedRebase++;
                            row.rebaseMissEdgeDistancesM.Add(edge);
                            row.maxEdgeDistanceOfRebaseMissM = Math.Max(row.maxEdgeDistanceOfRebaseMissM, edge);
                        }
                        // Negative control: planet-centred float32.
                        if (Addr(PlanetFrame.PlanetCentred.Float32RoundTrip(p)) != want)
                        {
                            row.wrongPlanetCentred++;
                            row.maxEdgeDistanceOfPlanetCentredMissM = Math.Max(row.maxEdgeDistanceOfPlanetCentredMissM, edge);
                            if (edge > EdgeThreshold) row.planetCentredMissesBeyondThreshold++;
                        }
                    }
                    rows.Add(row);
                }
            return rows;
        }

        private static PlanetVector NearbyOrigin(Random rng, PlanetVector p, double radius)
        {
            var frame = PlanetFrame.Tangent(p, Pole);
            double r = RebaseBound * Math.Sqrt(rng.NextDouble()), a = 2 * Math.PI * rng.NextDouble();
            return Move(p, frame.East * (r * Math.Cos(a)) + frame.North * (r * Math.Sin(a)), radius);
        }

        private static PlanetVector Move(PlanetVector p, PlanetVector offset, double radius) => (p + offset).Normalized() * radius;

        [Fact]
        public void C1_Precision_EqualAngle_Float64Zero_CameraRelativeMissesOnlyAtEdges_PlanetCentredFails()
        {
            var rows = RunPrecision(2000, 24003);
            var sb = new StringBuilder("[\n");
            for (int r = 0; r < rows.Count; r++)
            {
                var x = rows[r];
                sb.Append(Inv($"  {{\"sphere\":\"{x.sphere}\",\"level\":{x.level},\"cellWidthCentreLineM\":{F(x.cellWidthCentreLineM)},\"points\":{x.points},") + Inv($"\"wrongFloat64\":{x.wrongFloat64},\"wrongCameraRelative\":{x.wrongCameraRelative},") + Inv($"\"maxEdgeDistanceOfCameraRelativeMissM\":{F(x.maxEdgeDistanceOfCameraRelativeMissM)},") + Inv($"\"cameraRelativeMissesBeyond1mm\":{x.cameraRelativeMissesBeyondThreshold},") + Inv($"\"wrongAfterForcedRebase\":{x.wrongAfterForcedRebase},\"maxEdgeDistanceOfRebaseMissM\":{F(x.maxEdgeDistanceOfRebaseMissM)},") + Inv($"\"wrongPlanetCentred\":{x.wrongPlanetCentred},\"maxEdgeDistanceOfPlanetCentredMissM\":{F(x.maxEdgeDistanceOfPlanetCentredMissM)},") + Inv($"\"planetCentredMissesBeyond1mm\":{x.planetCentredMissesBeyondThreshold}}}"));
                sb.Append(r + 1 < rows.Count ? ",\n" : "\n");
                _output.WriteLine(Inv($"{x.sphere} L{x.level,2} cell {x.cellWidthCentreLineM,12:0.###} m: f64 {x.wrongFloat64}; cam-rel {x.wrongCameraRelative} (max edge {x.maxEdgeDistanceOfCameraRelativeMissM:0.###e0} m); ") + Inv($"rebase {x.wrongAfterForcedRebase}; planet-centred {x.wrongPlanetCentred} (beyond 1 mm {x.planetCentredMissesBeyondThreshold})"));
            }
            sb.Append("]\n");
            Evidence("stage0-precision-by-level.json", sb.ToString());
            // Every camera-relative and forced-rebase miss, one by one, with its distance from the nearest cell edge (the planet-centred
            // control's thousands of misses stay summarised per level above).
            var misses = new StringBuilder("[\n");
            bool first = true;
            foreach (var x in rows)
                foreach (var (kind, list) in new[] { ("camera-relative float32", x.cameraRelativeMissEdgeDistancesM), ("forced rebase 600 m, float32", x.rebaseMissEdgeDistancesM) })
                    foreach (double d in list)
                    {
                        misses.Append(first ? "" : ",\n");
                        first = false;
                        misses.Append(Inv($"  {{\"sphere\":\"{x.sphere}\",\"level\":{x.level},\"kind\":\"{kind}\",\"edgeDistanceM\":{F(d)},\"cellWidthCentreLineM\":{F(x.cellWidthCentreLineM)}}}"));
                    }
            misses.Append("\n]\n");
            Evidence("stage0-precision-misses.json", misses.ToString());

            Assert.All(rows, x => Assert.Equal(0, x.wrongFloat64));                                    // float64: 0 wrong
            Assert.All(rows, x => Assert.Equal(0, x.cameraRelativeMissesBeyondThreshold));             // camera-relative: only at edges
            Assert.All(rows, x => Assert.True(x.wrongAfterForcedRebase == 0 || x.maxEdgeDistanceOfRebaseMissM <= EdgeThreshold));
            // Negative control: planet-centred float32 fails the same gate on Earth at 2 m-class cells and on the 1e9 sphere.
            Assert.True(rows.Where(x => x.sphere == "earth" && x.level >= 22).Sum(x => x.planetCentredMissesBeyondThreshold) > 0);
            Assert.True(rows.Where(x => x.sphere == "1e9" && x.level >= 22).All(x => x.planetCentredMissesBeyondThreshold > 0));
        }

        [Fact]
        public void C2_NegativeControl_PrecisionGate_CatchesAMismatchedMapping()
        {
            // A plausible bug: addresses computed with the gnomonic inverse while points are made with the equal-angle mapping.
            PlanetCellId Gnomonic(PlanetVector q, double radius, int level)
            {
                int face = PlanetMapping.OwningFace(q);
                double dn = q.Dot(PlanetCube.NormalV(face));
                return PlanetCells.CellOfParams(face, q.Dot(PlanetCube.AxisAV(face)) / dn, q.Dot(PlanetCube.AxisBV(face)) / dn, level);
            }
            var rows = RunPrecision(200, 24004, address: Gnomonic);
            Assert.True(rows.Sum(x => x.wrongFloat64) > 0); // the float64 gate goes red
        }

        // ------------------------------------------------------------------ (d) forced-rebase replay of picking probes, float32 ray

        private sealed class PickRow
        {
            public string frame;
            public int probes;
            public int sameAsReference;
            public int different;
            public int differentBeyondThreshold;
            public double maxEdgeDistanceOfDifferenceM;
        }

        private sealed class PickReplay
        {
            public int poses, probes, referenceCells;
            public readonly Dictionary<string, PickRow> rows = new Dictionary<string, PickRow>();
            /// Round 24 review (Codex 2): each rebased frame against the un-rebased one on the SAME probe (before vs after the rebase),
            /// so the rebase's own effect is counted directly rather than as a difference of counts against the float64 reference.
            public readonly Dictionary<string, PickRow> beforeAfter = new Dictionary<string, PickRow>();
        }

        private const string BoardOriginFrame = "board-origin (the stage-1 player: board at the Unity origin)";

        private static PickReplay RunPickReplay(BrickWalkGrid grid, IEnumerable<ProbePose> poses)
        {
            var patch = PlanetPatch.Default(PlanetPatch.EarthRadius);
            var r = new PickReplay();
            foreach (var pose in poses)
            {
                r.poses++;
                var camPlanet = patch.ToPlanet(pose.cx, pose.cy, pose.cz);
                var ground = patch.OnSphere(pose.cx, pose.cz);
                var frames = new (string, PlanetFrame)[]
                {
                    (BoardOriginFrame, patch.Frame),
                    ("forced rebase to the camera's ground point", PlanetFrame.Tangent(ground, Pole)),
                    ("forced rebase 1 km from the camera (the illustrative bound B)", PlanetFrame.Tangent(Move(ground, patch.Frame.East * RebaseBound, patch.Radius), Pole)),
                    ("NEGATIVE CONTROL planet-centred float32", PlanetFrame.PlanetCentred),
                };
                foreach (var (dx, dy, dz) in ProbeDirections(pose))
                {
                    r.probes++;
                    var reference = BrickWalkPicking.Pick(grid, pose.cx, pose.cy, pose.cz, dx, dy, dz, BrickWalkPicking.NoCut, out var refHit, out bool refAny);
                    if (reference.HasValue) r.referenceCells++;
                    var dirPlanet = patch.DirectionToPlanet(dx, dy, dz);
                    var before = reference;
                    BrickRayHit beforeHit = refHit;
                    bool beforeAny = refAny;
                    foreach (var (name, frame) in frames)
                    {
                        // The ray as Unity gives it: a float32 Vector3 origin (the camera in this frame) and a float32 unit direction.
                        var (ox, oy, oz) = frame.ToLocal(camPlanet);
                        var (ex, ey, ez) = frame.DirectionToLocal(dirPlanet);
                        float fx = (float)ex, fy = (float)ey, fz = (float)ez;
                        float len = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
                        fx /= len; fy /= len; fz /= len;
                        // Back in float64: planet coordinates, then the board's (the double pick math runs as today).
                        var (bx, by, bz) = patch.ToBoard(frame.FromLocal(ox, oy, oz));
                        var (bdx, bdy, bdz) = patch.DirectionToBoard(frame.DirectionFromLocal(fx, fy, fz));
                        var got = BrickWalkPicking.Pick(grid, bx, by, bz, bdx, bdy, bdz, BrickWalkPicking.NoCut, out var gotHit, out bool gotAny);
                        // How close a hit is to a pick boundary: a fine hex edge (on a top face) or the edge of the cube face it hit.
                        Tally(r.rows, name, Nullable.Equals(got, reference), refAny ? BoundaryDistance(refHit) : gotAny ? BoundaryDistance(gotHit) : double.MaxValue);
                        if (name == BoardOriginFrame) { before = got; beforeHit = gotHit; beforeAny = gotAny; }
                        else if (!name.StartsWith("NEGATIVE"))
                            Tally(r.beforeAfter, name + " vs board-origin, same probe (after vs before the rebase)", Nullable.Equals(got, before),
                                  beforeAny ? BoundaryDistance(beforeHit) : gotAny ? BoundaryDistance(gotHit) : double.MaxValue);
                    }
                }
            }
            return r;
        }

        private static void Tally(Dictionary<string, PickRow> rows, string name, bool same, double edge)
        {
            if (!rows.TryGetValue(name, out var row)) rows[name] = row = new PickRow { frame = name };
            row.probes++;
            if (same) { row.sameAsReference++; return; }
            row.different++;
            row.maxEdgeDistanceOfDifferenceM = Math.Max(row.maxEdgeDistanceOfDifferenceM, edge);
            if (edge > EdgeThreshold) row.differentBeyondThreshold++;
        }

        private void WritePickEvidence(string file, PickReplay r)
        {
            var sb = new StringBuilder();
            sb.Append(Inv($"{{\"poses\":{r.poses},\"probes\":{r.probes},\"probesHittingACell\":{r.referenceCells},\"frames\":[\n"));
            void Rows(IList<PickRow> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var x = list[i];
                    sb.Append(Inv($"  {{\"frame\":\"{x.frame}\",\"probes\":{x.probes},\"sameAsReference\":{x.sameAsReference},\"different\":{x.different},") + Inv($"\"differentBeyond1mm\":{x.differentBeyondThreshold},\"maxEdgeDistanceOfDifferenceM\":{F(x.maxEdgeDistanceOfDifferenceM == double.MaxValue ? -1 : x.maxEdgeDistanceOfDifferenceM)}}}"));
                    sb.Append(i + 1 < list.Count ? ",\n" : "\n");
                    _output.WriteLine($"{x.frame}: {x.sameAsReference}/{x.probes} same; different {x.different} (beyond 1 mm of a boundary: {x.differentBeyondThreshold}; farthest {x.maxEdgeDistanceOfDifferenceM:R} m)");
                }
            }
            Rows(r.rows.Values.ToList());
            sb.Append("],\"beforeAfter\":[\n");
            Rows(r.beforeAfter.Values.ToList());
            sb.Append("]}\n");
            Evidence(file, sb.ToString());
        }

        [Fact]
        public void D1_PickingProbes_ForcedRebaseReplay_Float32Ray_SameCells_PlanetCentredFails()
        {
            var world = new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
            var r = RunPickReplay(world.DetailGrid, ProbePoses(world.DetailGrid));
            WritePickEvidence("stage0-picking-replay.json", r);
            Assert.True(r.referenceCells >= 200, $"too few probes hit a cell: {r.referenceCells}");
            foreach (var x in r.rows.Values.Where(x => !x.frame.StartsWith("NEGATIVE")))
                Assert.Equal(0, x.differentBeyondThreshold);
            foreach (var x in r.beforeAfter.Values)
                Assert.Equal(0, x.differentBeyondThreshold);
            Assert.True(r.rows.Values.Single(x => x.frame.StartsWith("NEGATIVE")).differentBeyondThreshold > 0); // shown failing
        }

        [Fact]
        public void D2_PickingProbes_GenericPoses_ForcedRebaseReplay_CountedExactly()
        {
            // Round 24 review (Codex 2): D1's poses sit on exact lattice ties by construction (cameras over cell centres, a yaw of 0, a
            // centre probe column), where any float32 rounding flips a 0 m tie. The same replay from generic poses (offsets and turns
            // that put no probe on a tie on purpose) counts what is left: only hits within float32 rounding of a boundary can differ.
            var world = new BrickWorld(BrickTerrain.Round10Board(), BrickTerrain.Round10ColumnsList());
            var r = RunPickReplay(world.DetailGrid, GenericProbePoses(world.DetailGrid));
            WritePickEvidence("stage0-picking-replay-generic.json", r);
            Assert.True(r.referenceCells >= 200, $"too few probes hit a cell: {r.referenceCells}");
            foreach (var x in r.rows.Values.Where(x => !x.frame.StartsWith("NEGATIVE")).Concat(r.beforeAfter.Values))
                Assert.Equal(0, x.differentBeyondThreshold);
            Assert.True(r.rows.Values.Single(x => x.frame.StartsWith("NEGATIVE")).differentBeyondThreshold > 0); // shown failing
        }

        /// D1's poses moved off the lattice: odd offsets from the targets, odd distances, pitches and headings.
        private static IEnumerable<ProbePose> GenericProbePoses(BrickWalkGrid grid)
        {
            foreach (var pose in ProbePoses(grid))
            {
                double p = (pose.pitchDeg + 0.37) * Math.PI / 180, y = (pose.yawDeg + 7.31) * Math.PI / 180;
                double fx = Math.Sin(y) * Math.Cos(p), fy = -Math.Sin(p), fz = Math.Cos(y) * Math.Cos(p);
                double d = 1.0123;
                yield return new ProbePose(pose.cx + 0.3141592653 + fx * d, pose.cy + 0.0271828 + fy * d, pose.cz + 0.1414213562 + fz * d,
                                           pose.yawDeg + 7.31, pose.pitchDeg + 0.37);
            }
        }

        private readonly struct ProbePose
        {
            public readonly double cx, cy, cz, yawDeg, pitchDeg;
            public ProbePose(double cx, double cy, double cz, double yawDeg, double pitchDeg)
            { this.cx = cx; this.cy = cy; this.cz = cz; this.yawDeg = yawDeg; this.pitchDeg = pitchDeg; }
        }

        /// Camera poses over the board (board-local cubes): aimed at four board points (one is the bridge column [1,2]) from three
        /// distances, at the x1 pose's 60 degrees and the x4 pose's 80, from two headings.
        private static IEnumerable<ProbePose> ProbePoses(BrickWalkGrid grid)
        {
            var targets = new[] { new BrickChunk(1, 2), new BrickChunk(4, 4), new BrickChunk(-2, 1), new BrickChunk(7, 0) };
            foreach (var column in targets)
            {
                var o = BrickChunkLayout.OriginOf(column);
                var cells = grid.CellsIn(column);
                double ty = cells.Count > 0 ? cells[cells.Count - 1].Floor : 3;
                double tx = o.X + 1.0, tz = o.Z + 1.0;
                foreach (double distance in new[] { 10.4, 40.0, 120.0 })
                    foreach (double pitch in new[] { 60.0, 80.0 })
                        foreach (double yaw in new[] { 0.0, 35.0 })
                        {
                            double p = pitch * Math.PI / 180, y = yaw * Math.PI / 180;
                            double fx = Math.Sin(y) * Math.Cos(p), fy = -Math.Sin(p), fz = Math.Cos(y) * Math.Cos(p);
                            yield return new ProbePose(tx - fx * distance, ty - fy * distance, tz - fz * distance, yaw, pitch);
                        }
            }
        }

        /// 65 probes (a 13 x 5 grid of pixels) of a 1280 x 720 view with a 60-degree vertical field of view.
        private static IEnumerable<(double, double, double)> ProbeDirections(ProbePose pose)
        {
            double p = pose.pitchDeg * Math.PI / 180, y = pose.yawDeg * Math.PI / 180;
            double fx = Math.Sin(y) * Math.Cos(p), fy = -Math.Sin(p), fz = Math.Cos(y) * Math.Cos(p);
            double rx = Math.Cos(y), ry = 0, rz = -Math.Sin(y);
            double ux = ry * fz - rz * fy, uy = rz * fx - rx * fz, uz = rx * fy - ry * fx;
            if (uy < 0) { ux = -ux; uy = -uy; uz = -uz; }
            double tanV = Math.Tan(Math.PI / 6), tanH = tanV * 1280.0 / 720.0;
            for (int row = 0; row < 5; row++)
                for (int col = 0; col < 13; col++)
                {
                    double xn = -1 + 2 * (col + 0.5) / 13, yn = -1 + 2 * (row + 0.5) / 5;
                    double dx = fx + rx * xn * tanH + ux * yn * tanV, dy = fy + ry * xn * tanH + uy * yn * tanV, dz = fz + rz * xn * tanH + uz * yn * tanV;
                    double l = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    yield return (dx / l, dy / l, dz / l);
                }
        }

        /// The distance (cubes = m) from a ray hit to the nearest pick boundary: the edges of the cube face it lies on (each cube face
        /// is a unit square on integer planes) and, on a top face, the edges of the fine hex holding it.
        private static double BoundaryDistance(BrickRayHit hit)
        {
            double Frac(double c) => Math.Abs(c - Math.Round(c));
            double cube = hit.NormalX != 0 ? Math.Min(Frac(hit.PointY), Frac(hit.PointZ))
                        : hit.NormalY != 0 ? Math.Min(Frac(hit.PointX), Frac(hit.PointZ))
                        : Math.Min(Frac(hit.PointX), Frac(hit.PointY));
            return hit.IsTopFace ? Math.Min(cube, HexEdgeDistance(hit.PointX, hit.PointZ)) : cube;
        }

        /// The distance (cubes = m) from a point to the nearest edge of the fine hex holding it.
        private static double HexEdgeDistance(double x, double z)
        {
            var chunk = BrickHexGrid.Pick(x, z);
            var corners = BrickScaleLadder.VisualCorners(0, chunk.Column, chunk.Row);
            double best = double.MaxValue;
            for (int k = 0; k < 6; k++)
            {
                var a = corners[k];
                var b = corners[(k + 1) % 6];
                best = Math.Min(best, SegmentDistance(x, z, a.x, a.z, b.x, b.z));
            }
            return best;
        }

        private static double SegmentDistance(double px, double pz, double ax, double az, double bx, double bz)
        {
            double vx = bx - ax, vz = bz - az, wx = px - ax, wz = pz - az;
            double t = Math.Max(0, Math.Min(1, (wx * vx + wz * vz) / (vx * vx + vz * vz)));
            double dx = px - (ax + t * vx), dz = pz - (az + t * vz);
            return Math.Sqrt(dx * dx + dz * dz);
        }

        private static long NextLong(Random rng, long n) => n <= 1 ? 0 : (long)(rng.NextDouble() * n) % n;
    }
}
