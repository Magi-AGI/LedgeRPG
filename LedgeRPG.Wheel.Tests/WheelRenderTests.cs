using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Xunit;
using Xunit.Abstractions;
using static LedgeRPG.Wheel.Tests.LedgeWheelReferenceTests;

namespace LedgeRPG.Wheel.Tests
{
    /// Round 35: the explorer's map. Each pixel is the program asked at the pixel's centre with the pixel as the cube (cell = its
    /// side in metres), so zooming in recomputes at the new scale and the smaller wheels come in through the program's own LOD.
    public class WheelRenderTests
    {
        private readonly ITestOutputHelper _out;
        public WheelRenderTests(ITestOutputHelper output) { _out = output; }

        /// The outer-ring wheel due east of the pole (the figure's insets g and h): with Ela up and the colours clockwise, sector 3's
        /// centre line points along +x, and its outermost child sits at reach * ChildDist with radius reach * ChildSize.
        internal static (double X, double Y, double R) EastOuterWheel(WheelConfig c)
        {
            double reach = c.Layout.RimM * c.Layout.WheelReach;
            return (reach * LedgeWheel.ChildDist, 0.0, reach * LedgeWheel.ChildSize);
        }

        [Fact]
        public void Each_pixel_is_the_program_at_its_centre_with_the_pixel_as_the_cube()
        {
            var c = WheelConfig.Reference();
            var (ex, ey, er) = EastOuterWheel(c);
            var views = new[]
            {
                WheelViewRect.FullFace(c, 96),
                new WheelViewRect { CentreX = ex, CentreY = ey, WidthM = 2.2 * er, Pixels = 64 },
                new WheelViewRect { CentreX = ex + 0.3 * er, CentreY = ey - 0.2 * er, WidthM = 0.05 * er, Pixels = 48 },
            };
            foreach (var view in views)
                foreach (var name in FeatureNames)
                {
                    var img = WheelRender.Render(c, name, view);
                    for (int j = 0; j < view.Pixels; j++)
                        for (int i = 0; i < view.Pixels; i++)
                        {
                            double x = view.PixelX(i), y = view.PixelY(j);
                            double? v = LedgeWheel.Feature(name, x, y, view.CellM, c);
                            var zone = LedgeWheel.Sample(x, y, view.CellM, c).Zone;
                            int at = j * view.Pixels + i;
                            if (v.HasValue) Assert.Equal((float)v.Value, img.Value[at]);
                            else Assert.True(float.IsNaN(img.Value[at]));
                            Assert.Equal(zone == LedgeWheel.Zone.Wheels ? WheelRender.ZoneWheels : zone == LedgeWheel.Zone.Sea ? WheelRender.ZoneSea : WheelRender.ZoneOff, img.Zone[at]);
                            Assert.Equal(img.Zone[at] == WheelRender.ZoneOff, !v.HasValue);
                        }
                }
            // row 0 is the bottom: +y up, as the plan (Ela's wedge, world_ela_deg 90, at the top)
            var full = WheelViewRect.FullFace(c, 96);
            Assert.True(full.PixelY(0) < 0 && full.PixelY(95) > 0 && full.PixelX(0) < 0 && full.PixelX(95) > 0);
        }

