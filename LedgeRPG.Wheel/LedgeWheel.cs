using System;
using System.Collections.Generic;

namespace LedgeRPG.Wheel
{
    /// The Ledge Wheel layout of the world: a C# port of the reference program (ledge_wheel_reference.py, sha256 c4aa7a658b3c...,
    /// the authority named by the Magi Archive card "Games+The Ledge+Gods Game+World+Ledge Wheel Layout+Reference function").
    /// A place is given in plan: seen from straight above the north pole, the pole at (0, 0), x to the right and y up, in metres.
    ///   Sample(x, y, cell)            where the place is, its colour combination, the wheels it lies in, its mix of colours
    ///   Feature(name, x, y, cell)     one feature there; null beyond the rim (the reference's None), never a clamped 0
    /// cell is the side of the cube being asked about, in metres (0: a point, every wheel counted).
    /// The port follows the program statement by statement, in its order of evaluation: Python's float and int modulo are floor
    /// modulo (PyMod, FloorMod), radians(x) is x * (pi / 180), and sums run left to right from zero, as Python 3.11's sum() does.
    public static class LedgeWheel
    {
        /// sin(15 degrees), and the three ring numbers that follow from twelve touching wheels in a ring (geometry, not settings).
        public static readonly double S15 = Math.Sin(15.0 * (Math.PI / 180.0));
        /// The centre of an outer-ring child, as a share of its parent's radius (0.79440).
        public static readonly double ChildDist = 1.0 / (1.0 + S15);
        /// The radius of an outer-ring child, as a share of its parent's radius (0.20560).
        public static readonly double ChildSize = S15 / (1.0 + S15);
        /// Each ring inward is this times the ring outside it (0.58879).
        public static readonly double RingStep = (1.0 - S15) / (1.0 + S15);

        public enum Zone { Wheels, Sea, Off }

        /// The reference's zone strings: "wheels", "sea" (between the wheels and the rim) or "off" (beyond the rim).
        public static string ZoneName(Zone z) => z == Zone.Wheels ? "wheels" : z == Zone.Sea ? "sea" : "off";

        /// One wheel a place lies in: the sector (colour index into Names) the place falls in, the wheel's radius, the twelve colours
        /// as felt there once blended (they sum to 1), and how much the wheel counts there (0 to 1).
        public sealed class WheelHit
        {
            public int Colour;
            public double Radius;
            public readonly double[] Shares = new double[12];
            public double Strength;
        }

        /// A reusable list of wheels for one caller (each rendering thread holds its own): no allocation per place.
        public sealed class WheelBuffer
        {
            private readonly List<WheelHit> _pool = new List<WheelHit>();
            public int Count { get; private set; }
            public WheelHit this[int i] => _pool[i];
            public void Clear() => Count = 0;
            internal WheelHit Next()
            {
                if (Count == _pool.Count) _pool.Add(new WheelHit());
                return _pool[Count++];
            }
        }

        public static double Smooth(double t)
        {
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            return t * t * (3.0 - 2.0 * t);
        }

        /// Python's float modulo: the result takes the sign of the divisor (CPython float_rem).
        public static double PyMod(double a, double m)
        {
            double r = a % m;
            if (r != 0.0) { if ((m < 0.0) != (r < 0.0)) r += m; }
            else r = m < 0.0 ? -0.0 : 0.0;
            return r;
        }

        /// Python's int modulo (floor modulo).
        public static int FloorMod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }

