using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// LANE 3: the in-player test of distance-invariant travel on the REAL unit. Hidden runs only; never in a command for the owner.
    ///
    /// Flags: --lane3-travel-selftest VIEW and --lane3-travel-selftest-out FILE, beside --cube-planet --scaled and the switch
    /// --lane3-travel 3600 (VoxelTravelSwitch puts the unit in travel mode; this test only plays it). VIEW:
    ///   steady - every order given and every turn ended at camera level 11, each walk's picture watched to its end;
    ///   zoomed - the turns ended at camera levels 20, 0 and 14, mostly while the picture of the last walk is still playing.
    /// The same orders in both: about 10 km east of the start in one-hour turns, then (the turn length set to two hours through the
    /// walker, which no player control does yet) about 10 km further east. Orders are real ground clicks (the demo's Click, aimed at the
    /// target hex); turns end by the demo's own Enter. After every move the walker is held to the pure rule (VoxelTravel.cs) on the plan it
    /// took, and the unit's drawn point at rest to the walker's travel point. Each row records the walker's state key under a label, so a
    /// run can be compared line for line with the .NET record of the same sequence, and the two views' runs with each other.
    public sealed class VoxelTravelSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--lane3-travel-selftest", OutArg = "--lane3-travel-selftest-out";
        public const int AimLevel = 11; // orders are given here: its drawn hexes and its route cells are level 10
        private const string LogPrefix = "[TravelSelfTest] ";
        private const float ReadySeconds = 120f, SettleSeconds = 60f, TurnWaitSeconds = 10f, LimitSeconds = 420f;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class Row
        {
            public string label, stateKey, unitPoint, travelPoint, note;
            public int camera, drawnLevel, lastPictureTier;
            public double lastPictureSeconds;
            public bool animatingAtAction;
        }
        [Serializable] public class Report
        {
            public string result = "RUNNING", failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, view, body, mode;
            public int exitCode;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<Row> rows = new List<Row>();
            public List<LabelScan> scans = new List<LabelScan>();
            public List<string> movement = new List<string>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath, _view, _exception;
        private bool _finished, _manualPump, _pumpPending, _aimed;
        private Vector2 _aimPoint;
        private VoxelPlanetDemo _demo;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private readonly List<string> _ruleProblems = new List<string>();
        private static readonly Vector2 Parked = new Vector2(-10f, -10f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, FlagArg);
            if (i < 0) return; // every other launch: nothing happens
            var go = new GameObject(nameof(VoxelTravelSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<VoxelTravelSelfTest>();
            t._view = i + 1 < args.Length ? args[i + 1] : "";
            int o = Array.IndexOf(args, OutArg);
            t._outPath = o >= 0 && o + 1 < args.Length ? args[o + 1] : null;
            t._report.commandLine = string.Join(" ", args);
            t._report.view = t._view;
        }

        private void Start() { Application.logMessageReceived += OnLog; StartCoroutine(Run()); }
        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            if (type != LogType.Log && _report.errorsLogged.Count < 40) _report.errorsLogged.Add(type + ": " + condition);
            if (type == LogType.Exception && _exception == null) _exception = condition;
        }

        private void Update()
        {
            if (_manualPump && _pumpPending) { _pumpPending = false; InputSystem.Update(); }
            if (_finished) return;
            if (_exception != null) Finish(1, "an exception was logged: " + _exception);
            else if (Time.realtimeSinceStartup > LimitSeconds) Finish(3, $"timed out after {LimitSeconds:0} s");
        }

        private void Add(string name, bool pass, string detail)
        {
            _report.checks.Add(new Check { name = name, pass = pass, detail = detail });
            Debug.Log(LogPrefix + (pass ? "PASS " : "FAIL ") + name + " :: " + detail);
        }

        private void StepLog(string what) { _report.steps.Add($"[{Time.realtimeSinceStartup:0.0}s] {what}"); Debug.Log(LogPrefix + "STEP " + what); }

        private static string Pt(OVec p) => p.X.ToString("R", CultureInfo.InvariantCulture) + " " + p.Y.ToString("R", CultureInfo.InvariantCulture) + " " + p.Z.ToString("R", CultureInfo.InvariantCulture);

        private void Record(string label, bool animating, string note = "")
        {
            var w = _demo.Walker;
            string travel = w.TryTravelPoint(out double x, out double y, out double z) ? Pt(new OVec(x, y, z)) : "on a cell";
            _report.rows.Add(new Row
            {
                label = label, stateKey = w.StateKey(), unitPoint = Pt(_demo.UnitPoint), travelPoint = travel, note = note,
                camera = _demo.ZoomLevel, drawnLevel = _demo.DrawnLevel, lastPictureTier = _demo.LastWalkPictureTier,
                lastPictureSeconds = _demo.LastWalkSeconds, animatingAtAction = animating,
            });
            StepLog($"{label}: {w.StateKey()} | camera {_demo.ZoomLevel}");
        }

        /// The level-10 cell nearest the ground `metres` east of the start's floor point (the .NET tests' TargetEast, the same arithmetic).
        private VoxelCellId? TargetEast(double metres)
        {
            var p = _demo.Planet;
            VoxelPlanet.FloorPoint(_demo.StartCell, out double sx, out double _, out double sz);
            const int R = 10;
            double x = sx + metres, z = sz, ground = p.GroundOver(R, x, z);
            if (double.IsNaN(ground)) return null;
            return p.NearestCellAt(R, x, ground, z, 4 * VoxelPlanet.CubeEdge(R));
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            _report.unityVersion = Application.unityVersion;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            if (_view != "steady" && _view != "zoomed" && _view != "labels") { Finish(2, FlagArg + " needs a view after it: steady, zoomed or labels (got '" + _view + "')"); yield break; }
            while (_demo == null || !_demo.Ready)
            {
                if (Time.realtimeSinceStartup > ReadySeconds) { Finish(3, $"no cube planet was ready after {ReadySeconds:0} s"); yield break; }
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                yield return null;
            }
            _report.body = _demo.Planet.BodyLabel;
            for (int i = 0; i < 10 && !(VoxelTravelSwitch.Current != null && VoxelTravelSwitch.Current.Applied); i++) yield return null;
            if (_view == "labels") { yield return InputSetUp(); yield return LabelsView(); Conclude(); yield break; }
            var w = _demo.Walker;
            Add("T1 the launch switch put the real unit in travel mode before any input: one-hour turns, the first one whole",
                VoxelTravelSwitch.Current != null && VoxelTravelSwitch.Current.Applied && w.TravelMode && w.TravelTurnSeconds == 3600 &&
                w.CurrentTurnSeconds == 3600 && w.BudgetDm == 36_000 && w.SpentDm == 0 && w.Turn == 1 && w.SimulatedSeconds == 0,
                w.StateKey());
            Record("travel on", false);
            yield return InputSetUp();

            bool zoomed = _view == "zoomed";
            // ---- order 1: one-hour turns
            yield return Order("order 1", 10_000, 3);
            if (_finished) yield break;
            yield return TurnsUntilArrived("order 1", 3600, zoomed ? new[] { 20, 0 } : new[] { AimLevel, AimLevel });
            if (_finished) yield break;

            // ---- the two-hour setting (through the walker: no player control yet), one idle turn, then order 2
            w.UseTravelSeconds(7200);
            Add("T6 a new turn length is taken for the turns that begin afterwards, the turn in progress keeping its own",
                w.TravelTurnSeconds == 7200 && w.CurrentTurnSeconds == 3600 && w.BudgetDm == 36_000, w.StateKey());
            yield return EndTurnWithEnter("two-hour setting, turn end", zoomed ? 14 : AimLevel, 3600, 72_000);
            if (_finished) yield break;
            yield return Order("order 2", 20_000, 2);
            if (_finished) yield break;
            yield return TurnsUntilArrived("order 2", 7200, zoomed ? new[] { 14 } : new[] { AimLevel });
            if (_finished) yield break;

            Add("T7 every move matched the pure rule on the plan the unit took: distance, step, metres into it, and the world point",
                _ruleProblems.Count == 0, _ruleProblems.Count == 0 ? $"{_report.rows.Count} rows" : string.Join("; ", _ruleProblems));
            Conclude();
        }

        private void Conclude()
        {
            Add("no error or exception was logged during the run", _report.errorsLogged.Count == 0,
                _report.errorsLogged.Count == 0 ? "errorsLogged empty" : $"{_report.errorsLogged.Count} logged; the first: {_report.errorsLogged[0]}");
            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? null : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        private IEnumerator InputSetUp()
        {
            _mouse = InputSystem.AddDevice<Mouse>("TravelTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("TravelTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            QueueMouse(Parked, false);
        }

        // ------------------------------------------------------------------ VIEW "labels": the turn labels along a far route, as DRAWN
        // A ground click at camera level 17 on the hex 1,900 km east (hundreds of one-hour turns in travel mode); every turn label the demo
        // draws is read back from its own UI objects - its text, the characters its box actually shows, whose it is (the preview's or the
        // order's), where it is - at the destination, at the turn-500 stretch, and at camera levels 14, 17 and 20 on the same route; then
        // the unit walks the whole route turn by turn and each turn's real end is set against the label drawn for it. Default rules too,
        // when the launch has no travel switch. With a graphics device and a report path, five frames are saved.

        [Serializable] public class LabelInfo { public string text, kind; public int visibleChars, lines; public float x, y, preferredWidth, boxWidth; public bool wraps; }
        [Serializable] public class LabelScan
        {
            public string name, frame, duplicatesAtTwoPlaces, piles;
            public int camera, drawnLevel, labels, onScreen, truncated, numbersAtTwoPlaces, labelsSharingASpot;
            public List<LabelInfo> list = new List<LabelInfo>();
        }

        public const double FarMetres = 1_900_000;
        private Camera _cam;
        private RenderTexture _target;
        private Texture2D _full;
        private string _captureDir;

        private IEnumerator LabelsView()
        {
            var w = _demo.Walker;
            bool travel = w.TravelMode;
            _report.mode = travel ? $"travel, turns of {w.TravelTurnSeconds} s" : "default rules (no travel switch)";
            SetUpFrames();
            _demo.SetZoom(17);
            yield return Settle();
            int R = VoxelRoute.RouteLevel(_demo.Planet, 17);
            var target = TargetAt(R, FarMetres);
            if (!target.HasValue) { Add("L0 a far target", false, "none"); yield break; }
            yield return PointAt(target.Value);
            bool previewed = _aimed && _demo.HoverPlan != null && _demo.HoverPlan.Ok && _demo.HoverPlan.To == target.Value && _demo.HoverStops.Count > 0;
            Add("L0 the pointer on the hex 1,900 km east (camera level 17) picks it and the demo previews the route", previewed,
                $"aimed {_aimed}; hover {_demo.HoverTarget}; preview {_demo.HoverStops.Count} turn stops; the demo says: {_demo.LastMessage}");
            if (!previewed) yield break;
            yield return Scan("1 preview, before the order (pointer on the destination)", true);
            int orders = w.OrdersIssued;
            QueueMouse(_aimPoint, true); yield return Frames(1);
            QueueMouse(_aimPoint, false); yield return Frames(3);
            yield return WaitPicture();
            yield return Frames(3);
            if (w.OrdersIssued != orders + 1) { Add("L0b the click ordered the unit", false, _demo.LastMessage); yield break; }
            var dup = new LabelScan();
            yield return Scan("2 the order, the pointer still resting on the destination", true, s => dup = s);
            QueueMouse(Parked, false); yield return Frames(4);
            yield return Scan("3 the order only (pointer away)", false);
            var snapshot = new List<VoxelTurnStop>(_demo.OrderStops);
            int focusTurn = Math.Min(500, snapshot.Count) - 1;
            VoxelPlanet.FloorPoint(snapshot[focusTurn].Cell, out double fx, out double fy, out double fz);
            _demo.SetFocus(new OVec(fx, fy, fz));
            yield return Settle();
            var at17 = new LabelScan();
            yield return Scan($"4 the order's labels round turn {focusTurn + 1}, camera level 17", true, s => at17 = s);
            var texts17 = _demo.LabelsShown().Select(l => l.text).OrderBy(t => t, StringComparer.Ordinal).ToList();
            _demo.SetZoom(14); yield return Settle();
            yield return Scan($"5 the same, camera level 14", true);
            var texts14 = _demo.LabelsShown().Select(l => l.text).OrderBy(t => t, StringComparer.Ordinal).ToList();
            _demo.SetZoom(20); yield return Settle();
            yield return Scan($"6 the same, camera level 20", true);
            var texts20 = _demo.LabelsShown().Select(l => l.text).OrderBy(t => t, StringComparer.Ordinal).ToList();
            _demo.SetZoom(17); yield return Settle();
            Add("L6 the same route keeps the same turn labels at camera levels 14, 17 and 20 (the numbers drawn, wherever they fall on the screen)",
                travel ? texts14.SequenceEqual(texts17) && texts20.SequenceEqual(texts17) : true,
                $"{texts17.Count} labels at 17, {texts14.Count} at 14, {texts20.Count} at 20" + (travel ? "" : " (default rules: the order's forecast follows the zoom's tier by design, not compared)"));

            // the unit walks the route; each turn's real end is set against the label drawn for that turn at camera level 17 (the view fixed)
            var shown = _demo.LabelsShown();
            var cam = _demo.ViewCamera;
            var labelAt = new Dictionary<string, Vector2>();
            foreach (var l in shown) if (l.shown && l.onScreen && !labelAt.ContainsKey(l.text)) labelAt[l.text] = l.screen;
            var stops = new List<VoxelTurnStop>(_demo.OrderStops);
            int cellsWrong = 0, compared = 0; double worstPx = 0, worstKm = 0;
            for (int k = 0; k < stops.Count; k++)
            {
                var s = stops[k];
                if (w.Position != s.Cell) cellsWrong++;
                OVec real;
                if (w.TryTravelPoint(out double x, out double y, out double z)) real = new OVec(x, y, z);
                else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); real = new OVec(x, y, z); }
                VoxelPlanet.FloorPoint(s.Cell, out double cx, out double cy, out double cz);
                double km = (real - new OVec(cx, cy, cz)).Length / 1000.0;
                worstKm = Math.Max(worstKm, km);
                string text = (k + 1).ToString(CultureInfo.InvariantCulture);
                string px = "";
                if (labelAt.TryGetValue(text, out var screenAt))
                {
                    var dp = _demo.DisplayPoint(real);
                    var lw = dp + _demo.UpAt(dp) * (0.9 * _demo.UnitScale);
                    var sp = cam.WorldToScreenPoint(_demo.ToUnity(lw));
                    double d = (new Vector2(sp.x, sp.y) - screenAt).magnitude;
                    worstPx = Math.Max(worstPx, d); compared++;
                    px = $"; its label '{text}' drawn {d:0.0} px from the unit's real end";
                }
                if (k < 3 || (k >= 47 && k <= 51) || (k >= 497 && k <= 511) || k == stops.Count - 1)
                    _report.movement.Add($"turn {k + 1}: the unit really on {w.Position}{(w.IntoStepDm > 0 ? $" + {w.IntoStepDm / 10.0:#,0.#} m" : "")}; the forecast's cell {s.Cell}{(w.Position == s.Cell ? "" : " (DIFFERENT)")}; {km:#,0.###} km between{px}");
                if (!w.HasOrder) break;
                yield return Press(Key.Enter);
            }
            Add("L5 the order's forecast names, for every turn, the cell the walker really stands on (or has just passed) at its end",
                cellsWrong == 0 && !w.HasOrder, $"{stops.Count} turns walked; cells wrong {cellsWrong}; arrived {!w.HasOrder}");
            Add("L4 every turn label on the screen marks where the unit really ends that turn (within 2 px)",
                compared > 0 && worstPx <= 2.0, $"{compared} labels on the screen compared; the farthest {worstPx:0.0} px; in the world the farthest real turn end from its label's cell: {worstKm:#,0.###} km");
            Add("L1 every turn label shows its whole number", _report.scans.All(sc => sc.truncated == 0),
                string.Join("; ", _report.scans.Select(sc => $"{sc.name}: {sc.truncated} of {sc.onScreen} cut")));
            Add("L2 no two of the order's labels are drawn at the very same point (one turn's label over another's)", at17.labelsSharingASpot == 0, $"round turn {focusTurn + 1}: {at17.labelsSharingASpot} labels share a point; {at17.piles}");
            Add("L3 with the pointer resting on the destination, no turn number is drawn at two different places", dup.numbersAtTwoPlaces == 0,
                $"{dup.numbersAtTwoPlaces} numbers at two places; {dup.duplicatesAtTwoPlaces}");
        }

        private VoxelCellId? TargetAt(int level, double metresEast)
        {
            var p = _demo.Planet;
            VoxelPlanet.FloorPoint(_demo.StartCell, out double sx, out double _, out double sz);
            double x = sx + metresEast, z = sz, ground = p.GroundOver(level, x, z);
            if (double.IsNaN(ground)) return null;
            return p.NearestCellAt(level, x, ground, z, 4 * VoxelPlanet.CubeEdge(level));
        }

        /// A label's number is cut when it is wider than its box and the box wraps it (the third digit goes to a second line the box does
        /// not show: the first run's frames show "500" to "509" all reading "50").
        public static bool Cut(LabelInfo l) => l.wraps && l.preferredWidth > l.boxWidth + 0.5f;

        private static string Kind(Color c) => c.g > 0.3f && c.b > 0.3f ? "order" : c.r > 0.4f ? "preview, later turn" : "preview, this turn";

        /// Reads every turn label the demo has drawn: its text, how many characters its box shows, whose it is, where it is (canvas units
        /// from the centre). Labels within 2 px of another are counted as sharing a spot.
        private IEnumerator Scan(string name, bool frame, Action<LabelScan> keep = null)
        {
            yield return Frames(3);
            Canvas.ForceUpdateCanvases();
            var sc = new LabelScan { name = name, camera = _demo.ZoomLevel, drawnLevel = _demo.DrawnLevel };
            var canvas = _demo.HudCanvas;
            var size = ((RectTransform)canvas.transform).rect.size;
            foreach (Transform child in canvas.transform)
            {
                if (child.name != "Turn label") continue;
                sc.labels++;
                if (!child.gameObject.activeInHierarchy) continue;
                var txt = child.GetComponentInChildren<Text>();
                var img = child.GetComponent<Image>();
                var rt = (RectTransform)child;
                var pos = rt.anchoredPosition;
                if (Mathf.Abs(pos.x) > size.x * 0.5f || pos.y < -size.y * 0.5f || pos.y > size.y * 0.5f) continue;
                var gen = txt.cachedTextGenerator;
                sc.list.Add(new LabelInfo { text = txt.text, kind = img != null ? Kind(img.color) : "?", visibleChars = gen.characterCountVisible, lines = gen.lineCount,
                                            x = pos.x, y = pos.y, preferredWidth = txt.preferredWidth, boxWidth = rt.rect.width,
                                            wraps = txt.horizontalOverflow == HorizontalWrapMode.Wrap });
            }
            sc.onScreen = sc.list.Count;
            sc.truncated = sc.list.Count(Cut);
            var twoPlaces = sc.list.GroupBy(l => l.text).Where(g => g.Any(a => g.Any(b => (new Vector2(a.x - b.x, a.y - b.y)).magnitude > 2f))).ToList();
            sc.numbersAtTwoPlaces = twoPlaces.Count;
            sc.duplicatesAtTwoPlaces = string.Join(", ", twoPlaces.Take(8).Select(g => $"'{g.Key}' x{g.Count()} ({string.Join("/", g.Select(l => l.kind))})"));
            var sharing = sc.list.Where(a => sc.list.Any(b => !ReferenceEquals(a, b) && (new Vector2(a.x - b.x, a.y - b.y)).magnitude <= 0.01f)).ToList();
            sc.labelsSharingASpot = sharing.Count;
            sc.piles = string.Join(" | ", sharing.GroupBy(l => ((int)Math.Round(l.x), (int)Math.Round(l.y))).Take(4).Select(g => string.Join(",", g.Select(l => l.text))));
            if (frame) { yield return Capture("labels-" + _report.scans.Count.ToString(CultureInfo.InvariantCulture)); sc.frame = _lastFrame; }
            _report.scans.Add(sc);
            StepLog($"scan {name}: camera {sc.camera}; {sc.onScreen} labels on the screen of {sc.labels}; cut {sc.truncated}; numbers at two places {sc.numbersAtTwoPlaces}; sharing a spot {sc.labelsSharingASpot}");
            keep?.Invoke(sc);
        }

        private string _lastFrame = "";

        private void SetUpFrames()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || string.IsNullOrEmpty(_outPath)) { StepLog("no frames"); return; }
            string full = Path.GetFullPath(_outPath);
            _captureDir = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full) + "-captures");
            _cam = _demo.ViewCamera;
            _target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            _target.Create();
            _cam.targetTexture = _target;
            _full = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
            var c = _demo.HudCanvas;
            c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = _cam; c.planeDistance = 1f;
        }

        private IEnumerator Capture(string name)
        {
            _lastFrame = "";
            if (_target == null) yield break;
            KeepCanvasInFront();
            yield return null;
            KeepCanvasInFront();
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            Directory.CreateDirectory(_captureDir);
            _lastFrame = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(_lastFrame, _full.EncodeToPNG());
        }

        /// The demo's canvas drawn by the camera sits in front of it, at a distance the float scene can hold (VoxelCameraSelfTest's rule).
        private void KeepCanvasInFront()
        {
            if (_cam == null) return;
            var eye = _demo.CameraWorld;
            _demo.Planet.LocalUp(eye.X, eye.Y, eye.Z, out double _, out double _, out double _, out double height);
            double ground = Math.Max(eye.Length - _demo.Planet.BoundingRadius, height);
            _demo.HudCanvas.planeDistance = (float)Math.Max(1.0, Math.Min(_cam.transform.position.magnitude * 1e-3, 0.25 * ground));
        }

        // ------------------------------------------------------------------ the rule the walker must match, per order

        private TravelOrder _rule;
        private long _spent0;
        private int _steps0;

        private void HoldToRule(string label, TravelTurn t)
        {
            var w = _demo.Walker;
            var problems = new List<string>();
            if (w.TotalSpentDm - _spent0 != t.DoneDm) problems.Add($"walked {w.TotalSpentDm - _spent0} dm, the rule {t.DoneDm}");
            if (t.Arrived) { if (w.HasOrder || w.IntoStepDm != 0 || w.Steps - _steps0 != _rule.Route.Steps) problems.Add("not arrived as the rule"); }
            else
            {
                if (w.Steps - _steps0 != t.Step) problems.Add($"on step {w.Steps - _steps0}, the rule {t.Step}");
                if (w.IntoStepDm != t.IntoStepDm) problems.Add($"{w.IntoStepDm} dm into its step, the rule {t.IntoStepDm}");
            }
            var p = _rule.Route.PointAt(t.DoneDm);
            OVec at;
            if (w.TryTravelPoint(out double x, out double y, out double z)) at = new OVec(x, y, z);
            else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); at = new OVec(x, y, z); }
            if (!at.Equals(p)) problems.Add($"at {Pt(at)}, the rule {Pt(p)}");
            if (problems.Count > 0) _ruleProblems.Add(label + ": " + string.Join(", ", problems));
        }

        // ------------------------------------------------------------------ an order: aimed and clicked at camera level 11

        private IEnumerator Order(string label, double metresEast, int expectTurns)
        {
            var w = _demo.Walker;
            _demo.SetZoom(AimLevel);
            yield return Settle();
            var target = TargetEast(metresEast);
            if (!target.HasValue) { Add($"{label}: a target {metresEast / 1000:0} km east", false, "no level-10 cell there"); Finish(1, "no target"); yield break; }
            yield return PointAt(target.Value);
            var plan = _demo.HoverPlan;
            bool planned = _aimed && plan != null && plan.Ok && plan.To == target.Value;
            int forecast = _demo.HoverStops.Count > 0 ? _demo.HoverStops[_demo.HoverStops.Count - 1].Turn : 0;
            Add($"T2 {label}: the pointer on the hex {metresEast / 1000:0} km east picks it, and the preview forecasts {expectTurns} turns of the travel length",
                planned && forecast == expectTurns,
                $"aimed {_aimed} at ({_aimPoint.x:0}, {_aimPoint.y:0}); hover {_demo.HoverTarget}; plan {(plan != null ? plan.StepCount + " steps, " + plan.CostDm + " dm, to " + plan.To : "none")}; forecast {forecast} turns");
            if (!planned) { Finish(1, label + ": not planned"); yield break; }
            int orders = w.OrdersIssued;
            bool fresh = w.SpentDm == 0;              // given at the start of a turn: that turn's whole time is the order's first
            long firstSeconds = w.CurrentTurnSeconds;
            _spent0 = w.TotalSpentDm; _steps0 = w.Steps;
            _rule = new TravelOrder(TravelRoute.FromPlan(plan));
            QueueMouse(_aimPoint, true); yield return Frames(1);
            QueueMouse(_aimPoint, false); yield return Frames(3);
            var t = _rule.AdvanceTurn(firstSeconds);
            HoldToRule(label, t);
            Add($"T3 {label}: the ground click ordered the unit and its turn's whole time walked at once, stopping mid-leg",
                fresh && w.OrdersIssued == orders + 1 && w.SpentDm == w.BudgetDm && w.IntoStepDm > 0 && w.TotalSpentDm - _spent0 == t.DoneDm,
                $"given at a turn's start {fresh}; orders {orders} -> {w.OrdersIssued}; spent {w.SpentDm} of {w.BudgetDm}; {w.IntoStepDm} dm into step {w.Steps - _steps0}; the demo says: {_demo.LastMessage}");
            bool animating = _demo.Animating;
            if (_view == "steady") yield return WaitPicture();
            Record(label, animating);
            if (_view == "steady") CheckRest(label);
        }

        /// At rest (the picture over), the unit is drawn exactly at the walker's point: mid-leg, or its cell.
        private void CheckRest(string label)
        {
            var w = _demo.Walker;
            OVec at;
            if (w.TryTravelPoint(out double x, out double y, out double z)) at = new OVec(x, y, z);
            else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); at = new OVec(x, y, z); }
            Add($"T4 {label}: once its picture has played, the unit is drawn exactly where the walker stopped" + (w.IntoStepDm > 0 ? " (mid-leg)" : ""),
                !_demo.Animating && _demo.UnitPoint.Equals(at), $"drawn at {Pt(_demo.UnitPoint)}; the walker at {Pt(at)}; into {w.IntoStepDm} dm");
        }

        // ------------------------------------------------------------------ turns, ended by the demo's own Enter

        private IEnumerator TurnsUntilArrived(string label, long seconds, int[] cameras)
        {
            var w = _demo.Walker;
            for (int i = 1; w.HasOrder && i < 10; i++)
            {
                int camera = cameras[Math.Min(i - 1, cameras.Length - 1)];
                yield return EndTurnWithEnter($"{label}, turn end {i}", camera, seconds, seconds * VoxelWalker.TravelDmPerSecond);
                if (_finished) yield break;
                var t = _rule.AdvanceTurn(seconds);
                HoldToRule($"{label}, turn end {i}", t);
            }
            var dest = _rule.Route.Points[_rule.Route.Points.Count - 1];
            VoxelPlanet.FloorPoint(w.Position, out double x, out double y, out double z);
            Add($"T5 {label}: the unit arrived exactly at the destination, the distance walked is the plan's, and the turn's unused time is reported",
                !w.HasOrder && new OVec(x, y, z).Equals(dest) && w.TotalSpentDm - _spent0 == _rule.Route.LengthDm && w.IntoStepDm == 0,
                $"at {w.Position}; walked {w.TotalSpentDm - _spent0} dm of {_rule.Route.LengthDm}; unused this turn {w.RemainingDm} dm = {w.RemainingDm / 10.0} s; {w.Turn - 1} turns ended so far");
            if (_view == "steady") { yield return WaitPicture(); CheckRest(label + ", arrived"); }
        }

        /// One Enter at `camera`: exactly one turn ends; the clock adds the ending turn's own seconds; the next turn's budget is the travel
        /// length's, whatever the camera level.
        private IEnumerator EndTurnWithEnter(string label, int camera, long endingSeconds, long expectBudget)
        {
            var w = _demo.Walker;
            if (_demo.ZoomLevel != camera) { _demo.SetZoom(camera); yield return Settle(); }
            else if (_view == "steady") yield return WaitPicture();
            bool animating = _demo.Animating;
            int turn = w.Turn;
            long clock = w.SimulatedSeconds, ending = w.CurrentTurnSeconds;
            yield return Press(Key.Enter);
            float until = Time.realtimeSinceStartup + TurnWaitSeconds;
            while (w.Turn == turn && Time.realtimeSinceStartup < until) yield return null;
            bool ok = w.Turn == turn + 1 && ending == endingSeconds && w.SimulatedSeconds == clock + ending && w.BudgetDm == expectBudget && (!w.HasOrder || w.SpentDm == w.BudgetDm);
            Add($"T5a {label}: Enter at camera level {camera} ended one turn, the clock added {endingSeconds} s, and the next turn's budget is {expectBudget} dm whatever the zoom",
                ok, $"turn {turn} -> {w.Turn}; clock {clock} -> {w.SimulatedSeconds}; budget {w.BudgetDm}; spent {w.SpentDm}; picture playing at the Enter: {animating}; the demo says: {_demo.LastMessage}");
            Record(label, animating);
        }

        // ------------------------------------------------------------------ the camera and the pointer (as the city test aims)

        private IEnumerator PointAt(VoxelCellId cell)
        {
            _aimed = false;
            VoxelPlanet.FloorPoint(cell, out double x, out double y, out double z);
            var world = new OVec(x, y, z);
            _demo.SetFocus(world);
            yield return Settle();
            var cam = _demo.ViewCamera;
            var s = cam.WorldToScreenPoint(_demo.ToUnity(world));
            var centre = new Vector2(s.x, s.y);
            int tries = 0;
            for (float r = 0f; r <= 90f && !_aimed; r += 5f)
            {
                int n = r == 0f ? 1 : Mathf.Max(8, Mathf.RoundToInt(2f * Mathf.PI * r / 5f));
                for (int i = 0; i < n && !_aimed; i++)
                {
                    float a = Mathf.PI * 0.5f + 2f * Mathf.PI * i / n;
                    var at = centre + new Vector2(Mathf.Round(r * Mathf.Cos(a)), Mathf.Round(r * Mathf.Sin(a)));
                    if (s.z <= 0 || !cam.pixelRect.Contains(at)) continue;
                    tries++;
                    QueueMouse(at, false);
                    yield return Frames(2);
                    if (_demo.HoverTarget.HasValue && _demo.HoverTarget.Value == cell)
                    {
                        yield return Frames(4); // the pointer rests: the preview is planned
                        if (_demo.HoverTarget.HasValue && _demo.HoverTarget.Value == cell) { _aimed = true; _aimPoint = at; }
                    }
                }
            }
            float until = Time.realtimeSinceStartup + 10f;
            while (_aimed && (_demo.HoverPlan == null || _demo.HoverPlan.To != cell) && Time.realtimeSinceStartup < until) yield return null;
            StepLog($"aimed at {cell} after {tries} tries: {(_aimed ? $"({_aimPoint.x:0}, {_aimPoint.y:0})" : "NOT FOUND")}; hover {_demo.HoverTarget}");
        }

        private IEnumerator Settle()
        {
            yield return Frames(3);
            float until = Time.realtimeSinceStartup + SettleSeconds;
            while ((_demo.Gliding || _demo.Settling || _demo.TerrainBusy) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(4);
        }

        private IEnumerator WaitPicture()
        {
            float until = Time.realtimeSinceStartup + 60f;
            while (_demo.Animating && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(2);
        }

        private void QueueMouse(Vector2 at, bool down)
        {
            _mouse.MakeCurrent();
            var state = new MouseState { position = at };
            if (down) state = state.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        private void Keys(params Key[] keys)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, keys.Length > 0 ? new KeyboardState(keys) : new KeyboardState());
            if (_manualPump) _pumpPending = true;
        }

        private IEnumerator Press(Key key) { QueueMouse(Parked, false); Keys(key); yield return Frames(1); Keys(); yield return Frames(2); }
        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private void Finish(int exitCode, string reason)
        {
            if (_finished) return;
            _finished = true;
            _report.exitCode = exitCode;
            _report.result = exitCode == 0 ? "PASS" : "FAIL";
            _report.failureReason = reason;
            _report.realtimeSeconds = Time.realtimeSinceStartup;
            if (!string.IsNullOrEmpty(_outPath))
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_outPath))); File.WriteAllText(_outPath, JsonUtility.ToJson(_report, true)); }
                catch (Exception e) { Debug.LogWarning(LogPrefix + "could not write the report: " + e.Message); }
            }
            Debug.Log(LogPrefix + (exitCode == 0 ? "PASS" : "FAIL " + reason) + $"; checks {_report.checks.Count(c => c.pass)}/{_report.checks.Count}");
            if (_target != null && _cam != null) { _cam.targetTexture = null; _target.Release(); }
            Application.Quit(exitCode);
        }
    }
}
