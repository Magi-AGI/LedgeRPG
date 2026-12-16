using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace LedgeRPG.Wheel.Tests
{
    /// Round 35, part 1: the C# port of the Ledge Wheel reference program checked the way the Archive card says a second version
    /// passes: "for every row of ledge_wheel_test_places.csv, the zone and the combination are identical and every number agrees
    /// to one part in a million". Checked twice: against the card's file as printed (9 decimals for the features, 6 for the radius)
    /// and against the program's own values at full precision (reference-values.json, written by running the reference program
    /// itself on the same 47 places).
    public class LedgeWheelReferenceTests
    {
        private readonly ITestOutputHelper _out;
        public LedgeWheelReferenceTests(ITestOutputHelper output) { _out = output; }

        internal const string CsvPath = "LedgeRPG/Assets/_Project/Resources/LedgeRPG/ledge_wheel_test_places.csv";
        internal const string CsvSha256 = "69e4c339bcd192c03ba988531dc2f796358bed041ca8b5d9e5a43a159f7c6b94";
        internal const string FixturePath = "LedgeRPG.Wheel.Tests/reference-values.json";
        internal const string ReferenceSha256 = "c4aa7a658b3cf4d59c3920f07afee60b45ac1b14017858f40ae0a86d0b2db22c";
        internal const string CsvHeader = "id,x_m,y_m,cube_side_m,zone,combination,smallest_wheel_radius_m,earth_width,volcanic_activity,temperature,humidity,storminess,metal";
        internal static readonly string[] FeatureNames = { "earth_width", "volcanic_activity", "temperature", "humidity", "storminess", "metal" };
        /// The card's gate: one part in a million.
        internal const double Gate = 1e-6;

        internal static string RepoFile(string relative)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
            if (dir == null) throw new FileNotFoundException(relative);
            return Path.Combine(dir.FullName, relative);
        }

        internal sealed class Place
        {
            public int Id;
            public string XText, YText, CellText;
            public double X, Y, Cell;
            public string Zone, Combination, RadiusText;
            public readonly string[] FeatureText = new string[6];
        }

        internal static List<Place> ReadPlaces()
        {
            var lines = File.ReadAllText(RepoFile(CsvPath)).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            Assert.Equal(CsvHeader, lines[0]);
            var places = new List<Place>();
            foreach (var line in lines.Skip(1))
            {
                Assert.DoesNotContain("\"", line); // no quoting in this file: a plain split is exact
                var f = line.Split(',');
                Assert.Equal(13, f.Length);
                var p = new Place
                {
                    Id = int.Parse(f[0], CultureInfo.InvariantCulture), XText = f[1], YText = f[2], CellText = f[3],
                    X = double.Parse(f[1], CultureInfo.InvariantCulture), Y = double.Parse(f[2], CultureInfo.InvariantCulture), Cell = double.Parse(f[3], CultureInfo.InvariantCulture),
                    Zone = f[4], Combination = f[5], RadiusText = f[6],
                };
                for (int k = 0; k < 6; k++) p.FeatureText[k] = f[7 + k];
                places.Add(p);
            }
            return places;
        }

        internal sealed class FixtureRow
        {
            public int Id;
            public double X, Y, Cell;
            public string Zone, Combination;
            public double? Radius;
            public readonly double?[] Features = new double?[6];
        }

        internal static List<FixtureRow> ReadFixture()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(RepoFile(FixturePath)));
            Assert.Equal(ReferenceSha256, doc.RootElement.GetProperty("reference_sha256").GetString());
            var rows = new List<FixtureRow>();
            foreach (var r in doc.RootElement.GetProperty("rows").EnumerateArray())
            {
                var row = new FixtureRow
                {
                    Id = r.GetProperty("id").GetInt32(), X = r.GetProperty("x_m").GetDouble(), Y = r.GetProperty("y_m").GetDouble(), Cell = r.GetProperty("cell").GetDouble(),
                    Zone = r.GetProperty("zone").GetString(), Combination = r.GetProperty("combination").GetString(),
                    Radius = r.GetProperty("smallest_wheel_radius_m").ValueKind == JsonValueKind.Null ? (double?)null : r.GetProperty("smallest_wheel_radius_m").GetDouble(),
                };
                var fs = r.GetProperty("features");
                for (int k = 0; k < 6; k++) { var e = fs.GetProperty(FeatureNames[k]); row.Features[k] = e.ValueKind == JsonValueKind.Null ? (double?)null : e.GetDouble(); }
                rows.Add(row);
            }
            return rows;
        }

        internal static string Sha256Of(string path)
        {
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(File.ReadAllBytes(path)).Select(b => b.ToString("x2")));
        }

        internal static void WriteReport(string name, string text)
        {
            string dir = Environment.GetEnvironmentVariable("LEDGE_WHEEL_REPORT_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, name), text.Replace("\r\n", "\n"));
        }

        /// A running maximum of |port - expected| and of |port - expected| / |expected| (expected not 0), with the rows that set them.
        internal sealed class Residual
        {
            public int Compared, ExactZero, ExactEqual;
            public double MaxAbs, MaxRel, MaxAbsAtZero;
            public int MaxAbsRow = -1, MaxRelRow = -1;
            public double MaxRelExpected, MaxRelPort;
            public void Add(int row, double port, double expected)
            {
                Compared++;
                if (port == expected) ExactEqual++;
                if (expected == 0.0 && port == 0.0) ExactZero++;
                double abs = Math.Abs(port - expected);
                if (expected == 0.0) MaxAbsAtZero = Math.Max(MaxAbsAtZero, abs);
                if (abs > MaxAbs || MaxAbsRow < 0) { MaxAbs = abs; MaxAbsRow = row; }
                if (expected != 0.0)
                {
                    double rel = abs / Math.Abs(expected);
                    if (rel > MaxRel || MaxRelRow < 0) { MaxRel = rel; MaxRelRow = row; MaxRelExpected = expected; MaxRelPort = port; }
                }
            }
            public static string E(double v) => v.ToString("0.00E+00", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ the file is the card's

        [Fact]
        public void The_places_file_is_the_cards_file_and_the_fixture_is_the_programs()
        {
            Assert.Equal(CsvSha256, Sha256Of(RepoFile(CsvPath)));
            var places = ReadPlaces();
            Assert.Equal(47, places.Count);
            Assert.Equal(Enumerable.Range(1, 47), places.Select(p => p.Id));
            Assert.Equal(42, places.Count(p => p.Zone == "wheels"));
            Assert.Equal(4, places.Count(p => p.Zone == "sea"));
            Assert.Equal(1, places.Count(p => p.Zone == "off"));
            var fixture = ReadFixture();
            Assert.Equal(47, fixture.Count);
            for (int i = 0; i < 47; i++)
            {
                // the fixture was computed at the CSV's own places, read from its text
                Assert.Equal(places[i].Id, fixture[i].Id);
                Assert.Equal(places[i].X, fixture[i].X);
                Assert.Equal(places[i].Y, fixture[i].Y);
                Assert.Equal(places[i].Cell, fixture[i].Cell);
            }
        }

        [Fact]
        public void Ring_numbers_follow_from_sin_15_degrees()
        {
            Assert.Equal(Math.Sin(15.0 * (Math.PI / 180.0)), LedgeWheel.S15);
            Assert.Equal(1.0 / (1.0 + LedgeWheel.S15), LedgeWheel.ChildDist);
            Assert.Equal(LedgeWheel.S15 / (1.0 + LedgeWheel.S15), LedgeWheel.ChildSize);
            Assert.Equal((1.0 - LedgeWheel.S15) / (1.0 + LedgeWheel.S15), LedgeWheel.RingStep);
            // the program's comments give them to five places; the port derives them, it does not copy those
            Assert.Equal(0.79440, Math.Round(LedgeWheel.ChildDist, 5));
            Assert.Equal(0.20560, Math.Round(LedgeWheel.ChildSize, 5));
            Assert.Equal(0.58879, Math.Round(LedgeWheel.RingStep, 5));
            Assert.NotEqual(0.58879, LedgeWheel.RingStep);
            // twelve touching wheels: a child's centre and radius make the parent's radius, and the next ring in is the gap between
            Assert.True(Math.Abs(LedgeWheel.ChildDist + LedgeWheel.ChildSize - 1.0) < 1e-15);
            Assert.True(Math.Abs(LedgeWheel.ChildDist - LedgeWheel.ChildSize - LedgeWheel.RingStep) < 1e-15);
            // neighbouring children 30 degrees apart touch: the chord between their centres is two radii
            double chord = 2.0 * LedgeWheel.ChildDist * Math.Sin(15.0 * Math.PI / 180.0);
            Assert.True(Math.Abs(chord - 2.0 * LedgeWheel.ChildSize) < 1e-15);
        }

        // ------------------------------------------------------------------ the acceptance: all 47 rows

        [Fact]
        public void All_47_places_agree_with_the_cards_file()
        {
            var c = WheelConfig.Reference();
            var places = ReadPlaces();
            var fixture = ReadFixture();
            var radius = new Residual();
            var radiusFull = new Residual();
            var feat = FeatureNames.Select(_ => new Residual()).ToArray();
            var featFull = FeatureNames.Select(_ => new Residual()).ToArray();
            int zoneSame = 0, comboSame = 0, radiusTextSame = 0, radiusRows = 0, featureTextSame = 0, featureCells = 0, nullSame = 0;
            var worstRowRel = new Dictionary<int, double>();
            var worstRowRelFull = new Dictionary<int, double>();
            var mismatches = new List<string>();
            var table = new StringBuilder();
            table.AppendLine("| id | cell m | zone | combination | smallest radius m | " + string.Join(" | ", FeatureNames) + " |");
            table.AppendLine("|---:|---:|---|---|---:|" + string.Concat(FeatureNames.Select(_ => "---:|")));

            for (int i = 0; i < places.Count; i++)
            {
                var p = places[i];
                var fx = fixture[i];
                var s = LedgeWheel.Sample(p.X, p.Y, p.Cell, c);
                string zone = LedgeWheel.ZoneName(s.Zone);
                if (zone == p.Zone) zoneSame++; else mismatches.Add($"row {p.Id}: zone {zone} != {p.Zone}");
                Assert.Equal(fx.Zone, p.Zone);
                if (s.Combination == p.Combination) comboSame++; else mismatches.Add($"row {p.Id}: combination {s.Combination} != {p.Combination}");
                Assert.Equal(fx.Combination, p.Combination);

                string radiusText = s.Address.Length > 0 ? s.SmallestRadiusM.ToString("F6", CultureInfo.InvariantCulture) : "";
                if (p.RadiusText.Length > 0)
                {
                    radiusRows++;
                    double expected = double.Parse(p.RadiusText, CultureInfo.InvariantCulture);
                    radius.Add(p.Id, s.SmallestRadiusM, expected);
                    radiusFull.Add(p.Id, s.SmallestRadiusM, fx.Radius.Value);
                    if (radiusText == p.RadiusText) radiusTextSame++; else mismatches.Add($"row {p.Id}: radius {radiusText} != {p.RadiusText}");
                    Track(worstRowRel, p.Id, Math.Abs(s.SmallestRadiusM - expected) / Math.Abs(expected));
                    Track(worstRowRelFull, p.Id, Math.Abs(s.SmallestRadiusM - fx.Radius.Value) / Math.Abs(fx.Radius.Value));
                }
                else if (radiusText != "") mismatches.Add($"row {p.Id}: radius {radiusText} where the file has none");

                var cells = new List<string>();
                for (int k = 0; k < 6; k++)
                {
                    double? v = LedgeWheel.Feature(FeatureNames[k], p.X, p.Y, p.Cell, c);
                    string text = v.HasValue ? v.Value.ToString("F9", CultureInfo.InvariantCulture) : "";
                    cells.Add(v.HasValue ? v.Value.ToString("R", CultureInfo.InvariantCulture) : "null");
                    if (p.FeatureText[k].Length == 0)
                    {
                        if (!v.HasValue) nullSame++; else mismatches.Add($"row {p.Id}: {FeatureNames[k]} {text} where the file has no data");
                        Assert.Null(fx.Features[k]);
                        continue;
                    }
                    featureCells++;
                    if (!v.HasValue) { mismatches.Add($"row {p.Id}: {FeatureNames[k]} null where the file has {p.FeatureText[k]}"); continue; }
                    double expected = double.Parse(p.FeatureText[k], CultureInfo.InvariantCulture);
                    feat[k].Add(p.Id, v.Value, expected);
                    featFull[k].Add(p.Id, v.Value, fx.Features[k].Value);
                    if (text == p.FeatureText[k]) featureTextSame++; else mismatches.Add($"row {p.Id}: {FeatureNames[k]} {text} != {p.FeatureText[k]}");
                    if (expected != 0.0) Track(worstRowRel, p.Id, Math.Abs(v.Value - expected) / Math.Abs(expected));
                    if (fx.Features[k].Value != 0.0) Track(worstRowRelFull, p.Id, Math.Abs(v.Value - fx.Features[k].Value) / Math.Abs(fx.Features[k].Value));
                }
                table.AppendLine($"| {p.Id} | {p.CellText} | {zone} | {s.Combination} | {(s.Address.Length > 0 ? s.SmallestRadiusM.ToString("R", CultureInfo.InvariantCulture) : "")} | {string.Join(" | ", cells)} |");
            }

            var sb = new StringBuilder();
            sb.AppendLine("# Ledge Wheel port: the 47 test places");
            sb.AppendLine();
            sb.AppendLine($"Places file {CsvPath} (sha256 {CsvSha256}); full-precision values from the reference program (sha256 {ReferenceSha256}) in {FixturePath}.");
            sb.AppendLine();
            sb.AppendLine($"- zone identical: {zoneSame}/47");
            sb.AppendLine($"- combination identical (+-joined, in order): {comboSame}/47");
            sb.AppendLine($"- smallest wheel radius, printed as the file prints it (6 decimals), identical: {radiusTextSame}/{radiusRows}");
            sb.AppendLine($"- feature values, printed as the file prints them (9 decimals), identical: {featureTextSame}/{featureCells}");
            sb.AppendLine($"- no data where the file has none (row 47, beyond the rim): {nullSame}/{47 * 6 - featureCells}");
            sb.AppendLine();
            sb.AppendLine("Residuals, port minus expected. Relative = |port - expected| / |expected|, over the rows whose expected value is not 0 (rows where both are exactly 0 counted apart).");
            sb.AppendLine();
            sb.AppendLine("| number | rows | exactly 0 in both | vs file: max abs (row) | vs file: max rel (row) | vs program, full precision: max abs (row) | vs program: max rel (row) | bit-identical to program |");
            sb.AppendLine("|---|---:|---:|---|---|---|---|---:|");
            void Line(string name, Residual r, Residual full) =>
                sb.AppendLine($"| {name} | {r.Compared} | {r.ExactZero} | {Residual.E(r.MaxAbs)} ({r.MaxAbsRow}) | {Residual.E(r.MaxRel)} ({r.MaxRelRow}) | {Residual.E(full.MaxAbs)} ({full.MaxAbsRow}) | {Residual.E(full.MaxRel)} ({full.MaxRelRow}) | {full.ExactEqual}/{full.Compared} |");
            Line("smallest_wheel_radius_m", radius, radiusFull);
            for (int k = 0; k < 6; k++) Line(FeatureNames[k], feat[k], featFull[k]);
            var worst = worstRowRel.OrderByDescending(kv => kv.Value).First();
            var worstFull = worstRowRelFull.OrderByDescending(kv => kv.Value).First();
            sb.AppendLine();
            sb.AppendLine($"Worst single row against the file: row {worst.Key}, max relative residual {Residual.E(worst.Value)} over its numbers.");
            sb.AppendLine($"Worst single row against the program at full precision: row {worstFull.Key}, max relative residual {Residual.E(worstFull.Value)}.");
            for (int k = 0; k < 6; k++)
            {
                var r = feat[k];
                if (r.MaxRel > Gate)
                    sb.AppendLine($"Note {FeatureNames[k]}: the file's value at row {r.MaxRelRow} is {r.MaxRelExpected.ToString("F9", CultureInfo.InvariantCulture)} (9 decimals: " +
                                  $"{SignificantDigits(r.MaxRelExpected)} significant digits), the port's {r.MaxRelPort.ToString("R", CultureInfo.InvariantCulture)}; the residual " +
                                  $"{Residual.E(Math.Abs(r.MaxRelPort - r.MaxRelExpected))} is under the file's own rounding step (half of 1e-9 = 5.0E-10), and the port printed the file's way is identical.");
            }
            if (mismatches.Count > 0) { sb.AppendLine(); sb.AppendLine("MISMATCHES:"); foreach (var m in mismatches) sb.AppendLine("- " + m); }
            sb.AppendLine();
            sb.AppendLine("## Every row, the port's values in full (R format)");
            sb.AppendLine();
            sb.Append(table);
            _out.WriteLine(sb.ToString());
            WriteReport("wheel-47-rows.md", sb.ToString());

            Assert.Empty(mismatches);
            Assert.Equal(47, zoneSame);
            Assert.Equal(47, comboSame);
            Assert.Equal(42, radiusRows);
            Assert.Equal(46 * 6, featureCells);
            Assert.Equal(6, nullSame);
            // the card's gate against the program's own values: one part in a million (relative), or exact where the value is 0
            Assert.True(radiusFull.MaxRel <= Gate, $"radius {radiusFull.MaxRel}");
            for (int k = 0; k < 6; k++)
            {
                Assert.True(featFull[k].MaxRel <= Gate, $"{FeatureNames[k]} rel {featFull[k].MaxRel} at row {featFull[k].MaxRelRow}");
                Assert.True(featFull[k].MaxAbsAtZero == 0.0, $"{FeatureNames[k]}: {featFull[k].MaxAbsAtZero} where the program gives exactly 0");
            }
            // against the file as printed: within its own rounding (half the last printed decimal) wherever that is coarser than the gate
            Assert.True(radius.MaxAbs <= 5e-7 + 1e-9 || radius.MaxRel <= Gate);
            for (int k = 0; k < 6; k++)
                Assert.True(feat[k].MaxRel <= Gate || feat[k].MaxAbs <= 5e-10 + 1e-15, $"{FeatureNames[k]} vs file: rel {feat[k].MaxRel} abs {feat[k].MaxAbs}");
        }

        private static void Track(Dictionary<int, double> worst, int row, double rel)
        {
            if (!worst.TryGetValue(row, out double was) || rel > was) worst[row] = rel;
        }

        private static int SignificantDigits(double v)
        {
            string t = v.ToString("F9", CultureInfo.InvariantCulture).TrimStart('-').Replace(".", "").TrimStart('0');
            return t.Length;
        }

        // ------------------------------------------------------------------ the rim, the sea and beyond

        [Fact]
        public void Beyond_the_rim_is_no_data_not_zero()
        {
            var c = WheelConfig.Reference();
            var row47 = ReadPlaces().Single(p => p.Id == 47);
            Assert.Equal(LedgeWheel.Zone.Off, LedgeWheel.Sample(row47.X, row47.Y, row47.Cell, c).Zone);
            foreach (var name in FeatureNames)
            {
                Assert.Null(LedgeWheel.Feature(name, row47.X, row47.Y, row47.Cell, c));
                Assert.Null(LedgeWheel.Feature(name, 16000e3 + 1.0, 0.0, 0.0, c));      // just beyond the rim
                Assert.NotNull(LedgeWheel.Feature(name, 16000e3, 0.0, 0.0, c));          // the rim itself is still the face (d > rim_m is off)
                Assert.NotNull(LedgeWheel.Feature(name, 0.0, -16000e3, 64.0, c));
            }
            Assert.Equal(LedgeWheel.Zone.Sea, LedgeWheel.Sample(16000e3, 0.0, 0.0, c).Zone);
            Assert.Equal(LedgeWheel.Zone.Off, LedgeWheel.Sample(16000e3 + 1.0, 0.0, 0.0, c).Zone);
        }

        [Fact]
        public void The_sea_rows_reproduce_their_sea_values()
        {
            var c = WheelConfig.Reference();
            foreach (var p in ReadPlaces().Where(p => p.Id >= 43 && p.Id <= 46))
            {
                Assert.Equal("sea", p.Zone);
                var s = LedgeWheel.Sample(p.X, p.Y, p.Cell, c);
                Assert.Equal(LedgeWheel.Zone.Sea, s.Zone);
                Assert.Empty(s.Address);
                Assert.All(s.Mix, m => Assert.Equal(0.0, m));
                double d = LedgeWheel.Hypot(p.X, p.Y);
                // the features of the land stop at their sea value; the others carry on: temperature's baseline, the full sea terms
                Assert.Equal(0.0, LedgeWheel.Feature("earth_width", p.X, p.Y, p.Cell, c));
                Assert.Equal(0.0, LedgeWheel.Feature("volcanic_activity", p.X, p.Y, p.Cell, c));
                Assert.Equal(0.0, LedgeWheel.Feature("metal", p.X, p.Y, p.Cell, c));
                Assert.Equal(0.15 + 0.7 * d / 16000e3, LedgeWheel.Feature("temperature", p.X, p.Y, p.Cell, c));
                Assert.Equal(0.25 + 0.6 * 1.0, LedgeWheel.Feature("humidity", p.X, p.Y, p.Cell, c));
                Assert.Equal(1.0, LedgeWheel.Feature("storminess", p.X, p.Y, p.Cell, c)); // 0.1 + 0.9 at the shore, at its high of 1
            }
        }

        [Fact]
        public void Python_modulo_and_floor_are_mirrored()
        {
            // float % takes the divisor's sign; int % is floor modulo; a remainder of zero is +0.0 for a positive divisor
            Assert.Equal(2.0 * Math.PI - 1.0, LedgeWheel.PyMod(-1.0, 2.0 * Math.PI));
            Assert.Equal(1.0, LedgeWheel.PyMod(1.0, 2.0 * Math.PI));
            Assert.Equal(0.0, LedgeWheel.PyMod(-2.0 * Math.PI, 2.0 * Math.PI));
            Assert.False(double.IsNegative(LedgeWheel.PyMod(-2.0 * Math.PI, 2.0 * Math.PI)));
            Assert.Equal(2.0 * Math.PI, LedgeWheel.PyMod(-1e-300, 2.0 * Math.PI)); // as CPython: -tiny + 2pi rounds to 2pi itself
            Assert.Equal(11, LedgeWheel.FloorMod(-1, 12));
            Assert.Equal(0, LedgeWheel.FloorMod(12, 12));
            Assert.Equal(1, LedgeWheel.FloorMod(13, 12));
        }

        // ------------------------------------------------------------------ the card's warning: the centre is not the average

        [Fact]
        public void Volcanic_and_metal_cube_centres_are_not_the_average_of_their_smaller_cubes()
        {
            // The card: "volcanic activity and metal count every size of wheel alike ... A cube's value is taken at its centre, and for
            // these two features it is not the average of the smaller cubes inside it. With these settings the two differ by about 4%
            // of the feature's range for cubes 16 km across ... The other four features agree to within half a percent."
            // The port keeps that (no averaging is added). Measured here: cubes 16 km across at 400 places among the wheels, each
            // against the mean of its 16 x 16 cubes 1 km across; the mean |difference| as a share of the feature's range over those
            // places. This measure is ours; the card does not say how its 4% was taken.
            var c = WheelConfig.Reference();
            var rng = new Random(35);
            var centres = new List<(double X, double Y)>();
            while (centres.Count < 400)
            {
                double x = (rng.NextDouble() * 2 - 1) * 14.4e6, y = (rng.NextDouble() * 2 - 1) * 14.4e6;
                if (LedgeWheel.Hypot(x, y) < 0.85 * 14.4e6) centres.Add((x, y)); // among the wheels, clear of the shore's taper
            }
            var sb = new StringBuilder("| feature | mean abs(centre - mean of 256 sub-cubes) / range | 95th percentile | range over these places |\n|---|---:|---:|---:|\n");
            var share = new double[6];
            for (int k = 0; k < 6; k++)
            {
                var f = c.Feature(FeatureNames[k]);
                var v = LedgeWheel.ColourValues(f.Elements, c);
                var buf = new LedgeWheel.WheelBuffer();
                var diffs = new List<double>();
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                foreach (var (x, y) in centres)
                {
                    double centre = LedgeWheel.Feature(f, v, x, y, 16000.0, c, buf, out _).Value;
                    double sum = 0.0;
                    for (int a = 0; a < 16; a++)
                        for (int b = 0; b < 16; b++)
                            sum += LedgeWheel.Feature(f, v, x - 8000.0 + 500.0 + 1000.0 * a, y - 8000.0 + 500.0 + 1000.0 * b, 1000.0, c, buf, out _).Value;
                    double mean = sum / 256.0;
                    diffs.Add(Math.Abs(centre - mean));
                    lo = Math.Min(lo, Math.Min(centre, mean));
                    hi = Math.Max(hi, Math.Max(centre, mean));
                }
                double range = hi - lo;
                diffs.Sort();
                share[k] = diffs.Average() / range;
                sb.AppendLine($"| {FeatureNames[k]} | {share[k]:P2} | {diffs[(int)(0.95 * diffs.Count)] / range:P2} | {range:G6} |");
            }
            _out.WriteLine(sb.ToString());
            WriteReport("wheel-centre-vs-average.md", "# Cube centre vs the mean of its smaller cubes (16 km cubes, 1 km sub-cubes, 400 places)\n\n" + sb);
            // the two count-every-size features show the larger gap, as the card warns; nothing in the port smooths it away
            Assert.True(share[1] > share[2] && share[1] > share[3] && share[5] > share[2] && share[5] > share[3]);
        }
    }
}