        /// math.hypot(x, y) as CPython 3.11 computes it (Modules/mathmodule.c, math_hypot and vector_norm), operation for operation:
        /// lossless power-of-two scaling, Veltkamp-Dekker squaring, compensated summation and one differential correction of the
        /// square root. Round 35 review: the plain sqrt(x*x + y*y) used before could land one bit lower than Python at the rim
        /// (16000000.0 against 16000000.000000002 at (14881558.097439136, 5877008.473070607)), and the program's `d > rim_m` then
        /// turned no data into sea. Checked bit for bit against Python 3.11's math.hypot (LedgeWheelHypotTests): identical for every
        /// pair tested whose result is a normal double; a result below 2.2e-308 (subnormal) can differ by one unit, rounded twice here.
        public static double Hypot(double x, double y)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), max = 0.0;
            bool nan = double.IsNaN(ax) || double.IsNaN(ay);
            if (ax > max) max = ax;                               // as math_hypot: NaN never becomes the max
            if (ay > max) max = ay;
            return VectorNorm(ax, ay, max, nan);
        }

        private const double DblMin = 2.2250738585072014e-308;   // DBL_MIN, the smallest normal double

        private static double VectorNorm(double a, double b, double max, bool nan)
        {
            const double T27 = 134217729.0;                       // ldexp(1.0, 27) + 1.0
            if (double.IsInfinity(max)) return max;
            if (nan) return double.NaN;
            if (max == 0.0) return max;
            int maxE = FrexpExponent(max);
            if (maxE < -1023) return DblMin * VectorNorm(a / DblMin, b / DblMin, max / DblMin, false); // subnormals made normal
            double scale = Pow2(-maxE);
            double csum = 1.0, frac1 = 0.0, frac2 = 0.0, frac3 = 0.0, oldcsum, x, t, hi, lo;
            for (int i = 0; i < 2; i++)
            {
                x = (i == 0 ? a : b) * scale;
                t = x * T27;
                hi = t - (t - x);
                lo = x - hi;
                x = hi * hi;
                oldcsum = csum;
                csum += x;
                frac1 += (oldcsum - csum) + x;
                x = 2.0 * hi * lo;
                oldcsum = csum;
                csum += x;
                frac2 += (oldcsum - csum) + x;
                frac3 += lo * lo;
            }
            double h = Math.Sqrt(csum - 1.0 + (frac1 + frac2 + frac3));
            x = h;
            t = x * T27;
            hi = t - (t - x);
            lo = x - hi;
            x = -hi * hi;
            oldcsum = csum;
            csum += x;
            frac1 += (oldcsum - csum) + x;
            x = -2.0 * hi * lo;
            oldcsum = csum;
            csum += x;
            frac2 += (oldcsum - csum) + x;
            x = -lo * lo;
            oldcsum = csum;
            csum += x;
            frac3 += (oldcsum - csum) + x;
            x = csum - 1.0 + (frac1 + frac2 + frac3);
            return (h + x / (2.0 * h)) / scale;
        }

        /// frexp's exponent: v = m * 2^e with 0.5 <= m < 1 (v finite and above 0).
        private static int FrexpExponent(double v)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            int e = (int)((bits >> 52) & 0x7FF);
            if (e == 0) return FrexpExponent(v * 18014398509481984.0) - 54; // a subnormal, made normal by 2^54
            return e - 1022;
        }

        /// 2^e exactly (ldexp(1.0, e)), for -1074 <= e <= 1023.
        private static double Pow2(int e) =>
            e >= -1022 ? BitConverter.Int64BitsToDouble((long)(e + 1023) << 52) : BitConverter.Int64BitsToDouble(1L << (e + 1074));

        /// wheels_at: the zone, and every wheel the place lies in, largest first.
        public static Zone WheelsAt(double x, double y, double cell, WheelConfig c, WheelBuffer wheels)
        {
            var L = c.Layout;
            wheels.Clear();
            double reach = L.RimM * L.WheelReach;
            double d = Hypot(x, y);
            if (d >= reach) return d <= L.RimM ? Zone.Sea : Zone.Off;
            double turn = L.Clockwise ? 1.0 : -1.0;
            double cx = 0.0, cy = 0.0, R = reach;                 // the wheel being looked at: the world's own, first
            double ela = L.WorldElaDeg * (Math.PI / 180.0);
            int level = 0;
            while (true)
            {
                double dx = x - cx, dy = y - cy;
                double rho = Hypot(dx, dy) / R;
                double lod = cell <= 0.0 ? 1.0 : Smooth((R / cell - L.LodGone) / (L.LodFull - L.LodGone));
                if (lod <= 0.0) break;                            // this wheel is too small to show in a cube this size
                double a = PyMod(turn * (ela - Math.Atan2(dy, dx)), 2.0 * Math.PI); // angle round from Ela, in the wheel's own sense
                double s = a / (Math.PI / 6.0);
                int j = (int)Math.Floor(s + 0.5);
                double t = s - j;                                 // -0.5 .. 0.5 across the sector
                j = FloorMod(j, 12);
                int j2 = FloorMod(j + (t >= 0.0 ? 1 : -1), 12);   // the neighbouring sector on this side
                double e = L.EdgeBlend;
                double w2 = e > 0.0 ? 0.5 * Smooth((Math.Abs(t) - (0.5 - 0.5 * e)) / (0.5 * e)) : 0.0;
                double hub = L.HubBlend > 0.0 ? Smooth(rho / L.HubBlend) : 1.0;
                double fade = level == 0 ? L.ShoreBlend : L.RimBlend;
                double edge = fade > 0.0 ? Smooth((1.0 - rho) / fade) : 1.0;
                var w = wheels.Next();
                double even = (1.0 - hub) / 12.0;
                for (int q = 0; q < 12; q++) w.Shares[q] = even;
                w.Shares[j] += hub * (1.0 - w2);
                w.Shares[j2] += hub * w2;
                w.Colour = j;
                w.Radius = R;
                w.Strength = lod * edge;
                if (rho <= 0.0) break;
                int m = (int)Math.Floor(Math.Log(rho) / Math.Log(RingStep)); // which ring of this sector the place is level with
                double k = Math.Pow(RingStep, m);
                double dirn = ela - turn * j * (Math.PI / 6.0);  // the sector's centre line
                double ccx = cx + R * ChildDist * k * Math.Cos(dirn);
                double ccy = cy + R * ChildDist * k * Math.Sin(dirn);
                double cr = R * ChildSize * k;
                if (cr < L.SmallestWheelM || Hypot(x - ccx, y - ccy) >= cr) break; // in a gap between wheels: the combination ends here
                cx = ccx; cy = ccy; R = cr;
                ela = L.ElaTowardPole ? Math.Atan2(-cy, -cx) : Math.Atan2(cy, cx);
                level++;
            }
            return Zone.Wheels;
        }

        /// sample: the zone, the combination (each wheel's colour name, largest first), the radii and the blended mix of the twelve.
        public sealed class SampleResult
        {
            public Zone Zone;
            public string[] Address;
            public double[] RadiiM;
            public double[] Mix;
            public string Combination => string.Join("+", Address);
            /// The radius of the smallest wheel the place lies in (NaN where it lies in none).
            public double SmallestRadiusM => RadiiM.Length > 0 ? RadiiM[RadiiM.Length - 1] : double.NaN;
        }

        public static SampleResult Sample(double x, double y, double cell, WheelConfig c)
        {
            var wheels = new WheelBuffer();
            var zone = WheelsAt(x, y, cell, c, wheels);
            double total = 0.0;
            for (int i = 0; i < wheels.Count; i++) total += wheels[i].Strength;
            var mix = new double[12];
            if (total > 0.0)
                for (int q = 0; q < 12; q++)
                {
                    double sum = 0.0;
                    for (int i = 0; i < wheels.Count; i++) sum += wheels[i].Strength * wheels[i].Shares[q];
                    mix[q] = sum / total;
                }
            var address = new string[wheels.Count];
            var radii = new double[wheels.Count];
            for (int i = 0; i < wheels.Count; i++) { address[i] = c.Names[wheels[i].Colour]; radii[i] = wheels[i].Radius; }
            return new SampleResult { Zone = zone, Address = address, RadiiM = radii, Mix = mix };
        }

        /// colour_values: what each of the twelve colours is worth for a feature, measured from the colours' own average.
        public static double[] ColourValues(IList<KeyValuePair<string, double>> elements, WheelConfig c)
        {
            var v = new double[12];
            foreach (var ew in elements)
                foreach (var name in c.ElementColours(ew.Key))
                    v[c.Names.IndexOf(name)] += ew.Value;
            double sum = 0.0;
            for (int q = 0; q < 12; q++) sum += v[q];
            double mean = sum / 12.0;
            for (int q = 0; q < 12; q++) v[q] = v[q] - mean;
            return v;
        }

        /// sunlight: the table read at a share of the way from pole to rim (clamped to 0..1, as the program does), linear between rows.
        public static double Sunlight(double share, WheelConfig c)
        {
            share = 0.0 > share ? 0.0 : share;                     // min(max(share, 0.0), 1.0), as Python's max and min choose
            share = 1.0 < share ? 1.0 : share;
            var S = c.Sunlight;
            for (int i = 0; i + 1 < S.Count; i++)
            {
                double a = S[i].Share, va = S[i].Value, b = S[i + 1].Share, vb = S[i + 1].Value;
                if (share <= b) return va + (vb - va) * (share - a) / (b - a);
            }
            return S[S.Count - 1].Value;
        }

        /// feature: one feature at a place; null beyond the rim.
        public static double? Feature(string name, double x, double y, double cell, WheelConfig c)
        {
            var f = c.Feature(name) ?? throw new KeyNotFoundException("no feature '" + name + "'");
            return Feature(f, ColourValues(f.Elements, c), x, y, cell, c, new WheelBuffer(), out _);
        }

        /// The same with the feature's colour values computed once and a reusable buffer (the renderer); zone: where the place is.
        public static double? Feature(WheelFeature f, double[] v, double x, double y, double cell, WheelConfig c, WheelBuffer wheels, out Zone zone)
        {
            var L = c.Layout;
            double rimM = L.RimM;
            double reach = rimM * L.WheelReach;
            double d = Hypot(x, y);
            if (d > rimM) { zone = Zone.Off; return null; }        // beyond the rim
            double inland = reach - d > 0.0 ? reach - d : 0.0;     // how far in from the sea's edge: max(0.0, reach - d)
            double near = f.SeaReachM > 0.0 ? Math.Exp(-inland / f.SeaReachM) : (inland <= 0.0 ? 1.0 : 0.0);
            double value = f.Base + f.Out * d / rimM + f.Sun * Sunlight(d / rimM, c) + f.Sea * near;
            zone = WheelsAt(x, y, cell, c, wheels);
            if (zone == Zone.Wheels)
                for (int i = 0; i < wheels.Count; i++)
                {
                    var w = wheels[i];
                    double sum = 0.0;
                    for (int q = 0; q < 12; q++) sum += w.Shares[q] * v[q];
                    value += w.Strength * f.AtWorldSize * Math.Pow(w.Radius / reach, f.Exponent) * sum;
                }
            if (f.InSea.HasValue)                                  // a feature of the land: it tapers to its sea value across the shore
            {
                double shore = L.ShoreBlend > 0.0 ? Smooth(inland / (L.ShoreBlend * reach)) : (inland > 0.0 ? 1.0 : 0.0);
                value = f.InSea.Value + (value - f.InSea.Value) * shore;
            }
            if (f.Low.HasValue) value = value > f.Low.Value ? value : f.Low.Value;     // max(low, value): Python keeps the first unless
            if (f.High.HasValue) value = value < f.High.Value ? value : f.High.Value;  // the second is strictly beyond it (so NaN -> the limit)
            return value;
        }

        /// What `feature` gives everywhere at sea (from the shore out to the rim) for a feature of the land (in_sea set): there the
        /// shore factor is 0, so the value is in_sea, then the low and high limits exactly as `feature` applies them. Null when the
        /// feature has no in_sea (its sea is not one value). Round 35 review: the legend printed in_sea raw, so a limit past it
        /// (metal low 0.25) showed "0 at sea" while every sea pixel and the readout gave 0.25.
        public static double? SeaValue(WheelFeature f)
        {
            if (!f.InSea.HasValue) return null;
            double value = f.InSea.Value;
            if (f.Low.HasValue) value = value > f.Low.Value ? value : f.Low.Value;
            if (f.High.HasValue) value = value < f.High.Value ? value : f.High.Value;
            return value;
        }
    }
}
