using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 14: the world as drawn from x8 out (visual steps 3..7), and as the far ground round the detail region at x1..x4.
    /// Round 13 drew procedural ground round a board pasted into it; owner: "ideally this would be seamless the one would just
    /// connect to the other and again you know as we we zoom out we need to have levels of detail where we're using fewer and
    /// fewer polygons or a coarser and coarser representation of the home grid so that it's proportionate to ... the
    /// representation that we use for the larger world."
    ///
    /// ONE SURFACE, ONE RULE, board and world alike: step k samples BrickWorld on a regular grid of spacing s = 2^(k-2) cubes
    /// (2 at x8 .. 32 at x128), aligned to the cube lattice, 97 x 97 points over six of the step's hexes either side. Each point's
    /// height is the mean top floor (TopFloor: what is seen from above; the deck over the tunnel) of the cube cells in the s x s
    /// box round it: every cell up to s = 4 (x16), an even 4 x 4 subsample above (one cell in each chunk column's width at x32). The board is not special: its columns are
    /// sampled exactly like the world's, so there is no seam to stitch, and the board gets coarser with the world (its share of
    /// the 18,432 triangles falls about four-fold per step). Picking hits the drawn triangles (HeightAt, Raycast).
    public static class BrickOverviewTerrain
    {
        public const int SamplesPerHalfWidth = 48;
        public const int HexesEachSide = 6;
        public const int MaxBoxSamplesPerAxis = 4;
        /// The step whose grid is drawn as the far ground beyond the detail region at x1..x4 (x32: spacing 8, +-384 cubes).
        public const int FarStep = 5;

        /// Half the grid's width at step k, in cubes: six of that step's hexes (2^(k+1) cubes each).
        public static double HalfWidth(int k) => HexesEachSide * (double)BrickScaleLadder.VisualCubeSize(k);
        public static double Spacing(int k) => HalfWidth(k) / SamplesPerHalfWidth;
        public static int PointsPerSide => 2 * SamplesPerHalfWidth + 1;

        /// Colour bands, from a box's commonest terrain and its height: open ground is the board's sand low down (so the board
        /// and the ground round it are one colour), upland higher, rock and snow higher still; rubble, the sunken road's slate and
        /// the deck's timber keep their own colours.
        public enum Band { Ground = 0, Upland = 1, Rock = 2, Snow = 3, Rubble = 4, Tunnel = 5, Timber = 6 }
        public const int BandCount = 7;
        public const double UplandFrom = 12, RockFrom = 24, SnowFrom = 40;

        public static Band BandOf(BrickTerrainKind kind, double height)
        {
            switch (kind)
            {
                case BrickTerrainKind.Rubble: return Band.Rubble;
                case BrickTerrainKind.Tunnel: return Band.Tunnel;
                case BrickTerrainKind.Timber: return Band.Timber;
            }
            if (height >= SnowFrom) return Band.Snow;
            if (kind == BrickTerrainKind.Rock || height >= RockFrom) return Band.Rock;
            return height >= UplandFrom ? Band.Upland : Band.Ground;
        }

        /// The box sample at (x, z) for spacing s: mean top floor, commonest kind, and the share of the box on the board.
        public static (double height, Band band, double boardShare) SampleBox(BrickWorld world, double s, double x, double z)
        {
            int cells = (int)Math.Round(s);
            int n = Math.Min(cells, MaxBoxSamplesPerAxis);
            double stride = (double)cells / n;
            double x0 = x - s / 2.0, z0 = z - s / 2.0;
            double sum = 0;
            int board = 0, count = 0;
            var kinds = new int[5];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    int cx = (int)Math.Floor(x0 + (i + 0.5) * stride), cz = (int)Math.Floor(z0 + (j + 0.5) * stride);
                    var column = BrickChunkLayout.ChunkOf(new BrickCell(cx, cz));
                    if (!world.InBounds(column)) continue;
                    var (floor, kind, onBoard) = world.Top(column);
                    sum += floor;
                    kinds[(int)kind]++;
                    if (onBoard) board++;
                    count++;
                }
            if (count == 0) return (BrickWorld.MinFloor, Band.Ground, 0);
            int best = 0;
            for (int k = 1; k < kinds.Length; k++) if (kinds[k] > kinds[best]) best = k;
            double h = sum / count;
            return (h, BandOf((BrickTerrainKind)best, h), (double)board / count);
        }

        /// Step k's grid round (cx, cz), snapped to the step's spacing.
        public static OverviewGrid BuildGrid(BrickWorld world, int k, double cx, double cz)
        {
            if (k < 0 || k > BrickScaleLadder.TopVisualStep) throw new ArgumentOutOfRangeException(nameof(k));
            double s = Spacing(k);
            double x0 = Math.Floor(cx / s) * s - SamplesPerHalfWidth * s, z0 = Math.Floor(cz / s) * s - SamplesPerHalfWidth * s;
            return new OverviewGrid(k, x0, z0, s, PointsPerSide, (x, z) => SampleBox(world, s, x, z));
        }

        /// How far below the lowest top in its box a far-ground point inside the detail region is drawn (cubes).
        public const double FarSinkBelowLowestTop = 0.5;

        /// Round 14 review (Codex 2, AGY 3): the far ground at x1..x4 (x32's sampling round the board). A square is left out only
        /// when every cube cell it covers belongs to the detail region (which the cubes or round-11 meshes draw), so no gap opens
        /// at the region's staggered edge; a point within a square of the region is drawn half a cube below the lowest top within a
        /// square of it, so the far surface kept along the edge stays under the ring's tops (at the cost of a shallow dip just
        /// outside the ring, measured in .NET); picking ignores the squares left out.
        public static OverviewGrid BuildFarGrid(BrickWorld world, double cx, double cz)
        {
            int k = FarStep;
            double s = Spacing(k);
            double x0 = Math.Floor(cx / s) * s - SamplesPerHalfWidth * s, z0 = Math.Floor(cz / s) * s - SamplesPerHalfWidth * s;
            bool InsideCell(int x, int z) => world.IsDetail(BrickChunkLayout.ChunkOf(new BrickCell(x, z)));
            bool AllInside(double ax, double az, double bx, double bz)
            {
                for (int x = (int)Math.Floor(ax); x < (int)Math.Ceiling(bx); x++)
                    for (int z = (int)Math.Floor(az); z < (int)Math.Ceiling(bz); z++)
                        if (!InsideCell(x, z)) return false;
                return true;
            }
            bool AnyInside(double ax, double az, double bx, double bz)
            {
                for (int x = (int)Math.Floor(ax); x < (int)Math.Ceiling(bx); x++)
                    for (int z = (int)Math.Floor(az); z < (int)Math.Ceiling(bz); z++)
                        if (InsideCell(x, z)) return true;
                return false;
            }
            (double, Band, double) Sample(double x, double z)
            {
                var (h, band, share) = SampleBox(world, s, x, z);
                // A point whose box touches the detail region at all sits under the lowest top in its box (reach a whole square
                // round it, so a kept triangle reaching into the region stays under the ring's tops).
                if (!AnyInside(x - s, z - s, x + s, z + s)) return (h, band, share);
                double lowest = double.MaxValue;
                for (int i = (int)Math.Floor(x - s); i < (int)Math.Ceiling(x + s); i++)
                    for (int j = (int)Math.Floor(z - s); j < (int)Math.Ceiling(z + s); j++)
                        lowest = Math.Min(lowest, world.TopFloor(BrickChunkLayout.ChunkOf(new BrickCell(i, j))));
                return (lowest - FarSinkBelowLowestTop, band, share);
            }
            return new OverviewGrid(k, x0, z0, s, PointsPerSide, Sample, AllInside);
        }
    }

    /// One step's sampled ground: a regular grid, each square cut along its (i, j)-(i+1, j+1) diagonal into two triangles,
    /// clockwise seen from above. HeightAt interpolates on exactly those triangles, so picking hits what is drawn.
    public sealed class OverviewGrid
    {
        private readonly double[] _h;
        private readonly BrickOverviewTerrain.Band[] _band;
        private readonly double[] _boardShare;

        private readonly bool[] _skipped; // per square (both its triangles): left out of the drawing, and of picking

        public OverviewGrid(int step, double x0, double z0, double spacing, int size,
                            Func<double, double, (double height, BrickOverviewTerrain.Band band, double boardShare)> sample,
                            Func<double, double, double, double, bool> skipSquare = null)
        {
            Step = step; X0 = x0; Z0 = z0; Spacing = spacing; Size = size;
            _skipped = new bool[size * size];
            _h = new double[size * size];
            _band = new BrickOverviewTerrain.Band[size * size];
            _boardShare = new double[size * size];
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    var (h, b, share) = sample(x0 + i * spacing, z0 + j * spacing);
                    _h[j * size + i] = h;
                    _band[j * size + i] = b;
                    _boardShare[j * size + i] = share;
                }
            var bands = new List<int>[BrickOverviewTerrain.BandCount];
            for (int b = 0; b < bands.Length; b++) bands[b] = new List<int>();
            for (int j = 0; j + 1 < size; j++)
                for (int i = 0; i + 1 < size; i++)
                {
                    int p00 = j * size + i, p10 = p00 + 1, p01 = p00 + size, p11 = p01 + 1;
                    if (skipSquare != null && skipSquare(x0 + i * spacing, z0 + j * spacing, x0 + (i + 1) * spacing, z0 + (j + 1) * spacing))
                    {
                        _skipped[p00] = true;
                        SkippedTriangles += 2;
                        continue;
                    }
                    foreach (var (a, b, c) in new[] { (p00, p01, p11), (p00, p11, p10) })
                    {
                        bands[(int)_band[p00]].AddRange(new[] { a, b, c });
                        if ((_boardShare[a] + _boardShare[b] + _boardShare[c]) / 3.0 >= 0.5) BoardTriangles++;
                        else WorldTriangles++;
                    }
                }
            TrianglesByBand = bands;
        }

        public int Step { get; }
        public double X0 { get; }
        public double Z0 { get; }
        public double Spacing { get; }
        public int Size { get; }
        public int PointCount => Size * Size;
        /// Vertex indices, three per triangle, per colour band (BrickOverviewTerrain.Band).
        public IReadOnlyList<List<int>> TrianglesByBand { get; }
        public int DrawnTriangles { get { int n = 0; foreach (var t in TrianglesByBand) n += t.Count / 3; return n; } }
        /// Drawn triangles mostly over the board (the mean of their corners' board shares at least one half), and the rest.
        public int BoardTriangles { get; }
        public int WorldTriangles { get; }
        public int SkippedTriangles { get; }
        public double X1 => X0 + (Size - 1) * Spacing;
        public double Z1 => Z0 + (Size - 1) * Spacing;

        public (double x, double y, double z) Point(int index) => (X0 + index % Size * Spacing, _h[index], Z0 + index / Size * Spacing);
        public double HeightOfPoint(int i, int j) => _h[j * Size + i];
        public BrickOverviewTerrain.Band BandOfPoint(int i, int j) => _band[j * Size + i];
        public bool Contains(double x, double z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;

        /// Whether the square holding (x, z) is left out of the drawing (and so of picking).
        public bool IsSkippedAt(double x, double z)
        {
            double fx = (x - X0) / Spacing, fz = (z - Z0) / Spacing;
            if (fx < 0 || fz < 0 || fx > Size - 1 || fz > Size - 1) return false;
            int i = Math.Min((int)Math.Floor(fx), Size - 2), j = Math.Min((int)Math.Floor(fz), Size - 2);
            return _skipped[j * Size + i];
        }

        /// The drawn ground's height at (x, z), on the drawn triangles; NaN outside the grid, and over a square left out.
        public double HeightAt(double x, double z)
        {
            double fx = (x - X0) / Spacing, fz = (z - Z0) / Spacing;
            if (fx < 0 || fz < 0 || fx > Size - 1 || fz > Size - 1) return double.NaN;
            int i = Math.Min((int)Math.Floor(fx), Size - 2), j = Math.Min((int)Math.Floor(fz), Size - 2);
            if (_skipped[j * Size + i]) return double.NaN;
            double u = fx - i, v = fz - j;
            double h00 = _h[j * Size + i], h10 = _h[j * Size + i + 1], h01 = _h[(j + 1) * Size + i], h11 = _h[(j + 1) * Size + i + 1];
            return u >= v ? h00 + u * (h10 - h00) + v * (h11 - h10) : h00 + v * (h01 - h00) + u * (h11 - h01);
        }

        /// The first point where a ray meets the drawn ground (cubes): marched in steps under half a sample, then
        /// bisected. False if it leaves the grid or passes maxT without meeting it. A sample outside the grid counts as above.
        public bool Raycast(double ox, double oy, double oz, double dx, double dy, double dz, double maxT,
                            out double px, out double py, out double pz)
        {
            px = py = pz = double.NaN;
            double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len <= 0) return false;
            double horiz = Math.Sqrt(dx * dx + dz * dz);
            double dt = 0.5 * Spacing / Math.Max(horiz, 0.25 * len);
            double Above(double t) => oy + t * dy - HeightAt(ox + t * dx, oz + t * dz);
            double prevT = 0, prevF = Above(0);
            for (double t = dt; t <= maxT; t += dt)
            {
                double f = Above(t);
                if (!double.IsNaN(f) && f <= 0 && (double.IsNaN(prevF) || prevF > 0))
                {
                    double lo = prevT, hi = t;
                    for (int n = 0; n < 40; n++)
                    {
                        double mid = 0.5 * (lo + hi);
                        double fm = Above(mid);
                        if (double.IsNaN(fm) || fm > 0) lo = mid; else hi = mid;
                    }
                    px = ox + hi * dx; pz = oz + hi * dz; py = HeightAt(px, pz);
                    return true;
                }
                prevT = t;
                prevF = f;
            }
            return false;
        }
    }
}
