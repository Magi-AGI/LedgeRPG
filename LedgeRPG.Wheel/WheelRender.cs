using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace LedgeRPG.Wheel
{
    /// A square view of the northern face in plan (seen from above the north pole, x to the right, y up): its centre and width in
    /// metres, and how many pixels across. Each pixel is the cube asked about: it is sampled at its centre with `cell` = its side in
    /// metres, so the wheels too small to show at this scale drop out through the program's own LOD terms (lod_gone, lod_full),
    /// and zooming in brings in the smaller wheels - the detail is computed at the new scale, never enlarged from a coarser picture.
    public struct WheelViewRect
    {
        public double CentreX, CentreY, WidthM;
        public int Pixels;
        public double CellM => WidthM / Pixels;
        /// The plan x and y of the centre of pixel (i, j); row 0 is the bottom row (+y up, as the plan).
        public double PixelX(int i) => CentreX + (i + 0.5 - Pixels * 0.5) * CellM;
        public double PixelY(int j) => CentreY + (j + 0.5 - Pixels * 0.5) * CellM;
        /// The whole face and a margin round the rim.
        public static WheelViewRect FullFace(WheelConfig c, int pixels) => new WheelViewRect { CentreX = 0, CentreY = 0, WidthM = 2.1 * c.Layout.RimM, Pixels = pixels };
    }

    /// One feature rendered over a view: its value at every pixel (NaN beyond the rim: no data), where each pixel is, how many wheels
    /// count there, and the colours drawn.
    public sealed class WheelImage
    {
        public WheelViewRect View;
        public string Feature, Unit;
        public float[] Value;
        /// 0 among the wheels, 1 at sea, 2 beyond the rim.
        public byte[] Zone;
        public byte[] Depth;
        /// The range coloured, this view's own (each map on its own scale): land, and the sea where the feature carries on out there.
        public double Min, Max;
        /// The feature has a value out at sea (in_sea): its sea is drawn pale, as the sea, and is left out of the range.
        public bool SeaPale;
        public double SmallestRadiusCountedM = double.PositiveInfinity;
        public int MaxDepth;
        /// Time to sample and colour the view (round 35 review: it once stopped before the colouring); the texture upload is not in it.
        public double Milliseconds;
        /// RGBA, 4 bytes a pixel, row 0 at the bottom.
        public byte[] Rgba;
    }

    public static class WheelRender
    {
        public const byte ZoneWheels = 0, ZoneSea = 1, ZoneOff = 2;
        /// The sea where a feature stops at the shore (in_sea): the figure's pale band.
        public static readonly byte[] SeaRgb = { 200, 211, 218 };
        /// Beyond the rim: no data, a grey checker no colour of the scale can be mistaken for.
        public static readonly byte[] NoDataA = { 236, 236, 236 }, NoDataB = { 214, 214, 214 };
        public static readonly byte[] RimRgb = { 0, 0, 0 }, ShoreRgb = { 255, 255, 255 };

        public static WheelImage Render(WheelConfig c, string feature, WheelViewRect view, bool parallel = true)
        {
            var f = c.Feature(feature) ?? throw new ArgumentException("no feature '" + feature + "'");
            var v = LedgeWheel.ColourValues(f.Elements, c);
            int n = view.Pixels;
            var img = new WheelImage
            {
                View = view, Feature = feature, Unit = f.Unit, SeaPale = f.InSea.HasValue,
                Value = new float[n * n], Zone = new byte[n * n], Depth = new byte[n * n],
            };
            var watch = Stopwatch.StartNew();
            double cell = view.CellM;
            var smallest = new double[n];
            var depth = new int[n];
            void Row(int j, LedgeWheel.WheelBuffer buf)
            {
                double y = view.PixelY(j), rowSmallest = double.PositiveInfinity;
                int rowDepth = 0;
                for (int i = 0; i < n; i++)
                {
                    double x = view.PixelX(i);
                    var value = LedgeWheel.Feature(f, v, x, y, cell, c, buf, out var zone);
                    int at = j * n + i;
                    img.Value[at] = value.HasValue ? (float)value.Value : float.NaN;
                    img.Zone[at] = zone == LedgeWheel.Zone.Wheels ? ZoneWheels : zone == LedgeWheel.Zone.Sea ? ZoneSea : ZoneOff;
                    int dpt = zone == LedgeWheel.Zone.Wheels ? buf.Count : 0;
                    img.Depth[at] = (byte)Math.Min(255, dpt);
                    if (dpt > 0)
                    {
                        rowSmallest = Math.Min(rowSmallest, buf[dpt - 1].Radius);
                        rowDepth = Math.Max(rowDepth, dpt);
                    }
                }
                smallest[j] = rowSmallest;
                depth[j] = rowDepth;
            }
            if (parallel)
                Parallel.For(0, n, () => new LedgeWheel.WheelBuffer(), (j, state, buf) => { Row(j, buf); return buf; }, _ => { });
            else
            {
                var buf = new LedgeWheel.WheelBuffer();
                for (int j = 0; j < n; j++) Row(j, buf);
            }
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            for (int at = 0; at < n * n; at++)
            {
                if (img.Zone[at] == ZoneOff || (img.SeaPale && img.Zone[at] == ZoneSea)) continue;
                double x = img.Value[at];
                if (x < lo) lo = x;
                if (x > hi) hi = x;
            }
            for (int j = 0; j < n; j++) { img.SmallestRadiusCountedM = Math.Min(img.SmallestRadiusCountedM, smallest[j]); img.MaxDepth = Math.Max(img.MaxDepth, depth[j]); }
            img.Min = lo;
            img.Max = hi;
            Colourise(img, c);
            img.Milliseconds = watch.Elapsed.TotalMilliseconds;
            return img;
        }

        /// The colours: viridis over this view's range; the pale sea where the feature stops at the shore; the grey checker beyond
        /// the rim; the rim in black and the sea's edge (the shore, wheel_reach of the way out) dashed in white.
        public static void Colourise(WheelImage img, WheelConfig c)
        {
            int n = img.View.Pixels;
            var rgba = img.Rgba = new byte[n * n * 4];
            double span = img.Max > img.Min ? img.Max - img.Min : 1.0;
            double cell = img.View.CellM, rim = c.Layout.RimM, reach = rim * c.Layout.WheelReach;
            double dash = 6.0 * cell; // the shore's dashes: six pixels long at any zoom
            for (int j = 0; j < n; j++)
            {
                double y = img.View.PixelY(j);
                for (int i = 0; i < n; i++)
                {
                    int at = j * n + i, o = at * 4;
                    double x = img.View.PixelX(i), d = LedgeWheel.Hypot(x, y);
                    byte r, g, b;
                    if (Math.Abs(d - rim) <= 0.75 * cell) { r = RimRgb[0]; g = RimRgb[1]; b = RimRgb[2]; }
                    else if (Math.Abs(d - reach) <= 0.6 * cell && ((long)Math.Floor(Math.Atan2(y, x) * reach / dash) & 1) == 0) { r = ShoreRgb[0]; g = ShoreRgb[1]; b = ShoreRgb[2]; }
                    else if (img.Zone[at] == ZoneOff) { var p = (((i >> 3) + (j >> 3)) & 1) == 0 ? NoDataA : NoDataB; r = p[0]; g = p[1]; b = p[2]; }
                    else if (img.SeaPale && img.Zone[at] == ZoneSea) { r = SeaRgb[0]; g = SeaRgb[1]; b = SeaRgb[2]; }
                    else Viridis((img.Value[at] - img.Min) / span, out r, out g, out b);
                    rgba[o] = r; rgba[o + 1] = g; rgba[o + 2] = b; rgba[o + 3] = 255;
                }
            }
        }

        /// matplotlib's viridis at eleven points (0, 0.1, ... 1), linear between them.
        private static readonly double[,] ViridisTable =
        {
            { 0.267004, 0.004874, 0.329415 }, { 0.282623, 0.140926, 0.457517 }, { 0.253935, 0.265254, 0.529983 }, { 0.206756, 0.371758, 0.553117 },
            { 0.163625, 0.471133, 0.558148 }, { 0.127568, 0.566949, 0.550556 }, { 0.134692, 0.658636, 0.517649 }, { 0.266941, 0.748751, 0.440573 },
            { 0.477504, 0.821444, 0.318195 }, { 0.741388, 0.873449, 0.149561 }, { 0.993248, 0.906157, 0.143936 },
        };

        public static void Viridis(double t, out byte r, out byte g, out byte b)
        {
            if (double.IsNaN(t)) t = 0;
            t = Math.Max(0.0, Math.Min(1.0, t)) * 10.0;
            int k = Math.Min(9, (int)Math.Floor(t));
            double u = t - k;
            double C(int ch) => (ViridisTable[k, ch] + (ViridisTable[k + 1, ch] - ViridisTable[k, ch]) * u) * 255.0;
            r = (byte)Math.Round(C(0)); g = (byte)Math.Round(C(1)); b = (byte)Math.Round(C(2));
        }
    }
}
