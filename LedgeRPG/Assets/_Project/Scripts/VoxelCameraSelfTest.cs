using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

namespace Magi.LedgeRPG
{
    /// Round 38 B and C, proved through the input path (virtual mouse and keyboard, queued events - wheel detents, keys, the pointer and
    /// a click - never the demo's helpers for the motions themselves), in play's default (the terrain built on the worker):
    ///  - the wheel's room inside each level: a table of detent, continuous zoom, camera level, drawn level, camera distance and turn
    ///    tier, outbound and inbound, and a single-detent wiggle at a level threshold (no level change back and forth, no rebuild thrash);
    ///  - the free camera (T): the pivot stays where it is put while it moves level, rises and falls, is never under the ground, and the
    ///    eye stays above the land; the same mountain from different heights and angles (frames);
    ///  - a real hex clicked afterwards orders the unit; no camera motion spends or grants movement or advances the clock;
    ///  - the ground the worker built equals the main thread's build of the same request, face for face.
    /// Flags: --camera-selftest, --camera-selftest-out FILE, --camera-selftest-capture DIR. Exit 0 only if every check passes.
    public sealed class VoxelCameraSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--camera-selftest", OutArg = "--camera-selftest-out", CaptureArg = "--camera-selftest-capture";
        private const string LogPrefix = "[CameraSelfTest] ";
        public const int Width = 1280, Height = 720;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class DetentRow { public string phase; public int detent, zoomLevel, drawnLevel, tier, commits; public double zoomTarget, cameraKm, pivotAboveGroundKm; }
        [Serializable] public class CaptureRecord { public string name, file, note, camera; public int k, drawnLevel; public double pivotAboveGroundKm, eyeAboveGroundKm, tiltDeg, headingDeg; }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, terrainBuild;
            public int exitCode;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<DetentRow> detents = new List<DetentRow>();
            public List<CaptureRecord> captures = new List<CaptureRecord>();
            public List<string> measures = new List<string>();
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
            var go = new GameObject(nameof(VoxelCameraSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<VoxelCameraSelfTest>();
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
            // round 38 review: the HUD canvas in front of the camera at a distance the float scene can hold (the geography test's rule;
            // b4's fixed 1 m smeared the panels in two of its frames)
            if (_gpu && _demo != null && _demo.Ready && _cam != null && _demo.HudCanvas != null && _demo.HudCanvas.renderMode == RenderMode.ScreenSpaceCamera)
            {
                var eye = _demo.CameraWorld;
                _demo.Planet.LocalUp(eye.X, eye.Y, eye.Z, out double _, out double _, out double _, out double height);
                double ground = Math.Max(eye.Length - _demo.Planet.BoundingRadius, height);
                float plane = (float)Math.Max(1.0, Math.Min(_cam.transform.position.magnitude * 1e-3, 0.25 * ground));
                _demo.HudCanvas.planeDistance = plane;
                if (_ov != null && _ov.PanelCanvas != null && _ov.PanelCanvas.renderMode == RenderMode.ScreenSpaceCamera) _ov.PanelCanvas.planeDistance = plane * 0.99f;
            }
            if (!_finished && Time.realtimeSinceStartup > 1500f) Finish(3, "timed out");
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
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _gpu = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            while (!_finished)
            {
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                _ov = FindAnyObjectByType<WheelSurfaceOverlay>();
                if (_demo != null && _demo.Ready && _ov != null && _ov.Ready) break;
                yield return null;
            }
            _cam = _demo.ViewCamera;
            _mouse = InputSystem.AddDevice<Mouse>("CameraTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("CameraTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            _report.terrainBuild = VoxelPlanetDemo.SyncTerrain ? "main thread (--sync-terrain)" : "worker thread (play's default)";
            if (_gpu)
            {
                _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
                _target.Create();
                _cam.targetTexture = _target;
                _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                if (_demo.HudCanvas != null) { _demo.HudCanvas.renderMode = RenderMode.ScreenSpaceCamera; _demo.HudCanvas.worldCamera = _cam; _demo.HudCanvas.planeDistance = 1f; }
            }
            yield return Frames(20);
            string walker0 = _demo.Walker.StateKey(); long clock0 = _demo.Walker.SimulatedSeconds;

            yield return DollyTable();
            yield return Wiggle();
            yield return FreeCamera();
            yield return FreeCeiling();
            yield return LowTilt();
            yield return SameMountain();
            yield return Equivalence();
            yield return CutWhileBuilding();
            yield return CoarsePlan();
            string walker1 = _demo.Walker.StateKey(); long clock1 = _demo.Walker.SimulatedSeconds;
            Add("no camera motion spends or grants movement or advances time: the unit's state and clock are the same after every wheel detent, free-camera move, turn and tilt",
                walker1 == walker0 && clock1 == clock0, $"walker state {(walker1 == walker0 ? "unchanged" : "CHANGED")} ({walker0}); simulated clock {clock0} s -> {clock1} s");
            yield return ClickAHex();
            // round 38 review: fail closed - b4's runs logged KeyNotFoundExceptions and passed
            Add("no error or exception was logged during the run", _report.errorsLogged.Count == 0,
                _report.errorsLogged.Count == 0 ? "errorsLogged empty" : $"{_report.errorsLogged.Count} logged; the first: {_report.errorsLogged[0]}");
            Finish(_report.checks.All(c => c.pass) ? 0 : 1, _report.checks.All(c => c.pass) ? null : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ B: the wheel's room

        private DetentRow Row(string phase, int detent)
        {
            var eye = _demo.CameraWorld;
            return new DetentRow
            {
                phase = phase, detent = detent, zoomTarget = _demo.ZoomTarget, zoomLevel = _demo.ZoomLevel, drawnLevel = _demo.DrawnLevel,
                tier = VoxelLedger.TierAt(_demo.ZoomLevel), cameraKm = _demo.ViewDistance / 1000.0, commits = _demo.TerrainCommits,
                pivotAboveGroundKm = FreeCameraRules.HeightAboveGround(P, _demo.DrawnLevel, _demo.Focus) / 1000.0,
            };
        }

        private IEnumerator DollyTable()
        {
            StepLog("the wheel's room: from Wim's centre at k 21 (J), 10 detents OUT one at a time, then 10 IN");
            yield return ToSite(8);
            _report.detents.Add(Row("start", 0));
            for (int i = 1; i <= 10; i++) { yield return Notch(-1f); yield return SettleAll(); _report.detents.Add(Row("out", i)); }
            for (int i = 1; i <= 10; i++) { yield return Notch(1f); yield return SettleAll(); _report.detents.Add(Row("in", i)); }
            var rows = _report.detents;
            var outRows = rows.Where(r => r.phase != "in").ToList(); var inRows = rows.Where(r => r.phase == "in").ToList();
            bool outMono = true, inMono = true;
            for (int i = 1; i < outRows.Count; i++) if (!(outRows[i].cameraKm > outRows[i - 1].cameraKm * 1.05)) outMono = false;
            for (int i = 0; i < inRows.Count; i++) { double prev = i == 0 ? outRows.Last().cameraKm : inRows[i - 1].cameraKm; if (!(inRows[i].cameraKm < prev / 1.05)) inMono = false; }
            // a level holds several detents: no two consecutive detents both change the level, and each level change happens past its band
            int maxRun = 0, run = 0, changes = 0; bool bandOk = true;
            for (int i = 1; i < rows.Count; i++)
            {
                bool changed = rows[i].zoomLevel != rows[i - 1].zoomLevel;
                if (changed) { changes++; run = 0; if (Math.Abs(rows[i].zoomTarget - rows[i].zoomLevel) > 0.5 + VoxelDollyBand.Hysteresis + 1e-9) bandOk = false; }
                else run++;
                maxRun = Math.Max(maxRun, run);
                if (!changed && Math.Abs(rows[i].zoomTarget - rows[i].zoomLevel) > 0.5 + VoxelDollyBand.Hysteresis + 1e-9) bandOk = false;
            }
            bool drawnFollows = rows.All(r => r.drawnLevel == VoxelZoom.DrawnLevel(P, r.zoomLevel));
            bool back = Math.Abs(rows.Last().zoomTarget - rows[0].zoomTarget) < 1e-9 && Math.Abs(rows.Last().cameraKm - rows[0].cameraKm) <= 0.001 * rows[0].cameraKm && rows.Last().zoomLevel == rows[0].zoomLevel;
            string table = string.Join("; ", rows.Select(r => $"{r.phase} {r.detent}: zoom {r.zoomTarget:0.00} k {r.zoomLevel} L {r.drawnLevel} n {r.tier} camera {r.cameraKm:#,0} km"));
            _report.measures.Add("detent table: " + table);
            Add("the wheel: every detent moves the camera perceptibly and continuously (out farther, in nearer, about 19 % a detent), within a level for several detents before the camera level changes, in both directions; the drawn level is the camera level's; ten out and ten in come back exactly",
                outMono && inMono && bandOk && drawnFollows && back && changes >= 4 && maxRun >= 2,
                $"out monotonic {outMono}, in monotonic {inMono}; level changes {changes} over 20 detents, longest run in one level {maxRun + 1} detents; within the band {bandOk}; drawn level = the level's {drawnFollows}; back where it began {back}; {table}");
        }

        private IEnumerator Wiggle()
        {
            StepLog("a level threshold: out until the camera level changes, then one detent in, one out, one in, one out");
            yield return ToSite(8);
            int k0 = _demo.ZoomLevel, detents = 0;
            while (_demo.ZoomLevel == k0 && detents < 12) { yield return Notch(-1f); detents++; }
            yield return SettleAll();
            int k1 = _demo.ZoomLevel; int commits0 = _demo.TerrainCommits; var levels = new List<int>(); var zooms = new List<double>();
            foreach (float d in new[] { 1f, -1f, 1f, -1f }) { yield return Notch(d); yield return SettleAll(); levels.Add(_demo.ZoomLevel); zooms.Add(_demo.ZoomTarget); }
            int commits = _demo.TerrainCommits - commits0;
            _report.measures.Add($"wiggle at the k {k0} -> {k1} threshold: after {detents} detents out; then in/out/in/out: zoom {string.Join(", ", zooms.Select(z => z.ToString("0.00")))}, levels {string.Join(", ", levels)}; terrain commits during the wiggle {commits}");
            Add("a tiny reversal at a level threshold does not flip the level back and forth (one detent either way keeps the new level) and rebuilds no ground",
                k1 != k0 && levels.All(l => l == k1) && commits == 0,
                $"k {k0} -> {k1} after {detents} detents out; one in, one out, one in, one out: levels {string.Join(", ", levels)}; terrain rebuilt {commits} times during the wiggle");
        }

        // ------------------------------------------------------------------ C: the free camera

        private IEnumerator FreeCamera()
        {
            StepLog("the free camera at Wim (k 20): T, then X (up) 1 s, W 0.6 s, Z (down) until it stops, T off");
            yield return ToSite(8);
            yield return WheelToLevel(20);
            int L = _demo.DrawnLevel; double s = VoxelPlanet.CubeEdge(L), margin = VoxelPlanetDemo.FreeMarginCubes * s;
            double h0 = AboveGround(_demo.Focus);
            _demo.Pose(out var _, out var tg0, out var _);
            double groundOff = (tg0 - _demo.Focus).Length, blend20 = VoxelZoom.CentreBlend(P, _demo.ZoomExp);
            yield return Press(Key.T);
            bool on = _demo.FreeCamera;
            // round 38 review: with the free camera the target is the pivot at every zoom (after T's short glide), also from k 20 out
            yield return WaitReal(VoxelPlanetDemo.FreeBlendSeconds + 0.2f);
            _demo.Pose(out var _, out var tg20, out var _);
            double off20 = (tg20 - _demo.Focus).Length;
            yield return WheelToLevel(21);
            _demo.Pose(out var _, out var tg21, out var _);
            double off21 = (tg21 - _demo.Focus).Length, blend21 = VoxelZoom.CentreBlend(P, _demo.ZoomExp);
            yield return WheelToLevel(20);
            Add("with the free camera the camera looks at its pivot at k 20 and k 21 (the ground-following camera's target is drawn toward the body's centre there)",
                on && groundOff > 1000.0 && off20 <= 1e-6 * _demo.Focus.Length + 1e-3 && off21 <= 1e-6 * _demo.Focus.Length + 1e-3,
                $"ground-following at k 20: target {groundOff / 1000:#,0.0} km from the focus (centre blend {blend20:0.000}); free: target {off20:0.000} m from the pivot at k 20, {off21:0.000} m at k 21 (the ground-following blend there {blend21:0.000})");
            Keys(Key.X); yield return WaitReal(1f); Keys(); yield return SettleAll();
            double hUp = AboveGround(_demo.Focus);
            P.LocalUp(_demo.Focus.X, _demo.Focus.Y, _demo.Focus.Z, out double _, out double _, out double _, out double lensUp);
            var before = _demo.Focus;
            Keys(Key.W); yield return WaitReal(0.6f); Keys(); yield return SettleAll();
            var after = _demo.Focus;
            P.LocalUp(after.X, after.Y, after.Z, out double _, out double _, out double _, out double lensAfter);
            double hAfterW = AboveGround(after);
            double movedKm = (after - before).Length / 1000.0;
            bool eyeOk1 = AboveGround(_demo.CameraWorld) > 0;
            int raises0 = _demo.FreeCameraRaises;
            Keys(Key.Z); yield return WaitReal(4f); Keys(); yield return SettleAll();
            double hDown = AboveGround(_demo.Focus);
            bool eyeOk2 = AboveGround(_demo.CameraWorld) > 0;
            _report.measures.Add($"free camera at level {L}: pivot above the ground {h0 / 1000:0.0} km (T off) -> {hUp / 1000:0.0} km after X 1 s; W 0.6 s moved it {movedKm:#,0} km keeping its height above the lens {lensUp / 1000:0.0} -> {lensAfter / 1000:0.0} km (above the ground under it {hAfterW / 1000:0.0} km); Z 4 s -> {hDown / 1000:0.000} km (the margin {margin / 1000:0.000} km), raised by the clamp {_demo.FreeCameraRaises - raises0} frames");
            Add("the free camera (T): the pivot rises with X, keeps its height while W moves it level (no snap back to the ground), stops at the margin above the ground when lowered with Z, and the eye stays above the land",
                on && hUp > h0 + 5 * s && movedKm > 1 && Math.Abs(lensAfter - lensUp) < 0.25 * (hUp + 1) && hAfterW > margin && hDown >= margin - 1.0 && hDown <= margin + 2 * s && eyeOk1 && eyeOk2,
                $"T on {on}; above the ground {h0 / 1000:0.0} -> {hUp / 1000:0.0} km (X); W moved {movedKm:#,0} km, height above the lens {lensUp / 1000:0.0} -> {lensAfter / 1000:0.0} km; Z -> {hDown / 1000:0.000} km (margin {margin / 1000:0.000}); eye above the land {eyeOk1}/{eyeOk2}");
            yield return Press(Key.T);
            Add("T again returns to the ground-following camera: the pivot back on the drawn ground below",
                !_demo.FreeCamera && Math.Abs(AboveGround(_demo.Focus)) <= 1.0 * s, $"free {_demo.FreeCamera}; pivot above the ground {AboveGround(_demo.Focus) / 1000:0.000} km (a cube is {s / 1000:0.000} km)");
        }

        private double AboveGround(OVec p) => FreeCameraRules.HeightAboveGround(P, _demo.DrawnLevel, p);

        /// Round 38 review: a pivot raised to its ceiling at k 20 and the wheel in to k 12 - the pivot comes down with the ceiling, the
        /// rings and the pick are sized from the eye, and the ground under the pivot is drawn and picked (b4 sized them from the pivot).
        private IEnumerator FreeCeiling()
        {
            StepLog("the free pivot's ceiling: at Wim (k 20) T, X held 7 s (it stops at the ceiling), then the wheel in to k 12; the pointer on the ground under the pivot, then the view's centre");
            yield return ToSite(8);
            yield return WheelToLevel(20);
            yield return Press(Key.T);
            int lowers0 = _demo.FreeCameraLowers;
            Keys(Key.X); yield return WaitReal(7f); Keys(); yield return SettleAll();
            double s20 = VoxelPlanet.CubeEdge(_demo.DrawnLevel), hTop = AboveGround(_demo.Focus), ceil20 = _demo.FreeCeiling;
            int lowersX = _demo.FreeCameraLowers - lowers0;
            yield return WheelToLevel(12);
            double s12 = VoxelPlanet.CubeEdge(_demo.DrawnLevel), h12 = AboveGround(_demo.Focus), ceil12 = _demo.FreeCeiling, eye12 = _demo.EyeToGround, d12 = _demo.Distance;
            var anchorAt = Project(_demo.GroundAnchor);
            // (on the lens's sloping northern face the ground straight below the pivot - the drawn columns' vertical - lies toward the
            // camera, often below the screen's edge; it is then only reported)
            string anchorPick = "the ground under the pivot is off the screen";
            bool anchorOk = true;
            if (anchorAt.HasValue)
            {
                yield return MoveTo(anchorAt.Value); yield return Frames(6);
                anchorOk = _demo.HoverHex.HasValue && !_demo.HoverIsFar;
                anchorPick = $"pointer ({anchorAt.Value.x:0}, {anchorAt.Value.y:0}) on the ground under the pivot: lit {_demo.HoverHex?.ToString() ?? "nothing"}{(_demo.HoverIsFar ? " (far cubes)" : "")}";
            }
            yield return MoveTo(new Vector2(_cam.pixelRect.width * 0.5f, _cam.pixelRect.height * 0.5f)); yield return Frames(6);
            bool centreOk = _demo.HoverHex.HasValue && !_demo.HoverIsFar;
            string centrePick = $"the view's centre: {(_demo.HoverCube.HasValue ? (_demo.HoverIsFar ? "far cubes (a coarser ring)" : "lit " + (_demo.HoverHex?.ToString() ?? "a cube, no hex")) : "NOTHING")}";
            _report.measures.Add($"free pivot ceiling (tilt {_demo.TiltDeg:0}, heading {_demo.HeadingDeg:0}): X 7 s at k 20 -> {hTop / 1000:#,0.0} km above the ground (ceiling {ceil20 / 1000:#,0.0} km, held by it {lowersX} frames); the wheel in to k 12 -> {h12 / 1000:0.000} km (ceiling {ceil12 / 1000:0.000} km); eye {eye12 / 1000:0.000} km from the ground under the pivot (ladder {d12 / 1000:0.000} km), {_demo.RingCount} rings; {anchorPick}; {centrePick}");
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Press(Key.T);
            yield return SettleAll();
            Add("the free pivot stops at its ceiling (2 ladder distances above the ground), comes down with it as the wheel zooms in, and at the finer level the view's centre picks a hex on the finest ring (the rings and the pick sized from the eye; the ground under the pivot too when it is on the screen)",
                lowersX > 0 && hTop <= ceil20 + s20 && h12 <= ceil12 + s12 && h12 < hTop && eye12 <= (VoxelPlanetDemo.FreeMaxHeightDistances + 1.5) * d12 && anchorOk && centreOk,
                $"held by the ceiling {lowersX} frames; {hTop / 1000:#,0.0} km (ceiling {ceil20 / 1000:#,0.0}) -> {h12 / 1000:0.000} km at k 12 (ceiling {ceil12 / 1000:0.000}); eye to ground {eye12 / 1000:0.000} km, ladder {d12 / 1000:0.000} km; {anchorPick}; {centrePick}");
        }

        /// Round 38 review: the free camera's 2 degree floor over the highest ground - the eye above the land at eight headings.
        private IEnumerator LowTilt()
        {
            StepLog("the 2 degree floor: the free camera over Wim's highest ground (k 20), the pivot lowered to its margin (Z), PageDown to the floor, eight headings (Q)");
            yield return ToSite(8);
            yield return WheelToLevel(20);
            _demo.SetFocus(PeakGround());
            yield return SettleAll();
            yield return Press(Key.T);
            Keys(Key.Z); yield return WaitReal(1.5f); Keys();
            for (int i = 0; i < 12; i++) yield return Press(Key.PageDown);
            yield return SettleAll();
            var rows = new List<string>(); bool allAbove = true; double minEye = double.MaxValue;
            int per = Math.Max(1, (int)Math.Round(45.0 / BrickOrbit.KeyTurnDeg));
            for (int h = 0; h < 8; h++)
            {
                double eye = AboveGround(_demo.CameraWorld);
                minEye = Math.Min(minEye, eye);
                if (!(eye > 0)) allAbove = false;
                rows.Add($"heading {_demo.HeadingDeg:0}: eye {eye / 1000:0.0} km above the ground, distance {_demo.ViewDistance / _demo.Distance:0.00} x the ladder's");
                for (int i = 0; i < per; i++) yield return Press(Key.Q);
                yield return SettleAll();
            }
            double tilt = _demo.TiltDeg, pivotH = AboveGround(_demo.Focus);
            yield return Press(Key.T);
            yield return SettleAll();
            Add("at the free camera's 2 degree floor, with the pivot at its margin over the highest ground, the eye stays above the land at every heading (the clearance rule)",
                Math.Abs(tilt - VoxelPlanetDemo.FreeMinTiltDeg) < 1e-6 && allAbove,
                $"tilt {tilt:0.0} deg; pivot {pivotH / 1000:0.000} km above the ground; lowest eye {minEye / 1000:0.0} km; " + string.Join("; ", rows));
        }

        /// The highest level-17 footprint round Wim's centre (the geography's own sample), on the drawn ground (the setup only).
        private OVec PeakGround()
        {
            var g = P.Geo;
            g.AnchorCentre(8, out double cx, out double cz);
            double s17 = VoxelPlanet.CubeEdge(17), best = -1, bx = cx, bz = cz;
            for (int i = -26; i <= 26; i++)
                for (int j = -26; j <= 26; j++)
                {
                    double x = cx + i * s17, z = cz + j * s17, h = P.GeoLift(17, x, 1, z);
                    if (h > best) { best = h; bx = x; bz = z; }
                }
            return FreeCameraRules.GroundBelow(P, _demo.DrawnLevel, new OVec(bx, 1, bz));
        }

        /// A world point on the screen through the camera's pose (null behind the camera or off the screen).
        private Vector2? Project(OVec world)
        {
            _demo.Pose(out var pos, out var target, out var upHint);
            var fwd = (target - pos).Normalized(); var right = upHint.Cross(fwd).Normalized(); var up = fwd.Cross(right).Normalized();
            double w = _cam.pixelRect.width, hgt = _cam.pixelRect.height;
            double focal = (hgt / 2.0) / Math.Tan(VoxelZoom.FovDeg * 0.5 * Math.PI / 180.0);
            var d = world - pos; double zf = d.Dot(fwd);
            if (zf <= 0) return null;
            var at = new Vector2((float)(w / 2.0 + d.Dot(right) / zf * focal), (float)(hgt / 2.0 + d.Dot(up) / zf * focal));
            return at.x >= 4 && at.x <= w - 4 && at.y >= 4 && at.y <= hgt - 4 ? at : (Vector2?)null;
        }

        /// Round 38 review: the cutaway while its ground builds - after the cut changes, until the rebuild lands, the pick is the drawn
        /// ground's (b4 picked with the new cut at once: through cubes still drawn).
        private IEnumerator CutWhileBuilding()
        {
            StepLog("the cutaway while the ground builds: R (x1 on the board), the pointer on the view's centre, the cut set to hide the picked cube (C's own call), the frames before and after the rebuild lands, then V's call");
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Press(Key.R);
            yield return SettleAll();
            yield return MoveTo(new Vector2(_cam.pixelRect.width * 0.5f, _cam.pixelRect.height * 0.5f));
            yield return SettleAll();
            var pick0 = _demo.HoverCube;
            if (!pick0.HasValue) { Add("the cutaway while its ground builds: the pick is the drawn ground's until the rebuild lands", false, "nothing picked at the view's centre at x1"); yield break; }
            var c0 = pick0.Value;
            double s = VoxelPlanet.CubeEdge(c0.level);
            int cut = (int)Math.Floor(c0.y * s);
            bool hidesIt = TerrainBuild.Hidden(cut, c0.level, c0.x, c0.y, c0.z);
            int drawn0 = _demo.TerrainCommits;
            _demo.SetCut(cut);
            yield return null; // one frame: the rebuild goes to the worker; the pick runs against the ground drawn now
            bool busy = _demo.TerrainBusy; var pending = _demo.HoverCube; int drawnCut = _demo.DrawnCut, cutNow = _demo.Cut, commitsPending = _demo.TerrainCommits - drawn0;
            yield return SettleAll();
            var after = _demo.HoverCube; int commitsAfter = _demo.TerrainCommits - drawn0;
            bool afterOk = !after.HasValue || after.Value.level != c0.level || !TerrainBuild.Hidden(cut, after.Value.level, after.Value.x, after.Value.y, after.Value.z);
            _demo.SetCut(BrickWalkPicking.NoCut);
            yield return SettleAll();
            yield return MoveTo(new Vector2(-10f, -10f));
            string Cube((int x, int y, int z, int level)? c) => c.HasValue ? $"L{c.Value.level} ({c.Value.x}, {c.Value.y}, {c.Value.z})" : "nothing";
            Add("the cutaway while its ground builds: until the rebuild lands the pick is the drawn ground's (the cube still drawn), after it the cube the new cut leaves",
                hidesIt && busy && commitsPending == 0 && drawnCut != cutNow && pending == pick0 && commitsAfter >= 1 && after != pick0 && afterOk,
                $"picked before {Cube(pick0)}; the cut set to {cut} (hides it: {hidesIt}); the next frame: rebuilding {busy}, commits {commitsPending}, drawn cut {drawnCut} vs cut {cutNow}, picked {Cube(pending)}; after the rebuild ({commitsAfter} commit(s)): picked {Cube(after)} (not hidden by the cut: {afterOk})");
        }

        /// Round 38 review: the planner thread's coarse route (k 21, a target at Wim far from the unit) is the main thread's.
        private IEnumerator CoarsePlan()
        {
            StepLog("a coarse route preview at k 21 (Wim, far from the unit): the planner thread's plan against the main thread's");
            yield return ToSite(8);
            yield return WheelToLevel(21);
            VoxelCellId? lit = null; Vector2 at = default;
            for (int i = 0; i < 30 && !lit.HasValue; i++)
            {
                at = new Vector2(_cam.pixelRect.width * (0.40f + 0.02f * (i % 10)), _cam.pixelRect.height * (0.40f + 0.05f * (i / 10)));
                yield return MoveTo(at);
                yield return Frames(4);
                if (_demo.HoverHex.HasValue && _demo.HoverTarget.HasValue && _demo.HoverTarget.Value.Level > 0) lit = _demo.HoverHex;
            }
            bool same = false; string detail = "no coarse target lit";
            if (lit.HasValue)
            {
                float until = Time.realtimeSinceStartup + 20f;
                while (Time.realtimeSinceStartup < until) { yield return null; if (_demo.HoverPlanMatchesMainThread(out detail)) { same = true; break; } }
            }
            int routeLevel = _demo.HoverRouteLevel;
            yield return MoveTo(new Vector2(-10f, -10f));
            Add("a coarse route preview (k 21) planned off the main thread is the main thread's own plan, cell for cell and cost for cost",
                lit.HasValue && routeLevel > 0 && same, $"pointer ({at.x:0}, {at.y:0}) lit {lit?.ToString() ?? "nothing"}, route level {routeLevel}; {detail}");
        }

        private IEnumerator SameMountain()
        {
            StepLog("the same mountain (Wim's highest ground) from four heights and angles, the free camera moved with its keys");
            yield return ToSite(8);
            yield return WheelToLevel(20);
            // the setup only: the pivot onto Wim's highest level-17 footprint (the geography's own sample); every move after is a key or the wheel
            _demo.SetFocus(PeakGround());
            yield return SettleAll();
            yield return Capture("c1-mountain-k20-ground", "the mountain at k 20 from the ground-following camera (tilt as left)");
            yield return Press(Key.T);
            Keys(Key.X); yield return WaitReal(0.8f); Keys(); yield return SettleAll();
            for (int i = 0; i < 3; i++) yield return Press(Key.PageDown);
            yield return SettleAll();
            yield return Capture("c2-mountain-raised-low-tilt", "free camera: pivot raised with X, tilted down to a low angle with PageDown x3 - the peak from the side");
            for (int i = 0; i < 6; i++) yield return Press(Key.Q);
            yield return SettleAll();
            yield return Capture("c3-mountain-turned", "free camera: turned with Q x6 - the same peak from another side");
            for (int i = 0; i < 4; i++) yield return Notch(-1f);
            for (int i = 0; i < 5; i++) yield return Press(Key.PageUp);
            yield return SettleAll();
            yield return Capture("c4-mountain-high-above", "free camera: four wheel detents out and PageUp x5 - high above, looking down");
            yield return Press(Key.T);
            yield return SettleAll();
            bool all = _report.captures.Count >= 4 && _report.captures.All(c => c.eyeAboveGroundKm > 0);
            Add("the same mountain from four viewing heights and angles (frames): the eye above the land in each",
                all, string.Join("; ", _report.captures.Select(c => $"{c.name}: k {c.k}, L {c.drawnLevel}, tilt {c.tiltDeg:0}, heading {c.headingDeg:0}, pivot {c.pivotAboveGroundKm:0.0} km and eye {c.eyeAboveGroundKm:#,0} km above the ground")));
        }

        private IEnumerator Equivalence()
        {
            StepLog("the worker's ground against the main thread's build of the same request");
            yield return SettleAll();
            bool same = _demo.CommittedTerrainMatchesMainThreadBuild(out string detail);
            Add("the ground built on the worker thread is the main thread's build of the same request, face for face and vertex for vertex",
                same && (VoxelPlanetDemo.SyncTerrain || _demo.LastTerrainOnWorker), detail + $"; worker builds so far {_demo.WorkerBuilds}");
        }

        private IEnumerator ClickAHex()
        {
            StepLog("afterwards: R (the start view), the wheel out to x16, the pointer on a hex near the unit, a click, then Esc");
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Press(Key.R);
            yield return SettleAll();
            yield return WheelToLevel(4);
            var before = _demo.Walker.Position;
            VoxelCellId? lit = null; Vector2 at = default;
            for (int i = 0; i < 30 && !lit.HasValue; i++)
            {
                at = new Vector2(Width * (0.40f + 0.02f * (i % 10)), Height * (0.40f + 0.05f * (i / 10)));
                yield return MoveTo(at);
                yield return Frames(4);
                if (_demo.HoverHex.HasValue && _demo.HoverTarget.HasValue && _demo.HoverTarget.Value != before) lit = _demo.HoverHex;
            }
            bool ordered = false; string dest = "none";
            if (lit.HasValue)
            {
                // the preview (planned off the main thread in play) lands within a few frames; it must be the main thread's own search
                float until = Time.realtimeSinceStartup + 10f;
                bool previewSame = false; string previewDetail = "";
                while (Time.realtimeSinceStartup < until) { yield return null; if (_demo.HoverPlanMatchesMainThread(out previewDetail)) { previewSame = true; break; } }
                Add("the route preview planned off the main thread is the main thread's own plan for the same target, cell for cell and cost for cost",
                    previewSame, previewDetail + $"; planner-thread plans so far {_demo.PlannerPlans}");
                yield return Frames(4);
                yield return Click();
                yield return Frames(6);
                ordered = _demo.Walker.HasOrder || _demo.Walker.Position != before;
                dest = _demo.Walker.HasOrder ? _demo.Walker.Destination.ToString() : _demo.Walker.Position.ToString();
            }
            Add("a real hex clicked afterwards (queued pointer and button) orders the unit: the pick and the order still work",
                lit.HasValue && ordered, $"pointer ({at.x:0}, {at.y:0}) lit {lit?.ToString() ?? "nothing"}; after the click: order {(_demo.Walker.HasOrder ? "to " + dest : "none")}, unit at {_demo.Walker.Position} (was {before})");
            yield return Press(Key.Escape);
            yield return Frames(4);
        }

        // ------------------------------------------------------------------ helpers (queued input)

        private IEnumerator ToSite(int site)
        {
            yield return MoveTo(new Vector2(-10f, -10f));
            if (_ov.Site == site) { yield return Chord(Key.LeftShift, Key.J); yield return SettleAll(); }
            int guard = 0; while (_ov.Site != site && guard++ < 14) { yield return Press(Key.J); yield return SettleAll(); }
            yield return SettleAll();
        }

        private IEnumerator WheelToLevel(int k)
        {
            int guard = 0;
            while (_demo.ZoomLevel != k && guard++ < 200) yield return Notch(_demo.ZoomLevel > k ? 1f : -1f);
            yield return SettleAll();
        }

        private IEnumerator SettleAll()
        {
            yield return Frames(3);
            float until = Time.realtimeSinceStartup + 60f;
            while ((_demo.Gliding || _demo.Settling || _demo.TerrainBusy || _demo.OutlineHexesPending > 0) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(4);
        }

        private IEnumerator Capture(string name, string note)
        {
            var rec = new CaptureRecord { name = name, note = note, k = _demo.ZoomLevel, drawnLevel = _demo.DrawnLevel, tiltDeg = _demo.TiltDeg, headingDeg = _demo.HeadingDeg };
            _demo.Pose(out var pos, out var target, out var _);
            rec.camera = $"position ({pos.X:0}, {pos.Y:0}, {pos.Z:0}); target ({target.X:0}, {target.Y:0}, {target.Z:0})";
            rec.pivotAboveGroundKm = AboveGround(_demo.Focus) / 1000.0;
            rec.eyeAboveGroundKm = AboveGround(pos) / 1000.0;
            _report.captures.Add(rec);
            if (!_gpu || string.IsNullOrEmpty(_captureDir)) { rec.note = "no frame (headless): " + note; yield break; }
            yield return null;
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            Directory.CreateDirectory(_captureDir);
            rec.file = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(rec.file, _full.EncodeToPNG());
            rec.note = "real in-game frame (offscreen, queued input): " + note;
        }

        private void QueueMouse(Vector2 position, bool left = false, float scroll = 0f)
        {
            _pointer = position;
            _mouse.MakeCurrent();
            var state = new MouseState { position = position, scroll = new Vector2(0f, scroll) };
            if (left) state = state.WithButton(MouseButton.Left);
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
        private IEnumerator WaitReal(float seconds) { float until = Time.realtimeSinceStartup + seconds; while (Time.realtimeSinceStartup < until) yield return null; }
        private IEnumerator MoveTo(Vector2 at) { QueueMouse(at); yield return Frames(3); }
        private IEnumerator Click() { QueueMouse(_pointer, left: true); yield return Frames(1); QueueMouse(_pointer); yield return Frames(2); }
        private IEnumerator Press(Key key) { Keys(key); yield return Frames(1); Keys(); yield return Frames(2); }
        private IEnumerator Chord(Key a, Key b) { Keys(a); yield return Frames(1); Keys(a, b); yield return Frames(1); Keys(); yield return Frames(2); }
        private IEnumerator Notch(float scroll) { QueueMouse(_pointer, scroll: scroll); yield return Frames(1); QueueMouse(_pointer); yield return Frames(2); }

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
                try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_outPath))); File.WriteAllText(_outPath, JsonUtility.ToJson(_report, true)); } catch (Exception e) { Debug.LogWarning(LogPrefix + e.Message); }
            }
            Debug.Log(LogPrefix + (exitCode == 0 ? "PASS" : "FAIL " + reason) + $"; checks {_report.checks.Count(c => c.pass)}/{_report.checks.Count}");
            Application.Quit(exitCode);
        }
    }
}
