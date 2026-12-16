using System;
using System.Collections.Generic;

namespace Magi.LedgeRPG
{
    /// Round 24, Stage 0 of the round-23 plan (design/round23-planet-scale/plan.md section 3 and section 5): the PLANET ADDRESS CORE.
    /// Pure C# (no UnityEngine), so LedgeRPG.BrickChunks.Tests compiles this very file and checks it with the Editor closed; the
    /// Unity player compiles the same file into Magi.LedgeRPG. Offline arithmetic only: nothing here draws, moves or plays.
    ///
    /// What it pins (plan section 3, unchanged in substance):
    ///   - RENDER TILES are neutral nested tiles of a cube-sphere quadtree with the EQUAL-ANGLE face mapping: face (6), level L
    ///     (0..30), column i and row j (0..2^L - 1). They say nothing about gameplay topology (plan section 8 stays open).
    ///   - THE ID is an UNSIGNED 64-bit integer: 3 face bits, then 2L position bits (i and j Morton-interleaved), then one marker
    ///     bit (the lowest set bit marks the level). At L = 30 that is exactly 64 bits and the top bit is a face bit, so the id is
    ///     held as ulong, never as a signed long. An explicit 5-bit level field would need 68 bits at L = 30.
    ///   - OWNERSHIP of points on shared edges and corners is deterministic: a direction belongs to the face of its largest
    ///     |component|; a tie goes to the lower axis (X before Y before Z); within a face a point on a grid line goes to the
    ///     higher cell, and a face's far edge (param +1) stays in its last cell. Parameter endpoints are exact (tan(pi/4) is
    ///     taken as 1 exactly), so an edge or corner point computed from any adjoining face is the same vector and gets the same
    ///     address.
    ///   - NEIGHBOURS are exact integer arithmetic on the cube's surface (no floating point): a cell centre is the integer point
    ///     N n + U a + V b (scaled by 2^L, U and V odd); a step across a face edge folds over the edge. So neighbours are
    ///     reciprocal by construction and the 8 cube corners are where 3 cells meet instead of 4 (Euler's 12-defect).
    ///   - PRECISION: authoritative state is integer (ids, today's WalkCell); absolute positions are float64 and only for
    ///     conversion; Unity sees camera-relative float32 through a PlanetFrame (render origin + tangent frame), which a rebase
    ///     moves. PlanetPatch maps today's board, unchanged, onto a flat tangent patch anchored on the sphere (the plan's default
    ///     "local play area"; it does not decide section 8).
    public readonly struct PlanetVector : IEquatable<PlanetVector>
    {
        public readonly double X, Y, Z;
        public PlanetVector(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static PlanetVector operator +(PlanetVector a, PlanetVector b) => new PlanetVector(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static PlanetVector operator -(PlanetVector a, PlanetVector b) => new PlanetVector(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static PlanetVector operator -(PlanetVector a) => new PlanetVector(-a.X, -a.Y, -a.Z);
        public static PlanetVector operator *(PlanetVector a, double s) => new PlanetVector(a.X * s, a.Y * s, a.Z * s);
        public static PlanetVector operator *(double s, PlanetVector a) => new PlanetVector(a.X * s, a.Y * s, a.Z * s);
        public double Dot(PlanetVector b) => X * b.X + Y * b.Y + Z * b.Z;
        public PlanetVector Cross(PlanetVector b) => new PlanetVector(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public PlanetVector Normalized()
        {
            double l = Length;
            return l > 0 ? new PlanetVector(X / l, Y / l, Z / l) : this;
        }
        public double this[int axis] => axis == 0 ? X : axis == 1 ? Y : Z;
        public bool Equals(PlanetVector o) => X.Equals(o.X) && Y.Equals(o.Y) && Z.Equals(o.Z);
        public override bool Equals(object obj) => obj is PlanetVector o && Equals(o);
        public override int GetHashCode() => X.GetHashCode() * 397 ^ Y.GetHashCode() * 17 ^ Z.GetHashCode();
        public override string ToString() => FormattableString.Invariant($"({X:R}, {Y:R}, {Z:R})");
        public static readonly PlanetVector Zero = new PlanetVector(0, 0, 0);
    }

    /// The cube's six faces. Face f has an outward normal n and two in-face axes a (the i direction) and b (the j direction),
    /// right-handed: a x b = n. Integer unit vectors, so the neighbour folding is exact.
    public static class PlanetCube
    {
        public const int Faces = 6;
        /// The face index of a signed axis: +X 0, +Y 1, +Z 2, -X 3, -Y 4, -Z 5.
        public static int FaceOf(int axis, bool positive) => positive ? axis : axis + 3;
        public static int AxisOf(int face) => face % 3;
        public static bool Positive(int face) => face < 3;

        private static readonly (int x, int y, int z)[] N =
            { (1, 0, 0), (0, 1, 0), (0, 0, 1), (-1, 0, 0), (0, -1, 0), (0, 0, -1) };
        private static readonly (int x, int y, int z)[] A =
            { (0, 1, 0), (0, 0, 1), (1, 0, 0), (0, 0, 1), (1, 0, 0), (0, 1, 0) };
        private static readonly (int x, int y, int z)[] B =
            { (0, 0, 1), (1, 0, 0), (0, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 0) };

        public static (int x, int y, int z) Normal(int face) => N[face];
        public static (int x, int y, int z) AxisA(int face) => A[face];
        public static (int x, int y, int z) AxisB(int face) => B[face];
        public static PlanetVector NormalV(int face) => V(N[face]);
        public static PlanetVector AxisAV(int face) => V(A[face]);
        public static PlanetVector AxisBV(int face) => V(B[face]);
        private static PlanetVector V((int x, int y, int z) v) => new PlanetVector(v.x, v.y, v.z);
    }

    /// The EQUAL-ANGLE face mapping (plan section 3): a face parameter s in [-1, 1] is uniform in angle; the cube-face tangent
    /// coordinate is u = tan(pi/4 s). Endpoints are exact (s = +-1 gives u = +-1, s = 0 gives 0), so edge and corner points
    /// computed from any adjoining face are bit-identical vectors.
    public static class PlanetMapping
    {
        public static double ParamToTangent(double s)
        {
            if (s == 1.0) return 1.0;
            if (s == -1.0) return -1.0;
            if (s == 0.0) return 0.0;
            return Math.Tan(Math.PI / 4.0 * s);
        }

        public static double TangentToParam(double u)
        {
            if (u == 1.0) return 1.0;
            if (u == -1.0) return -1.0;
            if (u == 0.0) return 0.0;
            return Math.Atan(u) * (4.0 / Math.PI);
        }

        /// The unit direction of face parameters (s, t) on a face (the equal-angle mapping).
        public static PlanetVector Direction(int face, double s, double t)
        {
            double u = ParamToTangent(s), v = ParamToTangent(t);
            var n = PlanetCube.NormalV(face);
            var a = PlanetCube.AxisAV(face);
            var b = PlanetCube.AxisBV(face);
            return (n + a * u + b * v).Normalized();
        }

        /// The owning face of a direction: the axis of the largest |component|, ties to the lower axis (X, then Y, then Z), the
        /// sign of that component deciding + or -. Deterministic for every nonzero vector, edges and corners included.
        public static int OwningFace(PlanetVector d)
        {
            double ax = Math.Abs(d.X), ay = Math.Abs(d.Y), az = Math.Abs(d.Z);
            int axis;
            if (ax >= ay && ax >= az) axis = 0;
            else if (ay >= az) axis = 1;
            else axis = 2;
            return PlanetCube.FaceOf(axis, d[axis] >= 0);
        }

        /// The owning face and the equal-angle parameters (s, t) of a direction (any length > 0).
        public static (int face, double s, double t) FaceParams(PlanetVector d)
        {
            int face = OwningFace(d);
            double dn = d.Dot(PlanetCube.NormalV(face));
            double u = d.Dot(PlanetCube.AxisAV(face)) / dn;
            double v = d.Dot(PlanetCube.AxisBV(face)) / dn;
            // On the owning face |u|, |v| <= 1 exactly when the largest component is the normal's (ties make them exactly 1).
            return (face, TangentToParam(Math.Max(-1.0, Math.Min(1.0, u))), TangentToParam(Math.Max(-1.0, Math.Min(1.0, v))));
        }
    }

    /// A render tile's id: an UNSIGNED 64-bit integer (plan section 3, pinned in round 24). Layout, most significant first:
    /// 3 face bits, 2L Morton bits (i in the higher bit of each pair, j in the lower), one marker bit, then zeros. The marker
    /// (the lowest set bit) gives the level: L = (60 - trailing zeros) / 2. Exactly 64 bits at L = 30. Ids of all descendants of a
    /// tile lie in [RangeMin, RangeMax] of that tile (Morton order).
    public readonly struct PlanetCellId : IEquatable<PlanetCellId>, IComparable<PlanetCellId>
    {
        public const int MaxLevel = 30;
        public const int FaceBits = 3;
        /// Bits the id spends at a level with its 1-bit marker: 3 + 2L + 1 (64 at L = 30).
        public static int BitsWithMarker(int level) => FaceBits + 2 * level + 1;
        /// Bits an explicit 5-bit level field would need instead: 3 + 2L + 5 (68 at L = 30: it does not fit 64).
        public static int BitsWithLevelField(int level) => FaceBits + 2 * level + 5;

        public readonly ulong Value;
        private PlanetCellId(ulong value) { Value = value; }

        public static PlanetCellId From(int face, int level, long i, long j)
        {
            if (face < 0 || face >= PlanetCube.Faces) throw new ArgumentOutOfRangeException(nameof(face));
            if (level < 0 || level > MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
            long n = 1L << level;
            if (i < 0 || i >= n) throw new ArgumentOutOfRangeException(nameof(i));
            if (j < 0 || j >= n) throw new ArgumentOutOfRangeException(nameof(j));
            ulong morton = (Spread((ulong)i) << 1) | Spread((ulong)j);
            ulong value = ((ulong)face << 61) | (level > 0 ? morton << (61 - 2 * level) : 0UL) | (1UL << (60 - 2 * level));
            return new PlanetCellId(value);
        }

        /// A raw value as an id, or false when it is not one (no marker, an odd marker position, or a face above 5).
        public static bool TryFromValue(ulong value, out PlanetCellId id)
        {
            id = default;
            if (value == 0) return false;
            int tz = TrailingZeros(value);
            if (tz > 60 || (tz & 1) != 0) return false;
            if ((value >> 61) > 5) return false;
            id = new PlanetCellId(value);
            return true;
        }

        public int Face => (int)(Value >> 61);
        public int Level => (60 - TrailingZeros(Value)) / 2;
        public long I => (long)Compact(MortonBits >> 1);
        public long J => (long)Compact(MortonBits);
        private ulong MortonBits
        {
            get
            {
                int level = Level;
                if (level == 0) return 0UL;
                ulong mask = level == 30 ? (1UL << 60) - 1 : (1UL << (2 * level)) - 1;
                return (Value >> (61 - 2 * level)) & mask;
            }
        }

        public ulong LowestBit => Value & (~Value + 1);
        public ulong RangeMin => Value - (LowestBit - 1);
        public ulong RangeMax => Value + (LowestBit - 1);
        public bool Contains(PlanetCellId other) => other.Value >= RangeMin && other.Value <= RangeMax;

        public PlanetCellId Parent
        {
            get
            {
                int level = Level;
                if (level == 0) throw new InvalidOperationException("a face tile has no parent");
                return From(Face, level - 1, I >> 1, J >> 1);
            }
        }

        /// Child c (0..3): i bit (c >> 1), j bit (c & 1).
        public PlanetCellId Child(int c)
        {
            int level = Level;
            if (level >= MaxLevel) throw new InvalidOperationException("level 30 tiles have no children");
            return From(Face, level + 1, 2 * I + (c >> 1), 2 * J + (c & 1));
        }

        public bool Equals(PlanetCellId o) => Value == o.Value;
        public override bool Equals(object obj) => obj is PlanetCellId o && Equals(o);
        public override int GetHashCode() => Value.GetHashCode();
        public int CompareTo(PlanetCellId o) => Value.CompareTo(o.Value);
        public static bool operator ==(PlanetCellId a, PlanetCellId b) => a.Value == b.Value;
        public static bool operator !=(PlanetCellId a, PlanetCellId b) => a.Value != b.Value;
        public override string ToString() => $"F{Face} L{Level} ({I},{J}) 0x{Value:X16}";

        private static ulong Spread(ulong x)
        {
            x &= 0xFFFFFFFFUL;
            x = (x | (x << 16)) & 0x0000FFFF0000FFFFUL;
            x = (x | (x << 8)) & 0x00FF00FF00FF00FFUL;
            x = (x | (x << 4)) & 0x0F0F0F0F0F0F0F0FUL;
            x = (x | (x << 2)) & 0x3333333333333333UL;
            x = (x | (x << 1)) & 0x5555555555555555UL;
            return x;
        }

        private static ulong Compact(ulong x)
        {
            x &= 0x5555555555555555UL;
            x = (x | (x >> 1)) & 0x3333333333333333UL;
            x = (x | (x >> 2)) & 0x0F0F0F0F0F0F0F0FUL;
            x = (x | (x >> 4)) & 0x00FF00FF00FF00FFUL;
            x = (x | (x >> 8)) & 0x0000FFFF0000FFFFUL;
            x = (x | (x >> 16)) & 0x00000000FFFFFFFFUL;
            return x;
        }

        /// Trailing zero bits (64 for zero). Written out: .NET Standard 2.1 (Unity) has no BitOperations.
        public static int TrailingZeros(ulong v)
        {
            if (v == 0) return 64;
            int n = 0;
            if ((v & 0xFFFFFFFFUL) == 0) { n += 32; v >>= 32; }
            if ((v & 0xFFFFUL) == 0) { n += 16; v >>= 16; }
            if ((v & 0xFFUL) == 0) { n += 8; v >>= 8; }
            if ((v & 0xFUL) == 0) { n += 4; v >>= 4; }
            if ((v & 0x3UL) == 0) { n += 2; v >>= 2; }
            if ((v & 0x1UL) == 0) n += 1;
            return n;
        }
    }

    /// Cells (render tiles) on the sphere: addressing, centres, corners, exact neighbours and edge distances.
    public static class PlanetCells
    {
        /// The four in-face step directions: 0 = +i, 1 = -i, 2 = +j, 3 = -j.
        public const int Directions = 4;

        /// The cell holding a direction at a level (deterministic ownership, see the class doc of BrickPlanet's header).
        public static PlanetCellId CellAt(PlanetVector direction, int level)
        {
            var (face, s, t) = PlanetMapping.FaceParams(direction);
            return CellOfParams(face, s, t, level);
        }

        public static PlanetCellId CellOfParams(int face, double s, double t, int level)
        {
            long n = 1L << level;
            return PlanetCellId.From(face, level, Index(s, n), Index(t, n));
        }

        private static long Index(double s, long n)
        {
            long k = (long)Math.Floor((s + 1.0) * 0.5 * n);
            return k < 0 ? 0 : k >= n ? n - 1 : k;
        }

        /// The cell's parameter bounds on its face: s from S0 to S1, t from T0 to T1.
        public static (double s0, double s1, double t0, double t1) Bounds(PlanetCellId id)
        {
            double n = 1L << id.Level;
            return (-1.0 + 2.0 * id.I / n, -1.0 + 2.0 * (id.I + 1) / n, -1.0 + 2.0 * id.J / n, -1.0 + 2.0 * (id.J + 1) / n);
        }

        /// The unit direction of the cell's centre (the middle of its parameter square).
        public static PlanetVector Centre(PlanetCellId id)
        {
            var (s0, s1, t0, t1) = Bounds(id);
            return PlanetMapping.Direction(id.Face, 0.5 * (s0 + s1), 0.5 * (t0 + t1));
        }

        /// The four corner directions: (s0,t0), (s1,t0), (s1,t1), (s0,t1).
        public static PlanetVector[] Corners(PlanetCellId id)
        {
            var (s0, s1, t0, t1) = Bounds(id);
            int f = id.Face;
            return new[]
            {
                PlanetMapping.Direction(f, s0, t0), PlanetMapping.Direction(f, s1, t0),
                PlanetMapping.Direction(f, s1, t1), PlanetMapping.Direction(f, s0, t1),
            };
        }

        /// The cell centre as an exact integer point on the cube's surface, scaled by 2^L: N n + U a + V b with U = 2i + 1 - N,
        /// V = 2j + 1 - N (odd for L >= 1). Its largest |component| is N, on the face's normal axis.
        public static (long x, long y, long z) SurfacePoint(PlanetCellId id)
        {
            long n = 1L << id.Level;
            long u = 2 * id.I + 1 - n, v = 2 * id.J + 1 - n;
            var nn = PlanetCube.Normal(id.Face);
            var a = PlanetCube.AxisA(id.Face);
            var b = PlanetCube.AxisB(id.Face);
            return (n * nn.x + u * a.x + v * b.x, n * nn.y + u * a.y + v * b.y, n * nn.z + u * a.z + v * b.z);
        }

        /// The cell whose centre is the integer surface point p at a level (the inverse of SurfacePoint).
        public static PlanetCellId FromSurfacePoint((long x, long y, long z) p, int level)
        {
            long n = 1L << level;
            int axis;
            if (Math.Abs(p.x) == n) axis = 0;
            else if (Math.Abs(p.y) == n) axis = 1;
            else if (Math.Abs(p.z) == n) axis = 2;
            else throw new ArgumentException("not a cell centre at this level: no component equals 2^L");
            long along = axis == 0 ? p.x : axis == 1 ? p.y : p.z;
            int face = PlanetCube.FaceOf(axis, along > 0);
            var a = PlanetCube.AxisA(face);
            var b = PlanetCube.AxisB(face);
            long u = p.x * a.x + p.y * a.y + p.z * a.z;
            long v = p.x * b.x + p.y * b.y + p.z * b.z;
            return PlanetCellId.From(face, level, (u + n - 1) / 2, (v + n - 1) / 2);
        }

        /// The edge neighbour in direction dir (0 +i, 1 -i, 2 +j, 3 -j), exact integer arithmetic. Inside a face: the next cell.
        /// Across a face edge: the surface point folds over the edge (one half-cell up to the edge, one half-cell down the next
        /// face), which lands on the adjacent face's first row or column. Reciprocal by construction.
        public static PlanetCellId Neighbour(PlanetCellId id, int dir)
        {
            int level = id.Level;
            long n = 1L << level;
            var p = SurfacePoint(id);
            var e = dir == 0 ? PlanetCube.AxisA(id.Face) : dir == 1 ? Neg(PlanetCube.AxisA(id.Face))
                  : dir == 2 ? PlanetCube.AxisB(id.Face) : Neg(PlanetCube.AxisB(id.Face));
            long c = p.x * e.x + p.y * e.y + p.z * e.z; // the coordinate along the step
            if (c + 2 <= n - 1)
                return FromSurfacePoint((p.x + 2 * e.x, p.y + 2 * e.y, p.z + 2 * e.z), level);
            var nn = PlanetCube.Normal(id.Face);
            return FromSurfacePoint((p.x + e.x - nn.x, p.y + e.y - nn.y, p.z + e.z - nn.z), level);
        }

        public static PlanetCellId[] Neighbours(PlanetCellId id) =>
            new[] { Neighbour(id, 0), Neighbour(id, 1), Neighbour(id, 2), Neighbour(id, 3) };

        private static (int x, int y, int z) Neg((int x, int y, int z) v) => (-v.x, -v.y, -v.z);

        /// The cell's four corners as exact integer surface points scaled by 2^L (even coordinates; a cube corner has every
        /// |component| = 2^L). Two cells share a vertex exactly when they share one of these points.
        public static (long x, long y, long z)[] SurfaceCorners(PlanetCellId id)
        {
            long n = 1L << id.Level;
            long u0 = 2 * id.I - n, u1 = u0 + 2, v0 = 2 * id.J - n, v1 = v0 + 2;
            var nn = PlanetCube.Normal(id.Face);
            var a = PlanetCube.AxisA(id.Face);
            var b = PlanetCube.AxisB(id.Face);
            (long, long, long) P(long u, long v) =>
                (n * nn.x + u * a.x + v * b.x, n * nn.y + u * a.y + v * b.y, n * nn.z + u * a.z + v * b.z);
            return new[] { P(u0, v0), P(u0 + 2, v0), P(u1, v1), P(u0, v1) };
        }

        /// The distance from a point (any radius; same units) to the nearest of the cell's four boundary planes. Each boundary of
        /// an equal-angle cell is a great circle (a plane through the centre), so this is the point's distance from the cell's
        /// outline, measured at the point's radius (for small distances, the arc distance along the surface).
        public static double EdgeDistance(PlanetVector p, PlanetCellId id)
        {
            var (s0, s1, t0, t1) = Bounds(id);
            var n = PlanetCube.NormalV(id.Face);
            var a = PlanetCube.AxisAV(id.Face);
            var b = PlanetCube.AxisBV(id.Face);
            double pn = p.Dot(n), pa = p.Dot(a), pb = p.Dot(b);
            double best = double.MaxValue;
            foreach (double s in new[] { s0, s1 })
            {
                double u = PlanetMapping.ParamToTangent(s);
                best = Math.Min(best, Math.Abs(pa - u * pn) / Math.Sqrt(1 + u * u));
            }
            foreach (double t in new[] { t0, t1 })
            {
                double v = PlanetMapping.ParamToTangent(t);
                best = Math.Min(best, Math.Abs(pb - v * pn) / Math.Sqrt(1 + v * v));
            }
            return best;
        }

        /// The finest level whose cells are no wider than a length on a sphere (equal-angle face-centre width: (pi/2) R / 2^L).
        public static int LevelForWidth(double radius, double width)
        {
            for (int level = 0; level <= PlanetCellId.MaxLevel; level++)
                if (Math.PI / 2 * radius / (1L << level) <= width) return level;
            return PlanetCellId.MaxLevel;
        }
    }

    /// A camera-relative render frame (plan section 2.2): a render origin O (float64, planet-centred) and an orthonormal tangent
    /// frame at O (East, Up, North). Unity sees only (float)(frame^T (P - O)); a REBASE moves O (and its frame) when the camera
    /// has drifted. Positions convert back in float64. PlanetCentred is the negative control: the origin at the planet's centre,
    /// the axes the planet's own, i.e. planet-centred float32.
    public sealed class PlanetFrame
    {
        public PlanetVector Origin { get; }
        public PlanetVector East { get; }
        public PlanetVector Up { get; }
        public PlanetVector North { get; }

        public PlanetFrame(PlanetVector origin, PlanetVector east, PlanetVector up, PlanetVector north)
        {
            Origin = origin; East = east; Up = up; North = north;
        }

        /// The tangent frame at a point of a sphere centred on the planet origin: Up radial; North towards the given pole
        /// (projected), East = North x Up (so East, Up, North map Unity's x, y, z). Falls back to another pole at the poles.
        public static PlanetFrame Tangent(PlanetVector origin, PlanetVector pole)
        {
            var up = origin.Normalized();
            var north = pole - up * pole.Dot(up);
            if (north.Length < 1e-9)
            {
                var other = Math.Abs(up.X) < 0.9 ? new PlanetVector(1, 0, 0) : new PlanetVector(0, 0, 1);
                north = other - up * other.Dot(up);
            }
            north = north.Normalized();
            var east = north.Cross(up).Normalized();
            return new PlanetFrame(origin, east, up, north);
        }

        public static readonly PlanetFrame PlanetCentred =
            new PlanetFrame(PlanetVector.Zero, new PlanetVector(1, 0, 0), new PlanetVector(0, 1, 0), new PlanetVector(0, 0, 1));

        /// Planet coordinates to this frame's local coordinates, in float64.
        public (double x, double y, double z) ToLocalExact(PlanetVector p)
        {
            var d = p - Origin;
            return (d.Dot(East), d.Dot(Up), d.Dot(North));
        }

        /// What Unity holds: the local coordinates as float32.
        public (float x, float y, float z) ToLocal(PlanetVector p)
        {
            var (x, y, z) = ToLocalExact(p);
            return ((float)x, (float)y, (float)z);
        }

        public PlanetVector FromLocal(double x, double y, double z) => Origin + East * x + Up * y + North * z;

        /// A direction (no translation) into this frame, float64, and back.
        public (double x, double y, double z) DirectionToLocal(PlanetVector d) => (d.Dot(East), d.Dot(Up), d.Dot(North));
        public PlanetVector DirectionFromLocal(double x, double y, double z) => East * x + Up * y + North * z;

        /// Round trip through Unity's float32: the planet point as the renderer would hold it, back in planet coordinates.
        public PlanetVector Float32RoundTrip(PlanetVector p)
        {
            var (x, y, z) = ToLocal(p);
            return FromLocal(x, y, z);
        }

        /// A forced rebase: the same frame construction at a new origin.
        public PlanetFrame RebasedTo(PlanetVector newOrigin, PlanetVector pole) => Tangent(newOrigin, pole);
    }

    /// The board's place on the planet (plan section 3, the default "local play area"): today's board and world, unchanged, on the
    /// flat tangent plane at an anchor on the sphere. Board-local coordinates are Unity's (cubes; 1 cube = 1 m, PROVISIONAL): x
    /// east, y up, z north. A board point maps to Anchor + x East + y Up + z North (flat, not bent onto the sphere).
    public sealed class PlanetPatch
    {
        /// Earth's equatorial radius from NASA's 12,756 km diameter (round 23 sources), in metres.
        public const double EarthRadius = 6378000.0;
        /// The round-23 plan's larger target: a 10^9-base-hex body, R = 1e9 m.
        public const double LargeRadius = 1.0e9;

        public double Radius { get; }
        public PlanetVector AnchorDirection { get; }
        public PlanetFrame Frame { get; }
        public PlanetVector Anchor => Frame.Origin;

        public PlanetPatch(double radius, PlanetVector anchorDirection, PlanetVector pole)
        {
            Radius = radius;
            AnchorDirection = anchorDirection.Normalized();
            Frame = PlanetFrame.Tangent(AnchorDirection * radius, pole);
        }

        /// The default patch: a generic anchor (not a face centre, edge or corner), latitude 35 N, longitude 20 E of the cube's
        /// +X face centre in the planet frame (Z is the pole). A fixed sphere position, so the same place always gets the same patch.
        public static PlanetPatch Default(double radius)
        {
            double lat = 35.0 * Math.PI / 180, lon = 20.0 * Math.PI / 180;
            var dir = new PlanetVector(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
            return new PlanetPatch(radius, dir, new PlanetVector(0, 0, 1));
        }

        public PlanetVector ToPlanet(double x, double y, double z) => Frame.FromLocal(x, y, z);
        public (double x, double y, double z) ToBoard(PlanetVector p) => Frame.ToLocalExact(p);
        public PlanetVector DirectionToPlanet(double x, double y, double z) => Frame.DirectionFromLocal(x, y, z);
        public (double x, double y, double z) DirectionToBoard(PlanetVector d) => Frame.DirectionToLocal(d);

        /// The planet's centre in board-local coordinates (straight down by the radius).
        public (double x, double y, double z) CentreInBoard => (0.0, -Radius, 0.0);

        /// A board point projected radially onto the sphere (where the flat patch's point lies on the planet's surface).
        public PlanetVector OnSphere(double x, double z) => ToPlanet(x, 0, z).Normalized() * Radius;
    }
}
