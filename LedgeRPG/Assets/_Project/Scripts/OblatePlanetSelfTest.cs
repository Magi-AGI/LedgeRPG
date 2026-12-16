using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeRPG
{
    /// Round 26: the walkable oblate planet's self-test (launch with OblatePlanetDemo.FlagArg and FlagArg). It plays the owner's loop
    /// through the PRODUCTION input path: a virtual Mouse and Keyboard added to the Input System, whose queued events the demo reads
    /// through Mouse.current / Keyboard.current exactly as it reads a real mouse and keyboard. The whole traversal (pointing, clicks,
    /// Enter, Esc, right-click, wheel, drags and view keys) goes through those devices; for it the test only reads the demo's state
    /// and the camera. One step is deliberately NOT input (round 26 review): the guard probe in 6 calls the controller directly to
    /// inject a fault, and says so. Then:
    ///   1. the planet the player built against the digest the .NET tests pin, and round 25's audits;
    ///   2. the start: N(0,46), selected, turn 1, 8.0 movement, the reproducible view (focus N(0,49), x2, tilt 55);
    ///   3. the pointer on E(78,2) and a click: the unit walks 6 steps across the north seam (step 4: N(0,49) -> E(77,0)), spends 6.4,
    ///      and stands on the ground's own up at every drawn frame;
    ///   4. Enter (turn 2), the pointer on N(0,46) and a click: the walk back, home on the same cell with the same up;
    ///   5. the same cell and the same cost under the pointer at every zoom step x1..x128;
    ///   6. view input only (wheel, middle-drag, Q/E, Page Up/Down, W/A/S/D, F, R): the movement economy untouched; then a probe of
    ///      the guard itself; then Esc drops an order with nothing refunded or spent.
    /// With a GPU (no -nographics) the camera renders into a 1280 x 720 RenderTexture and named frames are saved as PNG; without
    /// one the same checks run and no frames are saved. Exit code 0 only when every check passes.
    public sealed class OblatePlanetSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--oblate-selftest";
        public const string OutArg = "--oblate-selftest-out";
        public const string CaptureArg = "--oblate-selftest-capture";
        private const string LogPrefix = "[OblatePlanetSelfTest] ";
        public const int Width = 1280, Height = 720;
        public const float TimeoutSeconds = 900f;
        /// The planet's digest as the .NET tests compute it (OblatePlanetTests pins the same value).
        public const string ExpectedDigest = "7664034c87e1fbda";
        public static readonly string[] ExpectedOut = { "N(0,46)", "N(-1,47)", "N(0,48)", "N(0,49)", "E(77,0)", "E(77,1)", "E(78,2)" };
        public static readonly string[] ExpectedBack = { "E(78,2)", "E(78,1)", "E(79,0)", "N(-2,49)", "N(-1,48)", "N(-1,47)", "N(0,46)" };
        public const int ExpectedLegTenths = 64;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class FrameRecord
        {
            public int frame; public float time; public int step; public string from, to; public bool seamStep;
            public float upVsGroundNormalDeg, downFromAxisDeg, x, y, z;
        }
        [Serializable] public class CaptureRecord { public string name, file, note; public int frame; }
        [Serializable] public class ZoomRecord
        {
            public int step; public string zoom; public bool onScreen; public float screenX, screenY, tilePx;
            public string hovered; public int previewTenths; public int previewSteps; public bool counted;
        }
        [Serializable] public class ViewRecord { public string input; public int guardActionsAdded; public bool ledgerUnchanged; public string note; }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, screen, planet, digest, audit;
            public bool isBatchMode;
            public int exitCode;
            public float realtimeSeconds;
            public double graphBuildMs, meshBuildMs;
            public List<Check> checks = new List<Check>();
            public List<string> walkedOut = new List<string>(), walkedBack = new List<string>();
            public List<FrameRecord> walkOutFrames = new List<FrameRecord>(), walkBackFrames = new List<FrameRecord>();
            public List<CaptureRecord> captures = new List<CaptureRecord>();
            public List<ZoomRecord> zooms = new List<ZoomRecord>();
            public List<ViewRecord> viewInputs = new List<ViewRecord>();
            public List<string> observations = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _hudMidWalk = "", _hudLanded = "";
        private string _outPath, _captureDir;
        private bool _finished;
        private float _deadline;
        private OblatePlanetDemo _demo;
        private Camera _cam;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private bool _manualPump, _pumpPending;
        private RenderTexture _target;
        private Texture2D _full;
        private bool _gpu;
        private Vector2 _pointer = new Vector2(Width * 0.5f, Height * 0.5f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(OblatePlanetSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<OblatePlanetSelfTest>();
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

        private OblatePlanetGraph G => _demo.Graph;
        private OblateController Ctl => _demo.Controller;
        private string Id(int i) => i >= 0 ? G.Cells[i].ToString() : "none";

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
                _demo = FindAnyObjectByType<OblatePlanetDemo>();
                if (_demo != null && _demo.Ready) break;
                yield return null;
            }
            if (_finished) yield break;
            _cam = _demo.ViewCamera;
            _report.planet = OblatePlanetGraph.ProvisionalLabel + $"; {G.Count} cells, {G.LinkCount} links; K {G.K} belt rows x N {G.N}";
            _report.graphBuildMs = _demo.BuildMs;
            _report.meshBuildMs = _demo.MeshMs;

            _mouse = InputSystem.AddDevice<Mouse>("OblateSelfTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("OblateSelfTestKeyboard");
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
                var canvas = _demo.HudCanvas;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = _cam;
                canvas.planeDistance = 1f;
            }
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}; GPU frames {(_gpu ? "on" : "off (-nographics)")}";
            QueueMouse(Parked); // parked outside the view: it points at nothing
            yield return Frames(3);

            // 1. The planet: the .NET-pinned digest and round 25's audits.
            string digest = G.Digest();
            var audit = G.Audit();
            _report.digest = digest;
            _report.audit = audit.ToString();
            Add("the player built the planet the .NET tests pin (same cells, links, kinds, costs and tile corners)",
                digest == ExpectedDigest, $"digest {digest}, expected {ExpectedDigest}; graph {_demo.BuildMs:0} ms, meshes {_demo.MeshMs:0} ms");
            Add("round 25's audits hold in the player: links both ways, a closed triangulated sphere, the 12, today's six inside the caps and the belt, one tile corner per link",
                audit.NonReciprocal == 0 && audit.LinksNotInTwoTriangles == 0 && audit.Euler == 2 && audit.DefectSum == 12 &&
                audit.InteriorCapCellsDifferent == 0 && audit.InteriorBeltCellsChecked > 0 && audit.InteriorBeltCellsDifferent == 0 &&
                audit.TilesWithWrongCornerCount == 0, audit.ToString());

            // 2. The start.
            int start = _demo.StartCell, dest = _demo.SuggestedDestination;
            var w = Ctl.Walker;
            var expectedFocus = OblatePlanetDemo.StartViewFocus(G);
            var startUp = _demo.UnitUp;
            bool viewOk = Ctl.View.Step == OblateController.StartStep && Math.Abs(Ctl.View.TiltDeg - OblateController.StartTiltDeg) < 1e-9 &&
                          (Ctl.View.Focus - expectedFocus).Length < 1e-9;
            Add("the start: the unit on N(0,46), selected, turn 1 with 8.0 movement, the reproducible view (centred on the seam step N(0,49) -> E(77,0), looking north, x2, tilt 55)",
                Id(w.Position) == "N(0,46)" && Ctl.UnitSelected && w.Turn == 1 && w.RemainingTenths == 80 && !w.HasOrder && viewOk,
                $"unit {Id(w.Position)}, selected {Ctl.UnitSelected}, turn {w.Turn}, left {w.RemainingTenths}; view focus {Ctl.View.Focus} (expected {expectedFocus}), step {Ctl.View.Step}, tilt {Ctl.View.TiltDeg}");
            var sStart = ToScreen(G.P[start]); var sDest = ToScreen(G.P[dest]);
            Add("the start view shows both ends of the leg: the unit's hex and the belt destination are on screen, in front of the camera, 30 px or more across",
                OnScreen(sStart) && OnScreen(sDest) && TilePx(start) >= 30 && TilePx(dest) >= 30,
                Inv($"N(0,46) at ({sStart.x:0},{sStart.y:0}) of {_cam.pixelWidth}x{_cam.pixelHeight} (y up), {TilePx(start):0} px across; E(78,2) at ({sDest.x:0},{sDest.y:0}), {TilePx(dest):0} px across; seam step N(0,49) at {Xy(G.IndexOf(OblatePlanetDemo.SeamStepFromId))}, E(77,0) at {Xy(G.IndexOf(OblatePlanetDemo.SeamStepToId))}"));
            Add("the HUD labels the planet's shape PROVISIONAL (illustrative, not canon)",
                _demo.StatusText.Contains("PROVISIONAL shape: c/a 0.3, equatorial radius 100 cubes (illustrative, not canon)"),
                _demo.StatusText.Split('\n')[0]);
            yield return Capture("01-start-view", "the reproducible start view: centred on the seam, looking north; the unit on N(0,46) (purple) up the screen, the blue seam band across the middle, the green belt below");
            yield return SideCapture("01b-side-start", start, "side view of the unit on N(0,46): it stands on the ground's own up");
            yield return PickGrid();

            // 3. The pointer on E(78,2) (production mouse), then a click.
            yield return PointAt(dest);
            var plan = _demo.HoverPlan;
            string planCells = plan != null ? string.Join(" ", plan.Cells.Select(Id)) : "none";
            Add("hover: the production pointer on E(78,2) picks E(78,2) and previews 6 steps for 6.4 across the north seam",
                _demo.HoverCell == dest && plan != null && plan.Ok && planCells == string.Join(" ", ExpectedOut) && plan.CostTenths == ExpectedLegTenths,
                $"hovered {Id(_demo.HoverCell)}; preview {planCells}; cost {plan?.CostTenths}");
            yield return Capture("02-hover-destination", "the pointer on E(78,2): orange outline; the route previewed white, across the seam");
            var ledgerBefore = w.Ledger;
            yield return Click();
            var step = Ctl.LastStep;
            yield return WatchWalk(_report.walkOutFrames, "03-seam-crossing", "mid-walk, on the seam step N(0,49) -> E(77,0)");
            _report.walkedOut.AddRange(step != null ? step.Walked.Select(Id) : new string[0]);
            CheckLeg("out", step, ExpectedOut, ledgerBefore, 80 - ExpectedLegTenths, _report.walkOutFrames);
            yield return Capture("04-arrived", "arrived on E(78,2) in the belt: the unit stands on the belt's tilted ground");
            yield return SideCapture("04b-side-destination", dest, "side view of the unit on E(78,2): its down has turned with the ground");

            // 4. Enter (production keyboard), then the walk back.
            int turnBefore = w.Turn;
            yield return Press(Key.Enter);
            Add("Enter (production keyboard) ends the turn: turn 2 with a fresh 8.0, nothing walked (no order left)",
                w.Turn == turnBefore + 1 && w.RemainingTenths == 80 && w.Position == dest && w.GrantedTenths == 160,
                $"turn {w.Turn}, left {w.RemainingTenths}, unit {Id(w.Position)}, granted {w.GrantedTenths}");
            yield return PointAt(start);
            var back = _demo.HoverPlan;
            string backCells = back != null ? string.Join(" ", back.Cells.Select(Id)) : "none";
            Add("hover: the pointer on N(0,46) picks it and previews the walk back, 6 steps for 6.4",
                _demo.HoverCell == start && back != null && backCells == string.Join(" ", ExpectedBack) && back.CostTenths == ExpectedLegTenths,
                $"hovered {Id(_demo.HoverCell)}; preview {backCells}; cost {back?.CostTenths}");
            ledgerBefore = w.Ledger;
            yield return Click();
            step = Ctl.LastStep;
            yield return WatchWalk(_report.walkBackFrames, "05a-seam-crossing-back", "mid-walk back, on the seam step");
            _report.walkedBack.AddRange(step != null ? step.Walked.Select(Id) : new string[0]);
            CheckLeg("back", step, ExpectedBack, ledgerBefore, 80 - ExpectedLegTenths, _report.walkBackFrames);
            bool sameUp = _demo.UnitUp.Equals(startUp);
            Add("home again: the same cell id N(0,46), the same ground up (bit for bit), still selected, no order left; 12.8 spent in all",
                w.Position == start && sameUp && Ctl.UnitSelected && !w.HasOrder && w.SpentTenths == 2 * ExpectedLegTenths,
                $"unit {Id(w.Position)}, up {_demo.UnitUp} vs start {startUp} (equal {sameUp}), selected {Ctl.UnitSelected}, order {w.Order.Count}, spent {w.SpentTenths}");
            QueueMouse(Parked);
            yield return Frames(3);
            yield return Capture("05-returned", "back on N(0,46) (the pointer parked outside the view)");

            // 5. The same cell and the same cost at every zoom step (the unit on N(0,46) again: E(78,2) is 6.4 away).
            yield return ZoomSweep(dest);

            // 6. The view never touches the economy; the guard's own probe; Esc.
            yield return ViewOnlyInputs();
            yield return GuardProbe();
            yield return EscCancel();
            yield return RightClickCancel();

            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? "" : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ the loop's checks

        private void CheckLeg(string label, OblateStep step, string[] expected, OblateLedger before, int leftAfter, List<FrameRecord> frames)
        {
            var w = Ctl.Walker;
            var walked = step != null ? step.Walked : new List<int>();
            string walkedText = string.Join(" ", walked.Select(Id));
            bool linked = walked.Count > 1;
            int seamSteps = 0, seamAt = -1;
            var kinds = new List<string>();
            for (int i = 1; i < walked.Count; i++)
            {
                if (!G.IsEdge(walked[i - 1], walked[i])) { linked = false; kinds.Add("NOT A LINK"); continue; }
                var k = G.KindOf(walked[i - 1], walked[i]);
                kinds.Add($"{k} {G.CostTenths(walked[i - 1], walked[i])}");
                if (k == OblateLinkKind.Seam) { seamSteps++; seamAt = i; }
            }
            Add($"{label}: a click (production mouse) walks {expected[0]} -> {expected[expected.Length - 1]} cell by cell, every step a stored link, crossing the north seam exactly once",
                step != null && step.Accepted && step.Arrived && walkedText == string.Join(" ", expected) && linked && seamSteps == 1,
                $"walked {walkedText}; steps [{string.Join(", ", kinds)}]; seam crossed at step {seamAt} ({(seamAt > 0 ? Id(walked[seamAt - 1]) + " -> " + Id(walked[seamAt]) : "none")})");
            Add($"{label}: movement comes from the surface path: 6 steps cost 6.4 (five lattice steps 1.0, the seam step 1.4), 8.0 -> 1.6 left",
                step != null && step.SpentTenths == ExpectedLegTenths && w.RemainingTenths == leftAfter && w.SpentTenths - before.SpentTenths == ExpectedLegTenths,
                $"spent {step?.SpentTenths}, left {w.RemainingTenths}, total spent {w.SpentTenths}");
            double worst = frames.Count > 0 ? frames.Max(f => f.upVsGroundNormalDeg) : 999;
            int seamFrames = frames.Count(f => f.seamStep);
            string dest = expected[expected.Length - 1];
            string Line(string text, string start) => text.Split('\n').FirstOrDefault(l => l.StartsWith(start, StringComparison.Ordinal)) ?? "(none)";
            Add($"{label}: the HUD says where the drawn unit is while it walks and says \"arrived\" only once it has landed (round 26 review)",
                _hudMidWalk.Contains("heading for " + dest) && !_hudMidWalk.Contains("arrived,") && !_hudMidWalk.Contains("arrived.") &&
                _hudLanded.Contains("arrived") && Line(_hudLanded, "Unit:").StartsWith("Unit: " + dest, StringComparison.Ordinal),
                $"on the seam step: [{Line(_hudMidWalk, "Unit:")}] [{Line(_hudMidWalk, "Last:")}]; landed: [{Line(_hudLanded, "Unit:")}] [{Line(_hudLanded, "Last:")}]");
            Add($"{label}: the unit stood on the ground's own up at every drawn frame of the walk (local down), the seam step included",
                frames.Count >= 6 && seamFrames > 0 && worst <= 0.5,
                Inv($"{frames.Count} frames ({seamFrames} on the seam step); largest angle between the unit's up and the ground's normal under it {worst:0.0000} deg; its down went from {(frames.Count > 0 ? frames[0].downFromAxisDeg : -1):0.0} to {(frames.Count > 0 ? frames[frames.Count - 1].downFromAxisDeg : -1):0.0} deg off the planet's axis"));
        }

        /// Frames until the unit's walk animation ends, one record per frame (the drawn unit against the analytic normal under it), and
        /// one capture in the middle of the seam step.
        private IEnumerator WatchWalk(List<FrameRecord> frames, string captureName, string note)
        {
            bool captured = false;
            int guard = 0;
            _hudMidWalk = "";
            while (guard++ < 5000 && !_finished)
            {
                if (!_demo.Animating && (frames.Count > 0 || guard > 10)) break;
                if (_demo.Animating)
                {
                    var t = _demo.UnitTransform;
                    var p = OblatePlanetDemo.O(t.position);
                    var up = OblatePlanetDemo.O(t.up);
                    var n = G.Sp.NormalAtPoint(p);
                    int from = _demo.WalkFrom, to = _demo.WalkTo;
                    bool seam = from >= 0 && to >= 0 && G.KindOf(from, to) == OblateLinkKind.Seam;
                    frames.Add(new FrameRecord
                    {
                        frame = Time.frameCount, time = Time.unscaledTime, step = _demo.WalkStepIndex + 1, from = Id(from), to = Id(to), seamStep = seam,
                        upVsGroundNormalDeg = (float)OVec.AngleDeg(up, n), downFromAxisDeg = (float)OVec.AngleDeg(-up, new OVec(0, -1, 0)),
                        x = (float)p.X, y = (float)p.Y, z = (float)p.Z,
                    });
                    if (seam && !captured && frames.Count(f => f.seamStep) >= 3)
                    {
                        captured = true;
                        _hudMidWalk = _demo.StatusText; // the HUD on the seam step (round 26 review: no "arrived" before the unit lands)
                        yield return Capture(captureName, note);
                        continue;
                    }
                }
                yield return null;
            }
            // The resting frame after the walk, too.
            yield return null;
            _hudLanded = _demo.StatusText;
            var tr = _demo.UnitTransform;
            var pe = OblatePlanetDemo.O(tr.position);
            frames.Add(new FrameRecord
            {
                frame = Time.frameCount, time = Time.unscaledTime, step = 0, from = Id(Ctl.Walker.Position), to = Id(Ctl.Walker.Position),
                upVsGroundNormalDeg = (float)OVec.AngleDeg(OblatePlanetDemo.O(tr.up), G.Sp.NormalAtPoint(pe)),
                downFromAxisDeg = (float)OVec.AngleDeg(-OblatePlanetDemo.O(tr.up), new OVec(0, -1, 0)), x = (float)pe.X, y = (float)pe.Y, z = (float)pe.Z,
            });
            yield return Frames(2);
        }

        private IEnumerator ZoomSweep(int dest)
        {
            var expected = Ctl.Walker.Preview(dest);
            var cells = new HashSet<string>();
            var costs = new HashSet<int>();
            int counted = 0;
            for (int k = 0; k <= OblateView.TopStep; k++)
            {
                yield return WheelTo(k);
                var s = ToScreen(G.P[dest]);
                float tile = TilePx(dest);
                var rec = new ZoomRecord { step = k, zoom = "x" + (1 << k), onScreen = OnScreen(s), screenX = s.x, screenY = s.y, tilePx = tile };
                if (rec.onScreen)
                {
                    yield return MoveTo(new Vector2(s.x, s.y));
                    rec.hovered = Id(_demo.HoverCell);
                    rec.previewTenths = _demo.HoverPlan?.CostTenths ?? -1;
                    rec.previewSteps = _demo.HoverPlan?.StepCount ?? -1;
                    rec.counted = tile >= 4f && !_demo.HoverOnUnit;
                    if (_demo.HoverOnUnit) rec.hovered += " (pointer on the unit marker)";
                    if (rec.counted) { counted++; cells.Add(rec.hovered); costs.Add(rec.previewTenths); }
                }
                _report.zooms.Add(rec);
                if (k == 0 || k == 3 || k == 5 || k == 7) yield return Capture($"06-zoom-x{1 << k}", $"zoom x{1 << k}, the pointer on E(78,2)");
            }
            Add("the same cell and the same cost at every zoom: the pointer on E(78,2) picks E(78,2) and previews 6.4 at every step where its hex is 4 px or more",
                counted >= 4 && cells.Count == 1 && cells.Contains("E(78,2)") && costs.Count == 1 && costs.Contains(expected.CostTenths),
                $"{counted} zoom steps counted; cells seen {string.Join(",", cells)}; costs seen {string.Join(",", costs)}; per step: " +
                string.Join("; ", _report.zooms.Select(z => Inv($"{z.zoom} tile {z.tilePx:0.0}px {(z.onScreen ? z.hovered + " " + z.previewTenths : "off screen")}"))));
            yield return WheelTo(OblateController.StartStep);
        }

        /// Every view input the owner has, through the devices; the economy's ledger must not move and the guard must count them.
        private IEnumerator ViewOnlyInputs()
        {
            var w = Ctl.Walker;
            var before = w.Ledger;
            int violationsBefore = Ctl.Guard.Violations;
            yield return ViewInput("wheel out x3, in x3", Wheel3());
            yield return ViewInput("middle-drag 240 px right, 120 px up", Drag());
            yield return ViewInput("Q", PressRoutine(Key.Q));
            yield return ViewInput("E", PressRoutine(Key.E));
            yield return ViewInput("Page Up", PressRoutine(Key.PageUp));
            yield return ViewInput("Page Down", PressRoutine(Key.PageDown));
            foreach (var key in new[] { Key.W, Key.A, Key.S, Key.D }) yield return ViewInput(key + " held 0.3 s", Hold(key, 0.3f));
            yield return ViewInput("F", PressRoutine(Key.F));
            yield return ViewInput("R", PressRoutine(Key.R));
            var after = w.Ledger;
            bool home = Ctl.View.Step == OblateController.StartStep && (Ctl.View.Focus - OblatePlanetDemo.StartViewFocus(G)).Length < 1e-9;
            Add("camera movement never touches the economy: wheel, middle-drag, Q/E, Page Up/Down, W/A/S/D, F and R (production devices) left the ledger exactly as it was",
                before.Equals(after) && Ctl.Guard.Violations == violationsBefore && _report.viewInputs.All(v => v.ledgerUnchanged && v.guardActionsAdded > 0) && home,
                $"ledger before {before}; after {after}; guard violations {Ctl.Guard.Violations - violationsBefore}; view actions guarded per input: " +
                string.Join(", ", _report.viewInputs.Select(v => $"{v.input} {v.guardActionsAdded}")) + $"; R brought the start view back: {home}");
        }

        private IEnumerator ViewInput(string name, IEnumerator input)
        {
            var before = Ctl.Walker.Ledger;
            int actions = Ctl.Guard.ViewActions;
            yield return input;
            _report.viewInputs.Add(new ViewRecord { input = name, guardActionsAdded = Ctl.Guard.ViewActions - actions, ledgerUnchanged = Ctl.Walker.Ledger.Equals(before) });
        }

        private IEnumerator Wheel3()
        {
            for (int i = 0; i < 3; i++) yield return Notch(-1f);
            for (int i = 0; i < 3; i++) yield return Notch(+1f);
        }

        private IEnumerator Drag()
        {
            var a = new Vector2(Width * 0.5f, Height * 0.5f);
            for (int i = 0; i <= 12; i++)
            {
                QueueMouse(a + new Vector2(20f * i, 10f * i), middle: true);
                yield return Frames(1);
            }
            QueueMouse(a + new Vector2(240f, 120f));
            yield return Frames(3);
        }

        /// The guard itself (a probe, not a camera input): an action that ends a turn, run as if it were a view action, must be caught
        /// and undone.
        private IEnumerator GuardProbe()
        {
            var w = Ctl.Walker;
            var before = w.Ledger;
            int violations = Ctl.Guard.Violations;
            Ctl.ViewActionForProbe("self-test leak probe (AdvanceTurn inside a view action)", () => { w.AdvanceTurn(); return true; });
            Add("the guard catches a leak and undoes it (probe: a turn ended inside a view action)",
                Ctl.Guard.Violations == violations + 1 && w.Ledger.Equals(before),
                $"violations {violations} -> {Ctl.Guard.Violations}; {Ctl.Guard.LastViolation}; ledger restored {w.Ledger.Equals(before)}");
            yield return Frames(1);
        }

        /// Esc drops an order: a route of several turns is clicked (this turn's part walked), then Esc: nothing refunded or spent.
        private IEnumerator EscCancel()
        {
            var w = Ctl.Walker;
            int far = G.IndexOf(new OblateCellId(OblateRegion.Belt, 78, 5));
            yield return PointAt(far);
            yield return Click();
            while (_demo.Animating) yield return null;
            var mid = w.Ledger;
            bool hadOrder = w.HasOrder;
            yield return Press(Key.Escape);
            var after = w.Ledger;
            Add("Esc drops the rest of an order: the unit stays, nothing refunded or spent",
                hadOrder && !w.HasOrder && after.Position == mid.Position && after.RemainingTenths == mid.RemainingTenths &&
                after.SpentTenths == mid.SpentTenths && after.GrantedTenths == mid.GrantedTenths,
                $"order {(hadOrder ? "there" : "missing")} before Esc, {w.Order.Count} cells after; ledger before {mid}; after {after}");
        }

        /// One selectable chunk per displayed space, in the player: the production pointer at a 16 x 9 grid of the start view; each
        /// tile it picks must be the tile DRAWN under it (the pointer inside that tile's projected fan, within 1 px).
        private IEnumerator PickGrid()
        {
            int picked = 0, inside = 0, nearest = 0, none = 0, noneConfirmed = 0, onUnit = 0;
            var misses = new List<string>();
            var noneAt = new List<Vector2>();
            var hitAt = new List<Vector2>();
            for (int j = 0; j < 9; j++)
                for (int i = 0; i < 16; i++)
                {
                    var at = new Vector2((i + 0.5f) / 16f * _cam.pixelWidth, (j + 0.5f) / 9f * _cam.pixelHeight);
                    QueueMouse(at);
                    yield return Frames(2);
                    if (_demo.HoverOnUnit) { onUnit++; continue; }
                    int cell = _demo.HoverCell;
                    // Round 26 review: every position against ALL 18,306 tiles, not only the picker's candidates: a pick must be the
                    // NEAREST tile along the pointer's ray (what the depth test draws), and nothing picked must mean no tile at all.
                    int brute = NearestTileOfAll(_cam.ScreenPointToRay(new Vector3(at.x, at.y, 0f)));
                    if (cell < 0)
                    {
                        none++;
                        noneAt.Add(at);
                        if (brute < 0) noneConfirmed++;
                        else if (misses.Count < 10) misses.Add(Inv($"({at.x:0},{at.y:0}) picked nothing but its ray meets {Id(brute)}"));
                        continue;
                    }
                    picked++;
                    hitAt.Add(at);
                    if (brute == cell) nearest++;
                    else if (misses.Count < 10) misses.Add(Inv($"({at.x:0},{at.y:0}) picked {Id(cell)} but the nearest tile is {Id(brute)}"));
                    if (InsideDrawnTile(cell, at)) inside++;
                    else if (misses.Count < 10) misses.Add(Inv($"({at.x:0},{at.y:0}) picked {Id(cell)}, outside its drawn outline"));
                }
            QueueMouse(Parked);
            yield return Frames(2);
            string frame = "no GPU frame (headless): background not sampled";
            bool frameOk = true;
            if (_gpu)
            {
                // A frame of the same view with the HUD switched off: every position that picked nothing must show the plain background,
                // all the same colour; the positions that picked a tile are listed by how far they are from it.
                var canvas = _demo.HudCanvas;
                canvas.enabled = false;
                yield return null;
                _cam.Render();
                var px = ReadRt();
                canvas.enabled = true;
                Color32 At(Vector2 v) => px[Mathf.Clamp((int)v.y, 0, Height - 1) * Width + Mathf.Clamp((int)v.x, 0, Width - 1)];
                int Diff(Color32 a, Color32 b) => Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
                var bg = noneAt.Count > 0 ? At(noneAt[0]) : new Color32(0, 0, 0, 255);
                int uniform = noneAt.Count(v => Diff(At(v), bg) <= 4);
                int hitsDistinct = hitAt.Count(v => Diff(At(v), bg) > 12);
                frameOk = uniform == noneAt.Count;
                frame = Inv($"HUD-less frame: background colour ({bg.r},{bg.g},{bg.b}) (camera background {_cam.backgroundColor}); {uniform}/{noneAt.Count} nothing-picked positions show it (within 4/255); {hitsDistinct}/{hitAt.Count} tile positions differ from it by more than 12/255");
            }
            Add("what is drawn is what is clicked: at a 16 x 9 grid of pointer positions (production mouse), every pick is the nearest of all 18,306 tiles along the pointer's ray and lies inside that tile's drawn outline; every position that picked nothing meets no tile at all and (GPU) shows the empty background",
                picked >= 60 && inside == picked && nearest == picked && noneConfirmed == none && frameOk,
                $"{picked} positions picked a tile: {nearest} the nearest of all tiles, {inside} inside its drawn outline (1 px tolerance); {none} picked nothing: {noneConfirmed} meet no tile at all; {onUnit} on the unit; {frame}; problems: {string.Join("; ", misses)}");
        }

        /// The nearest tile of ALL the planet's tiles along a ray (the drawn fans, both faces), or -1: the picker's answer, checked
        /// without its spheroid seed or candidate radius.
        private int NearestTileOfAll(Ray ray)
        {
            var o = OblatePlanetDemo.O(ray.origin);
            var d = OblatePlanetDemo.O(ray.direction).Normalized();
            double best = double.MaxValue;
            int cell = -1;
            for (int i = 0; i < G.Count; i++)
            {
                var tile = G.Tile[i];
                for (int k = 0; k < tile.Length; k++)
                    if (OblatePlanetGraph.RayTriangle(o, d, G.P[i], G.Corner[tile[k]], G.Corner[tile[(k + 1) % tile.Length]], out double t) && t < best)
                    { best = t; cell = i; }
            }
            return cell;
        }

        private Color32[] ReadRt()
        {
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            return _full.GetPixels32();
        }

        private bool InsideDrawnTile(int cell, Vector2 at)
        {
            var c = ToScreen(G.P[cell]);
            var tile = G.Tile[cell];
            for (int k = 0; k < tile.Length; k++)
            {
                var a = ToScreen(G.Corner[tile[k]]);
                var b = ToScreen(G.Corner[tile[(k + 1) % tile.Length]]);
                if (InTriangle(at, c, a, b, 1f)) return true;
            }
            return false;
        }

        private static bool InTriangle(Vector2 p, Vector3 a, Vector3 b, Vector3 c, float tolPx)
        {
            float Side(Vector3 u, Vector3 v)
            {
                var e = new Vector2(v.x - u.x, v.y - u.y);
                float len = e.magnitude;
                return len < 1e-6f ? 0f : (e.x * (p.y - u.y) - e.y * (p.x - u.x)) / len; // signed distance from the edge, px
            }
            float s1 = Side(a, b), s2 = Side(b, c), s3 = Side(c, a);
            return (s1 >= -tolPx && s2 >= -tolPx && s3 >= -tolPx) || (s1 <= tolPx && s2 <= tolPx && s3 <= tolPx);
        }

        /// A right-click drops an order too (the flat demo's other cancel), nothing refunded or spent.
        private IEnumerator RightClickCancel()
        {
            var w = Ctl.Walker;
            yield return Press(Key.Enter); // a fresh turn, so this turn's part of the route is walked first
            while (_demo.Animating) yield return null;
            // A target on screen (20 px inside the view, its hex 20 px or more) whose route needs more than this turn's 8.0.
            int far = -1;
            for (int k = G.K - 1; k >= 0 && far < 0; k--)
                for (int n = 60; n <= 100 && far < 0; n++)
                {
                    int c = G.IndexOf(new OblateCellId(OblateRegion.Belt, n, k));
                    var sc = ToScreen(G.P[c]);
                    if (!(sc.z > 0 && sc.x > 20 && sc.y > 20 && sc.x < _cam.pixelWidth - 20 && sc.y < _cam.pixelHeight - 20) || TilePx(c) < 20) continue;
                    if (w.Preview(c).CostTenths > OblateWalker.AllowanceTenths + 10) far = c;
                }
            _report.observations.Add($"right-click test target: {Id(far)}");
            yield return PointAt(far);
            yield return Click();
            while (_demo.Animating) yield return null;
            var mid = w.Ledger;
            bool hadOrder = w.HasOrder;
            QueueMouse(_pointer, right: true);
            yield return Frames(1);
            QueueMouse(_pointer);
            yield return Frames(2);
            var after = w.Ledger;
            Add("a right-click drops the rest of an order: the unit stays, nothing refunded or spent",
                hadOrder && !w.HasOrder && after.Position == mid.Position && after.RemainingTenths == mid.RemainingTenths &&
                after.SpentTenths == mid.SpentTenths && after.GrantedTenths == mid.GrantedTenths,
                $"order {(hadOrder ? "there" : "missing")} before the right-click, {w.Order.Count} cells after; ledger before {mid}; after {after}");
        }

        // ------------------------------------------------------------------ input (production: queued device events)

        private void QueueMouse(Vector2 position, bool left = false, bool middle = false, float scroll = 0f, bool right = false)
        {
            _pointer = position;
            _mouse.MakeCurrent();
            var state = new MouseState { position = position, scroll = new Vector2(0f, scroll) };
            if (left) state = state.WithButton(MouseButton.Left);
            if (middle) state = state.WithButton(MouseButton.Middle);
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

        private IEnumerator MoveTo(Vector2 at)
        {
            QueueMouse(at);
            yield return Frames(3);
        }

        private IEnumerator PointAt(int cell)
        {
            var s = ToScreen(G.P[cell]);
            if (!OnScreen(s)) _report.observations.Add($"{Id(cell)} is off screen at ({s.x:0},{s.y:0},{s.z:0.0})");
            yield return MoveTo(new Vector2(s.x, s.y));
        }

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

        private IEnumerator PressRoutine(Key key) { yield return Press(key); }

        private IEnumerator Hold(Key key, float seconds)
        {
            Keys(key);
            float until = Time.unscaledTime + seconds;
            while (Time.unscaledTime < until) yield return null;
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

        private IEnumerator WheelTo(int k)
        {
            int guard = 0;
            while (Ctl.View.Step != k && guard++ < 20) yield return Notch(Ctl.View.Step > k ? 1f : -1f);
            if (Ctl.View.Step != k) _report.observations.Add($"the wheel did not reach step {k} (at {Ctl.View.Step})");
        }

        // ------------------------------------------------------------------ the camera and the frames

        private Vector3 ToScreen(OVec p) => _cam.WorldToScreenPoint(OblatePlanetDemo.V(p));
        private string Xy(int cell) { var s = ToScreen(G.P[cell]); return Inv($"({s.x:0},{s.y:0})"); }
        private static readonly Vector2 Parked = new Vector2(-10f, -10f);
        private bool OnScreen(Vector3 s) => s.z > 0 && _cam.pixelRect.Contains(new Vector2(s.x, s.y));

        private float TilePx(int cell)
        {
            float worst = 0;
            var tile = G.Tile[cell];
            for (int i = 0; i < tile.Length; i++)
                for (int j = i + 1; j < tile.Length; j++)
                {
                    var a = ToScreen(G.Corner[tile[i]]); var b = ToScreen(G.Corner[tile[j]]);
                    worst = Mathf.Max(worst, new Vector2(a.x - b.x, a.y - b.y).magnitude);
                }
            return worst;
        }

        private IEnumerator Capture(string name, string note)
        {
            if (!_gpu || string.IsNullOrEmpty(_captureDir)) yield break;
            yield return null;
            _cam.Render();
            SaveRt(name, note);
        }

        /// A side view of the unit on a cell from a separate evidence camera (not the player's view): from outside the planet, along the
        /// ground, the planet's axis up, so the unit's lean against the world shows.
        private IEnumerator SideCapture(string name, int cell, string note)
        {
            if (!_gpu || string.IsNullOrEmpty(_captureDir)) yield break;
            yield return null;
            var go = new GameObject("OblateSelfTestSideCamera");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.targetTexture = _target;
            cam.fieldOfView = 40f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 2000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
            var p = G.P[cell];
            var n = G.Nrm[cell];
            var east = new OVec(-Math.Sin(G.Lambda[cell]), 0, Math.Cos(G.Lambda[cell]));
            var eye = p + east * 9.0 + n * 2.0;
            var look = p + n * 0.8;
            go.transform.SetPositionAndRotation(OblatePlanetDemo.V(eye), Quaternion.LookRotation(OblatePlanetDemo.V(look - eye), Vector3.up));
            cam.Render();
            SaveRt(name, note + Inv($"; ground up {OVec.AngleDeg(n, new OVec(0, 1, 0)):0.0} deg from the planet's axis"));
            Destroy(go);
        }

        private void SaveRt(string name, string note)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            Directory.CreateDirectory(_captureDir);
            string file = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(file, _full.EncodeToPNG());
            _report.captures.Add(new CaptureRecord { name = name, file = file, note = note, frame = Time.frameCount });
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

        private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        private static void Log(string message) => Debug.Log(LogPrefix + message);
    }
}
