using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 26 (owner, round 25: "we want the globe itself to be navigable with the same sort of block-based structure and
    /// hex-based structure that we've been using"; round 26: "continue with the build ... a new demo that incorporates my previous
    /// feedback"). The walkable oblate planet of the round-25 concept, ported unchanged in substance from round 25's headless
    /// prototype for the opt-in --oblate-planet demo. Pure C# (no UnityEngine): LedgeRPG.BrickChunks.Tests runs it.
    ///   - Two polar caps carry today's chunk lattice (BrickChunkLayout, BrickHexGrid) laid by WALKING DISTANCE from each pole
    ///     (chart radius = meridian arc, chart angle = longitude; the south cap's angle runs the other way: the handedness fix).
    ///   - The belt (the concept's equatorial strip) is today's lattice again: K rows of N chunks, the column read modulo N.
    ///   - Cap-belt seam links come from a Delaunay triangulation of each seam band in log-polar coordinates.
    ///   - Every cell has one id: (part, i, j), integers only. A walkable cell is (id, floor) as today; the planet has one floor.
    /// Unity axes throughout: X = rho cos(lambda), Y = the polar axis (north up), Z = rho sin(lambda). Seen from above the north
    /// pole the north cap's chart (u, v) lies along (X, Z) exactly as the flat board's cubes do.
    /// The shape is PROVISIONAL: c/a 0.3 with an equatorial radius of 100 cubes (illustrative, from round 25's set; not canon).
    public readonly struct OVec : IEquatable<OVec>
    {
        public readonly double X, Y, Z;
        public OVec(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static OVec operator +(OVec a, OVec b) => new OVec(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static OVec operator -(OVec a, OVec b) => new OVec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static OVec operator -(OVec a) => new OVec(-a.X, -a.Y, -a.Z);
        public static OVec operator *(OVec a, double s) => new OVec(a.X * s, a.Y * s, a.Z * s);
        public static OVec operator *(double s, OVec a) => new OVec(a.X * s, a.Y * s, a.Z * s);
        public double Dot(OVec b) => X * b.X + Y * b.Y + Z * b.Z;
        public OVec Cross(OVec b) => new OVec(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public OVec Normalized() { double l = Length; return l > 0 ? new OVec(X / l, Y / l, Z / l) : this; }
        public static OVec Lerp(OVec a, OVec b, double t) => new OVec(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
        public static double AngleDeg(OVec a, OVec b)
        {
            double la = a.Length, lb = b.Length;
            if (la == 0 || lb == 0) return 0;
            double c = a.Dot(b) / (la * lb);
            if (c > 1) c = 1;
            if (c < -1) c = -1;
            return Math.Acos(c) * 180.0 / Math.PI;
        }
        /// Rotates v about the unit axis k by deg (Rodrigues: the same numbers as Unity's Quaternion.AngleAxis(deg, k) * v).
        public static OVec Rotate(OVec v, OVec k, double deg)
        {
            double r = deg * Math.PI / 180.0, c = Math.Cos(r), s = Math.Sin(r);
            return v * c + k.Cross(v) * s + k * (k.Dot(v) * (1 - c));
        }
        public bool Equals(OVec o) => X == o.X && Y == o.Y && Z == o.Z;
        public override bool Equals(object obj) => obj is OVec o && Equals(o);
        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() * 397) ^ (Z.GetHashCode() * 7919);
        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
    }

    /// Keys made of two indices, (u << 32) | v, would all hash to u ^ v; this comparer mixes all 64 bits first (the SplitMix64
    /// finaliser). Hashing never changes any result, only speed (round 25's fix).
    public sealed class OblateHash : IEqualityComparer<long>
    {
        public static readonly OblateHash Instance = new OblateHash();
        public bool Equals(long a, long b) => a == b;
        public int GetHashCode(long x) => Mix(x);

        public static int Mix(long value)
        {
            ulong z = unchecked((ulong)value);
            z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
            z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
            z ^= z >> 31;
            return unchecked((int)(z ^ (z >> 32)));
        }
    }

    /// An oblate spheroid (X^2 + Z^2)/A^2 + Y^2/C^2 = 1, C <= A. The meridian is parametrised by t in [0, pi] (0 the north pole,
    /// pi/2 the equator): rho(t) = A sin t, y(t) = C cos t. The arc length from the north pole is tabulated at 4096 panels with
    /// 16-point Gauss-Legendre each and refined exactly inside a panel (round 25's Spheroid, Unity axes).
    public sealed class OblateSpheroid
    {
        public double A { get; }
        public double C { get; }
        /// Quarter meridian: arc length from a pole to the equator.
        public double Q { get; }

        private const int Panels = 4096;
        private readonly double[] _arc = new double[Panels + 1];
        private static readonly double[] GlX, GlW;

        static OblateSpheroid()
        {
            const int n = 16;
            GlX = new double[n];
            GlW = new double[n];
            for (int i = 0; i < n; i++)
            {
                double z = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5));
                for (int it = 0; it < 100; it++)
                {
                    double p0 = 1, p1 = z;
                    for (int k = 2; k <= n; k++) { double p2 = ((2 * k - 1) * z * p1 - (k - 1) * p0) / k; p0 = p1; p1 = p2; }
                    double dp = n * (z * p1 - p0) / (z * z - 1);
                    double dz = p1 / dp;
                    z -= dz;
                    if (Math.Abs(dz) < 1e-16) break;
                }
                double q0 = 1, q1 = z;
                for (int k = 2; k <= n; k++) { double q2 = ((2 * k - 1) * z * q1 - (k - 1) * q0) / k; q0 = q1; q1 = q2; }
                double d = n * (z * q1 - q0) / (z * z - 1);
                GlX[i] = z;
                GlW[i] = 2.0 / ((1 - z * z) * d * d);
            }
            Array.Sort(GlX, GlW);
        }

        public OblateSpheroid(double a, double c)
        {
            if (!(c > 0 && c <= a)) throw new ArgumentOutOfRangeException(nameof(c));
            A = a;
            C = c;
            for (int i = 0; i < Panels; i++)
                _arc[i + 1] = _arc[i] + IntegrateSpeed(i * Math.PI / Panels, (i + 1) * Math.PI / Panels);
            Q = _arc[Panels / 2];
        }

        public double Speed(double t) { double ct = Math.Cos(t), st = Math.Sin(t); return Math.Sqrt(A * A * ct * ct + C * C * st * st); }

        private double IntegrateSpeed(double t0, double t1)
        {
            double m = 0.5 * (t0 + t1), h = 0.5 * (t1 - t0), sum = 0;
            for (int k = 0; k < GlX.Length; k++) sum += GlW[k] * Speed(m + h * GlX[k]);
            return sum * h;
        }

        private static int PanelOf(double t)
        {
            int i = (int)Math.Floor(t / Math.PI * Panels);
            return i < 0 ? 0 : i >= Panels ? Panels - 1 : i;
        }

        /// Meridian arc length from the north pole.
        public double ArcAt(double t)
        {
            if (t <= 0) return 0;
            if (t >= Math.PI) return _arc[Panels];
            int i = PanelOf(t);
            return _arc[i] + IntegrateSpeed(i * Math.PI / Panels, t);
        }

        /// The inverse of ArcAt.
        public double TAtArc(double s)
        {
            if (s <= 0) return 0;
            if (s >= _arc[Panels]) return Math.PI;
            int lo = 0, hi = Panels;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (_arc[mid] <= s) lo = mid; else hi = mid; }
            double t0 = lo * Math.PI / Panels, t1 = hi * Math.PI / Panels;
            double t = t0 + (s - _arc[lo]) / (_arc[hi] - _arc[lo]) * (t1 - t0);
            for (int it = 0; it < 8; it++)
            {
                double f = ArcAt(t) - s;
                t -= f / Speed(t);
                if (t < t0) t = t0;
                if (t > t1) t = t1;
            }
            return t;
        }

        public double Rho(double t) => A * Math.Sin(t);
        public double Height(double t) => C * Math.Cos(t);
        public OVec Point(double t, double lambda) => new OVec(Rho(t) * Math.Cos(lambda), Height(t), Rho(t) * Math.Sin(lambda));
        public OVec PointAtArc(double s, double lambda) => Point(TAtArc(s), lambda);

        /// The outward unit normal (the gradient of the implicit form): the surface's own "up". Gameplay down is its reverse.
        public OVec Normal(double t, double lambda)
        {
            double st = Math.Sin(t), ct = Math.Cos(t);
            return new OVec(st * Math.Cos(lambda) / A, ct / C, st * Math.Sin(lambda) / A).Normalized();
        }

        /// (t, lambda) of the surface point radially below a point in the spheroid's scaled space (exact for points on the
        /// surface; for a point just off it, the error is second order in the offset: what a camera focus needs).
        public (double T, double Lambda) ToSurface(OVec p)
        {
            double rho = Math.Sqrt(p.X * p.X + p.Z * p.Z);
            return (Math.Atan2(rho / A, p.Y / C), Math.Atan2(p.Z, p.X));
        }

        public OVec NormalAtPoint(OVec p) { var (t, l) = ToSurface(p); return Normal(t, l); }

        /// Geodetic latitude (the elevation of the surface normal above the equatorial plane), degrees.
        public double GeodeticLatDeg(double t) => Math.Atan2(Math.Cos(t) / C, Math.Sin(t) / A) * 180.0 / Math.PI;

        /// The meridian's radius of curvature at t: A/(c/a) at the poles, (c/a)^2 A at the equator (round 25: the rim).
        public double MeridionalCurvatureRadius(double t)
        {
            double v = Speed(t);
            return v * v * v / (A * C);
        }

        /// The first point where a ray meets the spheroid (t along the ray), or false.
        public bool Raycast(OVec origin, OVec dir, out double along)
        {
            // Scale to the unit sphere: (X/A, Y/C, Z/A).
            double ox = origin.X / A, oy = origin.Y / C, oz = origin.Z / A;
            double dx = dir.X / A, dy = dir.Y / C, dz = dir.Z / A;
            double qa = dx * dx + dy * dy + dz * dz, qb = 2 * (ox * dx + oy * dy + oz * dz), qc = ox * ox + oy * oy + oz * oz - 1;
            along = 0;
            double disc = qb * qb - 4 * qa * qc;
            if (qa <= 0 || disc < 0) return false;
            double sq = Math.Sqrt(disc), t1 = (-qb - sq) / (2 * qa), t2 = (-qb + sq) / (2 * qa);
            if (t1 > 0) { along = t1; return true; }
            if (t2 > 0) { along = t2; return true; }
            return false;
        }
    }

    /// The three parts of the planet. Every cell belongs to exactly one.
    public enum OblateRegion { North = 0, Belt = 1, South = 2 }

    /// The one gameplay identity of a hex column on the planet: (part, i, j), integers only (round 25).
    ///   North / South cap: (i, j) = today's BrickChunk (column, row) in that cap's own copy of today's lattice.
    ///   Belt:              (i, j) = (n, k): column n in [0, N) round the ring, row k in [0, K) from north to south.
    /// Printed N(i,j), E(n,k), S(i,j) as in round 25. Packed: 2 bits part, 31 bits i + 2^30, 31 bits j + 2^30.
    public readonly struct OblateCellId : IEquatable<OblateCellId>, IComparable<OblateCellId>
    {
        public readonly OblateRegion Region;
        public readonly int I, J;
        public OblateCellId(OblateRegion region, int i, int j) { Region = region; I = i; J = j; }
        public ulong Packed => ((ulong)(int)Region << 62) | ((ulong)(uint)(I + (1 << 30)) << 31) | (uint)(J + (1 << 30));
        public bool Equals(OblateCellId o) => Region == o.Region && I == o.I && J == o.J;
        public override bool Equals(object obj) => obj is OblateCellId o && Equals(o);
        public override int GetHashCode() => OblateHash.Mix(((long)(int)Region << 60) ^ ((long)I << 30) ^ (uint)J);
        public int CompareTo(OblateCellId o) =>
            Region != o.Region ? ((int)Region).CompareTo((int)o.Region) : J != o.J ? J.CompareTo(o.J) : I.CompareTo(o.I);
        public override string ToString() =>
            Region == OblateRegion.North ? $"N({I},{J})" : Region == OblateRegion.South ? $"S({I},{J})" : $"E({I},{J})";
        public static bool operator ==(OblateCellId a, OblateCellId b) => a.Equals(b);
        public static bool operator !=(OblateCellId a, OblateCellId b) => !a.Equals(b);
    }

    /// CapLattice / BeltLattice: today's six-neighbour rule. Seam: a cap cell to a belt cell. SeamRim: two cells of the same part
    /// that the seam band's triangulation joins although today's rule does not (across a notch of the cap's jagged edge).
    public enum OblateLinkKind { CapLattice, BeltLattice, Seam, SeamRim }

    /// Bowyer-Watson Delaunay triangulation (round 25's, unchanged): a visibility walk finds the triangle holding each new point,
    /// a breadth-first search the cavity. Points are inserted sorted along X. Deterministic: fixed order, ties broken by index.
    public static class OblateDelaunay
    {
        private struct Tri
        {
            public int A, B, C; // counter-clockwise
            public double Cx, Cy, R2;
            public bool Alive;
        }

        public static List<(int A, int B, int C)> Triangulate(IReadOnlyList<(double X, double Y)> points)
        {
            int n = points.Count;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in points)
            {
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
            }
            double span = Math.Max(maxX - minX, maxY - minY), mx = 0.5 * (minX + maxX), my = 0.5 * (minY + maxY);
            var pts = new List<(double X, double Y)>(points)
            {
                (mx - 40 * span, my - 30 * span),
                (mx + 40 * span, my - 30 * span),
                (mx, my + 40 * span),
            };
            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (a, b) => pts[a].X != pts[b].X ? pts[a].X.CompareTo(pts[b].X)
                                      : pts[a].Y != pts[b].Y ? pts[a].Y.CompareTo(pts[b].Y) : a.CompareTo(b));

            var tris = new List<Tri>();
            var edges = new Dictionary<long, (int T1, int T2)>(OblateHash.Instance);

            double Orient(int a, int b, int c) =>
                (pts[b].X - pts[a].X) * (pts[c].Y - pts[a].Y) - (pts[b].Y - pts[a].Y) * (pts[c].X - pts[a].X);

            long Key(int u, int v) => u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;

            void Register(int u, int v, int t)
            {
                long k = Key(u, v);
                if (edges.TryGetValue(k, out var e))
                {
                    if (e.T2 >= 0) throw new InvalidOperationException("an edge with three triangles");
                    edges[k] = (e.T1, t);
                }
                else edges[k] = (t, -1);
            }

            void Unregister(int u, int v, int t)
            {
                long k = Key(u, v);
                var e = edges[k];
                if (e.T1 == t) e = (e.T2, -1);
                else if (e.T2 == t) e = (e.T1, -1);
                if (e.T1 < 0) edges.Remove(k); else edges[k] = e;
            }

            int Neighbour(int t, int u, int v)
            {
                var e = edges[Key(u, v)];
                return e.T1 == t ? e.T2 : e.T1;
            }

            int Add(int a, int b, int c)
            {
                if (Orient(a, b, c) < 0) { int x = b; b = c; c = x; }
                double ax = pts[a].X, ay = pts[a].Y, bx = pts[b].X, by = pts[b].Y, cx = pts[c].X, cy = pts[c].Y;
                double d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
                double a2 = ax * ax + ay * ay, b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
                double ux = (a2 * (by - cy) + b2 * (cy - ay) + c2 * (ay - by)) / d;
                double uy = (a2 * (cx - bx) + b2 * (ax - cx) + c2 * (bx - ax)) / d;
                int t = tris.Count;
                tris.Add(new Tri { A = a, B = b, C = c, Cx = ux, Cy = uy, R2 = (ax - ux) * (ax - ux) + (ay - uy) * (ay - uy), Alive = true });
                Register(a, b, t); Register(b, c, t); Register(c, a, t);
                return t;
            }

            void Remove(int t)
            {
                var x = tris[t];
                x.Alive = false;
                tris[t] = x;
                Unregister(x.A, x.B, t); Unregister(x.B, x.C, t); Unregister(x.C, x.A, t);
            }

            bool InCircle(int t, int p)
            {
                var x = tris[t];
                double dx = pts[p].X - x.Cx, dy = pts[p].Y - x.Cy;
                return dx * dx + dy * dy < x.R2 * (1 - 1e-12);
            }

            int Locate(int p, int start)
            {
                int t = start;
                for (int step = 0; step < 4 * n + 1000; step++)
                {
                    var x = tris[t];
                    int[] v = { x.A, x.B, x.C };
                    bool moved = false;
                    for (int k = 0; k < 3; k++)
                    {
                        int e = (k + step) % 3;
                        int u = v[e], w = v[(e + 1) % 3];
                        if (Orient(u, w, p) < 0)
                        {
                            int nb = Neighbour(t, u, w);
                            if (nb >= 0) { t = nb; moved = true; break; }
                        }
                    }
                    if (!moved) return t;
                }
                for (int t2 = 0; t2 < tris.Count; t2++) // fallback, never expected
                    if (tris[t2].Alive && InCircle(t2, p)) return t2;
                throw new InvalidOperationException("point location failed");
            }

            int last = Add(n, n + 1, n + 2);
            var bad = new List<int>();
            var badSet = new HashSet<int>();
            var queue = new Queue<int>();
            var boundary = new List<(int, int)>();
            foreach (int p in order)
            {
                int t0 = Locate(p, last);
                bad.Clear(); badSet.Clear(); queue.Clear(); boundary.Clear();
                var seen = new HashSet<int> { t0 };
                queue.Enqueue(t0);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    if (u != t0 && !InCircle(u, p)) continue;
                    bad.Add(u);
                    badSet.Add(u);
                    var x = tris[u];
                    foreach (var (a, b) in new[] { (x.A, x.B), (x.B, x.C), (x.C, x.A) })
                    {
                        int nb = Neighbour(u, a, b);
                        if (nb >= 0 && seen.Add(nb)) queue.Enqueue(nb);
                    }
                }
                foreach (int u in bad)
                {
                    var x = tris[u];
                    foreach (var (a, b) in new[] { (x.A, x.B), (x.B, x.C), (x.C, x.A) })
                    {
                        int nb = Neighbour(u, a, b);
                        if (nb < 0 || !badSet.Contains(nb)) boundary.Add((a, b));
                    }
                }
                foreach (int u in bad) Remove(u);
                foreach (var (a, b) in boundary) last = Add(a, b, p);
            }
            var result = new List<(int, int, int)>();
            foreach (var t in tris)
                if (t.Alive && t.A < n && t.B < n && t.C < n) result.Add((t.A, t.B, t.C));
            return result;
        }
    }

    /// The planet's cells, links, seams, tiles and step costs (round 25's PlanetGrid plus what a playable demo needs: the tiles a
    /// player sees and clicks, each step's path along the surface and its cost).
    ///   TILES: the planet's links close into a triangulated sphere (round 25: every link in exactly two triangles, V - E + F = 2).
    ///   A cell's tile is the polygon through the centroids of its triangles, in order round it (the barycentric dual). Inside each
    ///   part that polygon is exactly today's hexagon (corners (+-1, +-2/3) and (0, +-4/3) round the chunk's centre); on the seams
    ///   it has 5, 7 or 8 corners. Neighbouring tiles share their corners, so the tiles cover the planet with no gap and no
    ///   overlap, and two tiles share an edge exactly when their cells are linked. One tile per chunk: what is drawn is what is
    ///   clicked (Pick casts against these same triangles).
    ///   COST (round 25's rule, PROVISIONAL): a step along today's lattice (inside a cap or the belt) costs what it costs today,
    ///   one nominal step (OpenStepTenths); a seam or rim step costs its length along the surface, in nominal steps of 2 cubes,
    ///   rounded to tenths, at least one step. A route's cost is the sum of its steps: movement comes from the surface path.
    public sealed class OblatePlanetGraph
    {
        public const double H = 2.0;                       // the row pitch, in cubes: one chunk row, as today
        /// PROVISIONAL planet shape (round 26): illustrative values from the round-25 set, labelled wherever they show. Not canon.
        public const double ProvisionalEquatorialRadius = 100.0; // cubes
        public const double ProvisionalCOverA = 0.3;
        public const string ProvisionalLabel = "PROVISIONAL shape: c/a 0.3, equatorial radius 100 cubes (illustrative, not canon)";
        public const int OpenStepTenths = 10;              // today's open-ground step (BrickTerrainCosts): one nominal step
        public const double NominalStepCubes = 2.0;        // a nominal step's length: one chunk pitch
        public const int PathSegments = 32;                // samples per step when a step's surface path is measured or drawn

        public readonly OblateSpheroid Sp;
        public readonly int N, K;
        public readonly double SNorth;   // the belt's north edge: meridian arc from the north pole
        public readonly int CapR3;       // the cap radius in thirds of a cube: a chunk is in the cap when its centre is within it
        public double CapR => CapR3 / 3.0;
        public readonly double Wa;       // a belt cell's width at the equator: 2 pi A / N
        public double NorthR0 { get; private set; }
        public double SouthR0 { get; private set; }

        public readonly List<OblateCellId> Cells = new List<OblateCellId>();
        private readonly Dictionary<OblateCellId, int> _index = new Dictionary<OblateCellId, int>();
        public int[][] Adj { get; private set; }
        public double[] S, T, Lambda;
        public OVec[] P, Nrm;
        /// Each cell's centre in its own part's chart: (u, v) for a cap, (x, y) for the belt (x along the ring at the equator's
        /// scale, y south from the belt's north edge).
        public double[] ChartA, ChartB;
        public readonly List<(OblateCellId Cap, OblateCellId Belt)> NorthSeam = new List<(OblateCellId, OblateCellId)>(), SouthSeam = new List<(OblateCellId, OblateCellId)>();
        public readonly List<(OblateCellId, OblateCellId)> NorthRim = new List<(OblateCellId, OblateCellId)>(), SouthRim = new List<(OblateCellId, OblateCellId)>();
        private readonly HashSet<long> _edges = new HashSet<long>(OblateHash.Instance);
        private readonly Dictionary<long, OblateLinkKind> _kind = new Dictionary<long, OblateLinkKind>(OblateHash.Instance);
        private readonly Dictionary<long, int> _seamCost = new Dictionary<long, int>(OblateHash.Instance);
        private readonly Dictionary<long, double> _length = new Dictionary<long, double>(OblateHash.Instance);

        /// Every triangle of the planet's link graph (a < b < c, sorted), its centroid on the surface, and each cell's tile: its
        /// triangles in order round it (the fan's winding faces outwards).
        public (int A, int B, int C)[] Triangles { get; private set; }
        public OVec[] Corner { get; private set; }
        public int[][] Tile { get; private set; }
        private readonly Dictionary<long, (int T1, int T2)> _linkTriangles = new Dictionary<long, (int, int)>(OblateHash.Instance);
        private Dictionary<long, List<int>> _buckets;
        private const double BucketCubes = 4.0;

        public int Count => Cells.Count;
        public int IndexOf(OblateCellId c) => _index.TryGetValue(c, out int i) ? i : -1;

        public OblatePlanetGraph(double a = ProvisionalEquatorialRadius, double cOverA = ProvisionalCOverA)
        {
            Sp = new OblateSpheroid(a, a * cOverA);
            double sBal = a; // the balanced seam: the cap's stretch s/rho equals the belt's a/rho there (round 25)
            K = Math.Max(4, 2 * (int)Math.Round((Sp.Q - sBal) / H, MidpointRounding.AwayFromZero));
            SNorth = Sp.Q - K * H / 2.0;
            CapR3 = (int)Math.Floor(3.0 * (SNorth - H / 2.0));
            N = (int)Math.Round(2.0 * Math.PI * a / 2.0, MidpointRounding.AwayFromZero);
            Wa = 2.0 * Math.PI * a / N;
            Build();
            BuildTiles();
        }

        // ------------------------------------------------------------------ membership (exact integers)

        /// A chunk's centre's offset from the pole, in thirds of a cube. The pole is the centre of chunk (0, 0): cube (1, 1).
        public static (long Dx3, long Dz3) Offset3(BrickChunk chunk)
        {
            var c = BrickHexGrid.Centre3(chunk);
            return (c.X3 - 3L, c.Z3 - 3L);
        }

        public bool InCap(BrickChunk chunk)
        {
            var (dx, dz) = Offset3(chunk);
            return dx * dx + dz * dz <= (long)CapR3 * CapR3;
        }

        public static int Mod(int a, int m) { int x = a % m; return x < 0 ? x + m : x; }

        // ------------------------------------------------------------------ construction

        private void Build()
        {
            int span = CapR3 / 6 + 4;
            var capChunks = new List<BrickChunk>();
            for (int row = -span; row <= span; row++)
                for (int col = -span - 1; col <= span + 1; col++)
                {
                    var ch = new BrickChunk(col, row);
                    if (InCap(ch)) capChunks.Add(ch);
                }
            foreach (var ch in capChunks)
            {
                Cells.Add(new OblateCellId(OblateRegion.North, ch.Column, ch.Row));
                Cells.Add(new OblateCellId(OblateRegion.South, ch.Column, ch.Row));
            }
            for (int k = 0; k < K; k++)
                for (int n = 0; n < N; n++)
                    Cells.Add(new OblateCellId(OblateRegion.Belt, n, k));
            Cells.Sort();
            for (int i = 0; i < Cells.Count; i++) _index[Cells[i]] = i;

            int count = Cells.Count;
            S = new double[count]; T = new double[count]; Lambda = new double[count];
            P = new OVec[count]; Nrm = new OVec[count];
            ChartA = new double[count]; ChartB = new double[count];
            for (int i = 0; i < count; i++)
            {
                var cell = Cells[i];
                var (s, lam) = CentreArc(cell);
                S[i] = s;
                T[i] = Sp.TAtArc(s);
                Lambda[i] = lam;
                P[i] = Sp.Point(T[i], lam);
                Nrm[i] = Sp.Normal(T[i], lam);
                if (cell.Region == OblateRegion.Belt)
                {
                    ChartA[i] = (cell.I + 0.5 + 0.5 * (cell.J & 1)) * Wa;
                    ChartB[i] = (cell.J + 0.5) * H;
                }
                else
                {
                    var (dx, dz) = Offset3(new BrickChunk(cell.I, cell.J));
                    ChartA[i] = dx / 3.0;
                    ChartB[i] = dz / 3.0;
                }
            }

            // Lattice links inside each cap and inside the belt: today's rule (BrickChunkLayout.Neighbours), verbatim.
            foreach (var cell in Cells)
            {
                if (cell.Region == OblateRegion.Belt)
                {
                    foreach (var nb in BrickChunkLayout.Neighbours(new BrickChunk(cell.I, cell.J)))
                    {
                        if (nb.Row < 0 || nb.Row >= K) continue;
                        AddEdge(cell, new OblateCellId(OblateRegion.Belt, Mod(nb.Column, N), nb.Row), OblateLinkKind.BeltLattice);
                    }
                }
                else
                {
                    foreach (var nb in BrickChunkLayout.Neighbours(new BrickChunk(cell.I, cell.J)))
                        if (InCap(nb)) AddEdge(cell, new OblateCellId(cell.Region, nb.Column, nb.Row), OblateLinkKind.CapLattice);
                }
            }

            BuildSeam(OblateRegion.North);
            BuildSeam(OblateRegion.South);

            var lists = new List<int>[count];
            for (int i = 0; i < count; i++) lists[i] = new List<int>(6);
            var keys = new List<long>(_edges);
            keys.Sort();
            foreach (long e in keys)
            {
                int u = (int)(e >> 32), v = (int)(e & 0xffffffff);
                lists[u].Add(v);
                lists[v].Add(u);
            }
            Adj = new int[count][];
            for (int i = 0; i < count; i++) { lists[i].Sort(); Adj[i] = lists[i].ToArray(); }

            // The seam and rim steps' costs: their length along the surface (stored, so the game never re-measures them).
            foreach (long e in keys)
            {
                var kind = _kind[e];
                if (kind != OblateLinkKind.Seam && kind != OblateLinkKind.SeamRim) continue;
                int u = (int)(e >> 32), v = (int)(e & 0xffffffff);
                double len = SurfaceLength(u, v);
                int tenths = (int)Math.Round(OpenStepTenths * len / NominalStepCubes, MidpointRounding.AwayFromZero);
                _seamCost[e] = Math.Max(OpenStepTenths, tenths);
            }
        }

        /// A cell's centre as (meridian arc from the north pole, longitude).
        public (double S, double Lambda) CentreArc(OblateCellId cell)
        {
            switch (cell.Region)
            {
                case OblateRegion.Belt:
                    double x = (cell.I + 0.5 + 0.5 * (cell.J & 1)) * Wa;
                    return (SNorth + (cell.J + 0.5) * H, x / Sp.A);
                case OblateRegion.North:
                {
                    var (dx, dz) = Offset3(new BrickChunk(cell.I, cell.J));
                    double u = dx / 3.0, v = dz / 3.0;
                    return (Math.Sqrt(u * u + v * v), Math.Atan2(v, u));
                }
                default:
                {
                    var (dx, dz) = Offset3(new BrickChunk(cell.I, cell.J));
                    double u = dx / 3.0, v = dz / 3.0;
                    return (2 * Sp.Q - Math.Sqrt(u * u + v * v), -Math.Atan2(v, u));
                }
            }
        }

        private static long Key(int u, int v) => u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;

        private void AddEdge(OblateCellId a, OblateCellId b, OblateLinkKind kind)
        {
            int u = _index[a], v = _index[b];
            if (u == v) throw new InvalidOperationException("self link " + a);
            long k = Key(u, v);
            if (_edges.Add(k)) _kind[k] = kind;
        }

        public bool IsEdge(int u, int v) => u != v && _edges.Contains(Key(u, v));
        public OblateLinkKind KindOf(int u, int v) => _kind[Key(u, v)];
        public int LinkCount => _edges.Count;

        /// What one step from u to its neighbour v costs, in tenths of a nominal step (the rule above).
        public int CostTenths(int u, int v)
        {
            long k = Key(u, v);
            return _seamCost.TryGetValue(k, out int c) ? c : OpenStepTenths;
        }

        /// The seam band of one cap (round 25): cap cells within 4 rows of the cap's edge and the belt's 3 rows nearest that cap, in
        /// the cap's chart, triangulated in log-polar coordinates. Cap-belt edges from cap cells within 3 rows of the edge become seam
        /// links; same-part edges that today's rule lacks become rim links.
        private void BuildSeam(OblateRegion cap)
        {
            double inner = CapR - 4 * H, checkedFrom = CapR - 3 * H;
            var sites = new List<(OblateCellId Cell, double U, double V)>();
            var capSiteR = new List<double>();
            foreach (var cell in Cells)
            {
                if (cell.Region != cap) continue;
                var (dx, dz) = Offset3(new BrickChunk(cell.I, cell.J));
                double u = dx / 3.0, v = dz / 3.0, r = Math.Sqrt(u * u + v * v);
                if (r < inner) continue;
                sites.Add((cell, u, v));
                capSiteR.Add(r);
            }
            int capCount = sites.Count;
            var rows = cap == OblateRegion.North ? new[] { 0, 1, 2 } : new[] { K - 1, K - 2, K - 3 };
            foreach (int k in rows)
            {
                if (k < 0 || k >= K) continue;
                for (int n = 0; n < N; n++)
                {
                    var cell = new OblateCellId(OblateRegion.Belt, n, k);
                    var (s, lam) = CentreArc(cell);
                    // A tiny deterministic radial nudge (about 1e-8 cube) breaks the exact co-circularity of a whole ring.
                    double nudge = 1e-8 * (((n * 73856093) ^ (k * 19349663)) & 1023) / 1024.0;
                    double r = cap == OblateRegion.North ? s + nudge : 2 * Sp.Q - s + nudge;
                    double th = cap == OblateRegion.North ? lam : -lam;
                    sites.Add((cell, r * Math.Cos(th), r * Math.Sin(th)));
                }
            }
            var pts = new List<(double U, double V)>(sites.Count);
            foreach (var s in sites) pts.Add((s.U, s.V));
            var tris = TriangulateAnnulus(pts, out double r0);
            if (cap == OblateRegion.North) NorthR0 = r0; else SouthR0 = r0;
            int nearRow = cap == OblateRegion.North ? 0 : K - 1, nextRow = cap == OblateRegion.North ? 1 : K - 2;
            bool BeltChecked(OblateCellId c) => c.J == nearRow || c.J == nextRow;
            var delaunayEdges = new HashSet<long>(OblateHash.Instance);
            foreach (var (a, b, c) in tris)
            {
                delaunayEdges.Add(Key(a, b));
                delaunayEdges.Add(Key(b, c));
                delaunayEdges.Add(Key(c, a));
            }
            var sorted = new List<long>(delaunayEdges);
            sorted.Sort();
            var seam = new List<(OblateCellId, OblateCellId)>();
            var rim = new List<(OblateCellId, OblateCellId)>();
            foreach (long e in sorted)
            {
                int p = (int)(e >> 32), q = (int)(e & 0xffffffff);
                var cp = sites[p].Cell; var cq = sites[q].Cell;
                bool pCap = p < capCount, qCap = q < capCount;
                if (pCap != qCap)
                {
                    int ci = pCap ? p : q, si = pCap ? q : p;
                    if (capSiteR[ci] >= checkedFrom) seam.Add((sites[ci].Cell, sites[si].Cell));
                }
                else if (pCap && qCap)
                {
                    if (capSiteR[p] >= checkedFrom && capSiteR[q] >= checkedFrom && !IsEdge(_index[cp], _index[cq]))
                        rim.Add(cp.CompareTo(cq) < 0 ? (cp, cq) : (cq, cp));
                }
                else if (BeltChecked(cp) && BeltChecked(cq) && !IsEdge(_index[cp], _index[cq]))
                    rim.Add(cp.CompareTo(cq) < 0 ? (cp, cq) : (cq, cp));
            }
            seam.Sort((x, y) => x.Item1.CompareTo(y.Item1) != 0 ? x.Item1.CompareTo(y.Item1) : x.Item2.CompareTo(y.Item2));
            rim.Sort((x, y) => x.Item1.CompareTo(y.Item1) != 0 ? x.Item1.CompareTo(y.Item1) : x.Item2.CompareTo(y.Item2));
            var seamList = cap == OblateRegion.North ? NorthSeam : SouthSeam;
            var rimList = cap == OblateRegion.North ? NorthRim : SouthRim;
            foreach (var link in seam) { seamList.Add(link); AddEdge(link.Item1, link.Item2, OblateLinkKind.Seam); }
            foreach (var link in rim) { rimList.Add(link); AddEdge(link.Item1, link.Item2, OblateLinkKind.SeamRim); }
        }

        /// The log-polar plane of a seam band: X = r0 * angle, Y = r0 * ln(radius / r0), in the cap's chart (round 25).
        public static (double X, double Y) LogPolar(double u, double v, double r0) =>
            (r0 * Math.Atan2(v, u), r0 * Math.Log(Math.Sqrt(u * u + v * v) / r0));

        private static List<(int A, int B, int C)> TriangulateAnnulus(List<(double U, double V)> pts, out double r0)
        {
            int n = pts.Count;
            var radius = new double[n];
            var angle = new double[n];
            for (int i = 0; i < n; i++) { radius[i] = Math.Sqrt(pts[i].U * pts[i].U + pts[i].V * pts[i].V); angle[i] = Math.Atan2(pts[i].V, pts[i].U); }
            var sortedR = (double[])radius.Clone();
            Array.Sort(sortedR);
            r0 = sortedR[n / 2];
            double margin = 8 * H / r0;
            var ext = new List<(double X, double Y)>();
            var orig = new List<int>();
            for (int i = 0; i < n; i++) { ext.Add(LogPolar(pts[i].U, pts[i].V, r0)); orig.Add(i); }
            for (int i = 0; i < n; i++)
            {
                double y = r0 * Math.Log(radius[i] / r0);
                if (angle[i] < -Math.PI + margin) { ext.Add((r0 * (angle[i] + 2 * Math.PI), y)); orig.Add(i); }
                if (angle[i] > Math.PI - margin) { ext.Add((r0 * (angle[i] - 2 * Math.PI), y)); orig.Add(i); }
            }
            var raw = OblateDelaunay.Triangulate(ext);
            double lim = r0 * (Math.PI + margin / 2);
            var keep = new SortedSet<(int, int, int)>();
            foreach (var (a, b, c) in raw)
            {
                if (Math.Abs(ext[a].X) > lim || Math.Abs(ext[b].X) > lim || Math.Abs(ext[c].X) > lim) continue;
                var v = new[] { orig[a], orig[b], orig[c] };
                Array.Sort(v);
                if (v[0] == v[1] || v[1] == v[2]) continue;
                keep.Add((v[0], v[1], v[2]));
            }
            return new List<(int A, int B, int C)>(keep);
        }

        // ------------------------------------------------------------------ charts and surface paths

        /// The surface point of a chart point of a part: a cap's (u, v) by walking distance from its pole, the belt's (x, y).
        public OVec FromChart(OblateRegion region, double a, double b)
        {
            switch (region)
            {
                case OblateRegion.Belt:
                    return Sp.PointAtArc(SNorth + b, a / Sp.A);
                case OblateRegion.North:
                    return Sp.PointAtArc(Math.Sqrt(a * a + b * b), Math.Atan2(b, a));
                default:
                    return Sp.PointAtArc(2 * Sp.Q - Math.Sqrt(a * a + b * b), -Math.Atan2(b, a));
            }
        }

        /// A cell's centre in a cap's seam band: that cap's chart, polar (belt cells by their walking distance from that pole).
        private (double U, double V) BandUV(OblateRegion cap, int i)
        {
            var cell = Cells[i];
            if (cell.Region == cap) return (ChartA[i], ChartB[i]);
            double r = cap == OblateRegion.North ? S[i] : 2 * Sp.Q - S[i];
            double th = cap == OblateRegion.North ? Lambda[i] : -Lambda[i];
            return (r * Math.Cos(th), r * Math.Sin(th));
        }

        private OVec FromBand(OblateRegion cap, double x, double y)
        {
            double r0 = cap == OblateRegion.North ? NorthR0 : SouthR0;
            double r = r0 * Math.Exp(y / r0), th = x / r0;
            return FromChart(cap, r * Math.Cos(th), r * Math.Sin(th));
        }

        /// The path along the surface from cell u's centre to its neighbour v's: the straight segment in the part's own chart (a
        /// step inside a cap or the belt, rim steps included), or in the seam band's log-polar plane (a cap-belt step), mapped onto
        /// the surface. segments + 1 points, u's centre first and v's last.
        public OVec[] StepPath(int u, int v, int segments = PathSegments)
        {
            var pts = new OVec[segments + 1];
            var cu = Cells[u]; var cv = Cells[v];
            if (cu.Region == cv.Region)
            {
                double a0 = ChartA[u], b0 = ChartB[u], a1 = ChartA[v], b1 = ChartB[v];
                if (cu.Region == OblateRegion.Belt)
                {
                    double ring = N * Wa;
                    if (a1 - a0 > ring / 2) a1 -= ring;
                    else if (a0 - a1 > ring / 2) a1 += ring;
                }
                for (int i = 0; i <= segments; i++)
                {
                    double f = (double)i / segments;
                    pts[i] = FromChart(cu.Region, a0 + (a1 - a0) * f, b0 + (b1 - b0) * f);
                }
            }
            else
            {
                var cap = cu.Region != OblateRegion.Belt ? cu.Region : cv.Region;
                double r0 = cap == OblateRegion.North ? NorthR0 : SouthR0;
                var (u0, v0) = BandUV(cap, u);
                var (u1, v1) = BandUV(cap, v);
                var (x0, y0) = LogPolar(u0, v0, r0);
                var (x1, y1) = LogPolar(u1, v1, r0);
                double period = 2 * Math.PI * r0;
                if (x1 - x0 > period / 2) x1 -= period;
                else if (x0 - x1 > period / 2) x1 += period;
                for (int i = 0; i <= segments; i++)
                {
                    double f = (double)i / segments;
                    pts[i] = FromBand(cap, x0 + (x1 - x0) * f, y0 + (y1 - y0) * f);
                }
            }
            pts[0] = P[u];
            pts[segments] = P[v];
            return pts;
        }

        /// A step's length along the surface (its StepPath at PathSegments samples), cached. Not the chord.
        public double SurfaceLength(int u, int v)
        {
            long k = Key(u, v);
            if (_length.TryGetValue(k, out double len)) return len;
            var path = StepPath(Math.Min(u, v), Math.Max(u, v));
            len = 0;
            for (int i = 1; i < path.Length; i++) len += (path[i] - path[i - 1]).Length;
            _length[k] = len;
            return len;
        }

        // ------------------------------------------------------------------ tiles (the barycentric dual) and picking

        private void BuildTiles()
        {
            var tris = new List<(int, int, int)>();
            for (int u = 0; u < Count; u++)
            {
                var au = Adj[u];
                foreach (int v in au)
                {
                    if (v <= u) continue;
                    var av = Adj[v];
                    int i = 0, j = 0;
                    while (i < au.Length && j < av.Length)
                    {
                        if (au[i] == av[j]) { if (au[i] > v) tris.Add((u, v, au[i])); i++; j++; }
                        else if (au[i] < av[j]) i++;
                        else j++;
                    }
                }
            }
            Triangles = tris.ToArray();
            Corner = new OVec[Triangles.Length];
            var around = new List<int>[Count];
            for (int i = 0; i < Count; i++) around[i] = new List<int>(6);
            for (int t = 0; t < Triangles.Length; t++)
            {
                var (a, b, c) = Triangles[t];
                Corner[t] = Centroid(a, b, c);
                around[a].Add(t); around[b].Add(t); around[c].Add(t);
                foreach (long k in new[] { Key(a, b), Key(b, c), Key(a, c) })
                    _linkTriangles[k] = _linkTriangles.TryGetValue(k, out var lt) ? (lt.T1, t) : (t, -1);
            }
            Tile = new int[Count][];
            for (int i = 0; i < Count; i++)
            {
                var n = Nrm[i];
                var list = around[i];
                var e1 = (Corner[list[0]] - P[i]);
                e1 = (e1 - n * e1.Dot(n)).Normalized();
                var e2 = n.Cross(e1);
                var angles = new double[list.Count];
                var idx = list.ToArray();
                for (int k = 0; k < idx.Length; k++)
                {
                    var d = Corner[idx[k]] - P[i];
                    angles[k] = Math.Atan2(d.Dot(e2), d.Dot(e1));
                }
                Array.Sort(angles, idx);
                Tile[i] = idx;
            }
            BuildBuckets();
        }

        /// A triangle's corner of the tiles: its centroid in the chart the three cells share (a cap's (u, v), the belt's (x, y)), or
        /// in the seam band's log-polar plane when it joins a cap to the belt; then mapped onto the surface. Computed once per
        /// triangle, so the three tiles that meet there share the point exactly.
        private OVec Centroid(int a, int b, int c)
        {
            var ra = Cells[a].Region; var rb = Cells[b].Region; var rc = Cells[c].Region;
            if (ra == rb && rb == rc)
            {
                double xa = ChartA[a], xb = ChartA[b], xc = ChartA[c];
                if (ra == OblateRegion.Belt)
                {
                    double ring = N * Wa;
                    xb = Unwrap(xb, xa, ring);
                    xc = Unwrap(xc, xa, ring);
                }
                return FromChart(ra, (xa + xb + xc) / 3.0, (ChartB[a] + ChartB[b] + ChartB[c]) / 3.0);
            }
            var cap = ra != OblateRegion.Belt ? ra : rb != OblateRegion.Belt ? rb : rc;
            double r0 = cap == OblateRegion.North ? NorthR0 : SouthR0;
            double period = 2 * Math.PI * r0;
            var (ua, va) = BandUV(cap, a); var (ub, vb) = BandUV(cap, b); var (uc, vc) = BandUV(cap, c);
            var (pa, qa) = LogPolar(ua, va, r0); var (pb, qb) = LogPolar(ub, vb, r0); var (pc, qc) = LogPolar(uc, vc, r0);
            pb = Unwrap(pb, pa, period);
            pc = Unwrap(pc, pa, period);
            return FromBand(cap, (pa + pb + pc) / 3.0, (qa + qb + qc) / 3.0);
        }

        private static double Unwrap(double x, double reference, double period)
        {
            if (x - reference > period / 2) return x - period;
            if (reference - x > period / 2) return x + period;
            return x;
        }

        /// The two triangles on either side of a link: the link's edge between the two tiles runs from one's corner to the other's.
        public (int T1, int T2) TrianglesOf(int u, int v) => _linkTriangles[Key(u, v)];

        private static long BucketKey(int bx, int by, int bz) =>
            ((long)(bx + (1 << 20)) << 42) | ((long)(by + (1 << 20)) << 21) | (long)(bz + (1 << 20));

        private void BuildBuckets()
        {
            _buckets = new Dictionary<long, List<int>>(OblateHash.Instance);
            for (int i = 0; i < Count; i++)
            {
                long k = BucketKey((int)Math.Floor(P[i].X / BucketCubes), (int)Math.Floor(P[i].Y / BucketCubes), (int)Math.Floor(P[i].Z / BucketCubes));
                if (!_buckets.TryGetValue(k, out var list)) _buckets[k] = list = new List<int>();
                list.Add(i);
            }
        }

        /// The cell whose TILE a ray meets first (the same triangles the demo draws), or -1: the ray is first met with the smooth
        /// spheroid, then tested against the tiles of the cells whose centres lie within 6 cubes of that point. hitAlong: the
        /// distance along the (unit) ray to the tile.
        public int Pick(OVec origin, OVec dir, out double hitAlong)
        {
            hitAlong = double.MaxValue;
            dir = dir.Normalized();
            if (!Sp.Raycast(origin, dir, out double along)) return -1;
            var hit = origin + dir * along;
            int bx = (int)Math.Floor(hit.X / BucketCubes), by = (int)Math.Floor(hit.Y / BucketCubes), bz = (int)Math.Floor(hit.Z / BucketCubes);
            int best = -1;
            for (int x = bx - 2; x <= bx + 2; x++)
                for (int y = by - 2; y <= by + 2; y++)
                    for (int z = bz - 2; z <= bz + 2; z++)
                    {
                        if (!_buckets.TryGetValue(BucketKey(x, y, z), out var list)) continue;
                        foreach (int i in list)
                        {
                            if ((P[i] - hit).Length > 6.0) continue;
                            var tile = Tile[i];
                            for (int k = 0; k < tile.Length; k++)
                            {
                                var c0 = Corner[tile[k]];
                                var c1 = Corner[tile[(k + 1) % tile.Length]];
                                if (RayTriangle(origin, dir, P[i], c0, c1, out double t) && t < hitAlong) { hitAlong = t; best = i; }
                            }
                        }
                    }
            return best;
        }

        /// Moller-Trumbore, both faces. A hair of tolerance on the edges (EdgeTolerance) so a ray through a shared corner or edge (the
        /// fan's centre, a tile's edge) still meets one of the triangles that share it instead of slipping between them by rounding.
        public const double EdgeTolerance = 1e-9;

        public static bool RayTriangle(OVec o, OVec d, OVec a, OVec b, OVec c, out double t)
        {
            t = 0;
            var e1 = b - a; var e2 = c - a;
            var p = d.Cross(e2);
            double det = e1.Dot(p);
            if (Math.Abs(det) < 1e-14) return false;
            double inv = 1.0 / det;
            var s = o - a;
            double uu = s.Dot(p) * inv;
            if (uu < -EdgeTolerance || uu > 1 + EdgeTolerance) return false;
            var q = s.Cross(e1);
            double vv = d.Dot(q) * inv;
            if (vv < -EdgeTolerance || uu + vv > 1 + EdgeTolerance) return false;
            t = e2.Dot(q) * inv;
            return t > 0;
        }

        /// Round 26 review: true when the cell's tile is exactly today's hexagon: six triangles, each joining three cells of the cell's
        /// own part by lattice links (so every corner is a chart centroid). Only these tiles get the 2 x 2 cube lines, which are drawn
        /// from the ideal chart hexagon and would otherwise poke into a shifted tile next to a seam.
        public bool TileIsTodaysHexagon(int i)
        {
            var tile = Tile[i];
            if (tile.Length != 6) return false;
            var region = Cells[i].Region;
            foreach (int t in tile)
            {
                var (a, b, c) = Triangles[t];
                if (Cells[a].Region != region || Cells[b].Region != region || Cells[c].Region != region) return false;
                if (!IsLattice(a, b) || !IsLattice(b, c) || !IsLattice(a, c)) return false;
            }
            return true;
        }

        private bool IsLattice(int u, int v)
        {
            var k = KindOf(u, v);
            return k == OblateLinkKind.CapLattice || k == OblateLinkKind.BeltLattice;
        }

        // ------------------------------------------------------------------ audits and identity

        /// Is this cell on a seam (it has a seam or rim link)?
        public bool OnSeam(int i)
        {
            foreach (int v in Adj[i])
            {
                var k = KindOf(i, v);
                if (k == OblateLinkKind.Seam || k == OblateLinkKind.SeamRim) return true;
            }
            return false;
        }

        /// One number for the whole planet: FNV-1a 64 over every cell's packed id, every link (both ends, kind, cost) and every
        /// tile's corner count, in index order. Two builds with the same digest have the same cells, links, costs and tiles.
        public string Digest()
        {
            ulong h = 14695981039346656037UL;
            void Mix(ulong x)
            {
                for (int b = 0; b < 8; b++) { h ^= (x >> (8 * b)) & 0xff; h *= 1099511628211UL; }
            }
            for (int i = 0; i < Count; i++)
            {
                Mix(Cells[i].Packed);
                Mix((ulong)Tile[i].Length);
                foreach (int v in Adj[i])
                {
                    if (v < i) continue;
                    Mix(Cells[v].Packed);
                    Mix((ulong)KindOf(i, v));
                    Mix((ulong)CostTenths(i, v));
                }
            }
            return h.ToString("x16");
        }

        public sealed class AuditResult
        {
            public int Cells, Links, Triangles, NonReciprocal, LinksNotInTwoTriangles, DefectSum, Euler, TilesWithWrongCornerCount;
            public int InteriorCapCellsChecked, InteriorCapCellsDifferent, InteriorBeltCellsChecked, InteriorBeltCellsDifferent, NonSix;
            public override string ToString() =>
                $"cells {Cells}, links {Links}, triangles {Triangles}; reciprocity failures {NonReciprocal}; links not in two triangles " +
                $"{LinksNotInTwoTriangles}; Euler V - E + F = {Euler}; sum of (6 - valence) = {DefectSum}; tiles whose corners differ " +
                $"from their links {TilesWithWrongCornerCount}; interior cap cells checked {InteriorCapCellsChecked}, different " +
                $"{InteriorCapCellsDifferent}; interior belt cells checked {InteriorBeltCellsChecked}, different {InteriorBeltCellsDifferent}; " +
                $"cells without six neighbours {NonSix}";
        }

        /// Round 25's audits, on this build: reciprocity, a closed triangulated sphere, the 12, today's six neighbours inside the
        /// caps, and one tile corner per link round each cell.
        public AuditResult Audit()
        {
            var r = new AuditResult { Cells = Count, Links = LinkCount, Triangles = Triangles.Length };
            for (int u = 0; u < Count; u++)
            {
                r.DefectSum += 6 - Adj[u].Length;
                if (Adj[u].Length != 6) r.NonSix++;
                if (Tile[u].Length != Adj[u].Length) r.TilesWithWrongCornerCount++;
                foreach (int v in Adj[u])
                {
                    if (Array.BinarySearch(Adj[v], u) < 0) r.NonReciprocal++;
                    if (v < u) continue;
                    var (t1, t2) = _linkTriangles.TryGetValue(Key(u, v), out var lt) ? lt : (-1, -1);
                    if (t1 < 0 || t2 < 0) r.LinksNotInTwoTriangles++;
                }
                var cell = Cells[u];
                if (cell.Region == OblateRegion.Belt)
                {
                    // A belt cell off the belt's first and last rows: exactly today's six, the column read modulo N.
                    if (cell.J < 1 || cell.J > K - 2) continue;
                    r.InteriorBeltCellsChecked++;
                    var belt = new List<int>();
                    foreach (var nb in BrickChunkLayout.Neighbours(new BrickChunk(cell.I, cell.J)))
                        belt.Add(_index[new OblateCellId(OblateRegion.Belt, Mod(nb.Column, N), nb.Row)]);
                    belt.Sort();
                    bool beltSame = belt.Count == Adj[u].Length;
                    for (int k = 0; beltSame && k < belt.Count; k++) beltSame = belt[k] == Adj[u][k];
                    if (!beltSame) r.InteriorBeltCellsDifferent++;
                    continue;
                }
                var today = BrickChunkLayout.Neighbours(new BrickChunk(cell.I, cell.J));
                bool all = true;
                foreach (var nb in today) if (!InCap(nb)) all = false;
                if (!all) continue;
                r.InteriorCapCellsChecked++;
                var expected = new List<int>();
                foreach (var nb in today) expected.Add(_index[new OblateCellId(cell.Region, nb.Column, nb.Row)]);
                expected.Sort();
                bool same = expected.Count == Adj[u].Length;
                for (int k = 0; same && k < expected.Count; k++) same = expected[k] == Adj[u][k];
                if (!same) r.InteriorCapCellsDifferent++;
            }
            r.Euler = r.Cells - r.Links + r.Triangles;
            return r;
        }

        /// Which part a cell is in, in words.
        public static string PartName(OblateCellId cell) =>
            cell.Region == OblateRegion.North ? "north cap" : cell.Region == OblateRegion.South ? "south cap" : $"belt row {cell.J}";

        /// The angle between a cell's gameplay down (minus its normal) and the planet's axis (minus Y), degrees.
        public double DownFromAxisDeg(int i) => OVec.AngleDeg(-Nrm[i], new OVec(0, -1, 0));
    }

    /// A planned route: the cells from the unit's cell to the destination, each step's cost, the total.
    public sealed class OblatePlan
    {
        public int From, To;
        public bool Ok;
        public string Reason = "";
        public readonly List<int> Cells = new List<int>();
        public readonly List<int> StepTenths = new List<int>();
        public int CostTenths;
        public int StepCount => Cells.Count > 0 ? Cells.Count - 1 : 0;
    }

    /// The cheapest route along the links (Dijkstra on tenths; ties: fewer steps, then the lower cell index, so it is the same every
    /// time). The cost is the sum of the steps' costs: a route's movement comes from the path walked on the surface.
    public static class OblateRoute
    {
        public static OblatePlan Plan(OblatePlanetGraph g, int from, int to)
        {
            var plan = new OblatePlan { From = from, To = to };
            if (from < 0 || to < 0) { plan.Reason = "no cell there"; return plan; }
            if (from == to) { plan.Ok = true; plan.Cells.Add(from); return plan; }
            int n = g.Count;
            var cost = new int[n];
            var steps = new int[n];
            var prev = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) { cost[i] = int.MaxValue; prev[i] = -1; }
            cost[from] = 0;
            var heap = new List<(int C, int S, int I)>();
            Push(heap, (0, 0, from));
            while (heap.Count > 0)
            {
                var (c, s, u) = Pop(heap);
                if (done[u] || c != cost[u] || s != steps[u]) continue;
                done[u] = true;
                if (u == to) break;
                foreach (int v in g.Adj[u])
                {
                    if (done[v]) continue;
                    int nc = c + g.CostTenths(u, v), ns = s + 1;
                    if (nc < cost[v] || (nc == cost[v] && (ns < steps[v] || (ns == steps[v] && u < prev[v]))))
                    {
                        cost[v] = nc; steps[v] = ns; prev[v] = u;
                        Push(heap, (nc, ns, v));
                    }
                }
            }
            if (!done[to]) { plan.Reason = "unreachable"; return plan; }
            for (int x = to; x >= 0; x = prev[x]) plan.Cells.Add(x);
            plan.Cells.Reverse();
            for (int i = 1; i < plan.Cells.Count; i++)
            {
                int t = g.CostTenths(plan.Cells[i - 1], plan.Cells[i]);
                plan.StepTenths.Add(t);
                plan.CostTenths += t;
            }
            plan.Ok = true;
            return plan;
        }

        private static bool Less((int C, int S, int I) a, (int C, int S, int I) b) =>
            a.C != b.C ? a.C < b.C : a.S != b.S ? a.S < b.S : a.I < b.I;

        private static void Push(List<(int C, int S, int I)> h, (int C, int S, int I) x)
        {
            h.Add(x);
            int i = h.Count - 1;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (!Less(h[i], h[p])) break;
                var t = h[i]; h[i] = h[p]; h[p] = t;
                i = p;
            }
        }

        private static (int C, int S, int I) Pop(List<(int C, int S, int I)> h)
        {
            var top = h[0];
            int last = h.Count - 1;
            h[0] = h[last];
            h.RemoveAt(last);
            int i = 0;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < h.Count && Less(h[l], h[m])) m = l;
                if (r < h.Count && Less(h[r], h[m])) m = r;
                if (m == i) break;
                var t = h[i]; h[i] = h[m]; h[m] = t;
                i = m;
            }
            return top;
        }

        /// Tenths as steps, "8.0" (BrickTerrainCosts' format).
        public static string Format(int tenths) => BrickTerrainCosts.Format(tenths);
    }

    /// Everything the movement economy holds, as one comparable value: the turn, this turn's movement left, the unit's cell, the
    /// totals ever granted and spent, the steps walked, the order still to walk, and the committed plan itself (compared by
    /// reference: round 26 review, a guarded Cancel used to come back with its cells restored but the plan lost). Camera movement
    /// must never change any of it.
    public readonly struct OblateLedger : IEquatable<OblateLedger>
    {
        public readonly int Turn, RemainingTenths, Position, StepsWalked;
        public readonly long GrantedTenths, SpentTenths;
        public readonly int[] Order;
        public readonly OblatePlan Committed;
        public OblateLedger(int turn, int remaining, int position, long granted, long spent, int steps, int[] order, OblatePlan committed)
        {
            Turn = turn; RemainingTenths = remaining; Position = position; GrantedTenths = granted; SpentTenths = spent;
            StepsWalked = steps; Order = order; Committed = committed;
        }
        public bool Equals(OblateLedger o)
        {
            if (Turn != o.Turn || RemainingTenths != o.RemainingTenths || Position != o.Position || GrantedTenths != o.GrantedTenths ||
                SpentTenths != o.SpentTenths || StepsWalked != o.StepsWalked || !ReferenceEquals(Committed, o.Committed)) return false;
            int n = Order?.Length ?? 0, m = o.Order?.Length ?? 0;
            if (n != m) return false;
            for (int i = 0; i < n; i++) if (Order[i] != o.Order[i]) return false;
            return true;
        }
        public override bool Equals(object obj) => obj is OblateLedger o && Equals(o);
        public override int GetHashCode() => Turn ^ (RemainingTenths * 31) ^ (Position * 131) ^ (int)SpentTenths;
        public override string ToString() =>
            $"turn {Turn}, left {RemainingTenths}, cell {Position}, granted {GrantedTenths}, spent {SpentTenths}, steps {StepsWalked}, order {Order?.Length ?? 0} cells, " +
            (Committed == null ? "no committed plan" : $"committed plan to cell {Committed.To} ({Committed.CostTenths})");
    }

    /// One order step's outcome: whether it was accepted, the route, the cells walked this time (the start first), what was spent.
    public sealed class OblateStep
    {
        public bool Accepted;
        public OblatePlan Plan;
        public readonly List<int> Walked = new List<int>();
        public int StepsWalked, SpentTenths;
        public bool Arrived;
        public string Note = "";
    }

    /// The planet's turn economy, the flat demo's rules (BrickWalker) on the planet's cells: a click commits the whole route and
    /// walks this turn's part; the end-turn key starts a new turn (its movement REPLACES what was left: nothing carries over) and
    /// walks the next part; Esc or a right-click drops the rest (nothing refunded or spent). A turn's movement is
    /// AllowanceTenths, PROVISIONAL (today's open-ground turn, 8 steps) and the same at every zoom: nothing about the view reads
    /// or changes it.
    public sealed class OblateWalker
    {
        public const int AllowanceTenths = 80;
        private readonly OblatePlanetGraph _g;
        private readonly List<int> _order = new List<int>();
        public int Position { get; private set; }
        public int Turn { get; private set; } = 1;
        public int RemainingTenths { get; private set; } = AllowanceTenths;
        public long GrantedTenths { get; private set; } = AllowanceTenths;
        public long SpentTenths { get; private set; }
        public int StepsWalked { get; private set; }
        public OblatePlan Committed { get; private set; }
        public bool HasOrder => _order.Count > 0;
        public IReadOnlyList<int> Order => _order;

        public OblateWalker(OblatePlanetGraph g, int start) { _g = g; Position = start; }

        public OblateLedger Ledger => new OblateLedger(Turn, RemainingTenths, Position, GrantedTenths, SpentTenths, StepsWalked, _order.ToArray(), Committed);

        /// A route from where the unit stands (it never changes anything).
        public OblatePlan Preview(int destination) => OblateRoute.Plan(_g, Position, destination);

        /// Commits the route to destination (replacing any order) and walks this turn's part.
        public OblateStep Issue(int destination)
        {
            var plan = OblateRoute.Plan(_g, Position, destination);
            var step = new OblateStep { Plan = plan };
            if (!plan.Ok || plan.StepCount == 0)
            {
                step.Note = !plan.Ok ? plan.Reason : "the unit is already there";
                step.Walked.Add(Position);
                return step;
            }
            _order.Clear();
            for (int i = 1; i < plan.Cells.Count; i++) _order.Add(plan.Cells[i]);
            Committed = plan;
            step.Accepted = true;
            WalkThisTurn(step);
            return step;
        }

        /// The end of turn: a new turn with a fresh AllowanceTenths (the old turn's leftover does not carry over), then the order's
        /// next part.
        public OblateStep AdvanceTurn()
        {
            Turn++;
            RemainingTenths = AllowanceTenths;
            GrantedTenths += AllowanceTenths;
            var step = new OblateStep { Plan = Committed, Accepted = _order.Count > 0 };
            if (_order.Count == 0) { step.Note = "no order"; step.Walked.Add(Position); return step; }
            WalkThisTurn(step);
            return step;
        }

        /// Drops what is left of the order: nothing refunded, nothing spent, the unit stays.
        public bool Cancel()
        {
            if (_order.Count == 0) return false;
            _order.Clear();
            Committed = null;
            return true;
        }

        private void WalkThisTurn(OblateStep step)
        {
            step.Walked.Add(Position);
            while (_order.Count > 0)
            {
                int next = _order[0];
                int c = _g.CostTenths(Position, next);
                if (c > RemainingTenths)
                {
                    step.Note = $"the next step costs {OblateRoute.Format(c)}, {OblateRoute.Format(RemainingTenths)} left";
                    break;
                }
                Position = next;
                RemainingTenths -= c;
                SpentTenths += c;
                StepsWalked++;
                step.SpentTenths += c;
                step.StepsWalked++;
                step.Walked.Add(next);
                _order.RemoveAt(0);
            }
            step.Arrived = _order.Count == 0;
            if (step.Arrived) { step.Note = "arrived"; Committed = null; }
        }

        /// The economy guard's undo: puts a snapshot back (only the guard calls this, after a view action changed the ledger).
        internal void Restore(OblateLedger l)
        {
            Turn = l.Turn; RemainingTenths = l.RemainingTenths; Position = l.Position; GrantedTenths = l.GrantedTenths;
            SpentTenths = l.SpentTenths; StepsWalked = l.StepsWalked;
            _order.Clear();
            if (l.Order != null) _order.AddRange(l.Order);
            Committed = l.Committed;
        }
    }

    /// Round 26 (the owner's requirement, as relayed): "Camera motion is not a game action. Moving, orbiting or zooming the view must
    /// not grant, spend or refund movement, credits or turn resources." Every view action runs through ViewOnly: the ledger is
    /// snapshot before and compared after; a change is counted, reported and undone. The demo routes every camera key, drag and
    /// wheel notch through it; the tests prove it catches a leak.
    public sealed class OblateEconomyGuard
    {
        public int ViewActions { get; private set; }
        public int Violations { get; private set; }
        public string LastViolation { get; private set; } = "";

        public bool ViewOnly(OblateWalker walker, string what, Func<bool> view)
        {
            var before = walker.Ledger;
            bool changed = view();
            ViewActions++;
            var after = walker.Ledger;
            if (!before.Equals(after))
            {
                Violations++;
                LastViolation = $"{what}: {before} -> {after}; undone";
                walker.Restore(before);
            }
            return changed;
        }
    }

    /// The view on the planet (pure C#: the demo copies its pose to the Unity camera). A focus on the surface, a heading along the
    /// ground, a tilt above it and a zoom step: the camera sits behind and above the focus, its "up" the ground's up at the focus
    /// when close (so the local ground looks level and the horizon turns as you travel), the planet's axis when far.
    /// The controls are the flat demo's: the wheel zooms (up in, down out, one step a notch, x1 .. x128), a middle-drag, Q/E and
    /// Page Up/Down turn and tilt round the focus, W/A/S/D pan along the ground at a pace proportional to the distance
    /// (BrickPan.KeyPaceOfDistance), F centres on the unit, R goes back to the start view. Never touches the movement economy.
    public sealed class OblateView
    {
        public const int TopStep = 7;                  // x128
        public const double BaseDistanceCubes = 14.0;  // x1: about 14 hexes across the view
        public const double MinTiltDeg = 10.0, MaxTiltDeg = 89.0;
        private readonly OblateSpheroid _sp;
        public OVec Focus { get; private set; }
        public OVec Heading { get; private set; }
        public double TiltDeg { get; private set; }
        public int Step { get; private set; }

        public OblateView(OblateSpheroid sp) { _sp = sp; }

        public double Distance => BaseDistanceCubes * (1 << Step);
        public OVec FocusNormal => _sp.NormalAtPoint(Focus);
        public string ZoomText => "x" + (1 << Step);

        public void Set(OVec focus, OVec heading, double tiltDeg, int step)
        {
            var (t, l) = _sp.ToSurface(focus);
            Focus = _sp.Point(t, l);
            var n = _sp.Normal(t, l);
            Heading = Tangent(heading, n);
            TiltDeg = Math.Max(MinTiltDeg, Math.Min(MaxTiltDeg, tiltDeg));
            Step = Math.Max(0, Math.Min(TopStep, step));
        }

        private static OVec Tangent(OVec h, OVec n)
        {
            var t = h - n * h.Dot(n);
            if (t.Length < 1e-9)
            {
                t = new OVec(0, 0, 1) - n * n.Z;
                if (t.Length < 1e-9) t = new OVec(1, 0, 0) - n * n.X;
            }
            return t.Normalized();
        }

        public bool Zoom(int delta)
        {
            int s = Math.Max(0, Math.Min(TopStep, Step + delta));
            if (s == Step) return false;
            Step = s;
            return true;
        }

        /// dYaw: degrees round the ground's up (Q/E, a sideways drag); dTilt: degrees towards straight down (Page Up/Down).
        public bool Orbit(double dYawDeg, double dTiltDeg)
        {
            if (dYawDeg == 0 && dTiltDeg == 0) return false;
            var n = FocusNormal;
            if (dYawDeg != 0) Heading = Tangent(OVec.Rotate(Heading, n, dYawDeg), n);
            TiltDeg = Math.Max(MinTiltDeg, Math.Min(MaxTiltDeg, TiltDeg + dTiltDeg));
            return true;
        }

        /// right / forward in -1..1 (D-A, W-S) for `seconds`: the focus slides along the ground; the heading is carried along.
        public bool Pan(double right, double forward, double seconds)
        {
            if ((right == 0 && forward == 0) || seconds <= 0) return false;
            var n = FocusNormal;
            var r = n.Cross(Heading);
            double pace = BrickPan.KeyPaceOfDistance * Distance * seconds;
            return MoveFocus(Focus + (r * right + Heading * forward) * pace);
        }

        /// The focus moved to a point (projected onto the surface); the heading carried along (parallel to where it was).
        public bool MoveFocus(OVec point)
        {
            var (t, l) = _sp.ToSurface(point);
            var f = _sp.Point(t, l);
            if (f.Equals(Focus)) return false;
            var n = _sp.Normal(t, l);
            Focus = f;
            Heading = Tangent(Heading, n);
            return true;
        }

        /// The camera's position, forward and up for this view.
        public void Pose(out OVec position, out OVec forward, out OVec up)
        {
            var n = FocusNormal;
            double tr = TiltDeg * Math.PI / 180.0, d = Distance;
            position = Focus + n * (Math.Sin(tr) * d) - Heading * (Math.Cos(tr) * d);
            forward = (Focus - position).Normalized();
            // Close in, the ground's up at the focus; far out, the planet's axis; blended from x4 to x32.
            double w = Math.Max(0, Math.Min(1, (Step - 2) / 3.0));
            var refUp = OVec.Lerp(n, new OVec(0, 1, 0), w).Normalized();
            var upT = refUp - forward * refUp.Dot(forward);
            if (upT.Length < 1e-6) upT = Heading - forward * Heading.Dot(forward);
            up = upT.Normalized();
        }
    }

    /// The demo's rules: input intents in, the walker and the view out. Game intents (a click on a cell or on the unit, the end-turn
    /// key, Esc / right-click) go to the walker; view intents go to the view through the economy guard. Pure C#: the tests drive it
    /// exactly as the demo does.
    public sealed class OblateController
    {
        public readonly OblatePlanetGraph Graph;
        public readonly OblateWalker Walker;
        public readonly OblateView View;
        public readonly OblateEconomyGuard Guard = new OblateEconomyGuard();
        public readonly int StartCell;
        public readonly OVec StartFocus, StartHeading;
        public const double StartTiltDeg = 55.0;
        public const int StartStep = 1; // x2
        public bool UnitSelected { get; private set; } = true;
        public string LastMove { get; private set; } = "";
        public OblateStep LastStep { get; private set; }
        public int Clicks { get; private set; }
        public int Orders { get; private set; }

        public OblateController(OblatePlanetGraph graph, int startCell, OVec startFocus, OVec startHeading)
        {
            Graph = graph;
            StartCell = startCell;
            StartFocus = startFocus;
            StartHeading = startHeading;
            Walker = new OblateWalker(graph, startCell);
            View = new OblateView(graph.Sp);
            ResetViewPose();
            LastMove = $"Unit selected on {graph.Cells[startCell]}: click a hex to send it there.";
        }

        /// The reproducible start view: the focus on StartFocus (the demo puts it on the north seam, in the middle of the leg's seam
        /// step), looking along StartHeading (the demo: north, towards the unit), StartTiltDeg above the ground, StartStep. R brings
        /// it back.
        private bool ResetViewPose()
        {
            var before = (View.Focus, View.Heading, View.TiltDeg, View.Step);
            View.Set(StartFocus, StartHeading, StartTiltDeg, StartStep);
            return !before.Equals((View.Focus, View.Heading, View.TiltDeg, View.Step));
        }

        // ---- game intents

        /// A left click. cell: the tile under the pointer (-1: none); onUnit: the pointer is on the unit.
        public OblateStep Click(int cell, bool onUnit)
        {
            Clicks++;
            LastStep = null;
            // As in the flat demo (OnUnit): a click on the unit, or on the hex it stands on, selects or deselects it.
            if (onUnit || (cell >= 0 && cell == Walker.Position))
            {
                UnitSelected = !UnitSelected;
                LastMove = UnitSelected ? $"Unit selected on {Graph.Cells[Walker.Position]}: click a hex to send it there."
                                        : "Unit deselected: clicks only point. Click it again to select it.";
                return null;
            }
            if (cell < 0) { LastMove = "No hex there: no order."; return null; }
            if (!UnitSelected) { LastMove = "No order: the unit is not selected (click it to select it)."; return null; }
            int turns = TurnsFor(Walker.Preview(cell)); // from this turn's movement BEFORE the walk spends it
            var step = Walker.Issue(cell);
            LastStep = step;
            var plan = step.Plan;
            if (!step.Accepted) { LastMove = $"No order to {Graph.Cells[cell]}: {step.Note}."; return step; }
            Orders++;
            LastMove = $"Order to {Graph.Cells[cell]}: {plan.StepCount} step{(plan.StepCount == 1 ? "" : "s")}, {OblateRoute.Format(plan.CostTenths)} in all, " +
                       $"{turns} turn{(turns == 1 ? "" : "s")}. This turn: walked {step.StepsWalked} for {OblateRoute.Format(step.SpentTenths)}" +
                       (step.Arrived ? ", arrived." : $"; {step.Note}. Enter ends the turn and walks on.");
            return step;
        }

        /// The end-turn key (Enter): a new turn, then the order's next part.
        public OblateStep EndTurn()
        {
            int before = Walker.Turn;
            var step = Walker.AdvanceTurn();
            LastStep = step;
            string turn = $"Turn {Walker.Turn} ({OblateRoute.Format(OblateWalker.AllowanceTenths)} movement).";
            LastMove = !step.Accepted ? $"{turn} No order: the unit stays on {Graph.Cells[Walker.Position]}."
                     : $"{turn} Walked {step.StepsWalked} step{(step.StepsWalked == 1 ? "" : "s")} for {OblateRoute.Format(step.SpentTenths)}, " +
                       (step.Arrived ? $"arrived on {Graph.Cells[Walker.Position]}." : $"stopped on {Graph.Cells[Walker.Position]} ({step.Note}).");
            return step;
        }

        /// Esc or a right-click: drop the rest of the order.
        public bool Cancel(string how)
        {
            bool had = Walker.Cancel();
            LastStep = null;
            LastMove = had ? $"{how}: order dropped. Nothing refunded or spent; the unit stays on {Graph.Cells[Walker.Position]}."
                           : $"{how}: no order to drop.";
            return had;
        }

        /// How many turns a plan takes from now (this turn's movement first, then whole turns).
        public int TurnsFor(OblatePlan plan)
        {
            if (plan == null || !plan.Ok || plan.StepCount == 0) return 0;
            int turns = 1, left = Walker.RemainingTenths;
            foreach (int c in plan.StepTenths)
            {
                if (c > left) { turns++; left = OblateWalker.AllowanceTenths; }
                left -= c;
            }
            return turns;
        }

        // ---- view intents: every one through the economy guard

        public bool ViewZoom(int delta) => Guard.ViewOnly(Walker, "zoom", () => View.Zoom(delta));
        public bool ViewOrbit(double dYaw, double dTilt) => Guard.ViewOnly(Walker, "turn/tilt", () => View.Orbit(dYaw, dTilt));
        public bool ViewPan(double right, double forward, double seconds) => Guard.ViewOnly(Walker, "pan", () => View.Pan(right, forward, seconds));
        public bool ViewReset() => Guard.ViewOnly(Walker, "reset view", ResetViewPose);
        public bool ViewFocus(OVec point) => Guard.ViewOnly(Walker, "focus on unit", () => View.MoveFocus(point));
        /// For the tests and the self-test's guard probe only: an arbitrary action run as if it were a view action.
        public bool ViewActionForProbe(string what, Func<bool> action) => Guard.ViewOnly(Walker, what, action);
    }
}