        [Fact]
        public void Zooming_into_one_outer_wheel_brings_in_smaller_wheels_not_an_enlarged_picture()
        {
            var c = WheelConfig.Reference();
            var (ex, ey, er) = EastOuterWheel(c);
            var sb = new StringBuilder("| view | width km | cell m/px | smallest wheel counted, m | deepest combination | ms |\n|---|---:|---:|---:|---:|---:|\n");
            WheelImage Row(string label, WheelViewRect v, string feature)
            {
                var img = WheelRender.Render(c, feature, v);
                sb.AppendLine($"| {label} ({feature}) | {v.WidthM / 1000:F0} | {v.CellM:F1} | {img.SmallestRadiusCountedM:F1} | {img.MaxDepth} | {img.Milliseconds:F0} |");
                return img;
            }
            var overview = Row("north full face", WheelViewRect.FullFace(c, 700), "temperature");
            var wheel = Row("the east outer wheel", new WheelViewRect { CentreX = ex, CentreY = ey, WidthM = 2.2 * er, Pixels = 700 }, "temperature");
            var closer = Row("an eighth of that", new WheelViewRect { CentreX = ex, CentreY = ey, WidthM = 2.2 * er / 8, Pixels = 700 }, "temperature");
            var volcanicOverview = Row("north full face", WheelViewRect.FullFace(c, 700), "volcanic_activity");
            var volcanicWheel = Row("the east outer wheel", new WheelViewRect { CentreX = ex, CentreY = ey, WidthM = 2.2 * er, Pixels = 700 }, "volcanic_activity");
            _out.WriteLine(sb.ToString());
            WriteReport("wheel-zoom-detail.md", "# Zoom: the smaller wheels come in\n\n" + sb);
            Assert.True(wheel.SmallestRadiusCountedM < overview.SmallestRadiusCountedM / 4);
            Assert.True(closer.SmallestRadiusCountedM < wheel.SmallestRadiusCountedM / 4);
            Assert.True(wheel.MaxDepth > overview.MaxDepth, $"{wheel.MaxDepth} vs {overview.MaxDepth}");
            // (the deepest combination need not grow again at the next zoom: a smaller view holds fewer places; the smallest wheel counted does fall)
            Assert.True(volcanicWheel.MaxDepth > volcanicOverview.MaxDepth, $"{volcanicWheel.MaxDepth} vs {volcanicOverview.MaxDepth}");

            // the zoomed picture against the overview's own pixels over the same ground, enlarged (nearest): they differ where the
            // smaller wheels have come in
            // the zoomed picture against the overview's own pixels over the same ground, enlarged (nearest): they differ where the
            // smaller wheels have come in. Temperature favours the large wheels (exponent 0.5: a wheel 15 km across adds about 3% of
            // what the world's own wheel adds), so its new detail is faint; volcanic activity counts every size alike (exponent 0).
            (int Differ, int Compared, double MaxDiff) Against(WheelImage zoomed, WheelImage over)
            {
                var ov = over.View;
                int differ = 0, compared = 0;
                double span = zoomed.Max - zoomed.Min, maxDiff = 0.0;
                for (int j = 0; j < 700; j++)
                    for (int i = 0; i < 700; i++)
                    {
                        int at = j * 700 + i;
                        if (zoomed.Zone[at] != WheelRender.ZoneWheels) continue;
                        double x = zoomed.View.PixelX(i), y = zoomed.View.PixelY(j);
                        int oi = (int)Math.Floor((x - (ov.CentreX - ov.WidthM / 2)) / ov.CellM), oj = (int)Math.Floor((y - (ov.CentreY - ov.WidthM / 2)) / ov.CellM);
                        double diff = Math.Abs(zoomed.Value[at] - over.Value[oj * 700 + oi]) / span;
                        compared++;
                        maxDiff = Math.Max(maxDiff, diff);
                        if (diff > 0.05) differ++;
                    }
                return (differ, compared, maxDiff);
            }
            var t = Against(wheel, overview);
            var vo = Against(volcanicWheel, volcanicOverview);
            sb.AppendLine();
            sb.AppendLine("The east outer wheel at 700 px against the full-face overview's own pixels over the same ground (enlarged, nearest), land pixels:");
            sb.AppendLine();
            sb.AppendLine($"- temperature: {t.Differ} of {t.Compared} ({100.0 * t.Differ / t.Compared:F1}%) differ by more than 5% of the zoomed view's range ({wheel.Min:G4} to {wheel.Max:G4}); largest difference {100 * t.MaxDiff:F1}% of it");
            sb.AppendLine($"- volcanic_activity: {vo.Differ} of {vo.Compared} ({100.0 * vo.Differ / vo.Compared:F1}%) differ by more than 5% of the zoomed view's range ({volcanicWheel.Min:G4} to {volcanicWheel.Max:G4}); largest difference {100 * vo.MaxDiff:F1}% of it");
            _out.WriteLine(sb.ToString());
            WriteReport("wheel-zoom-detail.md", "# Zoom: the smaller wheels come in\n\n" + sb);
            Assert.True(vo.Differ > vo.Compared / 20, $"{vo.Differ} of {vo.Compared}");
            Assert.True(t.Differ > 0 && t.MaxDiff > 0.05, $"{t.Differ}, {t.MaxDiff}");
        }

