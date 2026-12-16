using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace LedgeRPG.Wheel
{
    /// The reference program's LAYOUT: twelve settings.
    public sealed class WheelLayout
    {
        public double RimM, WheelReach, WorldElaDeg;
        public bool Clockwise, ElaTowardPole;
        public double SmallestWheelM, EdgeBlend, HubBlend, RimBlend, ShoreBlend, LodGone, LodFull;
        public WheelLayout Clone() => (WheelLayout)MemberwiseClone();
    }

    /// One entry of the reference program's FEATURES: eleven settings and the element weights.
    public sealed class WheelFeature
    {
        public string Unit = "";
        public double Base, Out, Sun, Sea, SeaReachM;
        public double? InSea;
        public List<KeyValuePair<string, double>> Elements = new List<KeyValuePair<string, double>>();
        public double AtWorldSize, Exponent;
        public double? Low, High;

        public WheelFeature Clone()
        {
            var f = (WheelFeature)MemberwiseClone();
            f.Elements = new List<KeyValuePair<string, double>>(Elements);
            return f;
        }
    }

    /// Every setting of the Ledge Wheel layout: LAYOUT, NAMES, ELEMENTS, SUNLIGHT and FEATURES, in the program's own order. Edited by
    /// PATH, as text (TrySet): the viewer and the tests change any setting through the same door, and every change is validated as a
    /// whole before it is kept. Validation refuses only what the reference program itself cannot run (a division by zero, a name it
    /// cannot find, a table it cannot read) or would loop on; it never clamps or rounds a value.
    public sealed class WheelConfig
    {
        public WheelLayout Layout;
        /// NAMES: the twelve colours, clockwise from Ela (order matters: a sector's index is its place here).
        public List<string> Names;
        /// ELEMENTS: each element's colours (the Element Cycle card).
        public List<KeyValuePair<string, List<string>>> Elements;
        /// SUNLIGHT: (share of the way from pole to rim, mean sunlight), shares rising.
        public List<(double Share, double Value)> Sunlight;
        /// FEATURES, in order.
        public List<KeyValuePair<string, WheelFeature>> Features;

        public static readonly string[] LayoutKeys = { "rim_m", "wheel_reach", "world_ela_deg", "clockwise", "ela_toward_pole", "smallest_wheel_m", "edge_blend", "hub_blend", "rim_blend", "shore_blend", "lod_gone", "lod_full" };
        /// The eleven settings of a feature that are not its element weights ("elements").
        public static readonly string[] FeatureKeys = { "unit", "base", "out", "sun", "sea", "sea_reach_m", "in_sea", "at_world_size", "exponent", "low", "high" };
        private static readonly HashSet<string> NullableFeatureKeys = new HashSet<string> { "in_sea", "low", "high" };

        /// The reference program's own settings (ledge_wheel_reference.py, sha256 c4aa7a658b3c...), value for value.
        public static WheelConfig Reference()
        {
            WheelFeature F(string unit, double b, double o, double sun, double sea, double seaReach, double? inSea, (string, double)[] el, double at, double exp, double? low, double? high) =>
                new WheelFeature { Unit = unit, Base = b, Out = o, Sun = sun, Sea = sea, SeaReachM = seaReach, InSea = inSea, Elements = el.Select(e => new KeyValuePair<string, double>(e.Item1, e.Item2)).ToList(), AtWorldSize = at, Exponent = exp, Low = low, High = high };
            return new WheelConfig
            {
                Layout = new WheelLayout
                {
                    RimM = 16000e3, WheelReach = 0.9, WorldElaDeg = 90.0, Clockwise = true, ElaTowardPole = true, SmallestWheelM = 0.5,
                    EdgeBlend = 1.0, HubBlend = 0.25, RimBlend = 0.3, ShoreBlend = 0.1, LodGone = 1.0, LodFull = 4.0,
                },
                Names = new List<string> { "Ela", "Biz", "Yun", "Jutu", "Glei", "Sace", "Rha", "Dau", "Wim", "Pfi", "Quae", "Vei" },
                Elements = new List<KeyValuePair<string, List<string>>>
                {
                    new KeyValuePair<string, List<string>>("Earth", new List<string> { "Yun" }),
                    new KeyValuePair<string, List<string>>("Metal", new List<string> { "Wim" }),
                    new KeyValuePair<string, List<string>>("Fire", new List<string> { "Dau", "Rha" }),
                    new KeyValuePair<string, List<string>>("Water", new List<string> { "Ela", "Biz" }),
                    new KeyValuePair<string, List<string>>("Air", new List<string> { "Pfi", "Quae" }),
                    new KeyValuePair<string, List<string>>("Electricity", new List<string> { "Glei", "Jutu" }),
                    new KeyValuePair<string, List<string>>("Dust", new List<string> { "Sace", "Vei" }),
                },
                Sunlight = new List<(double, double)>
                {
                    (0.00, 0.9306), (0.05, 0.9352), (0.10, 0.9479), (0.15, 0.9637), (0.20, 0.9783), (0.25, 0.9903), (0.30, 0.9983), (0.35, 1.0000), (0.40, 0.9961), (0.45, 0.9888), (0.50, 0.9774),
                    (0.55, 0.9658), (0.60, 0.9543), (0.65, 0.9437), (0.70, 0.9321), (0.75, 0.9212), (0.80, 0.9090), (0.85, 0.8917), (0.90, 0.8858), (0.95, 0.9334), (1.00, 0.9290),
                },
                Features = new List<KeyValuePair<string, WheelFeature>>
                {
                    new KeyValuePair<string, WheelFeature>("earth_width", F("m", 3000.0, 0.0, 0.0, 0.0, 0.0, 0.0, new[] { ("Earth", 1.0) }, 3000.0, 0.8, 0.0, null)),
                    new KeyValuePair<string, WheelFeature>("volcanic_activity", F("0 to 1", 0.05, 0.0, 0.0, 0.0, 0.0, 0.0, new[] { ("Fire", 1.0) }, 0.3, 0.0, 0.0, 1.0)),
                    new KeyValuePair<string, WheelFeature>("temperature", F("relative", 0.15, 0.7, 0.0, 0.0, 0.0, null, new[] { ("Fire", 1.0), ("Water", -1.0) }, 0.2, 0.5, null, null)),
                    new KeyValuePair<string, WheelFeature>("humidity", F("0 to 1", 0.25, 0.0, 0.0, 0.6, 3000e3, null, new[] { ("Water", 1.0), ("Dust", -1.0) }, 0.3, 0.5, 0.0, 1.0)),
                    new KeyValuePair<string, WheelFeature>("storminess", F("0 to 1", 0.1, 0.0, 0.0, 0.9, 1500e3, null, new[] { ("Electricity", 1.0), ("Air", 1.0) }, 0.3, 0.3, 0.0, 1.0)),
                    new KeyValuePair<string, WheelFeature>("metal", F("0 to 1", 0.05, 0.0, 0.0, 0.0, 0.0, 0.0, new[] { ("Metal", 1.0) }, 0.3, 0.0, 0.0, 1.0)),
                },
            };
        }

        public WheelConfig Clone() => new WheelConfig
        {
            Layout = Layout.Clone(),
            Names = new List<string>(Names),
            Elements = Elements.Select(e => new KeyValuePair<string, List<string>>(e.Key, new List<string>(e.Value))).ToList(),
            Sunlight = new List<(double, double)>(Sunlight),
            Features = Features.Select(f => new KeyValuePair<string, WheelFeature>(f.Key, f.Value.Clone())).ToList(),
        };

        public WheelFeature Feature(string name) { foreach (var f in Features) if (f.Key == name) return f.Value; return null; }
        public IEnumerable<string> FeatureNames => Features.Select(f => f.Key);
        public List<string> ElementColours(string element) { foreach (var e in Elements) if (e.Key == element) return e.Value; throw new KeyNotFoundException("no element '" + element + "'"); }

        // ------------------------------------------------------------------ validation (refuse only what the program cannot run)

        public List<string> Validate()
        {
            var bad = new List<string>();
            var L = Layout;
            bool Fin(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
            foreach (var (k, v) in new[] { ("rim_m", L.RimM), ("wheel_reach", L.WheelReach), ("world_ela_deg", L.WorldElaDeg), ("smallest_wheel_m", L.SmallestWheelM), ("edge_blend", L.EdgeBlend),
                                           ("hub_blend", L.HubBlend), ("rim_blend", L.RimBlend), ("shore_blend", L.ShoreBlend), ("lod_gone", L.LodGone), ("lod_full", L.LodFull) })
                if (!Fin(v)) bad.Add($"LAYOUT.{k} is not a finite number");
            if (L.RimM <= 0.0) bad.Add("LAYOUT.rim_m must be above 0 (the program divides by it)");
            if (L.WheelReach <= 0.0) bad.Add("LAYOUT.wheel_reach must be above 0 (with it at 0 the program divides 0 by 0 at the shore)");
            if (L.SmallestWheelM <= 0.0) bad.Add("LAYOUT.smallest_wheel_m must be above 0 (no wheel smaller than this: at 0 the wheels never stop)");
            if (L.LodFull == L.LodGone) bad.Add("LAYOUT.lod_full must differ from lod_gone (the program divides by their difference)");
            if (Names == null || Names.Count != 12) bad.Add($"NAMES must hold exactly twelve colours (the program's sectors are twelfths), not {Names?.Count ?? 0}");
            else
            {
                if (Names.Any(string.IsNullOrWhiteSpace)) bad.Add("NAMES: a colour has no name");
                foreach (var g in Names.GroupBy(n => n).Where(g => g.Count() > 1)) bad.Add($"NAMES: '{g.Key}' appears {g.Count()} times");
            }
            var elementNames = new HashSet<string>();
            foreach (var e in Elements)
            {
                if (string.IsNullOrWhiteSpace(e.Key)) bad.Add("ELEMENTS: an element has no name");
                if (!elementNames.Add(e.Key)) bad.Add($"ELEMENTS: '{e.Key}' twice");
                foreach (var colour in e.Value)
                    if (Names == null || !Names.Contains(colour)) bad.Add($"ELEMENTS.{e.Key}: '{colour}' is not one of the twelve NAMES");
            }
            if (Sunlight == null || Sunlight.Count < 2) bad.Add("SUNLIGHT needs at least two rows");
            else
                for (int i = 0; i < Sunlight.Count; i++)
                {
                    if (!Fin(Sunlight[i].Share) || !Fin(Sunlight[i].Value)) bad.Add($"SUNLIGHT row {i}: not two finite numbers");
                    if (i > 0 && !(Sunlight[i].Share > Sunlight[i - 1].Share)) bad.Add($"SUNLIGHT row {i}: its share {Num(Sunlight[i].Share)} does not rise above row {i - 1}'s {Num(Sunlight[i - 1].Share)} (the program divides by the step)");
                }
            var featureNames = new HashSet<string>();
            if (Features.Count == 0) bad.Add("FEATURES is empty");
            foreach (var kv in Features)
            {
                string n = kv.Key; var f = kv.Value;
                if (string.IsNullOrWhiteSpace(n)) bad.Add("FEATURES: a feature has no name");
                if (!featureNames.Add(n)) bad.Add($"FEATURES: '{n}' twice");
                foreach (var (k, v) in new[] { ("base", f.Base), ("out", f.Out), ("sun", f.Sun), ("sea", f.Sea), ("sea_reach_m", f.SeaReachM), ("at_world_size", f.AtWorldSize), ("exponent", f.Exponent) })
                    if (!Fin(v)) bad.Add($"FEATURES.{n}.{k} is not a finite number");
                foreach (var (k, v) in new[] { ("in_sea", f.InSea), ("low", f.Low), ("high", f.High) })
                    if (v.HasValue && !Fin(v.Value)) bad.Add($"FEATURES.{n}.{k} is not a finite number (or null)");
                var seen = new HashSet<string>();
                foreach (var ew in f.Elements)
                {
                    if (!elementNames.Contains(ew.Key)) bad.Add($"FEATURES.{n}.elements: '{ew.Key}' is not an element of ELEMENTS");
                    if (!seen.Add(ew.Key)) bad.Add($"FEATURES.{n}.elements: '{ew.Key}' twice");
                    if (!Fin(ew.Value)) bad.Add($"FEATURES.{n}.elements.{ew.Key} is not a finite number");
                }
            }
            return bad;
        }

        // ------------------------------------------------------------------ editing by path, as text

        /// Every path the viewer offers for editing, grouped as the program groups them:
        ///   LAYOUT.&lt;key&gt; (12); FEATURES.&lt;feature&gt;.&lt;key&gt; (11 a feature) and FEATURES.&lt;feature&gt;.elements (its weights);
        ///   ELEMENTS.&lt;element&gt; (its colours); SUNLIGHT.&lt;row&gt; ("share value"); NAMES (the twelve, in order; NAMES.&lt;i&gt; also
        ///   renames one).
        public IEnumerable<string> EditablePaths()
        {
            foreach (var k in LayoutKeys) yield return "LAYOUT." + k;
            foreach (var f in Features)
            {
                foreach (var k in FeatureKeys) yield return $"FEATURES.{f.Key}.{k}";
                yield return $"FEATURES.{f.Key}.elements";
            }
            foreach (var e in Elements) yield return "ELEMENTS." + e.Key;
            for (int i = 0; i < Sunlight.Count; i++) yield return "SUNLIGHT." + i.ToString(CultureInfo.InvariantCulture);
            yield return "NAMES";
        }

        public static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        public static string Num(double? v) => v.HasValue ? Num(v.Value) : "null";

        public string GetText(string path)
        {
            var p = path.Split('.');
            switch (p[0])
            {
                case "LAYOUT": return LayoutText(p[1]);
                case "FEATURES":
                {
                    var f = Feature(p[1]) ?? throw new KeyNotFoundException(path);
                    if (p.Length == 3 && p[2] == "elements") return string.Join(", ", f.Elements.Select(e => e.Key + " " + Num(e.Value)));
                    if (p.Length == 4 && p[2] == "elements") return Num(f.Elements.First(e => e.Key == p[3]).Value);
                    return FeatureText(f, p[2]);
                }
                case "ELEMENTS": return string.Join(", ", ElementColours(p[1]));
                case "SUNLIGHT": { var r = Sunlight[int.Parse(p[1], CultureInfo.InvariantCulture)]; return Num(r.Share) + " " + Num(r.Value); }
                case "NAMES": return p.Length == 1 ? string.Join(", ", Names) : Names[int.Parse(p[1], CultureInfo.InvariantCulture)];
            }
            throw new KeyNotFoundException(path);
        }

        private string LayoutText(string key)
        {
            var L = Layout;
            switch (key)
            {
                case "rim_m": return Num(L.RimM);
                case "wheel_reach": return Num(L.WheelReach);
                case "world_ela_deg": return Num(L.WorldElaDeg);
                case "clockwise": return L.Clockwise ? "true" : "false";
                case "ela_toward_pole": return L.ElaTowardPole ? "true" : "false";
                case "smallest_wheel_m": return Num(L.SmallestWheelM);
                case "edge_blend": return Num(L.EdgeBlend);
                case "hub_blend": return Num(L.HubBlend);
                case "rim_blend": return Num(L.RimBlend);
                case "shore_blend": return Num(L.ShoreBlend);
                case "lod_gone": return Num(L.LodGone);
                case "lod_full": return Num(L.LodFull);
            }
            throw new KeyNotFoundException("LAYOUT." + key);
        }

        private static string FeatureText(WheelFeature f, string key)
        {
            switch (key)
            {
                case "unit": return f.Unit;
                case "base": return Num(f.Base);
                case "out": return Num(f.Out);
                case "sun": return Num(f.Sun);
                case "sea": return Num(f.Sea);
                case "sea_reach_m": return Num(f.SeaReachM);
                case "in_sea": return Num(f.InSea);
                case "at_world_size": return Num(f.AtWorldSize);
                case "exponent": return Num(f.Exponent);
                case "low": return Num(f.Low);
                case "high": return Num(f.High);
            }
            throw new KeyNotFoundException(key);
        }

        private static bool TryNumber(string text, out double v) =>
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        private static bool TryNullable(string text, out double? v)
        {
            v = null;
            string t = text.Trim();
            if (t.Length == 0 || t.Equals("null", StringComparison.OrdinalIgnoreCase) || t.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
            if (!TryNumber(t, out double x)) return false;
            v = x;
            return true;
        }

        private static bool TryBool(string text, out bool v)
        {
            string t = text.Trim().ToLowerInvariant();
            v = t == "true" || t == "1" || t == "yes";
            return v || t == "false" || t == "0" || t == "no";
        }

        private static List<string> SplitList(string text) => text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

        /// Sets one path from text on a copy and validates the copy as a whole. Returns null and the new settings when it is kept;
        /// otherwise the reason, and `updated` is null (this object never changes).
        public string TrySet(string path, string text, out WheelConfig updated)
        {
            updated = null;
            text = text ?? "";
            var c = Clone();
            var p = path.Split('.');
            try
            {
                switch (p[0])
                {
                    case "LAYOUT":
                    {
                        if (p.Length != 2 || !LayoutKeys.Contains(p[1])) return $"no setting {path}";
                        var L = c.Layout;
                        if (p[1] == "clockwise" || p[1] == "ela_toward_pole")
                        {
                            if (!TryBool(text, out bool b)) return $"{path} takes true or false, not '{text}'";
                            if (p[1] == "clockwise") L.Clockwise = b; else L.ElaTowardPole = b;
                            break;
                        }
                        if (!TryNumber(text, out double v)) return $"{path} takes a number, not '{text}'";
                        switch (p[1])
                        {
                            case "rim_m": L.RimM = v; break;
                            case "wheel_reach": L.WheelReach = v; break;
                            case "world_ela_deg": L.WorldElaDeg = v; break;
                            case "smallest_wheel_m": L.SmallestWheelM = v; break;
                            case "edge_blend": L.EdgeBlend = v; break;
                            case "hub_blend": L.HubBlend = v; break;
                            case "rim_blend": L.RimBlend = v; break;
                            case "shore_blend": L.ShoreBlend = v; break;
                            case "lod_gone": L.LodGone = v; break;
                            case "lod_full": L.LodFull = v; break;
                        }
                        break;
                    }
                    case "FEATURES":
                    {
                        if (p.Length < 3) return $"no setting {path}";
                        var f = c.Feature(p[1]);
                        if (f == null) return $"no feature '{p[1]}'";
                        if (p[2] == "elements")
                        {
                            if (p.Length == 4)
                            {
                                int i = f.Elements.FindIndex(e => e.Key == p[3]);
                                if (i < 0) return $"{p[1]} has no weight for '{p[3]}' (edit FEATURES.{p[1]}.elements to add one)";
                                if (!TryNumber(text, out double w)) return $"{path} takes a number, not '{text}'";
                                f.Elements[i] = new KeyValuePair<string, double>(p[3], w);
                                break;
                            }
                            // "Fire 1, Water -1": every weight of the feature, in order (an element left out has no weight)
                            var list = new List<KeyValuePair<string, double>>();
                            foreach (var item in SplitList(text))
                            {
                                var parts = item.Split(new[] { ' ', ':', '=' }, StringSplitOptions.RemoveEmptyEntries);
                                if (parts.Length != 2 || !TryNumber(parts[1], out double w)) return $"{path}: '{item}' is not 'Element weight'";
                                list.Add(new KeyValuePair<string, double>(parts[0], w));
                            }
                            f.Elements = list;
                            break;
                        }
                        if (p.Length != 3 || !FeatureKeys.Contains(p[2])) return $"no setting {path}";
                        if (p[2] == "unit") { f.Unit = text.Trim(); break; }
                        if (NullableFeatureKeys.Contains(p[2]))
                        {
                            if (!TryNullable(text, out double? nv)) return $"{path} takes a number or null, not '{text}'";
                            if (p[2] == "in_sea") f.InSea = nv; else if (p[2] == "low") f.Low = nv; else f.High = nv;
                            break;
                        }
                        if (!TryNumber(text, out double fv)) return $"{path} takes a number, not '{text}'";
                        switch (p[2])
                        {
                            case "base": f.Base = fv; break;
                            case "out": f.Out = fv; break;
                            case "sun": f.Sun = fv; break;
                            case "sea": f.Sea = fv; break;
                            case "sea_reach_m": f.SeaReachM = fv; break;
                            case "at_world_size": f.AtWorldSize = fv; break;
                            case "exponent": f.Exponent = fv; break;
                        }
                        break;
                    }
                    case "ELEMENTS":
                    {
                        if (p.Length != 2) return $"no setting {path}";
                        int i = c.Elements.FindIndex(e => e.Key == p[1]);
                        var colours = SplitList(text);
                        if (i < 0) c.Elements.Add(new KeyValuePair<string, List<string>>(p[1], colours)); // a new element
                        else c.Elements[i] = new KeyValuePair<string, List<string>>(p[1], colours);
                        break;
                    }
                    case "SUNLIGHT":
                    {
                        if (p.Length != 2 || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int i) || i < 0 || i >= c.Sunlight.Count) return $"no setting {path}";
                        var parts = text.Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length != 2 || !TryNumber(parts[0], out double share) || !TryNumber(parts[1], out double value)) return $"{path} takes 'share value', not '{text}'";
                        c.Sunlight[i] = (share, value);
                        break;
                    }
                    case "NAMES":
                    {
                        // NAMES: the whole list at once ("Ela, Biz, ..."), so the colours can be put in another order; NAMES.<i>: one
                        // colour renamed. A colour given a NEW name in its own place keeps its elements (ELEMENTS follows the rename);
                        // a list in another order keeps every element's colours by name.
                        List<string> next;
                        if (p.Length == 1) next = SplitList(text);
                        else if (p.Length == 2 && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < c.Names.Count)
                        { next = new List<string>(c.Names); next[i] = text.Trim(); }
                        else return $"no setting {path}";
                        var old = c.Names;
                        if (next.Count == old.Count)
                            for (int q = 0; q < old.Count; q++)
                                if (next[q] != old[q] && !next.Contains(old[q]) && !old.Contains(next[q]))
                                    for (int e = 0; e < c.Elements.Count; e++)
                                        c.Elements[e] = new KeyValuePair<string, List<string>>(c.Elements[e].Key, c.Elements[e].Value.Select(n => n == old[q] ? next[q] : n).ToList());
                        c.Names = next;
                        break;
                    }
                    default: return $"no setting {path}";
                }
            }
            catch (Exception e) { return $"{path}: {e.Message}"; }
            var bad = c.Validate();
            if (bad.Count > 0) return string.Join("; ", bad);
            updated = c;
            return null;
        }

        /// Adds a feature named `name`, a copy of `from` (the card: "adds a feature as one new entry").
        public string TryAddFeature(string name, string from, out WheelConfig updated)
        {
            updated = null;
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Contains(".")) return "a new feature needs a name without dots";
            if (Feature(name) != null) return $"'{name}' already exists";
            var src = Feature(from);
            if (src == null) return $"no feature '{from}' to copy";
            var c = Clone();
            c.Features.Add(new KeyValuePair<string, WheelFeature>(name, src.Clone()));
            var bad = c.Validate();
            if (bad.Count > 0) return string.Join("; ", bad);
            updated = c;
            return null;
        }

        // ------------------------------------------------------------------ JSON, in the program's own shape

        /// The settings as JSON shaped like the program's own dictionaries (LAYOUT, NAMES, ELEMENTS, SUNLIGHT, FEATURES).
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"LAYOUT\": {");
            sb.Append(string.Join(",", LayoutKeys.Select(k => $"\n    \"{k}\": {LayoutText(k)}")));
            sb.Append("\n  },\n  \"NAMES\": [").Append(string.Join(", ", Names.Select(Q))).Append("],\n  \"ELEMENTS\": {");
            sb.Append(string.Join(",", Elements.Select(e => $"\n    {Q(e.Key)}: [{string.Join(", ", e.Value.Select(Q))}]")));
            sb.Append("\n  },\n  \"SUNLIGHT\": [").Append(string.Join(", ", Sunlight.Select(r => $"[{Num(r.Share)}, {Num(r.Value)}]"))).Append("],\n  \"FEATURES\": {");
            sb.Append(string.Join(",", Features.Select(kv =>
            {
                var f = kv.Value;
                return $"\n    {Q(kv.Key)}: {{\"unit\": {Q(f.Unit)}, \"base\": {Num(f.Base)}, \"out\": {Num(f.Out)}, \"sun\": {Num(f.Sun)}, \"sea\": {Num(f.Sea)}, \"sea_reach_m\": {Num(f.SeaReachM)}, \"in_sea\": {Num(f.InSea)}, " +
                       $"\"elements\": {{{string.Join(", ", f.Elements.Select(e => Q(e.Key) + ": " + Num(e.Value)))}}}, \"at_world_size\": {Num(f.AtWorldSize)}, \"exponent\": {Num(f.Exponent)}, \"low\": {Num(f.Low)}, \"high\": {Num(f.High)}}}";
            })));
            sb.Append("\n  }\n}\n");
            return sb.ToString();
        }

        /// A JSON string: the backslash, the quote and every control character escaped (round 35 review: a unit typed with a tab or a
        /// newline through TrySet made JSON that FromJson then refused).
        private static string Q(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        /// Reads settings written by ToJson (or by hand in the same shape); null and the reason on any fault.
        public static WheelConfig FromJson(string json, out string error)
        {
            error = null;
            try
            {
                var root = MiniJson.Parse(json) as Dictionary<string, object> ?? throw new FormatException("not a JSON object");
                var c = Reference();
                var lay = (Dictionary<string, object>)root["LAYOUT"];
                foreach (var k in LayoutKeys)
                {
                    object v = lay[k];
                    if (k == "clockwise") c.Layout.Clockwise = (bool)v;
                    else if (k == "ela_toward_pole") c.Layout.ElaTowardPole = (bool)v;
                    else c.SetLayoutNumber(k, Convert.ToDouble(v, CultureInfo.InvariantCulture));
                }
                c.Names = ((List<object>)root["NAMES"]).Select(o => (string)o).ToList();
                c.Elements = ((Dictionary<string, object>)root["ELEMENTS"]).Select(kv => new KeyValuePair<string, List<string>>(kv.Key, ((List<object>)kv.Value).Select(o => (string)o).ToList())).ToList();
                c.Sunlight = ((List<object>)root["SUNLIGHT"]).Select(o => { var r = (List<object>)o; return (Convert.ToDouble(r[0], CultureInfo.InvariantCulture), Convert.ToDouble(r[1], CultureInfo.InvariantCulture)); }).ToList();
                c.Features = new List<KeyValuePair<string, WheelFeature>>();
                foreach (var kv in (Dictionary<string, object>)root["FEATURES"])
                {
                    var d = (Dictionary<string, object>)kv.Value;
                    double D(string k) => Convert.ToDouble(d[k], CultureInfo.InvariantCulture);
                    double? N(string k) => d[k] == null ? (double?)null : Convert.ToDouble(d[k], CultureInfo.InvariantCulture);
                    c.Features.Add(new KeyValuePair<string, WheelFeature>(kv.Key, new WheelFeature
                    {
                        Unit = (string)d["unit"], Base = D("base"), Out = D("out"), Sun = D("sun"), Sea = D("sea"), SeaReachM = D("sea_reach_m"), InSea = N("in_sea"),
                        Elements = ((Dictionary<string, object>)d["elements"]).Select(e => new KeyValuePair<string, double>(e.Key, Convert.ToDouble(e.Value, CultureInfo.InvariantCulture))).ToList(),
                        AtWorldSize = D("at_world_size"), Exponent = D("exponent"), Low = N("low"), High = N("high"),
                    }));
                }
                var bad = c.Validate();
                if (bad.Count > 0) throw new FormatException(string.Join("; ", bad));
                return c;
            }
            catch (Exception e) { error = e.Message; return null; }
        }

        private void SetLayoutNumber(string key, double v)
        {
            var L = Layout;
            switch (key)
            {
                case "rim_m": L.RimM = v; break;
                case "wheel_reach": L.WheelReach = v; break;
                case "world_ela_deg": L.WorldElaDeg = v; break;
                case "smallest_wheel_m": L.SmallestWheelM = v; break;
                case "edge_blend": L.EdgeBlend = v; break;
                case "hub_blend": L.HubBlend = v; break;
                case "rim_blend": L.RimBlend = v; break;
                case "shore_blend": L.ShoreBlend = v; break;
                case "lod_gone": L.LodGone = v; break;
                case "lod_full": L.LodFull = v; break;
            }
        }
    }
}
