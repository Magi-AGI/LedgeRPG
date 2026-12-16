using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;
using static LedgeRPG.Wheel.Tests.LedgeWheelReferenceTests;

namespace LedgeRPG.Wheel.Tests
{
    /// Round 35: every setting of the layout is editable through one door (WheelConfig.TrySet, the door the explorer uses), and a
    /// changed setting gives what the reference program gives with that setting: checked against the program run with the same
    /// changes (reference-values.json "variants") and against an independent reviewer's set of extra places and changed settings
    /// (oracle-extra-places.json).
    public class WheelSettingsTests
    {
        private readonly ITestOutputHelper _out;
        public WheelSettingsTests(ITestOutputHelper output) { _out = output; }

        // ------------------------------------------------------------------ the defaults are the program's

        [Fact]
        public void The_ports_defaults_are_the_programs_settings_value_for_value()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(RepoFile(FixturePath)));
            string settings = doc.RootElement.GetProperty("settings").GetRawText();
            var fromProgram = WheelConfig.FromJson(settings, out string error);
            Assert.Null(error);
            Assert.Equal(WheelConfig.Reference().ToJson(), fromProgram.ToJson());
            // and the JSON reads back to itself
            var again = WheelConfig.FromJson(WheelConfig.Reference().ToJson(), out error);
            Assert.Null(error);
            Assert.Equal(WheelConfig.Reference().ToJson(), again.ToJson());
        }

        // ------------------------------------------------------------------ coverage: what can be edited

        [Fact]
        public void Every_setting_of_the_five_tables_is_editable()
        {
            var c = WheelConfig.Reference();
            var paths = c.EditablePaths().ToList();
            Assert.Equal(paths.Count, paths.Distinct().Count());
            int layout = paths.Count(p => p.StartsWith("LAYOUT.", StringComparison.Ordinal));
            int featureKeys = paths.Count(p => p.StartsWith("FEATURES.", StringComparison.Ordinal) && !p.EndsWith(".elements", StringComparison.Ordinal));
            int featureWeights = c.Features.Sum(f => f.Value.Elements.Count);
            int elementPaths = paths.Count(p => p.StartsWith("ELEMENTS.", StringComparison.Ordinal));
            int memberships = c.Elements.Sum(e => e.Value.Count);
            int sunlight = paths.Count(p => p.StartsWith("SUNLIGHT.", StringComparison.Ordinal));
            int names = c.Names.Count;
            Assert.Equal(12, layout);
            Assert.Equal(66, featureKeys);
            Assert.Equal(9, featureWeights);
            Assert.Equal(7, elementPaths);
            Assert.Equal(12, memberships);
            Assert.Equal(21, sunlight);
            Assert.Equal(12, names);
            Assert.Contains("NAMES", paths);
            int settings = layout + featureKeys + featureWeights + memberships + sunlight + names;
            Assert.Equal(132, settings);
            _out.WriteLine($"editable: LAYOUT {layout}; FEATURES {featureKeys} + {featureWeights} element weights = {featureKeys + featureWeights}; " +
                           $"ELEMENTS {elementPaths} elements, {memberships} colour memberships; SUNLIGHT {sunlight} rows (share and value); NAMES {names}; " +
                           $"{settings} settings through {paths.Count} edit paths");
            WriteReport("wheel-editable-settings.md", "# Editable settings\n\n" + string.Join("\n", paths.Select(p => "- " + p + " = " + c.GetText(p))) +
                        $"\n\nLAYOUT {layout}; FEATURES {featureKeys} + {featureWeights} element weights = {featureKeys + featureWeights}; ELEMENTS {elementPaths} elements, " +
                        $"{memberships} colour memberships; SUNLIGHT {sunlight} rows; NAMES {names}. Total {settings} settings through {paths.Count} edit paths.\n");
        }

        /// A changed value for a path that the program can run with.
        private static string Changed(WheelConfig c, string path)
        {
            string now = c.GetText(path);
            var p = path.Split('.');
            switch (p[0])
            {
                case "LAYOUT":
                    if (now == "true" || now == "false") return now == "true" ? "false" : "true";
                    return WheelConfig.Num(double.Parse(now, CultureInfo.InvariantCulture) * 0.5 + 0.0625);
                case "FEATURES":
                    if (p[2] == "unit") return now + " (edited)";
                    if (p[2] == "elements")
                    {
                        var weights = c.Feature(p[1]).Elements;
                        string extra = c.Elements.Select(e => e.Key).First(e => weights.All(w => w.Key != e)); // an element it had no weight for
                        return string.Join(", ", weights.Select(e => e.Key + " " + WheelConfig.Num(e.Value * 2.0))) + ", " + extra + " 0.25";
                    }
                    if (now == "null") return "0.375";
                    if (p[2] == "in_sea" || p[2] == "low" || p[2] == "high") return "null";
                    return WheelConfig.Num(double.Parse(now, CultureInfo.InvariantCulture) * 0.5 + 0.0625);
                case "ELEMENTS":
                {
                    var have = c.ElementColours(p[1]);
                    return string.Join(", ", have.Concat(new[] { c.Names.First(n => !have.Contains(n)) }));
                }
                case "SUNLIGHT":
                {
                    var r = c.Sunlight[int.Parse(p[1], CultureInfo.InvariantCulture)];
                    return WheelConfig.Num(r.Share) + " " + WheelConfig.Num(r.Value + 0.05);
                }
                case "NAMES":
                    return string.Join(", ", c.Names.Skip(1).Concat(c.Names.Take(1))); // the same twelve, turned one place
            }
            throw new ArgumentException(path);
        }

        [Fact]
        public void Every_edit_path_takes_a_new_value_changes_only_itself_and_leaves_the_old_settings_alone()
        {
            var c = WheelConfig.Reference();
            string before = c.ToJson();
            var paths = c.EditablePaths().ToList();
            int applied = 0;
            foreach (var path in paths)
            {
                string text = Changed(c, path);
                string error = c.TrySet(path, text, out var updated);
                Assert.True(error == null, $"{path} = '{text}': {error}");
                Assert.NotEqual(c.GetText(path), updated.GetText(path));
                // what was set reads back (numbers as written, lists as given)
                Assert.Equal(Normalise(text), Normalise(updated.GetText(path)));
                // every other path is unchanged
                foreach (var other in paths.Where(o => o != path))
                    Assert.True(c.GetText(other) == updated.GetText(other), $"{path} also changed {other}");
                // and setting it back restores the program's settings exactly
                Assert.Null(updated.TrySet(path, c.GetText(path), out var back));
                Assert.Equal(before, back.ToJson());
                applied++;
            }
            Assert.Equal(before, c.ToJson()); // TrySet never changes the object it is called on
            Assert.Equal(paths.Count, applied);
            // one element weight at a time, and one colour renamed in its place
            Assert.Null(c.TrySet("FEATURES.temperature.elements.Water", "-2.5", out var w));
            Assert.Equal("Fire 1, Water -2.5", w.GetText("FEATURES.temperature.elements"));
            Assert.Null(c.TrySet("NAMES.0", "Aqua", out var renamed));
            Assert.Equal("Aqua, Biz", renamed.GetText("ELEMENTS.Water"));
            Assert.Equal("Aqua", renamed.Names[0]);
            // a new feature, a copy of one already there, then edited like the rest
            Assert.Null(c.TryAddFeature("heat_copy", "temperature", out var added));
            Assert.Equal(7, added.Features.Count);
            Assert.Equal(paths.Count + 12, added.EditablePaths().Count());
        }

        private static string Normalise(string text) => string.Join(",", text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

        [Fact]
        public void Values_the_program_cannot_run_are_refused_with_a_reason_and_nothing_changes()
        {
            var c = WheelConfig.Reference();
            string before = c.ToJson();
            var refused = new (string Path, string Text)[]
            {
                ("LAYOUT.rim_m", "abc"), ("LAYOUT.rim_m", "0"), ("LAYOUT.rim_m", "-1"), ("LAYOUT.rim_m", "NaN"), ("LAYOUT.rim_m", "Infinity"),
                ("LAYOUT.wheel_reach", "0"), ("LAYOUT.smallest_wheel_m", "0"), ("LAYOUT.lod_full", "1"), ("LAYOUT.clockwise", "maybe"),
                ("LAYOUT.no_such", "1"), ("FEATURES.no_such.base", "1"), ("FEATURES.temperature.no_such", "1"), ("FEATURES.temperature.base", ""),
                ("FEATURES.temperature.elements", "Nope 1"), ("FEATURES.temperature.elements", "Fire"), ("FEATURES.temperature.elements.Earth", "1"),
                ("ELEMENTS.Earth", "Nope"), ("SUNLIGHT.3", "0.5 1"), ("SUNLIGHT.3", "0.15"), ("SUNLIGHT.99", "0.1 1"),
                ("NAMES", "Ela, Biz"), ("NAMES", "Ela, Ela, Yun, Jutu, Glei, Sace, Rha, Dau, Wim, Pfi, Quae, Vei"), ("NAMES.0", "Biz"), ("NAMES.12", "X"),
                ("NOPE.x", "1"),
            };
            foreach (var (path, text) in refused)
            {
                string error = c.TrySet(path, text, out var updated);
                Assert.True(error != null, $"{path} = '{text}' was kept");
                Assert.Null(updated);
                _out.WriteLine($"{path} = '{text}': {error}");
            }
            Assert.Equal(before, c.ToJson());
            // what the program does run with is kept, however odd: no clamping
            foreach (var (path, text) in new[] { ("LAYOUT.wheel_reach", "1.5"), ("LAYOUT.edge_blend", "0"), ("LAYOUT.hub_blend", "-1"), ("LAYOUT.lod_gone", "9"),
                                                 ("FEATURES.metal.exponent", "-3"), ("FEATURES.humidity.low", "0.9"), ("SUNLIGHT.0", "-0.5 7") })
            {
                Assert.True(c.TrySet(path, text, out var kept) == null, path);
                Assert.Equal(Normalise(text), Normalise(kept.GetText(path)));
            }
        }

        // ------------------------------------------------------------------ changed settings agree with the program

        private static WheelConfig Apply(WheelConfig c, string path, string text)
        {
            string error;
            WheelConfig updated;
            if (path == "ADD") { var a = text.Split(' '); error = c.TryAddFeature(a[0], a[1], out updated); }
            else error = c.TrySet(path, text, out updated);
            Assert.True(error == null, $"{path} = '{text}': {error}");
            return updated;
        }

        [Fact]
        public void Changed_settings_give_what_the_program_gives_with_them()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(RepoFile(FixturePath)));
            var sb = new StringBuilder("| variant | edits | places | zone and combination identical | max rel (radius and features) | worst row |\n|---|---|---:|---:|---:|---:|\n");
            double worstAll = 0.0;
            int variants = 0;
            foreach (var v in doc.RootElement.GetProperty("variants").EnumerateArray())
            {
                var c = WheelConfig.Reference();
                var edits = v.GetProperty("edits").EnumerateArray().Select(e => (e[0].GetString(), e[1].GetString())).ToList();
                foreach (var (path, text) in edits) c = Apply(c, path, text);
                int same = 0, places = 0;
                double worst = 0.0;
                int worstRow = 0;
                foreach (var r in v.GetProperty("rows").EnumerateArray())
                {
                    places++;
                    double x = r.GetProperty("x_m").GetDouble(), y = r.GetProperty("y_m").GetDouble(), cell = r.GetProperty("cell").GetDouble();
                    var s = LedgeWheel.Sample(x, y, cell, c);
                    Assert.Equal(r.GetProperty("zone").GetString(), LedgeWheel.ZoneName(s.Zone));
                    Assert.Equal(r.GetProperty("combination").GetString(), s.Combination);
                    same++;
                    var radius = r.GetProperty("smallest_wheel_radius_m");
                    if (radius.ValueKind == JsonValueKind.Null) Assert.Empty(s.Address);
                    else Rel(s.SmallestRadiusM, radius.GetDouble(), r, ref worst, ref worstRow);
                    var names = r.GetProperty("features").EnumerateObject().Select(p => p.Name).ToList();
                    Assert.Equal(c.FeatureNames.ToList(), names);
                    foreach (var fp in r.GetProperty("features").EnumerateObject())
                    {
                        double? port = LedgeWheel.Feature(fp.Name, x, y, cell, c);
                        if (fp.Value.ValueKind == JsonValueKind.Null) { Assert.Null(port); continue; }
                        Assert.NotNull(port);
                        Rel(port.Value, fp.Value.GetDouble(), r, ref worst, ref worstRow);
                    }
                }
                variants++;
                worstAll = Math.Max(worstAll, worst);
                sb.AppendLine($"| {v.GetProperty("name").GetString()} | {string.Join("; ", edits.Select(e => e.Item1 + " = " + e.Item2))} | {places} | {same}/{places} | {LedgeWheel_E(worst)} | {worstRow} |");
                Assert.True(worst <= Gate, $"{v.GetProperty("name").GetString()}: {worst} at row {worstRow}");
            }
            Assert.Equal(9, variants);
            _out.WriteLine(sb.ToString());
            WriteReport("wheel-changed-settings.md", "# Changed settings: the port (edited through TrySet) against the program run with the same changes\n\n" + sb);
        }

        private static string LedgeWheel_E(double v) => v.ToString("0.00E+00", CultureInfo.InvariantCulture);

        private static void Rel(double port, double expected, JsonElement row, ref double worst, ref int worstRow)
        {
            double rel = expected == 0.0 ? Math.Abs(port) : Math.Abs(port - expected) / Math.Abs(expected); // exactly 0 must stay 0
            if (rel > worst) { worst = rel; worstRow = row.GetProperty("id").GetInt32(); }
        }

        [Fact]
        public void An_independent_set_of_extra_places_and_changed_settings_agrees()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(RepoFile("LedgeRPG.Wheel.Tests/oracle-extra-places.json")));
            Assert.StartsWith("ledge_wheel_reference.py sha256 " + ReferenceSha256, doc.RootElement.GetProperty("source").GetString());
            var groups = new Dictionary<string, (int Cases, double Worst, string WorstTag)>();
            int cases = 0;
            var mismatches = new List<string>();
            foreach (var cs in doc.RootElement.GetProperty("cases").EnumerateArray())
            {
                string tag = cs.GetProperty("tag").GetString();
                var c = WheelConfig.Reference();
                // the tag names the setting changed: layout-<key>=<value>, feature-<feature>.<key>=<value>, feature-<feature>.elements+<Element>=<w>
                if (tag.StartsWith("layout-", StringComparison.Ordinal))
                {
                    var kv = tag.Substring(7).Split('=');
                    c = Apply(c, "LAYOUT." + kv[0], kv[1]);
                }
                else if (tag.StartsWith("feature-", StringComparison.Ordinal))
                {
                    string rest = tag.Substring(8);
                    int plus = rest.IndexOf(".elements+", StringComparison.Ordinal);
                    if (plus >= 0)
                    {
                        string feature = rest.Substring(0, plus);
                        var kv = rest.Substring(plus + 10).Split('=');
                        c = Apply(c, $"FEATURES.{feature}.elements", c.GetText($"FEATURES.{feature}.elements") + ", " + kv[0] + " " + kv[1]);
                    }
                    else
                    {
                        var kv = rest.Split('=');
                        c = Apply(c, "FEATURES." + kv[0], kv[1]);
                    }
                }
                string group = tag.StartsWith("layout-", StringComparison.Ordinal) ? "changed LAYOUT" : tag.StartsWith("feature-", StringComparison.Ordinal) ? "changed FEATURES" :
                               tag.StartsWith("zoom-", StringComparison.Ordinal) ? "zoom sweep (cell 1 m to 16,777,216 m)" : tag.StartsWith("sector-", StringComparison.Ordinal) ? "sector edges" :
                               tag.StartsWith("outer-wheel", StringComparison.Ordinal) ? "outer-wheel patch" : tag.StartsWith("near-pole", StringComparison.Ordinal) ? "the pole" :
                               tag.Contains("rim") ? "the rim" : tag.Contains("shore") ? "the shore" : "other";
                double x = cs.GetProperty("x_m").GetDouble(), y = cs.GetProperty("y_m").GetDouble(), cell = cs.GetProperty("cube_side_m").GetDouble();
                var s = LedgeWheel.Sample(x, y, cell, c);
                if (LedgeWheel.ZoneName(s.Zone) != cs.GetProperty("zone").GetString()) mismatches.Add($"{tag}: zone {LedgeWheel.ZoneName(s.Zone)} != {cs.GetProperty("zone").GetString()}");
                if (s.Combination != cs.GetProperty("combination").GetString()) mismatches.Add($"{tag}: combination {s.Combination} != {cs.GetProperty("combination").GetString()}");
                double worst = 0.0;
                var radii = cs.GetProperty("radii_m").EnumerateArray().Select(e => e.GetDouble()).ToList();
                if (radii.Count != s.RadiiM.Length) mismatches.Add($"{tag}: {s.RadiiM.Length} wheels != {radii.Count}");
                else for (int i = 0; i < radii.Count; i++) worst = Math.Max(worst, Math.Abs(s.RadiiM[i] - radii[i]) / radii[i]);
                var mix = cs.GetProperty("mix").EnumerateArray().Select(e => e.GetDouble()).ToList();
                for (int q = 0; q < 12; q++) worst = Math.Max(worst, Math.Abs(s.Mix[q] - mix[q]));  // shares of 1: absolute is relative to the whole
                foreach (var name in FeatureNames)
                {
                    var e = cs.GetProperty(name);
                    double? port = LedgeWheel.Feature(name, x, y, cell, c);
                    if (e.ValueKind == JsonValueKind.Null) { if (port.HasValue) mismatches.Add($"{tag}: {name} {port} where the program gives None"); continue; }
                    if (!port.HasValue) { mismatches.Add($"{tag}: {name} null where the program gives {e.GetDouble()}"); continue; }
                    double expected = e.GetDouble();
                    worst = Math.Max(worst, expected == 0.0 ? Math.Abs(port.Value) : Math.Abs(port.Value - expected) / Math.Abs(expected));
                }
                cases++;
                groups.TryGetValue(group, out var g);
                groups[group] = (g.Cases + 1, Math.Max(g.Worst, worst), worst >= g.Worst ? tag : g.WorstTag);
            }
            var sb = new StringBuilder("| group | cases | max rel residual (radii, mix, six features) | at |\n|---|---:|---:|---|\n");
            foreach (var kv in groups.OrderBy(k => k.Key)) sb.AppendLine($"| {kv.Key} | {kv.Value.Cases} | {LedgeWheel_E(kv.Value.Worst)} | {kv.Value.WorstTag} |");
            if (mismatches.Count > 0) { sb.AppendLine("\nMISMATCHES:"); foreach (var m in mismatches) sb.AppendLine("- " + m); }
            _out.WriteLine(sb.ToString());
            WriteReport("wheel-independent-oracle.md", $"# An independent reviewer's extra places ({cases} cases), against the port\n\n" + sb);
            Assert.Equal(148, cases);
            Assert.Empty(mismatches);
            foreach (var kv in groups) Assert.True(kv.Value.Worst <= Gate, $"{kv.Key}: {kv.Value.Worst} at {kv.Value.WorstTag}");
        }
    }
}