        [Fact]
        public void Beyond_the_rim_is_no_data_and_the_sea_of_a_land_feature_is_pale()
        {
            var c = WheelConfig.Reference();
            var view = WheelViewRect.FullFace(c, 210);
            foreach (var name in FeatureNames)
            {
                var img = WheelRender.Render(c, name, view);
                var f = c.Feature(name);
                Assert.Equal(f.InSea.HasValue, img.SeaPale);
                int off = 0, sea = 0, paleSea = 0, checker = 0;
                for (int j = 0; j < view.Pixels; j++)
                    for (int i = 0; i < view.Pixels; i++)
                    {
                        int at = j * view.Pixels + i, o = at * 4;
                        double d = LedgeWheel.Hypot(view.PixelX(i), view.PixelY(j));
                        bool onLine = Math.Abs(d - c.Layout.RimM) <= 0.75 * view.CellM || Math.Abs(d - c.Layout.RimM * c.Layout.WheelReach) <= 0.6 * view.CellM;
                        if (onLine) continue;
                        byte r = img.Rgba[o], g = img.Rgba[o + 1], b = img.Rgba[o + 2];
                        if (img.Zone[at] == WheelRender.ZoneOff)
                        {
                            off++;
                            if ((r == WheelRender.NoDataA[0] && g == WheelRender.NoDataA[1] && b == WheelRender.NoDataA[2]) || (r == WheelRender.NoDataB[0] && g == WheelRender.NoDataB[1] && b == WheelRender.NoDataB[2])) checker++;
                        }
                        else if (img.Zone[at] == WheelRender.ZoneSea)
                        {
                            sea++;
                            if (r == WheelRender.SeaRgb[0] && g == WheelRender.SeaRgb[1] && b == WheelRender.SeaRgb[2]) paleSea++;
                        }
                    }
                Assert.True(off > 0 && off == checker, name);
                Assert.True(sea > 0, name);
                if (f.InSea.HasValue) Assert.Equal(sea, paleSea); else Assert.Equal(0, paleSea);
                // the range is this view's own, and it leaves out what is drawn as no data or as the pale sea
                var counted = Enumerable.Range(0, img.Value.Length).Where(a => img.Zone[a] == WheelRender.ZoneWheels || (img.Zone[a] == WheelRender.ZoneSea && !img.SeaPale)).Select(a => (double)img.Value[a]).ToList();
                Assert.Equal(counted.Min(), img.Min);
                Assert.Equal(counted.Max(), img.Max);
            }
        }

        [Fact]
        public void Changing_a_setting_changes_the_map_and_the_view_can_stay()
        {
            var c = WheelConfig.Reference();
            var view = WheelViewRect.FullFace(c, 128);
            var before = WheelRender.Render(c, "temperature", view);
            Assert.Null(c.TrySet("LAYOUT.world_ela_deg", "0", out var turned));
            var after = WheelRender.Render(turned, "temperature", view);
            int changed = Enumerable.Range(0, before.Value.Length).Count(a => before.Zone[a] == WheelRender.ZoneWheels && before.Value[a] != after.Value[a]);
            Assert.True(changed > before.Value.Length / 4, changed.ToString(CultureInfo.InvariantCulture));
            Assert.Null(c.TrySet("FEATURES.temperature.out", "0", out var flat));
            var flatImg = WheelRender.Render(flat, "temperature", view);
            Assert.True(flatImg.Max - flatImg.Min < before.Max - before.Min);
        }
    }
}
