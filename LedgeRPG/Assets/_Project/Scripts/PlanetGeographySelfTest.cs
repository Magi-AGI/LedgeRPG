using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeRPG
{
    /// Round 37: the Wheel-driven geography's self-test in the built player (launch with VoxelPlanetDemo.FlagArg,
    /// VoxelPlanetDemo.ScaledArg, WheelSurfaceOverlay.FlagArg and FlagArg). Production input only (a virtual Mouse and Keyboard whose
    /// queued events the demo and the overlay read - not a hand). Frames offscreen at 1280 x 720 (D3D11, -batchmode without
    /// -nographics); headless runs check the same numbers without pixels. Proves: the shape is in the cubes, the hits and the hex ground;
    /// the elements do what they say, from the DRAWN faces; the coarse pattern holds as the view zooms in; the overlay only paints; the
    /// button is a control; the shaped meshes follow the true surface. Exit 0 only if every check passes.
    public sealed class PlanetGeographySelfTest : MonoBehaviour
    {
        public const string FlagArg = "--geo-selftest";
        public const string OutArg = "--geo-selftest-out";
        public const string CaptureArg = "--geo-selftest-capture";
        private const string LogPrefix = "[GeoSelfTest] ";
        public const int Width = 1280, Height = 720;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class CaptureRecord { public string name, file, note, camera; public int k, drawnLevel, faces; }
        [Serializable] public class SiteRecord { public string name, note; public double planXKm, planYKm, liftKm; public int site; }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, screen;
            public int exitCode, cloudPuffs;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<CaptureRecord> captures = new List<CaptureRecord>();
            public List<SiteRecord> sites = new List<SiteRecord>();
            public List<string> measures = new List<string>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath, _captureDir;
        private bool _finished, _gpu, _manualPump, _pumpPending;
        private VoxelPlanetDemo _demo;
        private WheelSurfaceOverlay _ov;
        private PlanetClouds _clouds;
        private Camera _cam;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private RenderTexture _target;
        private Texture2D _full;
        private Vector2 _pointer = new Vector2(-10f, -10f);
        private double _pw = Width, _ph = Height;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(PlanetGeographySelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<PlanetGeographySelfTest>();
            t._outPath = Arg(args, OutArg);
            t._captureDir = Arg(args, CaptureArg);
            t._report.commandLine = string.Join(" ", args);
        }

        private static string Arg(string[] args, string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

        private void Start() { Application.logMessageReceived += OnLog; StartCoroutine(Run()); }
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
        private PlanetGeography G => _demo.Planet.Geo;

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            _report.unityVersion = Application.unityVersion;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _gpu = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            while (!_finished)
            {
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                _ov = FindAnyObjectByType<WheelSurfaceOverlay>();
                _clouds = FindAnyObjectByType<PlanetClouds>();
                if (_demo != null && _demo.Ready && _ov != null && _ov.Ready) break;
                yield return null;
            }
            _cam = _demo.ViewCamera;
            _mouse = InputSystem.AddDevice<Mouse>("GeoTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("GeoTestKeyboard");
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
            if (G == null) { Finish(2, "no geography: launched with --r36-planet?"); yield break; }
            yield return Frames(4);
            _report.cloudPuffs = _clouds != null ? _clouds.Puffs : -1;
            Add("the planet has the Wheel-driven geography, the overlay starts off, and the clouds are built",
                G != null && !_ov.On && _clouds != null && _clouds.Puffs > 0,
                $"geography {(G != null)}; overlay on {_ov.On} ('{_ov.ButtonText}'); cloud puffs {(_clouds != null ? _clouds.Puffs : -1)}");
            yield return Button();
            yield return SitesStrip();
            yield return Orbit();
            yield return JumpKey();
            FindSites(out var mountain, out var lake, out var coast, out double mountainLift);
            yield return Sites(mountain, lake, coast, mountainLift);
            yield return ElevationInMeshAndHits(mountain);
            yield return OverlayOnlyPaints(mountain);
            yield return FieldEffects();
            yield return Multiscale(coast);
            yield return PanOverLand(mountain);
            yield return PicksOverTheIsland();
            yield return Smoothing();
            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? "" : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ the button

        private IEnumerator Button()
        {
            StepLog("the overlay's on-screen button with a queued pointer");
            var unit = _demo.MarkerCell; int stops = _demo.OrderStops.Count; var pinned = _demo.PinnedHex; int clicks = _ov.ButtonClicks;
            var rect = _ov.ButtonScreenRect;
            yield return MoveTo(rect.center);
            yield return Frames(3);
            bool claimed = _demo.PointerOnControls && !_demo.HoverHex.HasValue && !_demo.HoverCube.HasValue;
            yield return Click();
            yield return Frames(5);
            bool on = _ov.On && _ov.ButtonClicks == clicks + 1;
            bool still = _demo.MarkerCell.Equals(unit) && _demo.OrderStops.Count == stops && Equals(_demo.PinnedHex, pinned) && !_demo.Animating;
            yield return Click();
            yield return Frames(5);
            bool off = !_ov.On && _ov.ButtonClicks == clicks + 2 && _ov.OverlayRenderers.All(r => r == null || !r.enabled);
            bool still2 = _demo.MarkerCell.Equals(unit) && _demo.OrderStops.Count == stops && Equals(_demo.PinnedHex, pinned);
            Add("the button: a queued pointer at its screen rectangle turns the overlay on and off; the pointer there picks nothing and the clicks move nothing",
                claimed && on && still && off && still2,
                $"button at ({rect.xMin:0}, {rect.yMin:0}) {rect.width:0} x {rect.height:0} px; claimed {claimed}; click 1 -> on {on}; click 2 -> off {off}; unit {_demo.MarkerCell} (was {unit}), stops {_demo.OrderStops.Count} (was {stops}), pin {_demo.PinnedHex} (was {pinned})");
            yield return MoveTo(new Vector2(-10f, -10f));
        }

        // ------------------------------------------------------------------ round 37 review: the continent strip is a control

        private IEnumerator SitesStrip()
        {
            StepLog("the continent strip (left of the button): a queued click flies to the next continent and never reaches the ground");
            var unit = _demo.MarkerCell; int stops = _demo.OrderStops.Count; var pinned = _demo.PinnedHex; int before = _ov.Site, clicks = _ov.SitesClicks;
            var rect = _ov.SitesScreenRect;
            yield return MoveTo(rect.center);
            yield return Frames(3);
            bool claimed = _demo.PointerOnControls && !_demo.HoverHex.HasValue && !_demo.HoverCube.HasValue;
            yield return Click();
            yield return Frames(5);
            bool advanced = _ov.SitesClicks == clicks + 1 && _ov.Site == ((before + 1) % 12 + 12) % 12;
            bool still = _demo.MarkerCell.Equals(unit) && _demo.OrderStops.Count == stops && Equals(_demo.PinnedHex, pinned) && !_demo.Animating;
            Add("the continent strip is a control: a queued pointer at its rectangle is claimed (nothing hovered or picked), its click flies to the next continent, and the unit and its order do not change",
                claimed && advanced && still,
                $"strip at ({rect.xMin:0}, {rect.yMin:0}) {rect.width:0} x {rect.height:0} px; claimed {claimed}; site {before} -> {_ov.Site} ({_ov.SiteName(_ov.Site)}) {advanced}; unit {_demo.MarkerCell} (was {unit}), stops {_demo.OrderStops.Count} (was {stops}), pin {_demo.PinnedHex} (was {pinned})");
            yield return MoveTo(new Vector2(-10f, -10f));
            _demo.ResetView();
            yield return Settle();
        }

        // ------------------------------------------------------------------ round 37 review: panning over raised land

        private IEnumerator PanOverLand((double x, double z) mountain)
        {
            StepLog("J to Wim, onto its highest ground, then W/A/S/D: the focus stays on the lifted ground and the eye outside it, at k 21, 16 and 10");
            var lines = new List<string>(); bool ok = true; int samples = 0, raised = 0;
            _ov.JumpToSite(8);
            yield return Settle();
            foreach (int k in new[] { 21, 16, 10 })
            {
                // the wheel's own centre can be sea or lake: each level starts on Wim's highest ground (the mountain site), on that
                // level's drawn ground, so the pans run over raised land
                _demo.SetZoom(k);
                yield return Settle();
                _demo.SetFocus(_demo.OnLiftedGround(_demo.DrawnLevel, new OVec(mountain.x, 1.0, mountain.z), out var onMountain) ? onMountain : _demo.Focus);
                yield return Settle();
                foreach (var key in new[] { Key.W, Key.D, Key.S, Key.A })
                {
                    _keyboard.MakeCurrent();
                    InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
                    if (_manualPump) _pumpPending = true;
                    yield return Frames(6);
                    InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
                    if (_manualPump) _pumpPending = true;
                    yield return Settle();
                    var f = _demo.Focus;
                    P.LocalUp(f.X, f.Y, f.Z, out double _, out double _, out double _, out double hf);
                    double liftF = _demo.FocusLift(f), s = VoxelPlanet.CubeEdge(_demo.DrawnLevel);
                    var eye = _demo.CameraWorld;
                    P.LocalUp(eye.X, eye.Y, eye.Z, out double _, out double _, out double _, out double he);
                    double liftE = _demo.FocusLift(eye);
                    bool onGround = Math.Abs(hf - liftF) <= 1.0 * s, outside = eye.Y <= 0 || he >= liftE;
                    samples++; if (liftF >= 2.0 * s) raised++;
                    if (!(onGround && outside)) ok = false;
                    if (lines.Count < 12) lines.Add($"k {k} {key}: focus {hf / 1000:0.###} km above the lens, the lift there {liftF / 1000:0.###} km ({(hf - liftF) / s:0.00} cubes off); eye {he / 1000:0.###} km above the lens, the lift under it {liftE / 1000:0.###} km");
                }
            }
            _report.measures.AddRange(lines);
            Add("panning over raised land (J to Wim, onto its highest ground, then W/A/S/D, queued keys): the focus stays on the lifted ground (within a cube) and the eye stays above the land under it, at k 21, 16 and 10 - and most samples are on raised land (two cubes or more)",
                ok && samples == 12 && raised >= 10, $"{raised} of {samples} samples on ground lifted two cubes or more; " + string.Join("; ", lines));
            _demo.ResetView();
            yield return Settle();
        }

        // ------------------------------------------------------------------ round 37 review: drawn faces are picked

        /// Over the Yun-chain island where b6's k21 pan frame showed a hole: at k 18 (level 15, the level of the failed pick), drawn faces
        /// near the screen's centre - tops and sides, facing the camera - are pointed at with the queued pointer; each must pick a cube:
        /// its own, or one nearer the camera (a face in front of it). None may pick nothing.
        private IEnumerator PicksOverTheIsland()
        {
            StepLog("picks over the Yun-chain island at k 18 (level 15): every drawn face pointed at picks a cube");
            double rIsl = global::LedgeRPG.Wheel.LedgeWheel.ChildDist * Math.Pow(global::LedgeRPG.Wheel.LedgeWheel.RingStep, 2) * G.Reach, ang = Math.PI / 6;
            yield return Fly(rIsl * Math.Cos(ang), rIsl * Math.Sin(ang), 18, -2);
            Pose(out var pos, out var fwd, out var right, out var up, out double focal);
            var cands = new List<(VoxelFace f, Vector2 at, double dist)>();
            foreach (var mr in _demo.FineRenderers)
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                var v = new List<Vector3>(); mr.GetComponent<MeshFilter>().sharedMesh.GetVertices(v);
                for (int i = 0; i < owners.Count && 4 * i + 3 < v.Count; i++)
                {
                    var f = owners[i];
                    var c = new OVec(0, 0, 0); for (int q = 0; q < 4; q++) c = c + _demo.ToWorld(v[4 * i + q]);
                    c = c * 0.25;
                    VoxelMesh.Normal(f.Dir, out int nx, out int ny, out int nz);
                    var toCam = pos - c; double dist = toCam.Length;
                    if ((toCam.X * nx + toCam.Y * ny + toCam.Z * nz) / dist < 0.3) continue;
                    if (!Project(c, pos, fwd, right, up, focal, out float sx, out float sy)) continue;
                    if (Math.Abs(sx - _pw / 2) > 300 || Math.Abs(sy - _ph / 2) > 200) continue;
                    cands.Add((f, new Vector2(sx, sy), dist));
                }
            }
            int tried = 0, own = 0, nearer = 0, none = 0, farther = 0; var notes = new List<string>();
            int step = Math.Max(1, cands.Count / 40);
            for (int j = 0; j < cands.Count && tried < 40; j += step)
            {
                var c = cands[j]; tried++;
                yield return MoveTo(c.at);
                yield return Frames(3);
                var hc = _demo.HoverCube;
                if (!hc.HasValue) { none++; if (notes.Count < 6) notes.Add($"({c.at.x:0},{c.at.y:0}) face L{c.f.Level}({c.f.X},{c.f.Y},{c.f.Z}) dir {c.f.Dir}: picks NOTHING"); continue; }
                if (hc.Value.level == c.f.Level && hc.Value.x == c.f.X && hc.Value.y == c.f.Y && hc.Value.z == c.f.Z) { own++; continue; }
                double s = VoxelPlanet.CubeEdge(hc.Value.level);
                var hcCentre = new OVec((hc.Value.x + 0.5) * s, (hc.Value.y + 0.5) * s, (hc.Value.z + 0.5) * s);
                if ((hcCentre - pos).Length <= c.dist + s) nearer++; else { farther++; if (notes.Count < 6) notes.Add($"({c.at.x:0},{c.at.y:0}) face L{c.f.Level}({c.f.X},{c.f.Y},{c.f.Z}) dir {c.f.Dir}: picks a FARTHER cube {hc}"); }
            }
            yield return MoveTo(new Vector2(-10f, -10f));
            Add("over the Yun-chain island at k 18 (level 15), every drawn face pointed at with the queued pointer picks a cube - its own or one in front of it - and none picks nothing or a cube behind it",
                tried >= 20 && none == 0 && farther == 0,
                $"faces pointed at {tried} (of {cands.Count} candidates): own cube {own}, a nearer cube {nearer}, nothing {none}, a farther cube {farther}" + (notes.Count > 0 ? "; " + string.Join("; ", notes) : ""));
        }

        // ------------------------------------------------------------------ the whole planet

        private IEnumerator Orbit()
        {
            StepLog("orbit: the whole planet from above and obliquely (overlay off, clouds shown)");
            _demo.ResetView();
            _demo.SetZoom(24);
            for (int i = 0; i < 4; i++) yield return Tap(Key.PageUp);
            yield return Settle();
            Capture("g01-orbit-topdown", "the whole planet from above the north pole, k = 24: the natural materials, the 12 continents, the clouds (overlay off)");
            for (int i = 0; i < 6; i++) yield return Tap(Key.PageDown);
            yield return Settle();
            Capture("g02-orbit-oblique", "the whole planet obliquely (tilt ~29), k = 24: the continents on the curved northern face, the ocean south face, the Ring");
            int land = 0, sea = 0, lake = 0;
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                foreach (var f in owners)
                {
                    int fam = f.Style / 6;
                    if (fam == VoxelPlanet.NaturalFamily0 + PlanetGeography.Biome.Ocean || fam == VoxelPlanet.DeepSeaFamily) sea++;
                    else if (fam == VoxelPlanet.NaturalFamily0 + PlanetGeography.Biome.Lake) lake++;
                    else if (fam >= VoxelPlanet.NaturalFamily0) land++;
                }
            }
            Add("at the whole-world view the drawn body is mostly sea, with land and lakes (the natural families, from the geography)",
                sea > land && land > 0 && _clouds.Shown,
                $"drawn faces: sea {sea}, land {land}, lake {lake}; clouds shown {_clouds.Shown} ({_clouds.Puffs} puffs)");
        }

        private IEnumerator JumpKey()
        {
            StepLog("J flies the view to a continent (the unit stays)");
            var unit = _demo.MarkerCell;
            yield return Tap(Key.J);
            yield return Settle();
            int site = _ov.Site;
            G.AnchorCentre(site, out double ax, out double az);
            var focus = _demo.Focus;
            double off = Math.Sqrt((focus.X - ax) * (focus.X - ax) + (focus.Z - az) * (focus.Z - az));
            Capture("g03-jump-J-" + G.AnchorName(site), $"J: the view flown to the {_ov.SiteName(site)} first-tier wheel at k = {WheelSurfaceOverlay.SiteZoom}");
            Add("J flies the view to a first-tier wheel (a continent) without moving the unit",
                site >= 0 && off < 50e3 && _demo.ZoomLevel == WheelSurfaceOverlay.SiteZoom && _demo.MarkerCell.Equals(unit),
                $"site {site} {_ov.SiteName(site)}; the focus {off / 1000:0.0} km from its centre in plan; k {_demo.ZoomLevel}; the unit {_demo.MarkerCell} (was {unit}); the line reads '{_ov.SitesText}'");
        }

        // ------------------------------------------------------------------ sites

        private void FindSites(out (double x, double z) mountain, out (double x, double z) lake, out (double x, double z) coast, out double mountainLift)
        {
            var g = G;
            const int k = 17;
            double s = VoxelPlanet.CubeEdge(k);
            // the mountain: the highest top-view footprint centre on the Wim (Metal) wheel at level 17
            g.AnchorCentre(8, out double wx, out double wz);
            mountain = (wx, wz); mountainLift = -1;
            for (int i = -26; i <= 26; i++)
                for (int j = -26; j <= 26; j++)
                {
                    double x = wx + i * s, z = wz + j * s;
                    VoxelViews.ToView(VoxelView.Top, (int)Math.Floor(x / s), 0, (int)Math.Floor(z / s), out int ta, out int tb, out int _);
                    VoxelViews.ColumnOf(ta, tb, out int tc, out int tr);
                    VoxelViews.FootprintCentre(tc, tr, out int fa, out int fb);
                    double h = P.GeoLift(k, fa * s, 1, fb * s);
                    if (h > mountainLift) { mountainLift = h; mountain = (fa * s + 0.5 * s, fb * s + 0.5 * s); }
                }
            // the lake: the lake place nearest the Biz (Water) wheel's centre
            g.AnchorCentre(1, out double bx, out double bz);
            lake = (bx, bz);
            double bestD = double.MaxValue;
            for (int i = -22; i <= 22; i++)
                for (int j = -22; j <= 22; j++)
                {
                    double x = bx + i * s, z = bz + j * s;
                    g.At(x, z, s, out var smp);
                    double d = i * i + j * j;
                    if (smp.Biome == PlanetGeography.Biome.Lake && d < bestD) { bestD = d; lake = (x, z); }
                }
            // the coast: from the Yun (Earth) wheel's centre outward (away from the pole), the first sea place
            g.AnchorCentre(2, out double yx, out double yz);
            double len = Math.Sqrt(yx * yx + yz * yz), ux = yx / len, uz = yz / len;
            coast = (yx, yz);
            for (double t = 0; t < g.FirstTierRadius * 1.2; t += 20e3)
            {
                g.At(yx + ux * t, yz + uz * t, s, out var smp);
                if (!smp.Land && smp.Biome != PlanetGeography.Biome.Lake) { coast = (yx + ux * t, yz + uz * t); break; }
            }
            _report.sites.Add(new SiteRecord { name = "mountain", note = "the highest level-17 top-view footprint centre on the Wim (Metal) wheel", planXKm = mountain.x / 1000, planYKm = mountain.z / 1000, liftKm = mountainLift / 1000 });
            _report.sites.Add(new SiteRecord { name = "lake", note = "the lake place nearest the Biz (Water) wheel's centre", planXKm = lake.x / 1000, planYKm = lake.z / 1000 });
            _report.sites.Add(new SiteRecord { name = "coast", note = "the first sea place outward from the Yun (Earth) wheel's centre", planXKm = coast.x / 1000, planYKm = coast.z / 1000 });
        }

        private OVec Surface(double x, double z, bool lifted)
        {
            double r = Math.Min(Math.Sqrt(x * x + z * z), P.Lens.RimRadius);
            var p0 = new OVec(x, P.SurfaceHeight(r), z);
            P.LocalUp(p0.X, p0.Y, p0.Z, out double ux, out double uy, out double uz, out double h);
            double up = (lifted ? P.GeoLift(17, x, 1, z) : 0) - h;
            return new OVec(p0.X + ux * up, p0.Y + uy * up, p0.Z + uz * up);
        }

        private IEnumerator Fly(double x, double z, int k, int tiltPresses)
        {
            _demo.ResetView();
            _demo.SetFocus(Surface(x, z, true));
            _demo.SetZoom(k);
            for (int i = 0; i < Math.Abs(tiltPresses); i++) yield return Tap(tiltPresses > 0 ? Key.PageUp : Key.PageDown);
            yield return Settle();
        }

        private IEnumerator Sites((double x, double z) mountain, (double x, double z) lake, (double x, double z) coast, double mountainLift)
        {
            StepLog("the sites: a mountain, a lake, a coast, clouds");
            yield return Fly(mountain.x, mountain.z, 20, -2);
            Capture("g04-mountain-wim-k20", $"a mountain on the Wim (Metal) wheel, k = 20 (131 km cubes), tilt ~35: lifted {mountainLift / 1000:0} km at its highest footprint");
            yield return Fly(lake.x, lake.z, 20, 2);
            Capture("g05-lake-biz-k20", "an inland lake on the Biz (Water) wheel, k = 20, tilt ~75");
            yield return Fly(coast.x, coast.z, 20, 0);
            Capture("g06-coast-yun-k20", "the outer coast of the Yun (Earth) wheel's wide land, k = 20, tilt 55");
            G.AnchorCentre(9, out double px, out double pz);
            yield return Fly(px, pz, 22, -3);
            Capture("g07-clouds-pfi-k22", "clouds over the Pfi (Air) wheel, k = 22, tilt ~25");
            int near = _clouds.Centres.Count(c => Math.Sqrt((c.centre.X - px) * (c.centre.X - px) + (c.centre.Z - pz) * (c.centre.Z - pz)) < G.FirstTierRadius);
            G.AnchorCentre(3, out double jx, out double jz);
            int nearControl = _clouds.Centres.Count(c => Math.Sqrt((c.centre.X - jx) * (c.centre.X - jx) + (c.centre.Z - jz) * (c.centre.Z - jz)) < G.FirstTierRadius);
            Add("Air -> clouds: puffs stand over the Air (Pfi) wheel, more than over a control wheel (Jutu), and show at k = 22",
                near > 0 && near > nearControl && _clouds.Shown,
                $"puffs within the Pfi wheel {near}; within the Jutu wheel {nearControl}; shown {_clouds.Shown}; all puffs {_clouds.Puffs}");
        }

        // ------------------------------------------------------------------ the shape is in the cubes, the hits and the ground

        private IEnumerator ElevationInMeshAndHits((double x, double z) mountain)
        {
            StepLog("the mountain's height in the drawn mesh, in a pick, and in the hex ground");
            yield return Fly(mountain.x, mountain.z, 20, -2);
            const int k = 17;
            double s = VoxelPlanet.CubeEdge(k);
            int x0 = (int)Math.Floor(mountain.x / s), z0 = (int)Math.Floor(mountain.z / s);
            VoxelViews.ToView(VoxelView.Top, x0, 0, z0, out int ta, out int tb, out int _);
            VoxelViews.ColumnOf(ta, tb, out int c, out int r);
            int floor = P.ShapeFloor(k, VoxelView.Top, c, r);
            var plain = VoxelPlanet.Scaled(P.Astronomy, false);
            int plainFloor = plain.ShapeFloor(k, VoxelView.Top, c, r);
            var cells = P.FloorsOf(k, VoxelView.Top, c, r);
            // the drawn top face of that cube column, and its mesh's height above the lens
            MeshRenderer owner = null; int index = -1;
            foreach (var mr in _demo.FineRenderers)
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                for (int i = 0; i < owners.Count && index < 0; i++)
                    if (owners[i].Level == k && owners[i].Dir == 2 && owners[i].X == x0 && owners[i].Z == z0 && owners[i].Y == floor - 1) { owner = mr; index = i; }
                if (index >= 0) break;
            }
            double meshKm = double.NaN, lensKm = P.SurfaceHeight(Math.Sqrt(mountain.x * mountain.x + mountain.z * mountain.z)) / 1000;
            var top = new OVec((x0 + 0.5) * s, floor * s, (z0 + 0.5) * s);
            if (owner != null)
            {
                // the drawn face (shaped when the ring is: its corners may sit below the box's top, toward the true surface)
                var v = new List<Vector3>(); owner.GetComponent<MeshFilter>().sharedMesh.GetVertices(v);
                var ctr = new OVec(0, 0, 0); for (int q = 0; q < 4; q++) ctr = ctr + _demo.ToWorld(v[4 * index + q]);
                top = ctr * 0.25;
                meshKm = top.Y / 1000;
            }
            // a pick at the drawn face's centre, through the demo's own pointer
            Pose(out var pos, out var fwd, out var right, out var up, out double focal);
            bool onScreen = Project(top, pos, fwd, right, up, focal, out float sx, out float sy);
            yield return MoveTo(new Vector2(sx, sy));
            yield return Frames(4);
            var hc = _demo.HoverCube;
            bool picked = hc.HasValue && hc.Value.level == k && hc.Value.y == floor - 1 && Math.Abs(hc.Value.x - x0) <= 1 && Math.Abs(hc.Value.z - z0) <= 1;
            yield return MoveTo(new Vector2(-10f, -10f));
            _report.measures.Add($"mountain column ({c}, {r}) at level 17: floor {floor} cubes with the geography, {plainFloor} without; the drawn top face's mesh at {meshKm:0.0} km above the equator plane, the lens there at {lensKm:0.0} km; walk-cell floors {string.Join(",", cells)}; the pointer at ({sx:0}, {sy:0}) picks {hc}");
            Add("the mountain is in the cubes, the drawn mesh, the hits and the hex ground: its column's floor, the drawn top face, the pick under the pointer and the walk cell all stand on the lifted floor, several cubes above the lens",
                floor - plainFloor >= 3 && owner != null && Math.Abs(meshKm * 1000 - floor * s) <= CubeLocal.DefaultGuidedMaxShift * s && onScreen && picked && cells.Contains(floor),
                $"floor {floor} vs {plainFloor} without the geography ({(floor - plainFloor) * s / 1000:0} km higher); drawn top face found {owner != null} at {meshKm:0.0} km (the floor {floor * s / 1000:0.0} km; the lens {lensKm:0.0} km); the queued pointer at its projection picks cube {hc} (want y {floor - 1}) {picked}; walk-cell floors {string.Join(",", cells)}");
        }

        private IEnumerator OverlayOnlyPaints((double x, double z) mountain)
        {
            StepLog("the overlay only paints: off and on at the same camera, the terrain unchanged");
            yield return Fly(mountain.x, mountain.z, 20, -2);
            var before = TerrainDigest(out int faces, out var owners);
            var off = Capture("g08-overlay-off-mountain", "the mountain site, k = 20, the Wheel overlay OFF");
            var rect = _ov.ButtonScreenRect;
            yield return MoveTo(rect.center);
            yield return Click();
            yield return Frames(4);
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Frames(4);
            var after = TerrainDigest(out int faces2, out var owners2);
            var on = Capture("g08-overlay-on-mountain", "the same camera, the overlay ON (clicked with its button): it paints the same cubes");
            bool sameOwners = owners.Count == owners2.Count && owners.Zip(owners2, (a, b) => ReferenceEquals(a, b)).All(t => t);
            int changed = 0;
            if (on != null && off != null) for (int i = 0; i < on.Length; i++) if (Math.Abs(on[i].r - off[i].r) > 20 || Math.Abs(on[i].g - off[i].g) > 20 || Math.Abs(on[i].b - off[i].b) > 20) changed++;
            Add("the overlay only paints: with it off and on at the same camera the terrain's meshes are identical (vertex digest) and not rebuilt; the frames differ by the paint",
                before == after && faces == faces2 && sameOwners && _ov.On && (!_gpu || changed > 1000),
                $"terrain digest {before:x16} off, {after:x16} on; faces {faces} / {faces2}; the same face lists {sameOwners}; pixels changed {changed} ({(_gpu ? "GPU" : "headless")})");
            yield return MoveTo(rect.center);
            yield return Click();
            yield return Frames(4);
            yield return MoveTo(new Vector2(-10f, -10f));
        }

        private ulong TerrainDigest(out int faces, out List<IReadOnlyList<VoxelFace>> owners)
        {
            ulong h = 1469598103934665603UL; faces = 0; owners = new List<IReadOnlyList<VoxelFace>>();
            var v = new List<Vector3>();
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                if (!mr.enabled) continue;
                var o = _demo.FaceOwners(mr); owners.Add(o); faces += o?.Count ?? 0;
                mr.GetComponent<MeshFilter>().sharedMesh.GetVertices(v);
                foreach (var p in v) unchecked { h = (h ^ (ulong)BitConverter.SingleToInt32Bits(p.x)) * 1099511628211UL; h = (h ^ (ulong)BitConverter.SingleToInt32Bits(p.y)) * 1099511628211UL; h = (h ^ (ulong)BitConverter.SingleToInt32Bits(p.z)) * 1099511628211UL; }
            }
            return h;
        }

        // ------------------------------------------------------------------ the elements, from the DRAWN faces

        private IEnumerator FieldEffects()
        {
            StepLog("the elements' effects, measured on the drawn faces at k = 20");
            var rows = new List<(string name, double land, double meanKm, int lake, int faces)>();
            foreach (int j in new[] { 2, 8, 1, 0, 3 })   // Yun (Earth), Wim (Metal), Biz (Water), Ela (Water), Jutu (control)
            {
                G.AnchorCentre(j, out double ax, out double az);
                yield return Fly(ax, az, 20, 4);
                rows.Add(DrawnStats(ax, az, 0.92 * G.FirstTierRadius, G.AnchorName(j)));
            }
            // an open-ocean control: the calm sea round the pole (no land there by the rule), 990 km out, a 500 km disc
            double cx = 700e3, cz = -700e3;
            G.At(cx, cz, VoxelPlanet.CubeEdge(17), out var cs);
            yield return Fly(cx, cz, 20, 4);
            var ctl = DrawnStats(cx, cz, 500e3, "open-ocean control");
            // round 37 review: a second control where the Wheel runs - midway between the first-tier wheels Ela and Biz, 9,000 km out
            G.AnchorCentre(0, out double e0x, out double e0z); G.AnchorCentre(1, out double e1x, out double e1z);
            double ml = Math.Sqrt((e0x + e1x) * (e0x + e1x) + (e0z + e1z) * (e0z + e1z)), gx = (e0x + e1x) / ml * 9000e3, gz = (e0z + e1z) / ml * 9000e3;
            yield return Fly(gx, gz, 20, 4);
            var gap = DrawnStats(gx, gz, 500e3, "the sea between Ela and Biz");
            rows.Add(gap);
            foreach (var row in rows.Concat(new[] { ctl })) _report.measures.Add($"drawn at k = 20 round {row.name}: top faces {row.faces}, land share {row.land:0.00}, mean land height {row.meanKm:0} km, lake faces {row.lake}");
            var yun = rows[0]; var wim = rows[1]; var biz = rows[2]; var ela = rows[3]; var jutu = rows[4];
            Add("the elements, from the drawn faces: Earth (Yun) wider and Metal (Wim) taller than a control continent (Jutu), Water (Biz, Ela) with more lake, and two open-ocean controls with no land (the calm sea round the pole; the sea between two continents, where the Wheel runs)",
                yun.land > jutu.land && wim.meanKm > 1.15 * jutu.meanKm && biz.lake > jutu.lake && ela.lake > jutu.lake && ctl.land == 0 && ctl.faces > 0 && gap.land == 0 && gap.faces > 0,
                string.Join("; ", rows.Concat(new[] { ctl }).Select(t => $"{t.name}: land {t.land:0.00}, mean {t.meanKm:0} km, lake faces {t.lake} of {t.faces}")) + $" (the control's sample there: {PlanetGeography.Biome.Names[cs.Biome]})");
        }

        private (string name, double land, double meanKm, int lake, int faces) DrawnStats(double ax, double az, double radius, string name, bool allRings = false)
        {
            int faces = 0, land = 0, lake = 0; double hsum = 0;
            foreach (var mr in allRings ? _demo.FineRenderers.Concat(_demo.CoarseRenderers) : _demo.FineRenderers)
            {
                var owners = _demo.FaceOwners(mr);
                if (!mr.enabled || owners == null) continue;
                foreach (var f in owners)
                {
                    if (f.Dir != 2) continue;
                    double e = VoxelPlanet.CubeEdge(f.Level), x = (f.X + 0.5) * e, z = (f.Z + 0.5) * e;
                    if ((x - ax) * (x - ax) + (z - az) * (z - az) > radius * radius) continue;
                    faces++;
                    int fam = f.Style / 6;
                    if (fam == VoxelPlanet.NaturalFamily0 + PlanetGeography.Biome.Lake) lake++;
                    else if (fam >= VoxelPlanet.NaturalFamily0 + PlanetGeography.Biome.Beach && fam <= VoxelPlanet.CliffFamily)
                    {
                        land++;
                        hsum += (f.Y + 1) * e - P.SurfaceHeight(Math.Sqrt(x * x + z * z));
                    }
                }
            }
            return (name, faces > 0 ? (double)land / faces : 0, land > 0 ? hsum / land / 1000 : 0, lake, faces);
        }

        // ------------------------------------------------------------------ the same place at finer and finer cubes

        private IEnumerator Multiscale((double x, double z) coast)
        {
            StepLog("the coast at k = 22 down to k = 16: the same place, finer cubes");
            var lines = new List<string>();
            double minShare = 1, maxShare = 0; int prevFaces = 0; bool grows = true; int frames = 0;
            foreach (int k in new[] { 22, 21, 20, 19, 18, 17, 16 })
            {
                yield return Fly(coast.x, coast.z, k, 4);
                int L = _demo.DrawnLevel;
                var st = DrawnStats(coast.x, coast.z, 450e3, "coast", true);
                Capture($"g09-coast-zoom-k{k}", $"the same coastal place (Yun's outer coast) from above at k = {k} (level {L}, {VoxelPlanet.CubeEdge(L) / 1000:0.#} km cubes)");
                frames++;
                lines.Add($"k {k} (level {L}): {st.faces} top faces within 450 km, land share {st.land:0.00}");
                if (st.faces > 0) { minShare = Math.Min(minShare, st.land); maxShare = Math.Max(maxShare, st.land); }
                if (prevFaces > 0 && st.faces < prevFaces) grows = false;
                prevFaces = st.faces;
            }
            _report.measures.AddRange(lines);
            Add("zooming in on one place keeps its coarse pattern and adds detail: the land share round the coast holds while the drawn faces there multiply",
                maxShare - minShare <= 0.30 && grows && frames == 7,
                string.Join("; ", lines) + $"; land share range {minShare:0.00} to {maxShare:0.00}");
        }

        // ------------------------------------------------------------------ smoothing

        private IEnumerator Smoothing()
        {
            StepLog("the shaped meshes at the whole-world view: the surface-guided corners against round 32's fixed gains");
            _demo.ResetView();
            _demo.SetZoom(24);
            for (int i = 0; i < 2; i++) yield return Tap(Key.PageDown);
            yield return Settle();
            double guided = ShapedAngle(out int tg, out double guidedLifted, out double guidedRms);
            var a = Capture("g10-smooth-guided-k24", "k = 24, tilt ~45: the shaped meshes with round 37's surface-guided corners (delivered)");
            CubeLocal.LegacyGains = true;
            yield return Frames(3);
            yield return Settle();
            double legacy = ShapedAngle(out int tl, out double legacyLifted, out double legacyRms);
            var b = Capture("g10-smooth-legacy-k24", "the same camera with round 32's fixed gains (the A/B switch)");
            CubeLocal.LegacyGains = false;
            yield return Frames(3);
            yield return Settle();
            int limbA = Limb(a), limbB = Limb(b);
            _report.measures.Add($"k = 24 shaped meshes ({tg} triangles): RMS distance of the drawn vertices from the LIFTED surface {guidedRms:0.000} cubes guided, {legacyRms:0.000} with round 32's gains; area-weighted angle to the lifted surface's normal {guidedLifted:0.00} vs {legacyLifted:0.00} deg; to the bare lens's normal {guided:0.00} vs {legacy:0.00} deg; outline {limbA} vs {limbB} px");
            Add("the surface-guided corners bring the drawn whole-world surface nearer the true LIFTED surface than round 32's gains (RMS distance of the drawn vertices from it)",
                guidedRms < legacyRms && tg > 1000,
                $"RMS {guidedRms:0.000} cubes against {legacyRms:0.000}; angle to the lifted surface's normal {guidedLifted:0.00} deg against {legacyLifted:0.00}; to the bare lens's normal {guided:0.00} against {legacy:0.00} ({(_gpu ? "GPU frames" : "headless: no frames")})");
        }

        /// The lifted surface's depth (metres, positive inside) at a point: the lens's depth plus the geography's lift there (a point
        /// sample at the drawn level, as the shaped corners use), and its outward normal by central differences.
        private double LiftedDepth(int k, double x, double y, double z) => P.Depth(x, y, z, out double _, out double _, out double _) + P.GeoLift(k, x, y, z);

        private double ShapedAngle(out int triangles, out double liftedAngle, out double rms)
        {
            double asum = 0, wsum = 0, lsum = 0, d2 = 0; int nv = 0; triangles = 0;
            var v = new List<Vector3>(); var t = new List<int>();
            foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers))
            {
                if (!mr.enabled || !_demo.RendererShaped(mr)) continue;
                // each mesh against the surface its own corners were guided to: the lift at its own level, in its own cubes
                var own = _demo.FaceOwners(mr);
                int L = own != null && own.Count > 0 ? own[0].Level : _demo.DrawnLevel; double sL = VoxelPlanet.CubeEdge(L), hd = 0.5 * sL;
                var mesh = mr.GetComponent<MeshFilter>().sharedMesh;
                mesh.GetVertices(v); mesh.GetTriangles(t, 0);
                for (int i = 0; i + 2 < t.Count; i += 3)
                {
                    var p0 = _demo.ToWorld(v[t[i]]); var p1 = _demo.ToWorld(v[t[i + 1]]); var p2 = _demo.ToWorld(v[t[i + 2]]);
                    var n = (p1 - p0).Cross(p2 - p0); double area = n.Length;
                    if (area < 1e-3) continue;
                    var c = (p0 + p1 + p2) * (1.0 / 3.0);
                    P.SurfaceNormal(c.X, c.Y, c.Z, out double sx, out double sy, out double sz);
                    double cos = (n.X * sx + n.Y * sy + n.Z * sz) / area;
                    asum += area * Math.Acos(Math.Max(-1, Math.Min(1, cos))) * 180 / Math.PI; wsum += area; triangles++;
                    // the lifted surface's outward normal: minus the depth's gradient (central differences over half a cube)
                    double gx = LiftedDepth(L, c.X - hd, c.Y, c.Z) - LiftedDepth(L, c.X + hd, c.Y, c.Z), gy = LiftedDepth(L, c.X, c.Y - hd, c.Z) - LiftedDepth(L, c.X, c.Y + hd, c.Z),
                           gz = LiftedDepth(L, c.X, c.Y, c.Z - hd) - LiftedDepth(L, c.X, c.Y, c.Z + hd), gl = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                    if (gl > 0) { double cl = (n.X * gx + n.Y * gy + n.Z * gz) / (area * gl); lsum += area * Math.Acos(Math.Max(-1, Math.Min(1, cl))) * 180 / Math.PI; }
                    foreach (var pv in new[] { p0, p1, p2 }) { double dd = LiftedDepth(L, pv.X, pv.Y, pv.Z) / sL; d2 += dd * dd; nv++; }
                }
            }
            liftedAngle = wsum > 0 ? lsum / wsum : double.NaN;
            rms = nv > 0 ? Math.Sqrt(d2 / nv) : double.NaN;
            return wsum > 0 ? asum / wsum : double.NaN;
        }

        /// The body's outline length in a frame: pixels of anything that are next to the clear colour (space).
        private int Limb(Color32[] px)
        {
            if (px == null) return 0;
            var clear = _cam.backgroundColor;
            byte cr = (byte)Mathf.RoundToInt(clear.r * 255), cg = (byte)Mathf.RoundToInt(clear.g * 255), cb = (byte)Mathf.RoundToInt(clear.b * 255);
            bool Space(Color32 c) => Math.Abs(c.r - cr) <= 8 && Math.Abs(c.g - cg) <= 8 && Math.Abs(c.b - cb) <= 8;
            int n = 0;
            for (int y = 1; y < Height - 1; y++)
                for (int x = 1; x < Width - 1; x++)
                {
                    int i = y * Width + x;
                    if (Space(px[i])) continue;
                    if (Space(px[i - 1]) || Space(px[i + 1]) || Space(px[i - Width]) || Space(px[i + Width])) n++;
                }
            return n;
        }

        // ------------------------------------------------------------------ helpers (as the overlay's self-test)

        private void Pose(out OVec pos, out OVec fwd, out OVec right, out OVec up, out double focal)
        {
            _demo.Pose(out pos, out var target, out var upHint);
            fwd = (target - pos).Normalized();
            right = upHint.Cross(fwd).Normalized();
            up = fwd.Cross(right).Normalized();
            _pw = _cam.pixelWidth; _ph = _cam.pixelHeight;
            focal = (_ph / 2.0) / Math.Tan(VoxelZoom.FovDeg * 0.5 * Math.PI / 180.0);
        }

        private bool Project(OVec p, OVec pos, OVec fwd, OVec right, OVec up, double focal, out float sx, out float sy)
        {
            var d = p - pos;
            double z = d.Dot(fwd);
            sx = sy = 0;
            if (z <= 0) return false;
            sx = (float)(_pw / 2.0 + d.Dot(right) / z * focal);
            sy = (float)(_ph / 2.0 + d.Dot(up) / z * focal);
            return sx >= 0 && sx < _pw && sy >= 0 && sy < _ph;
        }

        private Color32[] Capture(string name, string note)
        {
            int faces = 0; foreach (var mr in _demo.FineRenderers.Concat(_demo.CoarseRenderers)) if (mr.enabled) faces += _demo.FaceOwners(mr)?.Count ?? 0;
            var rec = new CaptureRecord { name = name, note = note, k = _demo.ZoomLevel, drawnLevel = _demo.DrawnLevel, faces = faces };
            _demo.Pose(out var pos, out var target, out var _);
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
            for (int i = 0; i < 8; i++) yield return null;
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
