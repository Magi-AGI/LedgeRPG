using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using LedgeRPG.Wheel;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeRPG
{
    /// Round 35: the feature explorer's self-test (launch with WheelExplorer.FlagArg and FlagArg). It drives the explorer through the
    /// PRODUCTION input path: a virtual Mouse and Keyboard added to the Input System, whose queued events (pointer, clicks, the wheel,
    /// drags, keys, typed characters) the explorer reads through Mouse.current, Keyboard.current and Keyboard.onTextInput exactly as
    /// it reads a hand. Targets are aimed at from the explorer's own layout (a control's rectangle) and from the plan geometry
    /// (a place's screen point), never from the code under test's answer. It is not a hardware mouse: device routing and the feel
    /// stay the owner's to judge. With a GPU (no -nographics) named frames are rendered offscreen at 1280 x 720 and saved as PNG;
    /// headless runs check the same input path and numbers without pixels. Exit 0 only if every check passes.
    public sealed class WheelExplorerSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--wheel-selftest";
        public const string OutArg = "--wheel-selftest-out";
        public const string CaptureArg = "--wheel-selftest-capture";
        private const string LogPrefix = "[WheelExplorerSelfTest] ";
        public const int Width = 1280, Height = 720;
        public const float TimeoutSeconds = 1800f;
        public const string CsvSha256 = "69e4c339bcd192c03ba988531dc2f796358bed041ca8b5d9e5a43a159f7c6b94";
        private static readonly string[] FeatureNames = { "earth_width", "volcanic_activity", "temperature", "humidity", "storminess", "metal" };

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class CaptureRecord { public string name, file, note, feature, view; public int frame, renderCount, mapPixels, distinctColours, deepest; public double renderMs, smallestWheelM, low, high; }
        [Serializable] public class PairRecord { public string name, setting, before, after, beforeFile, afterFile, viewBefore, viewAfter, feature; public bool viewKept; public int valuesCompared, valuesChanged, mapPixelsCompared, mapPixelsChanged; public double maxValueChange; }
        [Serializable] public class SweepRecord { public string path, typed, readBack, feature; public bool applied, othersUnchanged, drawnWithIt, undone; public int valuesChanged; }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, screen, settingsFile;
            public bool isBatchMode;
            public int exitCode;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<CaptureRecord> captures = new List<CaptureRecord>();
            public List<PairRecord> pairs = new List<PairRecord>();
            public List<SweepRecord> sweep = new List<SweepRecord>();
            public List<string> parity = new List<string>();
            public List<string> timings = new List<string>();
            public List<string> steps = new List<string>();
            public List<string> observations = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath, _captureDir;
        private bool _finished;
        private float _deadline;
        private WheelExplorer _e;
        private Camera _cam;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private bool _manualPump, _pumpPending;
        private RenderTexture _target;
        private Texture2D _full;
        private bool _gpu;
        private Vector2 _pointer = Parked;
        private static readonly Vector2 Parked = new Vector2(-10f, -10f);
        private readonly Dictionary<string, Color32[]> _frames = new Dictionary<string, Color32[]>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(WheelExplorerSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<WheelExplorerSelfTest>();
            t._outPath = Arg(args, OutArg);
            t._captureDir = Arg(args, CaptureArg);
            t._report.commandLine = string.Join(" ", args);
        }

        private static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            if (type != LogType.Log && _report.errorsLogged.Count < 40) _report.errorsLogged.Add(type + ": " + condition);
        }

        private void Update()
        {
            if (_manualPump && _pumpPending) { _pumpPending = false; InputSystem.Update(); }
            if (!_finished && Time.realtimeSinceStartup > _deadline) Finish(3, $"timed out after {TimeoutSeconds}s");
        }

        private void Add(string name, bool pass, string detail)
        {
            _report.checks.Add(new Check { name = name, pass = pass, detail = detail });
            Log((pass ? "PASS " : "FAIL ") + name + " :: " + detail);
        }

        private void Step(string what) { _report.steps.Add($"[{Time.realtimeSinceStartup:0.0}s] {what}"); Log("STEP " + what); }

        private WheelConfig C => _e.Config;
        private static string V(WheelViewRect v) => $"centre ({v.CentreX:0.###}, {v.CentreY:0.###}) m, width {v.WidthM:0.###} m, {v.Pixels} px, cell {v.CellM:0.###} m";

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            _report.unityVersion = Application.unityVersion;
            _report.isBatchMode = Application.isBatchMode;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _gpu = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            while (!_finished)
            {
                _e = FindAnyObjectByType<WheelExplorer>();
                if (_e != null && _e.Ready) break;
                yield return null;
            }
            if (_finished) yield break;
            _cam = _e.ViewCamera;
            _report.settingsFile = _e.SettingsFile;
            _mouse = InputSystem.AddDevice<Mouse>("WheelSelfTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("WheelSelfTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            if (_gpu)
            {
                _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                _target.Create();
                _cam.targetTexture = _target;
                _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                var canvas = _e.HudCanvas;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = _cam;
                canvas.planeDistance = 1f;
            }
            QueueMouse(Parked);
            yield return Frames(4);
            yield return Idle();
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}; canvas scale {_e.HudCanvas.scaleFactor:0.###}; map {_e.View.Pixels} px; GPU frames {(_gpu ? "on (offscreen 1280x720)" : "off (-nographics)")}";

            yield return Parity();
            yield return Convention();
            yield return EveryFeatureOverTheFace();
            yield return PointerAndPick();
            yield return ZoomToTheOuterWheel();
            yield return FeatureEditAtTheZoom();
            yield return LayoutEditOverTheFace();
            yield return OtherEditsThroughTheScreen();
            yield return ReviewFixesThroughTheScreen();
            yield return EveryPathTypedThroughTheScreen();
            Coverage();

            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? "" : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ 1. the port in the player (Mono): the card's 47 places

        private IEnumerator Parity()
        {
            Step("the 47 test places, in the player's runtime");
            var asset = Resources.Load<TextAsset>("LedgeRPG/ledge_wheel_test_places");
            if (asset == null) { Add("the card's test places ship in the player", false, "Resources/LedgeRPG/ledge_wheel_test_places missing"); yield break; }
            string sha;
            using (var h = SHA256.Create()) sha = string.Concat(h.ComputeHash(asset.bytes).Select(b => b.ToString("x2")));
            var lines = asset.text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            var c = WheelConfig.Reference();
            int rows = 0, zone = 0, combo = 0, radiusText = 0, radiusRows = 0, featureText = 0, featureCells = 0, nulls = 0;
            var maxRel = new double[6];
            var maxRelRow = new int[6];
            var bad = new List<string>();
            foreach (var line in lines.Skip(1))
            {
                var f = line.Split(',');
                rows++;
                double x = double.Parse(f[1], CultureInfo.InvariantCulture), y = double.Parse(f[2], CultureInfo.InvariantCulture), cell = double.Parse(f[3], CultureInfo.InvariantCulture);
                var s = LedgeWheel.Sample(x, y, cell, c);
                if (LedgeWheel.ZoneName(s.Zone) == f[4]) zone++; else bad.Add($"row {f[0]} zone");
                if (s.Combination == f[5]) combo++; else bad.Add($"row {f[0]} combination {s.Combination}");
                if (f[6].Length > 0) { radiusRows++; if (s.SmallestRadiusM.ToString("F6", CultureInfo.InvariantCulture) == f[6]) radiusText++; else bad.Add($"row {f[0]} radius"); }
                for (int k = 0; k < 6; k++)
                {
                    double? v = LedgeWheel.Feature(FeatureNames[k], x, y, cell, c);
                    string want = f[7 + k];
                    if (want.Length == 0) { if (!v.HasValue) nulls++; else bad.Add($"row {f[0]} {FeatureNames[k]} not null"); continue; }
                    featureCells++;
                    if (!v.HasValue) { bad.Add($"row {f[0]} {FeatureNames[k]} null"); continue; }
                    if (v.Value.ToString("F9", CultureInfo.InvariantCulture) == want) featureText++; else bad.Add($"row {f[0]} {FeatureNames[k]} {v.Value:R} vs {want}");
                    double e = double.Parse(want, CultureInfo.InvariantCulture);
                    if (e != 0.0) { double rel = Math.Abs(v.Value - e) / Math.Abs(e); if (rel > maxRel[k]) { maxRel[k] = rel; maxRelRow[k] = int.Parse(f[0], CultureInfo.InvariantCulture); } }
                }
                if (rows % 10 == 0) yield return null;
            }
            for (int k = 0; k < 6; k++) _report.parity.Add($"{FeatureNames[k]}: max relative residual against the file as printed {maxRel[k]:0.00E+00} (row {maxRelRow[k]})");
            Add("the player's runtime reproduces the card's 47 test places: zone and combination identical, the radius and the six features identical when printed as the file prints them, no data beyond the rim",
                sha == CsvSha256 && rows == 47 && zone == 47 && combo == 47 && radiusRows == 42 && radiusText == 42 && featureCells == 276 && featureText == 276 && nulls == 6,
                $"file sha256 {sha}; rows {rows}; zone {zone}/47; combination {combo}/47; radius {radiusText}/{radiusRows}; features {featureText}/{featureCells}; no data {nulls}/6" +
                (bad.Count > 0 ? "; MISMATCHES " + string.Join(", ", bad.Take(10)) : ""));
            // round 35 review (BLK-1): at this off-axis rim point Python's math.hypot gives 16000000.000000002, so the program says no data;
            // the plain sqrt(x*x + y*y) gave 16000000.0 and the port said sea
            double rx = 14881558.097439136, ry = 5877008.473070607;
            double rd = LedgeWheel.Hypot(rx, ry);
            bool allNull = FeatureNames.All(n => !LedgeWheel.Feature(n, rx, ry, 0.0, c).HasValue);
            Add("in the player's runtime the review's rim point is beyond the rim, as in the program: math.hypot's distance, no data for all six features",
                BitConverter.DoubleToInt64Bits(rd) == BitConverter.DoubleToInt64Bits(16000000.000000002) && allNull && LedgeWheel.Sample(rx, ry, 0.0, c).Zone == LedgeWheel.Zone.Off,
                $"distance {rd:R} m (Python 16000000.000000002); all six null {allNull}");
        }

        // ------------------------------------------------------------------ 2. the convention on the screen

        private IEnumerator Convention()
        {
            Step("the orientation: Ela's wedge up");
            var L = C.Layout;
            double reach = L.RimM * L.WheelReach;
            var up = LedgeWheel.Sample(0, 0.5 * reach, 0, C);
            var right = LedgeWheel.Sample(0.5 * reach, 0, 0, C);
            var sUp = _e.ScreenOf(0, 0.5 * reach);
            var sCentre = _e.ScreenOf(0, 0);
            string title = _e.TitleText;
            Add("the screen shows the source's orientation: +y up on the screen, Ela's wedge (world_ela_deg 90) at the top, and the HUD says so",
                up.Address.Length > 0 && up.Address[0] == "Ela" && sUp.y > sCentre.y + 100 && Mathf.Abs(sUp.x - sCentre.x) < 1f &&
                title.Contains("+x right, +y up") && title.Contains("world_ela_deg = 90 deg") && title.Contains("90 = up"),
                $"halfway up from the pole the world wheel's sector is {string.Join("+", up.Address.Take(1))}; halfway right it is {string.Join("+", right.Address.Take(1))}; " +
                $"that place is drawn at screen {sUp} against the pole at {sCentre}; HUD: \"{title.Replace("\n", " / ")}\"");
            yield return null;
        }

        // ------------------------------------------------------------------ 3. every feature over the whole face

        private readonly Dictionary<string, WheelImage> _overview = new Dictionary<string, WheelImage>();

        private IEnumerator EveryFeatureOverTheFace()
        {
            Step("each of the six features over the whole northern face, chosen with its button");
            var face = WheelViewRect.FullFace(C, _e.View.Pixels);
            for (int i = 0; i < FeatureNames.Length; i++)
            {
                string name = FeatureNames[i];
                yield return ClickControl("feature:" + name);
                yield return Idle();
                var img = _e.Shown;
                var f = C.Feature(name);
                int wheels = 0, sea = 0, off = 0, pale = 0, checker = 0;
                for (int a = 0; a < img.Zone.Length; a++)
                {
                    if (img.Zone[a] == WheelRender.ZoneWheels) wheels++;
                    else if (img.Zone[a] == WheelRender.ZoneSea) { sea++; if (img.Rgba[a * 4] == WheelRender.SeaRgb[0] && img.Rgba[a * 4 + 1] == WheelRender.SeaRgb[1] && img.Rgba[a * 4 + 2] == WheelRender.SeaRgb[2]) pale++; }
                    else { off++; if (img.Rgba[a * 4] == WheelRender.NoDataA[0] || img.Rgba[a * 4] == WheelRender.NoDataB[0] || img.Rgba[a * 4] == WheelRender.RimRgb[0]) checker++; }
                }
                bool sameView = Same(_e.View, face) && Same(img.View, face);
                string legend = _e.LegendText;
                _overview[name] = img;
                Add($"feature button '{name}': the whole face drawn for it on its own scale, the sea {(f.InSea.HasValue ? "pale (a feature of the land)" : "coloured (it carries on at sea)")}, beyond the rim no data, the range and unit in the legend",
                    _e.FeatureName == name && img.Feature == name && sameView && img.SeaPale == f.InSea.HasValue && wheels > 0 && sea > 0 && off > 0 &&
                    (f.InSea.HasValue ? pale > sea * 0.9 : pale == 0) && checker > off * 0.9 && legend.Contains(f.Unit) && img.Max > img.Min,
                    $"view {V(img.View)}; pixels among the wheels {wheels}, at sea {sea} (pale {pale}), beyond the rim {off} (checker or rim {checker}); range {img.Min:G6} to {img.Max:G6} {f.Unit}; legend \"{legend}\"; drawn in {img.Milliseconds:0} ms");
                _report.timings.Add($"whole face, {name}: {img.View.Pixels} px in {img.Milliseconds:0} ms (the player's runtime, {Environment.ProcessorCount} logical processors)");
                yield return Capture($"a{i + 1}-{name}-north-face", $"the whole northern face, {name}, chosen with its button; each map on its own scale");
            }
        }

        // ------------------------------------------------------------------ 4. the pointer's readout and a picked place

        private IEnumerator PointerAndPick()
        {
            Step("the pointer's readout and a picked place");
            yield return ClickControl("feature:temperature");
            yield return Idle();
            var (ex, ey, er) = EastOuterWheel();
            // a place in the east outer wheel, aimed at from the geometry
            var at = _e.ScreenOf(ex, ey);
            yield return MoveTo(at);
            yield return Frames(2);
            _e.PlanAt(at, _e.View, out double px, out double py);
            double? v = LedgeWheel.Feature("temperature", px, py, _e.View.CellM, C);
            string want = v.Value.ToString("G7", CultureInfo.InvariantCulture);
            string readout = _e.ReadoutText;
            Add("the pointer's readout is the library's value at the place under the pointer, with the cube asked about being this view's pixel, in the feature's unit",
                readout.Contains("Pointer: x") && readout.Contains("temperature = " + want + " [relative]") && Math.Abs(px - ex) < _e.View.CellM && Math.Abs(py - ey) < _e.View.CellM,
                $"pointer at {at} over plan ({px:0}, {py:0}) m; library {want}; readout \"{readout.Split('\n').FirstOrDefault()} / {readout.Split('\n').Skip(1).FirstOrDefault()} / {readout.Split('\n').Skip(2).FirstOrDefault()}\"");
            yield return Click();
            yield return Frames(2);
            bool picked = _e.HasPick && Math.Abs(_e.PickX - px) < 1e-6 * Math.Max(1, Math.Abs(px)) + 1 && Math.Abs(_e.PickY - py) < 1e-6 * Math.Max(1, Math.Abs(py)) + 1;
            Add("a click on the map (no drag) picks that place, and the readout keeps it", picked && _e.ReadoutText.Contains("Picked: x"),
                $"picked ({_e.PickX:0}, {_e.PickY:0}) m; readout \"{_e.ReadoutText.Split('\n').Skip(3).FirstOrDefault()}\"");
            yield return MoveTo(new Vector2(at.x, at.y));
            yield return Capture("a0-temperature-north-face-picked", "the whole face, temperature, with the east outer wheel's centre picked (the pink cross): the region zoomed into next");
        }

        private (double X, double Y, double R) EastOuterWheel()
        {
            var L = C.Layout;
            double reach = L.RimM * L.WheelReach;
            return (reach * LedgeWheel.ChildDist, 0.0, reach * LedgeWheel.ChildSize); // Ela up, clockwise: sector 3's centre line is +x
        }

        // ------------------------------------------------------------------ 5. zoom to one outer wheel with the wheel, then a drag

        private WheelImage _wheelTemperature, _wheelVolcanic, _closerVolcanic;

        private IEnumerator ZoomToTheOuterWheel()
        {
            Step("the wheel zooms at the pointer into the east outer wheel; a drag centres it");
            var (ex, ey, er) = EastOuterWheel();
            double target = 2.2 * er;
            var at = _e.ScreenOf(ex, ey);
            yield return MoveTo(at);
            int notches = 0;
            while (_e.View.WidthM > target * 1.0001 && notches < 40) { yield return Notch(1f); notches++; }
            _e.PlanAt(at, _e.View, out double ux, out double uy);
            Add("each wheel notch zooms in at the pointer: the place under the pointer stays under it",
                notches > 0 && Math.Abs(ux - ex) < 1.5 * _e.View.CellM && Math.Abs(uy - ey) < 1.5 * _e.View.CellM,
                $"{notches} notches; view now {V(_e.View)}; under the pointer ({ux:0}, {uy:0}) m against the wheel's centre ({ex:0}, {ey:0}) m");
            // drag the wheel's centre to the middle of the map
            var middle = MapCentreScreen();
            yield return Drag(at, middle);
            yield return Idle();
            Add("a left drag pans the map: the wheel's centre is now in the middle of the map",
                Math.Abs(_e.View.CentreX - ex) < 2.0 * _e.View.CellM && Math.Abs(_e.View.CentreY - ey) < 2.0 * _e.View.CellM && _e.HasPick,
                $"view {V(_e.View)}; the wheel's centre ({ex:0}, {ey:0}) m; the drag did not pick (the pick from before stays)");
            _wheelTemperature = _e.Shown;
            var over = _overview["temperature"];
            Add("zoomed in, the map is recomputed at the new scale: smaller wheels come in (not an enlarged picture)",
                _wheelTemperature.SmallestRadiusCountedM < over.SmallestRadiusCountedM / 4 && _wheelTemperature.MaxDepth >= over.MaxDepth && SameView(_wheelTemperature.View, _e.View),
                $"whole face: {over.View.CellM:0} m a pixel, smallest wheel counted {over.SmallestRadiusCountedM:0} m, deepest combination {over.MaxDepth}; " +
                $"the outer wheel: {_wheelTemperature.View.CellM:0} m a pixel, smallest wheel counted {_wheelTemperature.SmallestRadiusCountedM:0} m, deepest {_wheelTemperature.MaxDepth}; drawn in {_wheelTemperature.Milliseconds:0} ms");
            yield return Capture("b1-temperature-outer-wheel", "the east outer wheel (the region picked in a0), temperature: zoomed with the wheel and centred with a drag");
            var keep = _e.View;
            yield return ClickControl("feature:volcanic_activity");
            yield return Idle();
            _wheelVolcanic = _e.Shown;
            var overV = _overview["volcanic_activity"];
            Add("changing the feature keeps the zoom and pan", SameView(_e.View, keep) && _e.FeatureName == "volcanic_activity" && SameView(_wheelVolcanic.View, keep),
                $"view before {V(keep)}; after {V(_e.View)}");
            Add("volcanic activity (every size of wheel alike) zoomed: smaller wheels come in",
                _wheelVolcanic.SmallestRadiusCountedM < overV.SmallestRadiusCountedM / 4 && _wheelVolcanic.MaxDepth >= overV.MaxDepth,
                $"whole face: smallest wheel counted {overV.SmallestRadiusCountedM:0} m, deepest {overV.MaxDepth}; the outer wheel: {_wheelVolcanic.SmallestRadiusCountedM:0} m, deepest {_wheelVolcanic.MaxDepth}");
            _report.timings.Add($"the outer wheel, volcanic_activity: {_wheelVolcanic.View.Pixels} px in {_wheelVolcanic.Milliseconds:0} ms");
            yield return Capture("b2-volcanic-outer-wheel", "the same east outer wheel, volcanic activity (the figure's inset h): the feature changed with its button, the view kept");
        }

        // ------------------------------------------------------------------ 6. one FEATURES setting typed, at the zoom

        private IEnumerator FeatureEditAtTheZoom()
        {
            Step("FEATURES.volcanic_activity.exponent 0 -> 0.5, typed at the zoom");
            yield return ClickControl("tab:FEATURE");
            yield return CapturePair("c2", "FEATURES.volcanic_activity.exponent", "0.5", "volcanic_activity",
                "the east outer wheel, volcanic activity", () => C.Feature("volcanic_activity").Exponent == 0.5);
            // the closer zoom, with the program's own settings back (Undo)
            yield return ClickControl("action:undo");
            yield return Idle();
            yield return MoveTo(MapCentreScreen());
            for (int i = 0; i < 9; i++) yield return Notch(1f);
            yield return Idle();
            _closerVolcanic = _e.Shown;
            Add("zooming further brings in smaller wheels again",
                C.Feature("volcanic_activity").Exponent == 0.0 && _closerVolcanic.SmallestRadiusCountedM < _wheelVolcanic.SmallestRadiusCountedM / 4,
                $"view {V(_e.View)}; smallest wheel counted {_closerVolcanic.SmallestRadiusCountedM:0} m (the outer wheel's view {_wheelVolcanic.SmallestRadiusCountedM:0} m); deepest {_closerVolcanic.MaxDepth}; drawn in {_closerVolcanic.Milliseconds:0} ms");
            yield return Capture("b3-volcanic-closer", "nine notches further in at the outer wheel's centre, volcanic activity: the smaller wheels drawn at their own scale");
        }

        // ------------------------------------------------------------------ 7. one LAYOUT setting typed, over the whole face

        private IEnumerator LayoutEditOverTheFace()
        {
            Step("LAYOUT.world_ela_deg 90 -> 0, typed over the whole face");
            yield return Press(Key.R);
            yield return ClickControl("feature:temperature");
            yield return Idle();
            yield return ClickControl("tab:LAYOUT");
            yield return CapturePair("c1", "LAYOUT.world_ela_deg", "0", "temperature", "the whole face, temperature", () => C.Layout.WorldElaDeg == 0.0);
            double reach = C.Layout.RimM * C.Layout.WheelReach;
            var east = LedgeWheel.Sample(0.5 * reach, 0, 0, C);
            Add("with world_ela_deg 0 Ela's wedge points along +x, and the HUD says so",
                east.Address.Length > 0 && east.Address[0] == "Ela" && _e.TitleText.Contains("world_ela_deg = 0 deg"),
                $"halfway right from the pole the world wheel's sector is {string.Join("+", east.Address.Take(1))}; HUD \"{_e.TitleText.Split('\n').Last()}\"");
            yield return ClickControl("action:reset-settings");
            yield return Idle();
            Add("Reset settings restores the reference program's own settings and keeps the view",
                C.ToJson() == WheelConfig.Reference().ToJson() && _e.FeatureName == "temperature" && _e.View.WidthM == WheelViewRect.FullFace(C, _e.View.Pixels).WidthM,
                $"status \"{_e.StatusText}\"; view {V(_e.View)}");
        }

        /// One setting typed into its field (click, type, Enter) with frames and numbers before and after, at the view on the screen.
        private IEnumerator CapturePair(string id, string path, string text, string feature, string where, Func<bool> applied)
        {
            yield return Idle();
            string before = C.GetText(path);
            var viewBefore = _e.View;
            var imgBefore = _e.Shown;
            int rendersBefore = _e.RenderCount;
            string fileBefore = $"{id}-before-{Slug(path)}-{Slug(before)}";
            yield return Capture(fileBefore, $"{where}: {path} = {before} (before)");
            yield return TypeInto(path, text);
            yield return Idle();
            var imgAfter = _e.Shown;
            string fileAfter = $"{id}-after-{Slug(path)}-{Slug(text)}";
            yield return Capture(fileAfter, $"{where}: {path} = {text} typed into its field, Enter (after); the view kept");
            int compared = 0, changed = 0;
            double maxChange = 0;
            for (int a = 0; a < imgBefore.Value.Length && a < imgAfter.Value.Length; a++)
            {
                float p = imgBefore.Value[a], q = imgAfter.Value[a];
                if (float.IsNaN(p) && float.IsNaN(q)) continue;
                compared++;
                if (p != q) { changed++; if (!float.IsNaN(p) && !float.IsNaN(q)) maxChange = Math.Max(maxChange, Math.Abs(p - q)); }
            }
            var rec = new PairRecord
            {
                name = id, setting = path, before = before, after = C.GetText(path), feature = feature, viewBefore = V(viewBefore), viewAfter = V(_e.View),
                viewKept = SameView(viewBefore, _e.View) && SameView(imgAfter.View, viewBefore) && _e.FeatureName == feature,
                valuesCompared = compared, valuesChanged = changed, maxValueChange = maxChange,
                beforeFile = _gpu && !string.IsNullOrEmpty(_captureDir) ? Path.Combine(_captureDir, fileBefore + ".png") : "",
                afterFile = _gpu && !string.IsNullOrEmpty(_captureDir) ? Path.Combine(_captureDir, fileAfter + ".png") : "",
            };
            if (_frames.TryGetValue(fileBefore, out var fb) && _frames.TryGetValue(fileAfter, out var fa)) MapDiff(fb, fa, out rec.mapPixelsCompared, out rec.mapPixelsChanged);
            _report.pairs.Add(rec);
            Add($"{path} {before} -> {text}, typed (click its field, type, Enter): applied, the map redrawn with it, the feature, zoom and pan kept",
                applied() && rec.viewKept && _e.RenderCount > rendersBefore && ReferenceEquals(_e.ShownConfig, C) && changed > 0 && !_e.StatusIsError,
                $"{changed} of {compared} values changed (largest {maxChange:G4}); frame pixels in the map changed {rec.mapPixelsChanged} of {rec.mapPixelsCompared} ({(_gpu ? "GPU frames" : "no frames: headless")}); view {rec.viewAfter}; status \"{_e.StatusText}\"");
        }

        private static string Slug(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');

        // ------------------------------------------------------------------ 8. the other kinds of setting, through the screen

        private IEnumerator OtherEditsThroughTheScreen()
        {
            Step("typing, Backspace, Esc, a refused value, flip, nudges, null, lists, a new element and feature, Undo, Save, Reset, Load");
            yield return ClickControl("tab:LAYOUT");
            string json0 = C.ToJson();
            // Backspace and Esc
            yield return ClickControl("field:LAYOUT.rim_m");
            yield return TypeText("123");
            yield return Press(Key.Backspace);
            string typed = _e.EditingText;
            yield return Press(Key.Escape);
            Add("typing replaces the value, Backspace takes a character back, Esc drops the edit and changes nothing",
                typed == "12" && _e.EditingPath == null && C.ToJson() == json0, $"typed '123', Backspace -> '{typed}'; after Esc editing {(_e.EditingPath ?? "nothing")}");
            // a value the program cannot run
            yield return ClickControl("field:LAYOUT.rim_m");
            yield return TypeText("-5");
            yield return Press(Key.Enter);
            bool refused = _e.StatusIsError && _e.StatusText.Contains("rim_m must be above 0") && C.ToJson() == json0 && _e.EditingPath == "LAYOUT.rim_m";
            string refusal = _e.StatusText;
            yield return Press(Key.Escape);
            Add("a value the program cannot run is refused with the reason, nothing changes, and the field stays open to fix", refused, $"status \"{refusal}\"");
            // a bool flipped, a number nudged up and down, then Undo three times
            yield return ClickControl("plus:LAYOUT.clockwise");
            yield return Idle();
            bool clockwiseAfter = C.Layout.Clockwise, flipped = !clockwiseAfter;
            yield return ClickControl("plus:LAYOUT.hub_blend");
            double up = C.Layout.HubBlend;
            yield return ClickControl("minus:LAYOUT.hub_blend");
            double down = C.Layout.HubBlend;
            yield return Idle();
            int depth = _e.UndoDepth;
            for (int i = 0; i < 3; i++) yield return ClickControl("action:undo");
            yield return Idle();
            Add("'flip' turns a true/false setting, -/+ nudge a number by a tenth, Undo steps each back",
                flipped && Math.Abs(up - 0.275) < 1e-12 && Math.Abs(down - 0.2475) < 1e-12 && C.ToJson() == json0 && depth >= 3,
                $"clockwise true -> {(clockwiseAfter ? "true" : "false")} with 'flip'; hub_blend 0.25 +: {up:R}, -: {down:R}; after three Undos the settings are the program's own: {C.ToJson() == json0}");
            // a nullable set to null, a feature's weights, ELEMENTS, a new element, SUNLIGHT past the fold, NAMES, the order of NAMES, a new feature
            yield return ClickControl("feature:earth_width");
            yield return ClickControl("tab:FEATURE");
            yield return TypeInto("FEATURES.earth_width.in_sea", "null");
            yield return Idle();
            Add("a nullable setting is set to null by typing null (not 0): earth width's sea is then coloured, not pale",
                C.Feature("earth_width").InSea == null && !_e.Shown.SeaPale && ReferenceEquals(_e.ShownConfig, C), $"in_sea = {C.GetText("FEATURES.earth_width.in_sea")}; pale sea {_e.Shown.SeaPale}");
            yield return TypeInto("FEATURES.earth_width.elements", "Earth 1, Metal 0.5");
            Add("a feature's element weights are typed as a list", C.GetText("FEATURES.earth_width.elements") == "Earth 1, Metal 0.5", C.GetText("FEATURES.earth_width.elements"));
            yield return ClickControl("tab:ELEMENTS");
            yield return TypeInto("ELEMENTS.Fire", "Dau");
            yield return TypeInto("ELEMENTS+", "Ice: Ela, Vei");
            Add("an element's colours are typed as a list, and a new element is added", C.GetText("ELEMENTS.Fire") == "Dau" && C.Elements.Any(e => e.Key == "Ice"),
                $"Fire: {C.GetText("ELEMENTS.Fire")}; elements {string.Join(", ", C.Elements.Select(e => e.Key))}");
            yield return ClickControl("tab:SUNLIGHT");
            yield return TypeInto("SUNLIGHT.20", "1 0.95");
            Add("a SUNLIGHT row below the fold is reached by scrolling the list with the wheel and typed as 'share value'", C.Sunlight[20].Share == 1.0 && C.Sunlight[20].Value == 0.95 && _e.RowScroll > 0,
                $"row 20 = {C.GetText("SUNLIGHT.20")}; list scrolled {_e.RowScroll} rows");
            yield return ClickControl("tab:NAMES");
            yield return TypeInto("NAMES.0", "Aqua");
            Add("a colour is renamed in its place and its elements follow it", C.Names[0] == "Aqua" && C.ElementColours("Water").Contains("Aqua"), $"names {string.Join(", ", C.Names)}; Water {C.GetText("ELEMENTS.Water")}");
            string order = string.Join(", ", C.Names.Skip(1).Concat(C.Names.Take(1)));
            yield return TypeInto("NAMES", order);
            Add("the twelve are put in another order by typing the list", string.Join(", ", C.Names) == order, string.Join(", ", C.Names));
            yield return ClickControl("tab:FEATURE");
            yield return TypeInto("ADD", "heat_copy");
            yield return Idle();
            Add("a new feature is added as a copy of the one shown, and gets its own button", C.Features.Count == 7 && _e.FeatureName == "heat_copy" && TryControlNow("feature:heat_copy"),
                $"features {string.Join(", ", C.FeatureNames)}; shown {_e.FeatureName}");
            // Save, Reset, Load
            string saved = C.ToJson();
            yield return ClickControl("action:save");
            bool file = File.Exists(_e.SettingsFile) && File.ReadAllText(_e.SettingsFile) == saved;
            yield return ClickControl("action:reset-settings");
            yield return Idle();
            bool reset = C.ToJson() == WheelConfig.Reference().ToJson();
            yield return ClickControl("action:load");
            yield return Idle();
            bool loaded = C.ToJson() == saved;
            yield return ClickControl("action:reset-settings");
            yield return Idle();
            yield return ClickControl("feature:temperature");
            yield return Idle();
            Add("Save writes the settings to a file, Reset settings restores the program's own, Load brings the saved ones back",
                file && reset && loaded && C.ToJson() == WheelConfig.Reference().ToJson(), $"file {_e.SettingsFile}; saved {file}; reset {reset}; loaded {loaded}");
        }

        // ------------------------------------------------------------------ 9. every edit path, typed through the screen, then Undo

        // ------------------------------------------------------------------ 8b. the round 35 review's two screen findings

        private IEnumerator ReviewFixesThroughTheScreen()
        {
            Step("review fixes: the sea legend after a limit edit; a ninth feature reached again with ] and [");
            yield return Press(Key.R);
            yield return ClickControl("feature:metal");
            yield return Idle();
            string legendBefore = _e.LegendText;
            yield return TypeInto("FEATURES.metal.low", "0.25");
            yield return Idle();
            string legendAfter = _e.LegendText;
            var sea = _e.ScreenOf(15000000.0, 0.0);                       // between the shore (14,400 km) and the rim (16,000 km)
            yield return MoveTo(sea);
            yield return Click();
            yield return Frames(2);
            double? lib = LedgeWheel.Feature("metal", _e.PickX, _e.PickY, _e.View.CellM, C);
            string picked = string.Join(" / ", _e.ReadoutText.Split('\n').Skip(3));
            Add("BLK-2: with metal's low limit set to 0.25 the legend's sea value is the program's (0.25, held by the limit), the same as a picked sea place's value",
                legendBefore.Contains("0 at sea") && legendAfter.Contains("0.25 at sea") && legendAfter.Contains("held by its limit") && lib == 0.25 && picked.Contains("metal = 0.25 [0 to 1]"),
                $"legend before \"{legendBefore}\"; after \"{legendAfter}\"; picked ({_e.PickX:0}, {_e.PickY:0}) m: library {lib}; readout \"{picked}\"");
            yield return Capture("e1-metal-low-0.25-sea-legend", "the whole face, metal, with FEATURES.metal.low typed as 0.25: the legend's sea line and the picked sea place both read 0.25");
            yield return ClickControl("action:undo");
            yield return Idle();
            // three features added past the six: the ninth has no button; ] and [ step through all nine
            yield return ClickControl("tab:FEATURE");
            foreach (var name in new[] { "f7", "f8", "f9" }) { yield return TypeInto("ADD", name); yield return Idle(); }
            bool nine = C.Features.Count == 9 && _e.FeatureName == "f9" && !TryControlNow("feature:f9");
            yield return ClickControl("feature:earth_width");
            int presses = 0;
            while (_e.FeatureName != "f9" && presses < 12) { yield return Press(Key.RightBracket); presses++; }
            bool reached = _e.FeatureName == "f9";
            yield return Press(Key.LeftBracket);
            bool back = _e.FeatureName == "f8";
            yield return ClickControl("action:reset-settings");
            yield return Idle();
            Add("NONBLK-3: a ninth feature (no button) is reached again with ] from the first, and [ steps back; Reset settings removes the added ones",
                nine && reached && presses == 8 && back && C.Features.Count == 6 && C.ToJson() == WheelConfig.Reference().ToJson(),
                $"nine features {nine}; from earth_width ] x{presses} -> {(reached ? "f9" : _e.FeatureName)}; [ -> {(back ? "f8" : "not f8")}; after reset {C.Features.Count} features, shown {_e.FeatureName}");
        }

        private IEnumerator EveryPathTypedThroughTheScreen()
        {
            Step("every editable path typed into its field, Enter, checked, then Undo");
            yield return Press(Key.R);
            yield return Idle();
            var reference = WheelConfig.Reference();
            string json0 = reference.ToJson();
            var paths = reference.EditablePaths().ToList();
            int applied = 0, drawn = 0, undone = 0, others = 0, changedMap = 0;
            foreach (var path in paths)
            {
                string feature = FeatureFor(path);
                if (_e.FeatureName != feature) { yield return ClickControl("feature:" + feature); yield return Idle(); }
                string text = Changed(C, path);
                var before = C;
                var imgBefore = _e.Shown;
                yield return TypeInto(path, text);
                yield return Idle();
                var rec = new SweepRecord { path = path, typed = text, readBack = C.GetText(path), feature = feature };
                rec.applied = !ReferenceEquals(before, C) && Normalise(rec.readBack) == Normalise(text) && !_e.StatusIsError;
                rec.othersUnchanged = paths.Where(o => o != path).All(o => before.GetText(o) == C.GetText(o));
                rec.drawnWithIt = ReferenceEquals(_e.ShownConfig, C) && _e.FeatureName == feature;
                for (int a = 0; a < imgBefore.Value.Length && a < _e.Shown.Value.Length; a++)
                    if (!(float.IsNaN(imgBefore.Value[a]) && float.IsNaN(_e.Shown.Value[a])) && imgBefore.Value[a] != _e.Shown.Value[a]) rec.valuesChanged++;
                yield return ClickControl("action:undo");
                yield return Idle();
                rec.undone = C.ToJson() == json0;
                _report.sweep.Add(rec);
                if (rec.applied) applied++;
                if (rec.drawnWithIt) drawn++;
                if (rec.undone) undone++;
                if (rec.othersUnchanged) others++;
                if (rec.valuesChanged > 0) changedMap++;
                if (!rec.applied || !rec.undone) Log($"SWEEP {path} typed '{text}' read back '{rec.readBack}' applied {rec.applied} undone {rec.undone} status '{_e.StatusText}'");
            }
            var quiet = _report.sweep.Where(r => r.valuesChanged == 0).Select(r => r.path).ToList();
            Add($"every one of the {paths.Count} edit paths (the {CountSettings(reference)} settings of LAYOUT, FEATURES, ELEMENTS, SUNLIGHT and NAMES) typed into its own field on the screen and applied: it reads back, nothing else changed, the map was redrawn with it, and Undo restored the program's settings",
                applied == paths.Count && others == paths.Count && drawn == paths.Count && undone == paths.Count,
                $"applied {applied}/{paths.Count}; others unchanged {others}; redrawn with it {drawn}; undone {undone}; " +
                $"the map's values at the whole-face view changed for {changedMap} of them; unchanged for {quiet.Count}: {string.Join(", ", quiet)}");
        }

        private static int CountSettings(WheelConfig c) => WheelConfig.LayoutKeys.Length + c.Features.Count * WheelConfig.FeatureKeys.Length + c.Features.Sum(f => f.Value.Elements.Count) +
                                                           c.Elements.Sum(e => e.Value.Count) + c.Sunlight.Count + c.Names.Count;

        /// The feature to show while a path is edited: the one it belongs to, or one that uses it.
        private static string FeatureFor(string path)
        {
            if (path.StartsWith("FEATURES.", StringComparison.Ordinal)) return path.Split('.')[1];
            if (path.StartsWith("ELEMENTS.", StringComparison.Ordinal))
                switch (path.Substring(9))
                {
                    case "Earth": return "earth_width";
                    case "Metal": return "metal";
                    case "Fire": return "volcanic_activity";
                    case "Water": case "Dust": return "humidity";
                    default: return "storminess";
                }
            return "temperature";
        }

        private static string Normalise(string text) => string.Join(",", text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

        /// A changed value the program can run with (the same rule as the .NET sweep).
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
                        string extra = c.Elements.Select(e => e.Key).First(e => weights.All(w => w.Key != e));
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
                    return string.Join(", ", c.Names.Skip(1).Concat(c.Names.Take(1)));
            }
            throw new ArgumentException(path);
        }

        // ------------------------------------------------------------------ 10. the coverage audit

        private void Coverage()
        {
            var reference = WheelConfig.Reference();
            var offered = new HashSet<string>(_e.AllRows().Select(r => r.Path));
            var paths = reference.EditablePaths().ToList();
            var missing = paths.Where(p => !offered.Contains(p)).ToList();
            int renames = Enumerable.Range(0, 12).Count(i => offered.Contains("NAMES." + i.ToString(CultureInfo.InvariantCulture)));
            Add("the screen offers a field for every edit path of the program's settings (and a rename for each colour, a new feature and a new element)",
                missing.Count == 0 && renames == 12 && offered.Contains("ADD") && offered.Contains("ELEMENTS+"),
                $"{paths.Count - missing.Count}/{paths.Count} edit paths offered, covering {CountSettings(reference)} settings (LAYOUT {WheelConfig.LayoutKeys.Length}; FEATURES {reference.Features.Count * WheelConfig.FeatureKeys.Length} + {reference.Features.Sum(f => f.Value.Elements.Count)} weights; " +
                $"ELEMENTS {reference.Elements.Count} elements, {reference.Elements.Sum(e => e.Value.Count)} memberships; SUNLIGHT {reference.Sunlight.Count} rows; NAMES {reference.Names.Count}); renames {renames}/12; {offered.Count} lines in all" +
                (missing.Count > 0 ? "; MISSING " + string.Join(", ", missing) : ""));
        }

        // ------------------------------------------------------------------ input (production: queued device events)

        private void QueueMouse(Vector2 position, bool left = false, float scroll = 0f, bool right = false)
        {
            _pointer = position;
            _mouse.MakeCurrent();
            var state = new MouseState { position = position, scroll = new Vector2(0f, scroll) };
            if (left) state = state.WithButton(MouseButton.Left);
            if (right) state = state.WithButton(MouseButton.Right);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        private void Keys(params Key[] keys)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, keys.Length > 0 ? new KeyboardState(keys) : new KeyboardState());
            if (_manualPump) _pumpPending = true;
        }

        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator MoveTo(Vector2 at) { QueueMouse(at); yield return Frames(3); }

        private IEnumerator Click()
        {
            QueueMouse(_pointer, left: true);
            yield return Frames(1);
            QueueMouse(_pointer);
            yield return Frames(2);
        }

        private IEnumerator Press(Key key)
        {
            Keys(key);
            yield return Frames(1);
            Keys();
            yield return Frames(2);
        }

        private IEnumerator Notch(float scroll)
        {
            QueueMouse(_pointer, scroll: scroll);
            yield return Frames(1);
            QueueMouse(_pointer);
            yield return Frames(2);
        }

        private IEnumerator Drag(Vector2 from, Vector2 to)
        {
            QueueMouse(from);
            yield return Frames(2);
            QueueMouse(from, left: true);
            yield return Frames(2);
            for (int i = 1; i <= 8; i++) { QueueMouse(Vector2.Lerp(from, to, i / 8f), left: true); yield return Frames(1); }
            yield return Frames(1);
            QueueMouse(to);
            yield return Frames(3);
        }

        private IEnumerator TypeText(string text)
        {
            _keyboard.MakeCurrent();
            foreach (char ch in text) InputSystem.QueueTextEvent(_keyboard, ch);
            if (_manualPump) _pumpPending = true;
            yield return Frames(3);
        }

        private bool TryControlNow(string key) => _e.TryControl(key, out _);

        private IEnumerator ClickControl(string key)
        {
            if (!_e.TryControl(key, out var at)) { _report.observations.Add("no control '" + key + "' on the screen"); Log("NO CONTROL " + key); yield break; }
            yield return MoveTo(at);
            yield return Click();
        }

        /// The tab, the feature and the list scrolled so the path's field shows; click it, type, Enter.
        private IEnumerator TypeInto(string path, string text)
        {
            string tab = path.StartsWith("LAYOUT.", StringComparison.Ordinal) ? "LAYOUT" : path.StartsWith("FEATURES.", StringComparison.Ordinal) || path == "ADD" ? "FEATURE" :
                         path.StartsWith("ELEMENTS", StringComparison.Ordinal) ? "ELEMENTS" : path.StartsWith("SUNLIGHT.", StringComparison.Ordinal) ? "SUNLIGHT" : "NAMES";
            if (path.StartsWith("FEATURES.", StringComparison.Ordinal) && _e.FeatureName != path.Split('.')[1]) yield return ClickControl("feature:" + path.Split('.')[1]);
            if (_e.Tab != tab) yield return ClickControl("tab:" + tab);
            int guard = 0;
            var rows = _e.RowsFor(tab, _e.FeatureName);
            int index = rows.FindIndex(r => r.Path == path);
            while (!_e.TryControl("field:" + path, out _) && guard++ < 40)
            {
                if (!_e.TryControl("tab:" + tab, out var tabAt)) break;
                var overRows = tabAt + new Vector2(0f, -60f * (_cam.pixelHeight / 720f));
                yield return MoveTo(overRows);
                yield return Notch(index >= _e.RowScroll ? -1f : 1f);  // the wheel down scrolls the list down
            }
            yield return ClickControl("field:" + path);
            yield return TypeText(text);
            yield return Press(Key.Enter);
        }

        private IEnumerator Idle()
        {
            yield return Frames(2);
            float until = Time.realtimeSinceStartup + 60f;
            while (_e.Busy && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(2);
        }

        private Vector2 MapCentreScreen()
        {
            var r = _e.MapRect;
            return RectTransformUtility.WorldToScreenPoint(_e.HudCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _cam, r.TransformPoint(r.rect.center));
        }

        private static bool Same(WheelViewRect a, WheelViewRect b) => a.CentreX == b.CentreX && a.CentreY == b.CentreY && a.WidthM == b.WidthM && a.Pixels == b.Pixels;
        private static bool SameView(WheelViewRect a, WheelViewRect b) => Same(a, b);

        // ------------------------------------------------------------------ frames

        private IEnumerator Capture(string name, string note)
        {
            yield return Idle();
            var img = _e.Shown;
            var rec = new CaptureRecord
            {
                name = name, note = note, feature = img.Feature, view = V(img.View), frame = Time.frameCount, renderCount = _e.RenderCount, mapPixels = img.View.Pixels,
                renderMs = img.Milliseconds, smallestWheelM = img.SmallestRadiusCountedM, deepest = img.MaxDepth, low = img.Min, high = img.Max,
            };
            if (_gpu && !string.IsNullOrEmpty(_captureDir))
            {
                _cam.Render();
                var previous = RenderTexture.active;
                RenderTexture.active = _target;
                _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                _full.Apply(false);
                RenderTexture.active = previous;
                var px = _full.GetPixels32();
                _frames[name] = px;
                var distinct = new HashSet<int>();
                for (int i = 0; i < px.Length; i += 7) distinct.Add((px[i].r << 16) | (px[i].g << 8) | px[i].b);
                rec.distinctColours = distinct.Count;
                Directory.CreateDirectory(_captureDir);
                rec.file = Path.Combine(_captureDir, name + ".png");
                File.WriteAllBytes(rec.file, _full.EncodeToPNG());
                rec.note = "real in-game frame (the player's own render; queued input, not a hand on the controls): " + note;
            }
            else rec.note = "no frame (headless): numbers only; " + note;
            _report.captures.Add(rec);
        }

        /// Pixels of the map's square that differ between two frames (any channel by more than 2 of 255).
        private void MapDiff(Color32[] a, Color32[] b, out int compared, out int changed)
        {
            compared = changed = 0;
            var r = _e.MapRect;
            var lo = RectTransformUtility.WorldToScreenPoint(_cam, r.TransformPoint(new Vector3(r.rect.xMin, r.rect.yMin, 0)));
            var hi = RectTransformUtility.WorldToScreenPoint(_cam, r.TransformPoint(new Vector3(r.rect.xMax, r.rect.yMax, 0)));
            int x0 = Mathf.Clamp(Mathf.CeilToInt(lo.x), 0, Width - 1), x1 = Mathf.Clamp(Mathf.FloorToInt(hi.x), 0, Width - 1);
            int y0 = Mathf.Clamp(Mathf.CeilToInt(lo.y), 0, Height - 1), y1 = Mathf.Clamp(Mathf.FloorToInt(hi.y), 0, Height - 1);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    int i = y * Width + x;
                    compared++;
                    if (Math.Abs(a[i].r - b[i].r) > 2 || Math.Abs(a[i].g - b[i].g) > 2 || Math.Abs(a[i].b - b[i].b) > 2) changed++;
                }
        }

        private void Finish(int exitCode, string reason)
        {
            if (_finished) return;
            _finished = true;
            _report.exitCode = exitCode;
            _report.result = exitCode == 0 ? "PASS" : "FAIL";
            _report.failureReason = reason;
            _report.realtimeSeconds = Time.realtimeSinceStartup;
            try
            {
                if (!string.IsNullOrEmpty(_outPath))
                {
                    var dir = Path.GetDirectoryName(_outPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_outPath, JsonUtility.ToJson(_report, true));
                }
            }
            catch (Exception e) { Debug.LogError(LogPrefix + "could not write the report: " + e.Message); }
            Log($"{_report.result} exit {exitCode} {reason}; checks {_report.checks.Count(c => c.pass)}/{_report.checks.Count}");
            if (_target != null && _cam != null) { _cam.targetTexture = null; _target.Release(); }
            Application.Quit(exitCode);
        }

        private static void Log(string message) => Debug.Log(LogPrefix + message);
    }
}
