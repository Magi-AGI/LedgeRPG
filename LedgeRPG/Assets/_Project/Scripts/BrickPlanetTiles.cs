using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 24, Stage 1 (round-23 plan sections 2.1, 2.5-2.7 and 4): the planet's procedural TERRAIN, its render TILES (one mesh per
    /// cube-sphere quadtree cell, BrickPlanet.cs's ids) and their SELECTION by screen-space error with horizon and view culling under
    /// fixed per-frame budgets. Pure C# (no UnityEngine): LedgeRPG.BrickChunks.Tests compiles this file too. BrickPlanetView turns
    /// the tiles into Unity meshes. Render tiles are neutral nested tiles: nothing here is gameplay (plan section 8 stays open).
    public static class PlanetTerrain
    {
        public const int BandCount = 7;
        public enum Band { DeepWater, Water, Shore, Lowland, Highland, Rock, Snow }

        /// Inside this half-width (cubes = m) round the anchor the planet follows today's flat world (BrickWorld's relief) a few
        /// metres BELOW it, so wherever the flat world is drawn it covers the planet, and beyond its drawn edge the planet carries on.
        public const double PatchHalfWidth = 1700.0;
        /// The blend from the flat world's relief to the planet's own terrain ends here (m from the anchor, square distance).
        public const double BlendOuter = 9000.0;
        /// How far below the flat world's relief the planet's surface stays inside the patch (m).
        public const double PatchSink = 3.5;
        /// Highest land (m), for the culling bounds.
        public const double MaxHeight = 4400.0;

        internal const double GlobalScale = 4200.0;    // m per unit of fBm
        private const double BaseFrequency = 1.6;      // cycles across the unit sphere for the first octave
        internal const double AnchorFbm = 0.02;        // the global terrain's value at the anchor: land, about 80 m up

        private static readonly double Relief0 = BrickWorld.Relief(BrickWorld.LandmarkX, BrickWorld.LandmarkZ);

        /// Octaves worth evaluating for a tile at a level (coarse tiles need few; capped at 14, about 260 m features on Earth).
        public static int OctavesFor(int level) => Math.Max(5, Math.Min(14, 4 + level * 2 / 3));

        /// A terrain sample: Surface is the height (m above sea level) the camera sees there, Band the height that picks its colour.
        public readonly struct Point
        {
            public readonly double Surface, Band;
            public Point(double surface, double band) { Surface = surface; Band = band; }
        }

        /// The terrain at a direction. Deterministic, a function of position alone: two tiles sharing an edge compute identical
        /// heights there. The planet's own terrain has seas (water is flat at sea level); inside the patch round the anchor the
        /// surface is today's flat world (BrickWorld's relief) sunk by PatchSink, never clamped to the sea (it stays under the flat
        /// world everywhere the flat world is drawn), blended out to the planet's own terrain by BlendOuter.
        public static Point Sample(PlanetPatch patch, PlanetVector direction, int octaves)
        {
            double global = GlobalHeight(patch, direction, octaves);
            var planet = new Point(Math.Max(0, global), global);
            double cosToAnchor = direction.Dot(patch.AnchorDirection);
            if (cosToAnchor < Math.Cos(BlendOuter * 1.5 / patch.Radius)) return planet;
            var (bx, _, bz) = patch.ToBoard(direction * (patch.Radius / Math.Max(1e-12, cosToAnchor)));
            double r = Math.Max(Math.Abs(bx), Math.Abs(bz));
            if (r >= BlendOuter) return planet;
            double flat = BrickWorld.BaseFloor + BrickWorld.Relief(bx, bz) - Relief0 - PatchSink;
            double flatBand = Math.Max(flat + PatchSink, 41.0); // the flat world reads as land (lowland), whatever its height
            if (r <= PatchHalfWidth) return new Point(flat, flatBand);
            double w = (r - PatchHalfWidth) / (BlendOuter - PatchHalfWidth);
            w = w * w * (3 - 2 * w);
            return new Point(flat + (planet.Surface - flat) * w, flatBand + (global - flatBand) * w);
        }

        /// The bias that puts each patch's anchor on land, per (anchor, octave count). Round 24 review (Gemini 1): keyed by octaves
        /// alone, a second patch with another anchor reused the first patch's bias.
        private static readonly Dictionary<(PlanetVector anchor, int octaves), double> AnchorBias = new Dictionary<(PlanetVector anchor, int octaves), double>();

        internal static double GlobalHeight(PlanetPatch patch, PlanetVector direction, int octaves)
        {
            double bias;
            var key = (patch.AnchorDirection, octaves);
            lock (AnchorBias)
            {
                if (!AnchorBias.TryGetValue(key, out bias))
                {
                    bias = Fbm(patch.AnchorDirection, octaves) - AnchorFbm;
                    AnchorBias[key] = bias;
                }
            }
            return GlobalScale * (Fbm(direction, octaves) - bias);
        }

        public static Band BandOf(double height)
        {
            if (height < -1200) return Band.DeepWater;
            if (height < 0) return Band.Water;
            if (height < 40) return Band.Shore;
            if (height < 600) return Band.Lowland;
            if (height < 1500) return Band.Highland;
            if (height < 2400) return Band.Rock;
            return Band.Snow;
        }

        /// Fractal value noise on the unit sphere's direction (3D lattice), roughly in [-1, 1].
        public static double Fbm(PlanetVector d, int octaves)
        {
            double sum = 0, amp = 1, norm = 0, f = BaseFrequency;
            for (int o = 0; o < octaves; o++)
            {
                sum += amp * Noise(d.X * f + 11.3, d.Y * f + 7.1, d.Z * f + 3.7, o);
                norm += amp;
                amp *= 0.5;
                f *= 2.0;
            }
            return sum / norm;
        }

        private static double Noise(double x, double y, double z, int octave)
        {
            double fx = Math.Floor(x), fy = Math.Floor(y), fz = Math.Floor(z);
            long ix = (long)fx, iy = (long)fy, iz = (long)fz;
            double u = x - fx, v = y - fy, w = z - fz;
            u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); w = w * w * (3 - 2 * w);
            double c000 = Lattice(ix, iy, iz, octave), c100 = Lattice(ix + 1, iy, iz, octave);
            double c010 = Lattice(ix, iy + 1, iz, octave), c110 = Lattice(ix + 1, iy + 1, iz, octave);
            double c001 = Lattice(ix, iy, iz + 1, octave), c101 = Lattice(ix + 1, iy, iz + 1, octave);
            double c011 = Lattice(ix, iy + 1, iz + 1, octave), c111 = Lattice(ix + 1, iy + 1, iz + 1, octave);
            double x00 = c000 + (c100 - c000) * u, x10 = c010 + (c110 - c010) * u;
            double x01 = c001 + (c101 - c001) * u, x11 = c011 + (c111 - c011) * u;
            double y0 = x00 + (x10 - x00) * v, y1 = x01 + (x11 - x01) * v;
            return y0 + (y1 - y0) * w;
        }

        private static double Lattice(long x, long y, long z, int octave)
        {
            unchecked
            {
                ulong h = (ulong)x * 0x9E3779B97F4A7C15UL ^ (ulong)y * 0xC2B2AE3D27D4EB4FUL ^ (ulong)z * 0x165667B19E3779F9UL ^
                          (ulong)(octave + 1) * 0xD6E8FEB86659FD93UL;
                h ^= h >> 33; h *= 0xFF51AFD7ED558CCDUL; h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53UL; h ^= h >> 33;
                return (h >> 11) * (1.0 / 9007199254740992.0) * 2.0 - 1.0;
            }
        }
    }

    /// One tile's geometry, pure: a (Grid+1)^2 vertex grid over the cell in equal-angle parameters, displaced by the terrain, with
    /// SKIRTS (a hanging edge round the tile, the plan's crack fallback) and per-triangle colour bands. Positions are planet-centred
    /// (float64); the view converts them to board-local float32 relative to the tile's own centre.
    public sealed class PlanetTileGeometry
    {
        public const int Grid = 16;
        public const int Side = Grid + 1;
        public PlanetCellId Id;
        public PlanetVector Centre;                 // on the surface at the cell's centre (planet-centred)
        public PlanetVector[] Positions;            // Side*Side grid, then 4*Side skirt
        public PlanetVector[] Normals;              // unit, planet frame
        public List<int>[] TrianglesByBand;         // indices into Positions, wound outward (planet frame, right-handed)
        public double SkirtDepth;
        public double EdgeLength;                   // the cell's longer edge on the sphere (m)
        public double MinRadius, MaxRadius;         // of the surface vertices (m from the planet centre)

        public static PlanetTileGeometry Build(PlanetCellId id, PlanetPatch patch)
        {
            int octaves = PlanetTerrain.OctavesFor(id.Level);
            var (s0, s1, t0, t1) = PlanetCells.Bounds(id);
            double ds = (s1 - s0) / Grid, dt = (t1 - t0) / Grid;
            double R = patch.Radius;
            // One extra ring of samples outside the tile, so normals at the tile's edge match the neighbour's (same function).
            int ext = Side + 2;
            var ring = new PlanetVector[ext * ext];
            var heights = new double[ext * ext];
            for (int b = 0; b < ext; b++)
                for (int a = 0; a < ext; a++)
                {
                    double s = a == 1 ? s0 : a == Side ? s1 : s0 + (a - 1) * ds;
                    double t = b == 1 ? t0 : b == Side ? t1 : t0 + (b - 1) * dt;
                    var dir = Direction(id.Face, s, t);
                    var sample = PlanetTerrain.Sample(patch, dir, octaves);
                    heights[b * ext + a] = sample.Band;
                    ring[b * ext + a] = dir * (R + sample.Surface);
                }
            var g = new PlanetTileGeometry { Id = id };
            g.Positions = new PlanetVector[Side * Side + 4 * Side];
            g.Normals = new PlanetVector[g.Positions.Length];
            g.MinRadius = double.MaxValue;
            g.MaxRadius = 0;
            for (int j = 0; j < Side; j++)
                for (int i = 0; i < Side; i++)
                {
                    int e = (j + 1) * ext + (i + 1);
                    var p = ring[e];
                    g.Positions[j * Side + i] = p;
                    var du = ring[e + 1] - ring[e - 1];
                    var dv = ring[e + ext] - ring[e - ext];
                    var n = du.Cross(dv).Normalized();
                    if (n.Dot(p) < 0) n = -n;
                    g.Normals[j * Side + i] = n;
                    double r = p.Length;
                    g.MinRadius = Math.Min(g.MinRadius, r);
                    g.MaxRadius = Math.Max(g.MaxRadius, r);
                }
            var c0 = g.Positions[0];
            var c1 = g.Positions[Side - 1];
            var c3 = g.Positions[(Side - 1) * Side];
            g.EdgeLength = Math.Max((c1 - c0).Length, (c3 - c0).Length);
            g.Centre = g.Positions[(Side / 2) * Side + Side / 2];
            // The skirt hangs below the tile's edge by more than the worst gap a coarser neighbour leaves (the tests check this).
            g.SkirtDepth = SkirtDepthFor(g.EdgeLength);
            int k = Side * Side;
            foreach (var idx in EdgeLoop())
            {
                var p = g.Positions[idx];
                g.Positions[k] = p - p.Normalized() * g.SkirtDepth;
                g.Normals[k] = g.Normals[idx];
                k++;
            }
            g.TrianglesByBand = new List<int>[PlanetTerrain.BandCount];
            for (int b = 0; b < PlanetTerrain.BandCount; b++) g.TrianglesByBand[b] = new List<int>();
            for (int j = 0; j < Grid; j++)
                for (int i = 0; i < Grid; i++)
                {
                    int v00 = j * Side + i, v10 = v00 + 1, v01 = v00 + Side, v11 = v01 + 1;
                    double hAvg = 0.25 * (heights[(j + 1) * ext + i + 1] + heights[(j + 1) * ext + i + 2] +
                                          heights[(j + 2) * ext + i + 1] + heights[(j + 2) * ext + i + 2]);
                    var list = g.TrianglesByBand[(int)PlanetTerrain.BandOf(hAvg)];
                    AddOutward(g, list, v00, v10, v11);
                    AddOutward(g, list, v00, v11, v01);
                }
            // Skirt quads: the edge loop's vertices and their hanging copies, coloured like the tile's lowest band present.
            int skirtBand = 0;
            for (int b = 0; b < PlanetTerrain.BandCount; b++) if (g.TrianglesByBand[b].Count > 0) { skirtBand = b; break; }
            var loop = EdgeLoop();
            for (int m = 0; m < loop.Length; m++)
            {
                int a = loop[m], b2 = loop[(m + 1) % loop.Length];
                int sa = Side * Side + m, sb = Side * Side + (m + 1) % loop.Length;
                if (a == b2) continue;
                AddOutwardFacing(g, g.TrianglesByBand[skirtBand], a, b2, sb, g.Centre);
                AddOutwardFacing(g, g.TrianglesByBand[skirtBand], a, sb, sa, g.Centre);
            }
            return g;
        }

        public static double SkirtDepthFor(double edgeLength) => 0.06 * edgeLength + 20.0;

        /// The tile's edge vertices in order round the square (4 * Side entries; corners repeat at the side joins).
        public static int[] EdgeLoop()
        {
            var loop = new int[4 * Side];
            int k = 0;
            for (int i = 0; i < Side; i++) loop[k++] = i;                                  // j = 0
            for (int j = 0; j < Side; j++) loop[k++] = j * Side + (Side - 1);              // i = Side - 1
            for (int i = Side - 1; i >= 0; i--) loop[k++] = (Side - 1) * Side + i;         // j = Side - 1
            for (int j = Side - 1; j >= 0; j--) loop[k++] = j * Side;                      // i = 0
            return loop;
        }

        private static PlanetVector Direction(int face, double s, double t) => PlanetMapping.Direction(face, s, t);

        /// A grid triangle wound so its normal points away from the planet's centre (right-handed planet frame).
        private static void AddOutward(PlanetTileGeometry g, List<int> list, int a, int b, int c)
        {
            var pa = g.Positions[a];
            var n = (g.Positions[b] - pa).Cross(g.Positions[c] - pa);
            if (n.Dot(pa) >= 0) { list.Add(a); list.Add(b); list.Add(c); }
            else { list.Add(a); list.Add(c); list.Add(b); }
        }

        /// A skirt triangle wound to face away from the tile's centre (outwards from the tile, so it is seen from beside the tile).
        private static void AddOutwardFacing(PlanetTileGeometry g, List<int> list, int a, int b, int c, PlanetVector centre)
        {
            var pa = g.Positions[a];
            var n = (g.Positions[b] - pa).Cross(g.Positions[c] - pa);
            var outward = (pa + g.Positions[b] + g.Positions[c]) * (1.0 / 3.0) - centre;
            if (n.Dot(outward) >= 0) { list.Add(a); list.Add(b); list.Add(c); }
            else { list.Add(a); list.Add(c); list.Add(b); }
        }
    }

    /// The camera, for selection: planet frame (float64).
    public readonly struct PlanetViewer
    {
        public readonly PlanetVector Position, Forward, Up;
        public readonly double FovYRadians, Aspect;
        public readonly int ScreenHeight;
        public PlanetViewer(PlanetVector position, PlanetVector forward, PlanetVector up, double fovYRadians, double aspect, int screenHeight)
        {
            Position = position; Forward = forward.Normalized(); Up = up.Normalized(); FovYRadians = fovYRadians; Aspect = aspect;
            ScreenHeight = screenHeight;
        }
    }

    /// SELECTION (plan section 4.1): screen-space error decides refine vs draw; whole tiles below the horizon (P.C >= R^2 for a
    /// tile's bounding sphere) or outside the view cone are skipped. Counts every node the walk visits (the walk is per-frame work the
    /// load budget does not bound: plan section 4.2).
    public sealed class PlanetTileSelector
    {
        public double Radius { get; }
        public int MaxLevel { get; }
        /// A tile's geometric error as a share of its edge (its grid is 16 quads across: one quad's width).
        public double ErrorFraction { get; set; } = 1.0 / PlanetTileGeometry.Grid;
        /// Refine while a tile's projected error exceeds this many pixels (illustrative; recorded with every measurement).
        public double ThresholdPx { get; set; } = 16.0;
        public int LastVisited { get; private set; }
        public int LastHorizonCulled { get; private set; }
        public int LastViewCulled { get; private set; }

        private readonly Dictionary<ulong, (PlanetVector centre, double radius, double edge)> _bounds =
            new Dictionary<ulong, (PlanetVector, double, double)>();

        public PlanetTileSelector(double radius, int maxLevel)
        {
            Radius = radius;
            MaxLevel = maxLevel;
        }

        /// The finest level whose tiles are about this long (m) on this sphere (equal-angle face-centre width).
        public static int LevelForTileEdge(double radius, double edge) => PlanetCells.LevelForWidth(radius, edge);

        public (PlanetVector centre, double radius, double edge) Bounds(PlanetCellId id)
        {
            if (_bounds.TryGetValue(id.Value, out var b)) return b;
            var centre = PlanetCells.Centre(id) * Radius;
            double rho = 0, edge = 0;
            var corners = PlanetCells.Corners(id);
            for (int k = 0; k < 4; k++)
            {
                rho = Math.Max(rho, (corners[k] * Radius - centre).Length);
                edge = Math.Max(edge, (corners[k] * Radius - corners[(k + 1) % 4] * Radius).Length);
            }
            // rho is the cell's planar reach from its centre (a little extra for the sphere's bulge); the terrain's height is added
            // per use: all of it for the horizon test (conservative), a tile-sized share for the view test and the error distance.
            rho = rho * 1.02;
            b = (centre, rho, edge);
            if (_bounds.Count > 200000) _bounds.Clear();
            _bounds[id.Value] = b;
            return b;
        }

        public void Select(PlanetViewer viewer, List<PlanetCellId> selected)
        {
            selected.Clear();
            int visited = 0, horizon = 0, outside = 0;
            var c = viewer.Position;
            double cn = c.Length, r2 = Radius * Radius;
            double tanHalf = Math.Tan(viewer.FovYRadians / 2);
            double halfDiag = Math.Atan(Math.Sqrt(tanHalf * tanHalf * (1 + viewer.Aspect * viewer.Aspect)));
            var stack = new Stack<PlanetCellId>();
            for (int f = PlanetCube.Faces - 1; f >= 0; f--) stack.Push(PlanetCellId.From(f, 0, 0, 0));
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                visited++;
                var (q, rhoPlanar, edge) = Bounds(id);
                if (q.Dot(c) + (rhoPlanar + PlanetTerrain.MaxHeight) * cn < r2) { horizon++; continue; } // wholly below the horizon
                double rho = rhoPlanar + Math.Min(PlanetTerrain.MaxHeight, 0.5 * edge + 200.0);
                var d = q - c;
                double dist = d.Length;
                if (dist > rho)
                {
                    double ang = Math.Acos(Math.Max(-1.0, Math.Min(1.0, d.Dot(viewer.Forward) / dist)));
                    if (ang - Math.Asin(Math.Min(1.0, rho / dist)) > halfDiag) { outside++; continue; }
                }
                double near = Math.Max(dist - (rhoPlanar + Math.Min(PlanetTerrain.MaxHeight, 0.25 * edge + 50.0)), 0.5);
                double sse = edge * ErrorFraction * viewer.ScreenHeight / (2 * near * tanHalf);
                if (sse > ThresholdPx && id.Level < MaxLevel)
                    for (int k = 3; k >= 0; k--) stack.Push(id.Child(k));
                else
                    selected.Add(id);
            }
            LastVisited = visited;
            LastHorizonCulled = horizon;
            LastViewCulled = outside;
        }

        /// What is DRAWN: each selected tile if it is built, otherwise its deepest built ancestor (the parent fallback); a tile under a
        /// drawn fallback is not drawn too (no overlap). The 6 face tiles are always built (pinned). `wanted` gets every selected tile
        /// and every ancestor of one (what the build queue serves, coarse first).
        public static void Resolve(List<PlanetCellId> selected, Func<PlanetCellId, bool> isBuilt, List<PlanetCellId> drawn,
                                   HashSet<ulong> wanted, out int fallbacks)
        {
            drawn.Clear();
            wanted.Clear();
            fallbacks = 0;
            var fallbackSet = new HashSet<ulong>();
            var direct = new List<PlanetCellId>();
            foreach (var id in selected)
            {
                var a = id;
                while (true)
                {
                    wanted.Add(a.Value);
                    if (a.Level == 0) break;
                    a = a.Parent;
                }
                if (isBuilt(id)) { direct.Add(id); continue; }
                var up = id;
                while (up.Level > 0 && !isBuilt(up)) up = up.Parent;
                if (fallbackSet.Add(up.Value)) fallbacks++;
            }
            foreach (var id in direct)
            {
                bool covered = false;
                var a = id;
                while (a.Level > 0)
                {
                    a = a.Parent;
                    if (fallbackSet.Contains(a.Value)) { covered = true; break; }
                }
                if (!covered) drawn.Add(id);
            }
            // A fallback under another fallback is covered by the coarser one.
            foreach (ulong v in fallbackSet)
            {
                PlanetCellId.TryFromValue(v, out var id);
                bool covered = false;
                var a = id;
                while (a.Level > 0)
                {
                    a = a.Parent;
                    if (fallbackSet.Contains(a.Value)) { covered = true; break; }
                }
                if (!covered) drawn.Add(id);
            }
        }
    }
}
