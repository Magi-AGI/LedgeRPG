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
    /// Round 36 part B: the Wheel overlay's self-test on the scaled body (launch with VoxelPlanetDemo.FlagArg,
    /// VoxelPlanetDemo.ScaledArg, WheelSurfaceOverlay.FlagArg and FlagArg). Production input only: a virtual Mouse and Keyboard
    /// whose queued events the demo and the overlay read through Mouse.current / Keyboard.current (G, [ ], the digits, Page Up and
    /// Down, the pointer and the left button, Enter) - not a hand on a real device. Frames are rendered offscreen at 1280 x 720
    /// (D3D11, -batchmode without -nographics); headless runs check the same numbers without pixels. Exit 0 only if every check passes.
    public sealed class WheelSurfaceOverlaySelfTest : MonoBehaviour
    {
        public const string FlagArg = "--wheel-overlay-selftest";
        public const string OutArg = "--wheel-overlay-selftest-out";
        public const string CaptureArg = "--wheel-overlay-selftest-capture";
        private const string LogPrefix = "[WheelOverlaySelfTest] ";
        public const int Width = 1280, Height = 720;
        private static readonly string[] FeatureNames = { "earth_width", "volcanic_activity", "temperature", "humidity", "storminess", "metal" };

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class CaptureRecord { public string name, file, note, feature, camera; public int k, drawnLevel, northFaces, overlayVertices; public double low, high, sampleMs, meshMs; }
        [Serializable] public class ProbeRow { public string where; public double planXKm, planYKm, cubeKm, painted, atFaceCentre, atPointSameCell, flatExplorer, flatCellKm; public int level; public bool found; }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, screen, settingsSource;
            public bool isBatchMode;
            public int exitCode;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<CaptureRecord> captures = new List<CaptureRecord>();
            public List<ProbeRow> probes = new List<ProbeRow>();
            public List<string> timings = new List<string>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath, _captureDir;
        private bool _finished, _gpu, _manualPump, _pumpPending;
        private VoxelPlanetDemo _demo;
        private WheelSurfaceOverlay _ov;
        private Camera _cam;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private RenderTexture _target;
        private Texture2D _full;
        private Vector2 _pointer = new Vector2(-10f, -10f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(WheelSurfaceOverlaySelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<WheelSurfaceOverlaySelfTest>();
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
            if (_gpu && _demo != null && _demo.Ready && _cam != null)
            {
                // as the round 34 self-test does: the canvases a little in front of the camera, never smeared
                var eye = _demo.CameraWorld;
                _demo.Planet.LocalUp(eye.X, eye.Y, eye.Z, out double _, out double _, out double _, out double height);
                double ground = Math.Max(eye.Length - _demo.Planet.BoundingRadius, height);
                float plane = (float)Math.Max(1.0, Math.Min(_cam.transform.position.magnitude * 1e-3, 0.25 * ground));
                if (_demo.HudCanvas != null && _demo.HudCanvas.renderMode == RenderMode.ScreenSpaceCamera) _demo.HudCanvas.planeDistance = plane;
                if (_ov != null && _ov.PanelCanvas != null && _ov.PanelCanvas.renderMode == RenderMode.ScreenSpaceCamera) _ov.PanelCanvas.planeDistance = plane * 0.99f;
            }
            if (!_finished && Time.realtimeSinceStartup > 1800f) Finish(3, "timed out");
        }

        private void Add(string name, bool pass, string detail)
        {
            _report.checks.Add(new Check { name = name, pass = pass, detail = detail });
            Debug.Log(LogPrefix + (pass ? "PASS " : "FAIL ") + name + " :: " + detail);
        }

        private void StepLog(string what) { _report.steps.Add($"[{Time.realtimeSinceStartup:0.0}s] {what}"); Debug.Log(LogPrefix + "STEP " + what); }

        private VoxelPlanet P => _demo.Planet;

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
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                _ov = FindAnyObjectByType<WheelSurfaceOverlay>();
                if (_demo != null && _demo.Ready && _ov != null && _ov.Ready) break;
                yield return null;
            }
            _cam = _demo.ViewCamera;
            _report.settingsSource = _ov.SettingsSource;
            _mouse = InputSystem.AddDevice<Mouse>("OverlayTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("OverlayTestKeyboard");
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
                foreach (var canvas in new[] { _demo.HudCanvas, _ov.PanelCanvas })
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = _cam;
                    canvas.planeDistance = 1f;
                }
            }
            PointerTo(_pointer);
            yield return Frames(3);
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}; frames {(_gpu ? "offscreen 1280x720" : "none (-nographics)")}";

            PlanetClouds.Suppressed = true;             // round 37, test only: this test is about the overlay's paint (clouds have their own)
            yield return ButtonClick();
            Parity();
            yield return PickAndMove();
            yield return Overview();
            yield return EveryFeature();
            yield return SettingsFlow();
            yield return Oblique();
            yield return PointerReadsThePaintedFace();
            yield return OuterWheel();
            Memory();
            PanelLayout();
            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? "" : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ round 37: the on-screen button (the overlay starts off)

        private IEnumerator ButtonClick()
        {
            StepLog("the on-screen button: the overlay starts off; a click on the button turns it on and never reaches the ground");
            yield return Frames(3);
            bool startedOff = !_ov.On && _ov.OverlayRenderers.All(r => r == null || !r.enabled) && _ov.ButtonText.Contains("OFF");
            var unit = _demo.MarkerCell; int stops = _demo.OrderStops.Count; var pinned = _demo.PinnedHex; int clicks = _ov.ButtonClicks;
            var rect = _ov.ButtonScreenRect;
            yield return MoveTo(rect.center);
            yield return Frames(3);
            bool claimed = _demo.PointerOnControls && !_demo.HoverHex.HasValue && !_demo.HoverCube.HasValue;
            yield return Click();
            yield return Frames(5);
            bool turnedOn = _ov.On && _ov.ButtonClicks == clicks + 1 && _ov.ButtonText.Contains("ON");
            bool unitStill = _demo.MarkerCell.Equals(unit) && _demo.OrderStops.Count == stops && Equals(_demo.PinnedHex, pinned) && !_demo.Animating;
            var panel = _ov.PanelScreenRect;
            yield return MoveTo(panel.center);
            yield return Frames(3);
            bool panelClaimed = _demo.PointerOnControls && !_demo.HoverHex.HasValue;
            yield return Click();
            yield return Frames(4);
            bool stillOn = _ov.On && _demo.MarkerCell.Equals(unit) && _demo.OrderStops.Count == stops && Equals(_demo.PinnedHex, pinned);
            yield return MoveTo(rect.center);
            yield return Click();
            yield return Frames(4);
            bool offAgain = !_ov.On && _ov.OverlayRenderers.All(r => r == null || !r.enabled);
            yield return Tap(Key.G);
            yield return Frames(4);
            bool gOn = _ov.On;
            Add("the on-screen button (bottom right) starts the overlay off and turns it on and off with a click; G still does; a click on the button or the panel never reaches the ground (queued pointer at the button's screen rectangle, not a hand)",
                startedOff && claimed && turnedOn && unitStill && panelClaimed && stillOn && offAgain && gOn,
                $"started off {startedOff}; button at screen ({rect.xMin:0}, {rect.yMin:0}) {rect.width:0} x {rect.height:0} px; pointer over it claimed by the controls {claimed}; click -> on {turnedOn} (clicks {_ov.ButtonClicks}); the unit {unit} and its order ({stops} stops, pin {pinned}) unchanged {unitStill}; a click on the panel claimed {panelClaimed}, still on and nothing ordered {stillOn}; the button again -> off {offAgain}; G -> on {gOn}; the button now reads '{_ov.ButtonText}'");
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Settle();
            yield return Rebuilt();
        }

        // ------------------------------------------------------------------ the kernel, on its own: the card's 47 places

        private void Parity()
        {
            StepLog("kernel parity (the sampler alone, before any projection)");
            var asset = Resources.Load<TextAsset>("LedgeRPG/ledge_wheel_test_places");
            string sha;
            using (var h = SHA256.Create()) sha = string.Concat(h.ComputeHash(asset.bytes).Select(b => b.ToString("x2")));
            var c = WheelConfig.Reference();
            int rows = 0, zone = 0, combo = 0, radius = 0, feats = 0, featCells = 0, nulls = 0;
            foreach (var line in asset.text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).Skip(1))
            {
                var f = line.Split(',');
                rows++;
                double x = double.Parse(f[1], CultureInfo.InvariantCulture), y = double.Parse(f[2], CultureInfo.InvariantCulture), cell = double.Parse(f[3], CultureInfo.InvariantCulture);
                var s = LedgeWheel.Sample(x, y, cell, c);
                if (LedgeWheel.ZoneName(s.Zone) == f[4]) zone++;
                if (s.Combination == f[5]) combo++;
                if (f[6].Length == 0 || s.SmallestRadiusM.ToString("F6", CultureInfo.InvariantCulture) == f[6]) radius++;
                for (int k = 0; k < 6; k++)
                {
                    double? v = LedgeWheel.Feature(FeatureNames[k], x, y, cell, c);
                    if (f[7 + k].Length == 0) { if (!v.HasValue) nulls++; continue; }
                    featCells++;
                    if (v.HasValue && v.Value.ToString("F9", CultureInfo.InvariantCulture) == f[7 + k]) feats++;
                }
            }
            Add("kernel parity, separate from the projection: the sampler in the player's runtime reproduces the card's 47 places (zone, combination, radius and the six features as the file prints them, no data beyond the rim)",
                sha == "69e4c339bcd192c03ba988531dc2f796358bed041ca8b5d9e5a43a159f7c6b94" && rows == 47 && zone == 47 && combo == 47 && radius == 47 && featCells == 276 && feats == 276 && nulls == 6,
                $"file sha256 {sha}; zone {zone}/47, combination {combo}/47, radius {radius}/47, features {feats}/{featCells}, no data {nulls}/6");
        }

        // ------------------------------------------------------------------ picking and movement with the overlay on

        private IEnumerator PickAndMove()
        {
            StepLog("hex picking and movement with the overlay on");
            yield return Settle();
            // aimed from the geometry: round the start cell's floor point as projected through the camera, the first place whose
            // pick names a hex other than the unit's
            Pose(out var pos, out var fwd, out var right, out var up, out double focal);
            VoxelPlanet.FloorPoint(_demo.StartCell, out double fx, out double fy, out double fz);
            Project(new OVec(fx, fy, fz), pos, fwd, right, up, focal, out float ux, out float uy);
            Vector2 at = new Vector2(ux, uy);
            foreach (var off in new[] { new Vector2(70, 0), new Vector2(-70, 0), new Vector2(0, 70), new Vector2(0, -70), new Vector2(140, 0), new Vector2(-140, 0), new Vector2(0, 140), new Vector2(100, 100), new Vector2(-100, -100), new Vector2(200, 40) })
            {
                yield return MoveTo(new Vector2(ux, uy) + off);
                yield return Frames(3);
                if (_demo.HoverHex.HasValue && !_demo.HoverHex.Value.Equals(_demo.MarkerCell)) { at = new Vector2(ux, uy) + off; break; }
            }
            yield return MoveTo(at);
            yield return Frames(4);
            var hexOn = _demo.HoverHex; var cubeOn = _demo.HoverCube;
            yield return Tap(Key.G);
            yield return Frames(4);
            yield return MoveTo(at + new Vector2(1, 0)); yield return MoveTo(at);
            yield return Frames(4);
            var hexOff = _demo.HoverHex; var cubeOff = _demo.HoverCube;
            yield return Tap(Key.G);
            yield return Frames(4);
            Add("the overlay does not change what the pointer picks: the same hex and cube with it on and off (G)",
                hexOn.HasValue && hexOn.Equals(hexOff) && cubeOn.Equals(cubeOff) && _ov.On,
                $"on: hex {hexOn}, cube {cubeOn}; off: hex {hexOff}, cube {cubeOff}; overlay on again {_ov.On}");
            var start = _demo.MarkerCell;
            yield return Click();
            yield return Frames(4);
            int stops = _demo.OrderStops.Count;
            yield return Tap(Key.Enter);
            float until = Time.realtimeSinceStartup + 30f;
            yield return Frames(3);
            while ((_demo.Animating) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(3);
            Add("movement still works with the overlay on: a click on a hex and Enter walk the unit there (queued input, not a hand)",
                !_demo.MarkerCell.Equals(start) && hexOn.HasValue && _demo.MarkerCell.Equals(hexOn.Value),
                $"clicked hex {hexOn}; turn stops listed {stops}; unit from {start} to {_demo.MarkerCell}");
        }

        // ------------------------------------------------------------------ the whole northern face, from above

        private IEnumerator Overview()
        {
            StepLog("the northern face from above: overview, orientation, off, and paint only on the ground");
            _demo.ResetView();
            _demo.SetZoom(24);
            for (int i = 0; i < 4; i++) yield return Tap(Key.PageUp);
            yield return Tap(Key.Digit3);
            yield return Settle();
            yield return Rebuilt();
            Capture("a-overview-temperature", "the northern face from above, the overlay on, temperature (the HUD and the overlay's panel shown)");
            // the comparison frames below: the HUD hidden with H (the overlay's panel follows it), and, test only, the drawings laid over
            // the ground (hex outlines, routes, the lit hex, the unit) hidden, so the frames differ only by what the overlay paints
            yield return Tap(Key.H);
            yield return Frames(2);
            var on = CaptureBare("a-overview-temperature-bare-decorations", "test only: the same, the HUD hidden (H) and the outlines, routes and unit hidden");
            // orientation: plan (0, +y) up on the screen, plan (+x, 0) to its right, as the flat explorer
            double reach = _ov.Config.Layout.RimM * _ov.Config.Layout.WheelReach;
            Pose(out var pos, out var fwd, out var right, out var up, out double focal);
            Project(Surface(0, 0), pos, fwd, right, up, focal, out float px0, out float py0);
            Project(Surface(0, 0.5 * reach), pos, fwd, right, up, focal, out float pxU, out float pyU);
            Project(Surface(0.5 * reach, 0), pos, fwd, right, up, focal, out float pxR, out float pyR);
            var ela = LedgeWheel.Sample(0, 0.5 * reach, 0, _ov.Config);
            Add("orientation as the flat explorer: plan +y (Ela's wedge at world_ela_deg 90) is up on the screen and plan +x to the right, seen from above the north pole at heading 0",
                pyU > py0 + 50 && Math.Abs(pxU - px0) < 0.1f * (pyU - py0) && pxR > px0 + 50 && Math.Abs(pyR - py0) < 0.1f * (pxR - px0) && ela.Address.Length > 0 && ela.Address[0] == "Ela",
                $"pole at ({px0:0}, {py0:0}); plan (0, {0.5 * reach / 1000:0} km) at ({pxU:0}, {pyU:0}); plan ({0.5 * reach / 1000:0} km, 0) at ({pxR:0}, {pyR:0}); the world wheel's sector there: {string.Join("+", ela.Address.Take(1))}");
            yield return ProbePoints("overview");
            // no floating: every overlay vertex is the drawn vertex it copies (the same mesh positions, nothing lifted)
            double maxLift = 0; int compared = 0;
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                var ovr = mr.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r != mr);
                var owners = _demo.FaceOwners(mr);
                if (ovr == null || owners == null || !mr.enabled) continue;
                var tv = new List<Vector3>(); mr.GetComponent<MeshFilter>().sharedMesh.GetVertices(tv);
                var ov = new List<Vector3>(); ovr.GetComponent<MeshFilter>().sharedMesh.GetVertices(ov);
                int j = 0;
                for (int i = 0; i < owners.Count && j + 3 < ov.Count; i++)
                {
                    if (!_ov.TryPainted(mr, i, out double _, out Color32 _)) continue;
                    for (int q = 0; q < 4; q++) { maxLift = Math.Max(maxLift, (tv[4 * i + q] - ov[j + q]).magnitude); compared++; }
                    j += 4;
                }
            }
            // no fighting: along rays that meet the true lens first on its northern face, inside the rim, the overlay must show
            int northRays = 0, unpainted = 0;
            Color32[] offForFight = null, bareForFight = null;
            int edgeSpace = 0;
            if (_gpu)
            {
                yield return Tap(Key.G);
                yield return Frames(4);
                offForFight = CaptureBare("a-overview-off-for-fighting", "the same camera, overlay off (for the fighting count)");
                // where the ground is drawn at all: the frame without the ground's renderers (test only) differs there
                var hide = _demo.FineRenderers.Concat(_demo.CoarseRenderers).Where(r => r.enabled).ToList();
                foreach (var r in hide) r.enabled = false;
                bareForFight = CaptureBare("a-overview-no-ground-for-fighting", "test only: the same camera, the ground's renderers hidden");
                foreach (var r in hide) r.enabled = true;
                yield return Tap(Key.G);
                yield return Settle();
                yield return Rebuilt();
                Pose(out var pp, out var pf, out var pr, out var pu, out double pfoc);
                for (int y = 2; y < Height; y += 6)
                    for (int x = 2; x < Width; x += 6)
                    {
                        var dir = (pf * pfoc + pr * (x + 0.5 - Width / 2.0) + pu * (y + 0.5 - Height / 2.0)).Normalized();
                        if (!FirstLensHit(pp, dir, out var hit) || hit.Y <= 0) continue;
                        double r = Math.Sqrt(hit.X * hit.X + hit.Z * hit.Z);
                        if (r > 0.97 * P.Lens.RimRadius) continue;     // clear of the rim's own drawn edge
                        int i = y * Width + x;
                        // the drawn body is cubes: near its edge a ray can meet the true lens where no cube is drawn (space in both
                        // frames): no ground there to paint, counted apart
                        if (!Diff(offForFight[i], bareForFight[i])) { edgeSpace++; continue; }
                        northRays++;
                        // round 37: painted = ANY change (the frames are the same camera in one run, so an unpainted pixel is identical):
                        // the overlay's viridis blues lie within 20/255 of the natural ocean's blue, which the >20 test read as unpainted
                        if (!AnyChange(on[i], offForFight[i])) unpainted++;
                    }
            }
            Add("the overlay neither floats nor fights the ground: its vertices are the drawn vertices, and along rays that meet the northern face the overlay shows",
                compared > 0 && maxLift == 0.0 && (!_gpu || (northRays > 1000 && unpainted == 0)),
                $"{compared} overlay vertices compared with the drawn ones, largest distance {maxLift} (scene units); rays onto the northern face where the ground is drawn {northRays}, of them showing the bare ground {unpainted}; rays onto the true lens where no cube is drawn (the cubes' edge, space in both frames) {edgeSpace} ({(_gpu ? "GPU frames" : "no frames: headless")})");
            yield return Tap(Key.G);
            yield return Frames(4);
            bool allOff = _ov.OverlayRenderers.All(r => r == null || !r.enabled);
            Fits("overlay off");
            var off = CaptureBare("a-overview-off", "the same camera, the overlay switched off with G (HUD and decorations hidden, test only)");
            // the ground's own pixels: the frame without the terrain renderers (test only), the rest of the scene unchanged
            var fine = _demo.FineRenderers.ToList(); var coarse = _demo.CoarseRenderers.ToList();
            var was = fine.Concat(coarse).Select(r => r.enabled).ToList();
            foreach (var r in fine.Concat(coarse)) r.enabled = false;
            var bare = CaptureBare("a-overview-no-ground", "test only: the same camera with the ground's renderers hidden (the Ring, the sky and space remain)");
            int idx = 0; foreach (var r in fine.Concat(coarse)) r.enabled = was[idx++];
            yield return Frames(2);
            int changed = 0, outside = 0, groundPx = 0;
            if (on != null && off != null && bare != null)
                for (int i = 0; i < on.Length; i++)
                {
                    bool ground = Diff(off[i], bare[i]);
                    if (ground) groundPx++;
                    if (!Diff(on[i], off[i])) continue;
                    changed++;
                    if (!ground) outside++;
                }
            Add("G switches the overlay off (every overlay renderer off, the frame back to the plain ground), and the overlay painted only where the ground is: nothing on the Ring, the sky or space",
                allOff && (!_gpu || (changed > 10000 && outside == 0)),
                $"overlay renderers off {allOff}; pixels changed by the overlay {changed}; of them where the ground is not drawn {outside}; ground pixels {groundPx} ({(_gpu ? "GPU frames" : "no frames: headless")})");
            yield return Tap(Key.H);
            yield return Tap(Key.G);
            yield return Settle();
            yield return Rebuilt();
        }

        /// Test only: the demo's drawings laid over the ground (outlines, routes, the lit hex, the picked face, the unit), enabled now.
        private List<Renderer> Decorations()
        {
            var names = new HashSet<string> { "Hex outlines", "Seam hex outlines", "Lit hex: the movement indicator", "Selected chunk: its cubes", "Picked cube face", "Route this turn", "Route later turns", "Committed route" };
            var list = new List<Renderer>();
            foreach (var r in _demo.GetComponentsInChildren<Renderer>(false))
                if (r.enabled && (names.Contains(r.gameObject.name) || r.transform.root.name == "CubePlanetUnit" || r.GetComponentInParent<Transform>().name == "CubePlanetUnit" || IsUnder(r.transform, "CubePlanetUnit"))) list.Add(r);
            return list;
        }

        private Color32[] CaptureBare(string name, string note)
        {
            var d = Decorations();
            foreach (var r in d) r.enabled = false;
            var px = Capture(name, note);
            foreach (var r in d) r.enabled = true;
            return px;
        }

        private static bool IsUnder(Transform t, string name) { for (; t != null; t = t.parent) if (t.name == name) return true; return false; }

        // ------------------------------------------------------------------ every feature, chosen with its keys

        private IEnumerator EveryFeature()
        {
            StepLog("each feature with the digits, and ] to step");
            for (int i = 0; i < 6; i++)
            {
                int before = _ov.Rebuilds;
                yield return Tap(Key.Digit1 + i);
                yield return Rebuilt(before);
                var f = _ov.Config.Feature(FeatureNames[i]);
                bool legend = _ov.PanelText.Contains(FeatureNames[i]) && _ov.PanelText.Contains("[" + f.Unit + "]") && !HasInfinity(_ov.PanelText);
                Fits($"feature {FeatureNames[i]}");
                Add($"key {i + 1} paints {FeatureNames[i]} on its own scale, with its unit and range in the panel",
                    _ov.FeatureName == FeatureNames[i] && _ov.Rebuilds > before && legend && _ov.HasRange && _ov.High > _ov.Low && _ov.NorthFaces > 0 && _ov.SeaPale == f.InSea.HasValue,
                    $"faces painted {_ov.NorthFaces} (sea {_ov.SeaFaces}, no data {_ov.NoDataFaces}, rim {_ov.RimFaces}, shore {_ov.ShoreFaces}; southern left {_ov.SouthFaces}); range {_ov.Low:G6} to {_ov.High:G6} [{_ov.Unit}] over {_ov.RangeOver}; sampled in {_ov.LastSampleMs:0} ms, meshes {_ov.LastMeshMs:0} ms");
                Capture($"a{i + 1}-overview-{FeatureNames[i]}", $"the northern face from above, {FeatureNames[i]}");
                _report.timings.Add($"overview {FeatureNames[i]}: {_ov.NorthFaces} faces sampled in {_ov.LastSampleMs:0} ms, meshes in {_ov.LastMeshMs:0} ms ({_ov.OverlayVertices} vertices)");
            }
            string was = _ov.FeatureName;
            yield return Tap(Key.RightBracket);
            yield return Rebuilt();
            Add("] steps to the next feature (round the end)", _ov.FeatureName == FeatureNames[0] && was == FeatureNames[5], $"{was} -> {_ov.FeatureName}");
        }

        // ------------------------------------------------------------------ settings: the explorer's file, re-read when it changes

        private IEnumerator SettingsFlow()
        {
            StepLog("settings from the explorer's file: a LAYOUT and a FEATURES override, re-read live, then the program's own back");
            string path = _ov.SettingsPath;
            var reference = WheelConfig.Reference();
            Assert(reference.TrySet("LAYOUT.world_ela_deg", "0", out var a) == null);
            Assert(a.TrySet("FEATURES.temperature.out", "0", out var edited) == null);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, edited.ToJson());
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));   // a stamp the watcher cannot have seen
            int before = _ov.Rebuilds;
            float until = Time.realtimeSinceStartup + 10f;
            while ((_ov.Config.Layout.WorldElaDeg != 0.0 || _ov.Rebuilds <= before) && Time.realtimeSinceStartup < until) yield return null;
            yield return Tap(Key.Digit3);
            yield return Rebuilt();
            double reach = _ov.Config.Layout.RimM * _ov.Config.Layout.WheelReach;
            var east = LedgeWheel.Sample(0.5 * reach, 0, 0, _ov.Config);
            bool flat = _ov.Config.Feature("temperature").Out == 0.0;
            Capture("a-overview-settings-ela0-out0", "the explorer's settings file edited: world_ela_deg 0 (Ela's wedge to the right) and temperature out 0, re-read live");
            yield return ProbePoints("settings edited");
            Add("the overlay honours the explorer's settings file, LAYOUT and FEATURES overrides included, and re-reads it when it changes",
                _ov.Config.Layout.WorldElaDeg == 0.0 && flat && east.Address.Length > 0 && east.Address[0] == "Ela" && _ov.SettingsSource.Contains(path),
                $"file {path}; world_ela_deg {_ov.Config.Layout.WorldElaDeg}; temperature out {_ov.Config.Feature("temperature").Out}; halfway along +x the world wheel's sector is {string.Join("+", east.Address.Take(1))}; {_ov.SettingsSource}");
            // round 36 review (both reviewers): a view where no drawn face carries a value on the scale. wheel_reach 0.01 puts every
            // wheel within 160 km of the pole, and at the whole-world view (1,049 km cubes) no face's centre is nearer than 524 km:
            // all sea, and earth width is a land feature. The panel must say so, hide the bar and never show infinities.
            Assert(reference.TrySet("LAYOUT.wheel_reach", "0.01", out var tiny) == null);
            yield return Tap(Key.Digit1);
            yield return Rebuilt();
            before = _ov.Rebuilds;
            File.WriteAllText(path, tiny.ToJson());
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(15));
            until = Time.realtimeSinceStartup + 10f;
            while ((_ov.Config.Layout.WheelReach != 0.01 || _ov.Rebuilds <= before) && Time.realtimeSinceStartup < until) yield return null;
            yield return Rebuilt();
            Fits("no value in view");
            Capture("a-overview-no-value-in-view", "settings: wheel_reach 0.01, earth width (a land feature) at the whole-world view: every drawn face is sea, the panel says there is no value in view");
            int scaleFaces = _ov.NorthFaces - _ov.SeaFaces - _ov.NoDataFaces - _ov.RimFaces - _ov.ShoreFaces;
            Add("a view where no drawn face has a value on the scale says \"no value in view\", hides the colour bar and shows no infinities (wheel_reach 0.01, earth width, the whole-world view)",
                _ov.FeatureName == "earth_width" && _ov.Config.Layout.WheelReach == 0.01 && _ov.RangeOver == "none" && double.IsNaN(_ov.Low) && double.IsNaN(_ov.High) && !_ov.BarShown &&
                !HasInfinity(_ov.PanelText) && _ov.PanelText.Contains("no value in view") && scaleFaces == 0 && _ov.NorthFaces > 0,
                $"range over {_ov.RangeOver}; low {_ov.Low}, high {_ov.High}; bar shown {_ov.BarShown}; faces {_ov.NorthFaces}: sea {_ov.SeaFaces}, no data {_ov.NoDataFaces}, rim {_ov.RimFaces}, shore {_ov.ShoreFaces}, on the scale {scaleFaces}; panel: {_ov.PanelText.Replace("\n", " | ")}");
            // a positive example of the no-data grey: the Wheel's rim set inside the body's (12,000 km): faces beyond it have no data
            Assert(reference.TrySet("LAYOUT.rim_m", "12000000", out var small) == null);
            yield return Tap(Key.Digit3);
            yield return Rebuilt();
            before = _ov.Rebuilds;
            File.WriteAllText(path, small.ToJson());
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(20));
            until = Time.realtimeSinceStartup + 10f;
            while ((_ov.Config.Layout.RimM != 12000e3 || _ov.Rebuilds <= before) && Time.realtimeSinceStartup < until) yield return null;
            yield return Rebuilt();
            int greyFaces = 0, greyChecked = 0;
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                for (int i = 0; i < owners.Count; i++)
                {
                    if (!_ov.TryPainted(mr, i, out double pv, out Color32 pc) || !double.IsNaN(pv)) continue;
                    greyChecked++;
                    if (pc.r == WheelRender.NoDataA[0] && pc.g == WheelRender.NoDataA[1] && pc.b == WheelRender.NoDataA[2]) greyFaces++;
                }
            }
            Capture("a-overview-no-data-beyond-a-12000-km-rim", "settings: rim_m 12,000 km (inside the body's 16,000 km rim), temperature: the faces beyond the Wheel's rim are the explorer's no-data grey");
            Add("faces beyond the Wheel's rim are painted the no-data grey (rim_m 12,000 km, inside the body's rim: a positive example)",
                _ov.Config.Layout.RimM == 12000e3 && _ov.NoDataFaces > 0 && greyFaces == _ov.NoDataFaces && _ov.HasRange,
                $"faces with no value {greyChecked} (the rest of them on the rim's black ring); painted the no-data grey {greyFaces}; the overlay's count {_ov.NoDataFaces}; range {_ov.Low:G6} to {_ov.High:G6} over {_ov.RangeOver}");
            File.WriteAllText(path, reference.ToJson());
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(25));
            until = Time.realtimeSinceStartup + 10f;
            while ((_ov.Config.Layout.WorldElaDeg != 90.0 || _ov.Config.Layout.RimM != 16000e3 || _ov.Config.Layout.WheelReach != 0.9) && Time.realtimeSinceStartup < until) yield return null;
            yield return Rebuilt();
            Add("and back to the program's own settings when the file is", _ov.Config.ToJson() == reference.ToJson(), _ov.SettingsSource);
        }

        private static void Assert(bool ok) { if (!ok) throw new InvalidOperationException("self-test setup"); }

        // ------------------------------------------------------------------ an oblique view of the curved body

        private IEnumerator Oblique()
        {
            StepLog("an oblique view: the overlay follows the curved surface");
            yield return Tap(Key.Digit3);
            for (int i = 0; i < 6; i++) yield return Tap(Key.PageDown);
            yield return Settle();
            yield return Rebuilt();
            Capture("b-oblique-temperature", "the whole world from a low angle (tilt ~29), temperature: the overlay on the curved northern face");
            Fits("oblique");
            // round 36 review: the count from frames without the HUD and the panel (H) and the decorations, so it is the paint alone
            yield return Tap(Key.H);
            yield return Frames(2);
            var on = CaptureBare("b-oblique-temperature-bare", "test only: the same camera, the HUD and the panel hidden (H), decorations hidden");
            yield return Tap(Key.G);
            yield return Frames(4);
            var off = CaptureBare("b-oblique-off-bare", "test only: the same, the overlay off");
            yield return Tap(Key.G);
            yield return Settle();
            yield return Rebuilt();
            yield return Tap(Key.H);
            yield return Frames(2);
            int changed = 0;
            if (on != null && off != null) for (int i = 0; i < on.Length; i++) if (Diff(on[i], off[i])) changed++;
            Add("in an oblique view the overlay paints the curved face (and switches off)", !_gpu || changed > 5000, $"tilt {_demo.TiltDeg:0}; pixels changed by the overlay, the HUD, the panel and the decorations hidden: {changed}");
        }

        // ------------------------------------------------------------------ the pointer reads the face it is on, as painted

        /// Round 36 review: the overlay paints a face at the FACE's centre (a side face's is half a cube from its cube's);
        /// the pointer read its cube's centre. Now it reads the face. Checked two ways: for every painted face, the pointer's formula
        /// gives the painted value; and with the pointer on side faces (and top ones) of the oblique view, the reading is the
        /// face's painted value, at its centre, worked out once while the pointer rests.
        private IEnumerator PointerReadsThePaintedFace()
        {
            StepLog("the pointer reads the face under it as the overlay paints it (side faces included)");
            int all = 0, same = 0, sides = 0, sidesSame = 0;
            double maxOffset = 0;
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                for (int i = 0; i < owners.Count; i++)
                {
                    if (!_ov.TryPainted(mr, i, out double painted, out Color32 _)) continue;
                    var f = owners[i];
                    double got = _ov.ValueOfFace(f.Level, f.X, f.Y, f.Z, f.Dir, out double px, out double py, out byte _) ?? double.NaN;
                    all++;
                    bool eq = got.Equals(painted);
                    if (eq) same++;
                    if (f.Dir == 2 || f.Dir == 3) continue;
                    sides++;
                    if (eq) sidesSame++;
                    double e = VoxelPlanet.CubeEdge(f.Level);
                    maxOffset = Math.Max(maxOffset, Math.Max(Math.Abs(px - (f.X + 0.5) * e), Math.Abs(py - (f.Z + 0.5) * e)));
                }
            }
            Add("the pointer's reading is worked out as the paint is, for every painted face: the value at the face's own centre (side faces half a cube from their cube's centre)",
                all > 300 && same == all && sides > 30 && sidesSame == sides,
                $"{same} of {all} painted faces give the painted value exactly ({sidesSame} of {sides} side faces); a side face's centre is up to {maxOffset / 1000:0.###} km in plan from its cube's centre (what the pointer read before)");
            // with the pointer: side faces of this oblique view that face the camera, nearest first
            Pose(out var pos, out var fwd, out var right, out var up, out double focal);
            var cands = new List<(MeshRenderer mr, int i, VoxelFace f, Vector2 at, double dist)>();
            foreach (var mr in _demo.FineRenderers)
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                for (int i = 0; i < owners.Count; i++)
                {
                    if (!_ov.TryPainted(mr, i, out double _, out Color32 _)) continue;
                    var f = owners[i];
                    WheelSurfaceOverlay.FaceCentre(f.Level, f.X, f.Y, f.Z, f.Dir, out double cx, out double cy, out double cz, out double _);
                    VoxelMesh.Normal(f.Dir, out int nx, out int ny, out int nz);
                    var c = new OVec(cx, cy, cz);
                    var toCam = pos - c;
                    double dist = toCam.Length;
                    if ((toCam.X * nx + toCam.Y * ny + toCam.Z * nz) / dist < 0.35) continue;
                    if (!Project(c, pos, fwd, right, up, focal, out float sx, out float sy)) continue;
                    if (sx < 40 || sx > _pw - 40 || sy < 40 || sy > _ph - 200) continue;
                    cands.Add((mr, i, f, new Vector2(sx, sy), dist));
                }
            }
            int sideTried = 0, sideHit = 0, sideOk = 0, topTried = 0, topHit = 0, topOk = 0;
            var notes = new List<string>();
            foreach (bool side in new[] { true, false })
            {
                var list = cands.Where(c => (c.f.Dir != 2 && c.f.Dir != 3) == side).OrderBy(c => c.dist).ToList();
                int step = Math.Max(1, list.Count / 30);
                for (int j = 0; j < list.Count && (side ? sideHit < 6 && sideTried < 40 : topHit < 3 && topTried < 15); j += step)
                {
                    var c = list[j];
                    if (side) sideTried++; else topTried++;
                    yield return MoveTo(c.at);
                    yield return Frames(3);
                    var hc = _demo.HoverCube;
                    if (!hc.HasValue || hc.Value.level != c.f.Level || hc.Value.x != c.f.X || hc.Value.y != c.f.Y || hc.Value.z != c.f.Z || _demo.HoverDir != c.f.Dir) continue;
                    if (side) sideHit++; else topHit++;
                    _ov.TryPainted(c.mr, c.i, out double painted, out Color32 _);
                    WheelSurfaceOverlay.FaceCentre(c.f.Level, c.f.X, c.f.Y, c.f.Z, c.f.Dir, out double cx, out double _, out double cz, out double e);
                    var r = _ov.Pointer;
                    int samples = _ov.PointerSamples;
                    yield return Frames(30);                                   // resting: the value is not worked out again
                    string shown = double.IsNaN(painted) ? "no data" : "= " + painted.ToString("G6", CultureInfo.InvariantCulture);
                    bool ok = r.OnFace && r.PlanX == cx && r.PlanY == cz && (r.HasValue ? r.Value.Equals(painted) : double.IsNaN(painted)) && _ov.PanelText.Contains(shown) && _ov.PointerSamples == samples;
                    if (ok) { if (side) sideOk++; else topOk++; }
                    if (notes.Count < 8) notes.Add($"{(side ? "side" : "top")} face L{c.f.Level} ({c.f.X},{c.f.Y},{c.f.Z}) dir {c.f.Dir}: painted {painted:G6}, read {r.Value:G6} at plan ({cx / 1000:0.###}, {cz / 1000:0.###}) km, its cube's centre ({(c.f.X + 0.5) * e / 1000:0.###}, {(c.f.Z + 0.5) * e / 1000:0.###}) km{(ok ? "" : " MISMATCH")}");
                }
            }
            Fits("pointer on a face");
            Add("with the pointer on side faces (and top faces) of the oblique view, the panel reads the face's painted value at the face's centre, worked out once while it rests (queued input, not a hand)",
                sideHit >= 3 && sideOk == sideHit && topHit >= 1 && topOk == topHit,
                $"side faces aimed at {sideTried}, picked by the demo {sideHit}, read as painted {sideOk}; top faces aimed at {topTried}, picked {topHit}, read as painted {topOk}; " + string.Join("; ", notes));
            yield return MoveTo(new Vector2(-10f, -10f));
        }

        // ------------------------------------------------------------------ the panel's layout

        private readonly List<string> _fitNotes = new List<string>();
        private bool _fitAll = true;

        private void Fits(string when)
        {
            bool ok = _ov.PanelFits(out string detail);
            _fitAll &= ok;
            if (_fitNotes.Count < 12) _fitNotes.Add($"{when}: {(ok ? "fits" : "DOES NOT FIT")} ({detail})");
        }

        private void PanelLayout()
        {
            Add("the overlay's panel: every line fits its own box and nothing overlaps the colour bar, in each state the run showed (round 36 review: the text ran into the bar)",
                !_gpu || (_fitAll && _fitNotes.Count >= 8),
                (_gpu ? "" : "not asserted headless (no fonts drawn); measured: ") + string.Join(" | ", _fitNotes));
        }

        private static bool HasInfinity(string s) => s.IndexOf("Infinity", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf('\u221E') >= 0;

        // ------------------------------------------------------------------ one outer wheel, closer

        private IEnumerator OuterWheel()
        {
            StepLog("the east outer wheel, closer: finer cubes, finer samples");
            var L = _ov.Config.Layout;
            double reach = L.RimM * L.WheelReach, ex = reach * LedgeWheel.ChildDist, er = reach * LedgeWheel.ChildSize;
            int coarseFaces = _ov.NorthFaces;
            _demo.ResetView();
            _demo.SetFocus(Surface(ex, 0));
            _demo.SetZoom(20);
            for (int i = 0; i < 4; i++) yield return Tap(Key.PageUp);
            yield return Tap(Key.Digit2);
            yield return Settle();
            yield return Rebuilt();
            Capture("c-outer-wheel-volcanic", "the east outer wheel (radius " + (er / 1000).ToString("0", CultureInfo.InvariantCulture) + " km) from above at k = 20, volcanic activity");
            yield return ProbePoints("outer wheel");
            yield return Tap(Key.Digit3);
            yield return Settle();
            yield return Rebuilt();
            Capture("c-outer-wheel-temperature", "the same, temperature");
            Fits("outer wheel");
            double cube = VoxelPlanet.CubeEdge(_demo.DrawnLevel);
            Add("closer in, the overlay is sampled finer: one sample a drawn cube, the cubes the demo draws at this zoom",
                _demo.DrawnLevel < 19 && _ov.NorthFaces > 0, $"drawn level {_demo.DrawnLevel} ({cube / 1000:0.#} km cubes, the metres a sample); {_ov.NorthFaces} faces sampled (the whole-world view: {coarseFaces})");
            // round 36 review: on a coarser ring's far ground the pointer gives no reading (its colour is a coarser cube's), and says so
            for (int i = 0; i < 6; i++) yield return Tap(Key.PageDown);
            yield return Settle();
            yield return Rebuilt();
            bool far = false; string farText = ""; (int x, int y, int z, int level)? farCube = null;
            for (float sy = (float)_ph - 30f; sy > (float)_ph / 2f && !far; sy -= 12f)
            {
                yield return MoveTo(new Vector2((float)(_pw / 2), sy));
                yield return Frames(2);
                if (_demo.HoverCube.HasValue && _demo.HoverCube.Value.level != _demo.DrawnLevel) { far = _ov.Pointer.Far; farCube = _demo.HoverCube; farText = _ov.PanelText; }
            }
            Fits("far ground");
            Add("on a coarser ring's far ground the pointer gives no value and says so (the colour there is a coarser cube's)",
                farCube.HasValue && far && farText.Contains("far ground") && farText.Contains("no reading"),
                farCube.HasValue ? $"pointer over a level-{farCube.Value.level} cube (the finest ring is level {_demo.DrawnLevel}); the panel: {farText.Replace("\n", " | ")}" : "no far ground found under the screen's centre line");
        }

        /// Same places, flat and 3D: the overlay's painted value at the drawn top face over a plan place, against the sampler at the
        /// face's centre (the value the overlay must have painted), at the place itself with the same cube, and as the flat explorer
        /// shows it at that place over the whole face (700 px: 48 km a pixel).
        private IEnumerator ProbePoints(string where)
        {
            yield return null;
            var c = _ov.Config;
            var places = new List<(double, double)>();
            double reach = c.Layout.RimM * c.Layout.WheelReach;
            for (int i = 0; i < 12; i++) { double th = i * Math.PI / 6 + 0.2, r = (0.1 + 0.07 * i) * reach; places.Add((r * Math.Cos(th), r * Math.Sin(th))); }
            if (where == "outer wheel") { double ex = reach * LedgeWheel.ChildDist; places.Clear(); for (int i = 0; i < 12; i++) places.Add((ex + (i % 4 - 1.5) * 300e3, (i / 4 - 1) * 300e3)); }
            int found = 0, exact = 0;
            double maxSame = 0, maxFlat = 0;
            foreach (var (x, y) in places)
            {
                var row = new ProbeRow { where = where, planXKm = x / 1000, planYKm = y / 1000 };
                foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
                {
                    if (!mr.enabled) continue;
                    var owners = _demo.FaceOwners(mr);
                    if (owners == null) continue;
                    for (int i = 0; i < owners.Count && !row.found; i++)
                    {
                        var f = owners[i];
                        if (f.Dir != 2) continue;                     // a top face of the northern (Top) view
                        double e = VoxelPlanet.CubeEdge(f.Level);
                        if (Math.Floor(x / e) != f.X || Math.Floor(y / e) != f.Z) continue;
                        if (!_ov.TryPainted(mr, i, out double painted, out Color32 _)) continue;
                        row.found = true; row.level = f.Level; row.cubeKm = e / 1000; row.painted = painted;
                        row.atFaceCentre = LedgeWheel.Feature(_ov.FeatureName, (f.X + 0.5) * e, (f.Z + 0.5) * e, e, c) ?? double.NaN;
                        row.atPointSameCell = LedgeWheel.Feature(_ov.FeatureName, x, y, e, c) ?? double.NaN;
                        row.flatCellKm = 33600.0 / 700.0;
                        row.flatExplorer = LedgeWheel.Feature(_ov.FeatureName, x, y, 48000.0, c) ?? double.NaN;
                    }
                    if (row.found) break;
                }
                _report.probes.Add(row);
                if (!row.found) continue;
                found++;
                if (row.painted.Equals(row.atFaceCentre)) exact++;
                maxSame = Math.Max(maxSame, Math.Abs(row.painted - row.atPointSameCell));
                maxFlat = Math.Max(maxFlat, Math.Abs(row.painted - row.flatExplorer));
            }
            Add($"same places, flat and 3D ({where}): the overlay painted each drawn top face with the sampler's value at the face's centre, exactly",
                found >= 8 && exact == found,
                $"{found} of {places.Count} places under a drawn top face; painted = the sampler at the face centre in {exact}; largest |painted - the sampler at the place itself, same cube| {maxSame:G4}; largest |painted - the flat explorer at the place (48 km pixel)| {maxFlat:G4} [{_ov.Unit}] (the difference is where in the cube and at what cube size it is asked)");
        }

        private void Memory()
        {
            long before = GC.GetTotalMemory(false);
            _report.timings.Add($"overlay: {_ov.Rebuilds} rebuilds, {_ov.OverlayRenderers.Count} overlay meshes (one a terrain renderer, reused), last rebuild {_ov.NorthFaces} faces / {_ov.OverlayVertices} vertices; managed heap {before / (1024 * 1024)} MB now, {_ov.ManagedBytesAfterLastRebuild / (1024 * 1024)} MB after the last rebuild");
            int terrain = _demo.FineRenderers.Count() + _demo.CoarseRenderers.Count();
            // round 37: one overlay mesh for each terrain renderer the demo has made (one a face style, never destroyed: the natural
            // materials add styles, so the old fixed cap of 128 no longer fits; the relation is the bound)
            Add("the overlay keeps one mesh for each terrain renderer and reuses its buffers (no unbounded growth over the run)",
                _ov.OverlayRenderers.Count <= terrain && _ov.Rebuilds > 6, $"{_ov.OverlayRenderers.Count} overlay renderers for {terrain} terrain renderers, after {_ov.Rebuilds} rebuilds");
        }

        // ------------------------------------------------------------------ helpers

        private OVec Surface(double planX, double planY)
        {
            double r = Math.Sqrt(planX * planX + planY * planY);
            var p0 = new OVec(planX, P.Lens.HeightAt(Math.Min(r, P.Lens.RimRadius)), planY);
            P.LocalUp(p0.X, p0.Y, p0.Z, out double ux, out double uy, out double uz, out double h);
            return p0 - new OVec(ux, uy, uz) * h;
        }

        private void Pose(out OVec pos, out OVec fwd, out OVec right, out OVec up, out double focal)
        {
            _demo.Pose(out pos, out var target, out var upHint);
            fwd = (target - pos).Normalized();
            right = upHint.Cross(fwd).Normalized();
            up = fwd.Cross(right).Normalized();
            _pw = _cam.pixelWidth; _ph = _cam.pixelHeight;
            focal = (_ph / 2.0) / Math.Tan(VoxelZoom.FovDeg * 0.5 * Math.PI / 180.0);
        }

        private double _pw = Width, _ph = Height;

        /// The camera's pixel point (from the bottom left) of a world point, through the demo's own pose.
        private bool Project(OVec p, OVec pos, OVec fwd, OVec right, OVec up, double focal, out float sx, out float sy)
        {
            var d = p - pos;
            double z = d.Dot(fwd);
            sx = sy = 0;
            if (z <= 0) return false;
            sx = (float)(_pw / 2.0 + d.Dot(right) / z * focal);
            sy = (float)(_ph / 2.0 + d.Dot(up) / z * focal);
            return true;
        }

        /// The first point of the true lens (r <= rim, |y| <= its height there) along a ray, sampled through the bounding sphere.
        private bool FirstLensHit(OVec o, OVec d, out OVec hit)
        {
            hit = default;
            double br = P.BoundingRadius, bq = o.Dot(d), cq = o.Dot(o) - br * br, disc = bq * bq - cq;
            if (disc <= 0) return false;
            double sq = Math.Sqrt(disc), t0 = Math.Max(0, -bq - sq), t1 = -bq + sq;
            if (t1 <= 0) return false;
            for (int i = 0; i <= 1024; i++)
            {
                var p = o + d * (t0 + (t1 - t0) * i / 1024.0);
                double r = Math.Sqrt(p.X * p.X + p.Z * p.Z);
                if (r <= P.Lens.RimRadius && Math.Abs(p.Y) <= P.Lens.HeightAt(r)) { hit = p; return true; }
            }
            return false;
        }

        private static bool Diff(Color32 a, Color32 b) => Math.Abs(a.r - b.r) > 20 || Math.Abs(a.g - b.g) > 20 || Math.Abs(a.b - b.b) > 20;
        private static bool AnyChange(Color32 a, Color32 b) => Math.Abs(a.r - b.r) > 2 || Math.Abs(a.g - b.g) > 2 || Math.Abs(a.b - b.b) > 2;

        private Color32[] Capture(string name, string note)
        {
            var rec = new CaptureRecord { name = name, note = note, feature = _ov.FeatureName, k = _demo.ZoomLevel, drawnLevel = _demo.DrawnLevel, northFaces = _ov.NorthFaces, overlayVertices = _ov.OverlayVertices, low = _ov.Low, high = _ov.High, sampleMs = _ov.LastSampleMs, meshMs = _ov.LastMeshMs };
            _demo.Pose(out var pos, out var target, out var upHint);
            rec.camera = $"position ({pos.X:0}, {pos.Y:0}, {pos.Z:0}); target ({target.X:0}, {target.Y:0}, {target.Z:0}); tilt {_demo.TiltDeg:0}; heading {_demo.HeadingDeg:0}";
            _report.captures.Add(rec);
            if (!_gpu || string.IsNullOrEmpty(_captureDir)) { rec.note = "no frame (headless): " + note; return null; }
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            Directory.CreateDirectory(_captureDir);
            rec.file = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(rec.file, _full.EncodeToPNG());
            rec.note = "real in-game frame (offscreen, queued input, not a hand): " + note;
            return _full.GetPixels32();
        }

        private IEnumerator Settle()
        {
            for (int i = 0; i < 3; i++) yield return null;
            float until = Time.realtimeSinceStartup + 60f;
            while ((_demo.Gliding || _demo.Settling) && Time.realtimeSinceStartup < until) yield return null;
            for (int i = 0; i < 6; i++) yield return null;
        }

        private IEnumerator Rebuilt(int before = -1)
        {
            float until = Time.realtimeSinceStartup + 20f;
            if (before >= 0) while (_ov.Rebuilds <= before && Time.realtimeSinceStartup < until) yield return null;
            for (int i = 0; i < 4; i++) yield return null;
        }

        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private void PointerTo(Vector2 at, bool left = false)
        {
            _pointer = at;
            _mouse.MakeCurrent();
            var state = new MouseState { position = at };
            if (left) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        private IEnumerator MoveTo(Vector2 at) { PointerTo(at); yield return Frames(3); }

        private IEnumerator Click() { PointerTo(_pointer, true); yield return Frames(1); PointerTo(_pointer); yield return Frames(2); }

        private IEnumerator Tap(Key key)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            if (_manualPump) _pumpPending = true;
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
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
            Debug.Log(LogPrefix + $"{_report.result} exit {exitCode} {reason}; checks {_report.checks.Count(c => c.pass)}/{_report.checks.Count}");
            if (_target != null && _cam != null) { _cam.targetTexture = null; _target.Release(); }
            Application.Quit(exitCode);
        }
    }
}
