using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using static LedgeRPG.Wheel.Tests.LedgeWheelReferenceTests;

namespace LedgeRPG.Wheel.Tests
{
    /// Round 35 review fixes: math.hypot bit for bit (the null-versus-sea decision at the rim), the sea value the legend shows
    /// (the limits applied), and settings JSON that survives any unit text.
    public class LedgeWheelHypotTests
    {
        private readonly ITestOutputHelper _out;
        public LedgeWheelHypotTests(ITestOutputHelper output) { _out = output; }

        private static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        [Fact]
        public void Hypot_is_Pythons_math_hypot_bit_for_bit()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(RepoFile("LedgeRPG.Wheel.Tests/hypot-values.json")));
            var bad = new List<string>();
            int n = 0;
            foreach (var r in doc.RootElement.GetProperty("rows").EnumerateArray())
            {
                double x = r[0].GetDouble(), y = r[1].GetDouble(), h = r[2].GetDouble();
                n++;
                double port = LedgeWheel.Hypot(x, y);
                if (!Same(port, h) && bad.Count < 10) bad.Add($"hypot({x:R}, {y:R}) = {port:R}, Python {h:R}");
            }
            string report = $"{n} pairs from Python {doc.RootElement.GetProperty("python").GetString()}: {n - bad.Count} bit-identical";
            // the optional larger one-off set (scratch, not kept with the tests): little-endian x, y, hypot triples
            string big = Environment.GetEnvironmentVariable("LEDGE_WHEEL_HYPOT_BIG");
            int bigN = 0, bigBad = 0, bigSubnormal = 0;
            var subnormal = new List<string>();
            if (!string.IsNullOrEmpty(big) && File.Exists(big))
            {
                using var br = new BinaryReader(File.OpenRead(big));
                long count = br.BaseStream.Length / 24;
                for (long i = 0; i < count; i++)
                {
                    double x = br.ReadDouble(), y = br.ReadDouble(), h = br.ReadDouble();
                    bigN++;
                    double port = LedgeWheel.Hypot(x, y);
                    if (Same(port, h)) continue;
                    // a result below the smallest normal double (2.2e-308) is rounded twice by the port (scaled up, then back down to
                    // the subnormal grid), once by CPython: counted apart; no plan distance in metres is that small
                    if (Math.Abs(h) < 2.2250738585072014e-308) { bigSubnormal++; if (subnormal.Count < 5) subnormal.Add($"subnormal: hypot({x:R}, {y:R}) = {port:R}, Python {h:R} ({Math.Abs(BitConverter.DoubleToInt64Bits(port) - BitConverter.DoubleToInt64Bits(h))} unit)"); }
                    else { bigBad++; if (bad.Count < 10) bad.Add($"big: hypot({x:R}, {y:R}) = {port:R}, Python {h:R}"); }
                }
                report += $"; one-off set {bigN} pairs: {bigN - bigBad - bigSubnormal} bit-identical, {bigBad} different with a normal result, {bigSubnormal} different with a subnormal result";
            }
            _out.WriteLine(report);
            WriteReport("wheel-hypot.md", "# LedgeWheel.Hypot against Python's math.hypot\n\n" + report + "\n" + string.Join("\n", bad.Concat(subnormal)) + "\n");
            Assert.True(n > 5000, n.ToString(CultureInfo.InvariantCulture));
            Assert.Empty(bad);
        }

        [Fact]
        public void The_reviews_rim_counterexample_is_beyond_the_rim_as_in_the_program()
        {
            // Python: math.hypot gives 16000000.000000002 here, so feature() returns None; sqrt(x*x + y*y) gave exactly 16000000.0
            double x = 14881558.097439136, y = 5877008.473070607;
            Assert.True(Same(16000000.000000002, LedgeWheel.Hypot(x, y)));
            Assert.Equal(16000000.0, Math.Sqrt(x * x + y * y));
            var c = WheelConfig.Reference();
            foreach (var name in FeatureNames) Assert.Null(LedgeWheel.Feature(name, x, y, 0.0, c));
            Assert.Equal(LedgeWheel.Zone.Off, LedgeWheel.Sample(x, y, 0.0, c).Zone);
        }

        [Fact]
        public void Infinity_and_nan_as_math_hypot_treats_them()
        {
            Assert.Equal(double.PositiveInfinity, LedgeWheel.Hypot(double.PositiveInfinity, double.NaN));
            Assert.Equal(double.PositiveInfinity, LedgeWheel.Hypot(double.NaN, double.NegativeInfinity));
            Assert.True(double.IsNaN(LedgeWheel.Hypot(double.NaN, 1.0)));
            Assert.Equal(0.0, LedgeWheel.Hypot(0.0, -0.0));
            Assert.Equal(5.0, LedgeWheel.Hypot(-3.0, 4.0));
        }

        [Fact]
        public void The_sea_value_is_what_feature_gives_at_sea_limits_included()
        {
            var variants = new List<(string What, WheelConfig C)> { ("the program's own settings", WheelConfig.Reference()) };
            foreach (var (path, text) in new[] { ("FEATURES.metal.low", "0.25"), ("FEATURES.earth_width.high", "-1"), ("FEATURES.volcanic_activity.in_sea", "0.5"),
                                                 ("FEATURES.humidity.in_sea", "2") })
            {
                Assert.Null(WheelConfig.Reference().TrySet(path, text, out var edited));
                variants.Add((path + " = " + text, edited));
            }
            int checkedPlaces = 0;
            foreach (var (what, c) in variants)
            {
                double rim = c.Layout.RimM, reach = rim * c.Layout.WheelReach;
                foreach (var kv in c.Features)
                {
                    double? sea = LedgeWheel.SeaValue(kv.Value);
                    if (!kv.Value.InSea.HasValue) { Assert.Null(sea); continue; }
                    foreach (double d in new[] { reach, reach + 1.0, 0.5 * (reach + rim), rim })
                        foreach (double th in new[] { 0.0, 1.0, 2.5, 4.0 })
                        {
                            Assert.Equal(sea, LedgeWheel.Feature(kv.Key, d * Math.Cos(th), d * Math.Sin(th), 0.0, c));
                            checkedPlaces++;
                        }
                }
            }
            Assert.Null(WheelConfig.Reference().TrySet("FEATURES.metal.low", "0.25", out var metal));
            Assert.Equal(0.25, LedgeWheel.SeaValue(metal.Feature("metal")));     // the review's case: the legend said 0 at sea
            Assert.Equal(0.25, LedgeWheel.Feature("metal", 15000000.0, 0.0, 0.0, metal));
            _out.WriteLine($"{checkedPlaces} sea places checked");
        }

        [Fact]
        public void Settings_json_survives_control_characters_in_a_unit()
        {
            string unit = "a\tb\nc\r\u0001\"\\ \u001f end";
            Assert.Null(WheelConfig.Reference().TrySet("FEATURES.temperature.unit", unit, out var c));
            Assert.Equal(unit.Trim(), c.GetText("FEATURES.temperature.unit"));
            string json = c.ToJson();
            var back = WheelConfig.FromJson(json, out string error);
            Assert.Null(error);
            Assert.Equal(c.GetText("FEATURES.temperature.unit"), back.GetText("FEATURES.temperature.unit"));
            Assert.Equal(json, back.ToJson());
        }
    }
}
