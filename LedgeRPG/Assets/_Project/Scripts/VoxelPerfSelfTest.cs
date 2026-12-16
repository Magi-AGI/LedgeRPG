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
    /// Round 38 (the owner: "I am seeing a lot of freezes now ... minimize those freezes and/or get a nice steady framerate of say 30
    /// fps"): the cube planet's frame times in representative scenes, driven ONLY by queued input (virtual mouse and keyboard through
    /// the Input System, as a hand would): idle, wheel zooms through every level both ways and in bursts, the continent jumps, hover
    /// near and far (on ground, sky and the Ring), failed and real orders, pans, turns and tilts over high relief, the overlay on, and
    /// last the long walk that stalled round 37's b10 self-test. Each scenario's frames come from VoxelFrameProbe: the actual interval
    /// between successive frames of this player (rendering every frame into a 1280 x 720 target, unthrottled: this is the offscreen
    /// player's cadence, not a presented frame rate), its Update phases, the render pipeline's CPU time and garbage collections.
    /// Reported per scenario: p50, p95, p99, worst, frames over 33.3 ms, frames over 250 ms, the sample's length, and the worst frames
    /// with their phases. Writes the report after every scenario (a run ended by the watchdog keeps what it measured).
    /// Flags: --perf-selftest, --perf-selftest-out FILE, --perf-only NAME[,NAME] (a subset), --perf-skip-walk, --perf-no-render. Round 38
    /// review: exits 1 (FAIL) when any error or exception was logged during the run.
    public sealed class VoxelPerfSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--perf-selftest", OutArg = "--perf-selftest-out", OnlyArg = "--perf-only", SkipWalkArg = "--perf-skip-walk", NoRenderArg = "--perf-no-render";
        private const string LogPrefix = "[PerfSelfTest] ";
        public const int Width = 1280, Height = 720;

        [Serializable] public class PhaseMs { public string phase; public double ms; }
        [Serializable] public class WorstFrame
        {
            public long index; public double intervalMs, updateMs, renderMs, externalMs, otherMs; public int gc, zoom, level, faces;
            public List<PhaseMs> phases = new List<PhaseMs>();
        }
        [Serializable] public class Scenario
        {
            public string name, note, stats;
            public int frames, misses, stalls, gcFrames;
            public double sampleSeconds, p50Ms, p95Ms, p99Ms, worstMs, meanMs;
            public double updateP50Ms, updateP95Ms, updateWorstMs, renderP50Ms, renderP95Ms, renderWorstMs;
            public double externalP95Ms, externalWorstMs; // round 38 review: the Wheel overlay's own Update (outside the demo's phases)
            // round 38 review: what the player waited for in the scene (VoxelPlanetDemo's per-event records): count, p50, p95, worst ms
            public string terrainWait, terrainBuild, previewWait, previewPlan, clickPlan;
            public int terrainWaits, previewWaits, clickPlans;
            public double terrainWaitP50Ms, terrainWaitP95Ms, terrainWaitWorstMs, previewWaitP50Ms, previewWaitP95Ms, previewWaitWorstMs, clickPlanWorstMs;
            public List<PhaseMs> phaseMeanMs = new List<PhaseMs>();
            public List<PhaseMs> phaseWorstMs = new List<PhaseMs>();
            public List<WorstFrame> worstFrames = new List<WorstFrame>();
            public List<string> notes = new List<string>();
        }
        [Serializable] public class Report
        {
            public string result, failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, measured, build, waitsAllScenes;
            public int exitCode, longFramesSeenByWatchdog;
            public float realtimeSeconds;
            public List<Scenario> scenarios = new List<Scenario>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath;
        private string[] _only;
        private bool _skipWalk, _finished, _gpu, _manualPump, _pumpPending;
        private VoxelPlanetDemo _demo;
        private WheelSurfaceOverlay _ov;
        private Camera _cam;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private RenderTexture _target;
        private Texture2D _px;
        private bool _renderEachFrame, _noRender;
        private Vector2 _pointer = new Vector2(-10f, -10f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(VoxelPerfSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<VoxelPerfSelfTest>();
            t._outPath = Arg(args, OutArg);
            string only = Arg(args, OnlyArg);
            t._only = string.IsNullOrEmpty(only) ? null : only.Split(',');
            t._skipWalk = Array.IndexOf(args, SkipWalkArg) >= 0;
            t._noRender = Array.IndexOf(args, NoRenderArg) >= 0;
            t._report.commandLine = string.Join(" ", args);
        }

        private static string Arg(string[] args, string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

        private void Start() { Application.logMessageReceived += OnLog; StartCoroutine(Run()); }
        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            RenderPipelineManager.beginContextRendering -= OnBeginRender;
            RenderPipelineManager.endContextRendering -= OnEndRender;
        }
        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            if (type != LogType.Log && _report.errorsLogged.Count < 40) _report.errorsLogged.Add(type + ": " + condition);
        }
        private static void OnBeginRender(ScriptableRenderContext ctx, List<Camera> cams) => VoxelFrameProbe.RenderBegin();
        private static void OnEndRender(ScriptableRenderContext ctx, List<Camera> cams) => VoxelFrameProbe.RenderEnd();

        private void Update()
        {
            if (_manualPump && _pumpPending) { _pumpPending = false; InputSystem.Update(); }
            if (!_finished && Time.realtimeSinceStartup > 3000f) Finish(3, "timed out");
        }

        /// A batch-mode player does not draw its camera by itself: every frame of the measurement renders the demo's camera into the
        /// 1280 x 720 target and reads one pixel back, so the frame waits for the GPU too (the nearest an offscreen run gets to a
        /// presented frame's cost; the read is one pixel, not the frame).
        private void LateUpdate()
        {
            if (!_renderEachFrame || _cam == null || _target == null) return;
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = previous;
        }

        private void StepLog(string what) { _report.steps.Add($"[{Time.realtimeSinceStartup:0.0}s] {what}"); Debug.Log(LogPrefix + "STEP " + what); }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;   // unthrottled: the interval is the frame's own work
            _report.unityVersion = Application.unityVersion;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _gpu = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            while (!_finished)
            {
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                _ov = FindAnyObjectByType<WheelSurfaceOverlay>();
                if (_demo != null && _demo.Ready && (_ov == null || _ov.Ready)) break;
                yield return null;
            }
            _cam = _demo.ViewCamera;
            _mouse = InputSystem.AddDevice<Mouse>("PerfTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("PerfTestKeyboard");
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
                if (_demo.HudCanvas != null) { _demo.HudCanvas.renderMode = RenderMode.ScreenSpaceCamera; _demo.HudCanvas.worldCamera = _cam; }
                _px = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _renderEachFrame = !_noRender; // --perf-no-render: round 37's batch frames as c0 measured them (Update only, nothing drawn)
            }
            RenderPipelineManager.beginContextRendering += OnBeginRender;
            RenderPipelineManager.endContextRendering += OnEndRender;
            _report.measured = (_gpu && !_noRender ? $"the player's own frames, each rendered by the demo's camera into a {Width} x {Height} target ({_report.graphicsDeviceType}, batch mode, no window) with a one-pixel read back (the frame waits for the GPU)"
                                : _gpu ? $"the player's own frames WITHOUT drawing (--perf-no-render: a batch-mode player does not draw its camera by itself; Update and the engine's own frame only, as the c0 baseline measured)"
                                     : "headless (no graphics device): Update only, nothing rendered")
                               + "; vsync off, frame rate unthrottled: the interval between frames is the frame's own work (offscreen cadence, NOT a presented frame rate); render = the render pipeline's CPU time between its begin and end events; GPU time not measured";
            _report.build = Application.version + (VoxelPlanetDemo.SyncTerrain ? "; terrain built on the main thread" : "; terrain built on the worker thread");
            VoxelFrameProbe.Recording = true;
            VoxelFrameWatchdog.Start(_outPath != null ? Path.ChangeExtension(_outPath, ".watchdog.jsonl") : null, 120);
            yield return Frames(30);

            yield return Measure("idle-start", "the start view (x1 on the board at the north pole), nothing pressed, 3 s", Idle(3f));
            yield return Measure("wheel-out-paced", "wheel detents OUT one at a time every 0.25 s from x1 to the whole planet (k 24), with the glides", WheelPaced(24, 0.25f));
            yield return Measure("idle-orbit", "the whole planet (k 24), nothing pressed, 3 s", Idle(3f));
            yield return Measure("wheel-in-paced", "wheel detents IN one at a time every 0.25 s from k 24 back to x1", WheelPaced(0, 0.25f));
            yield return Measure("wheel-bursts", "rapid wheel bursts at the board: 8 detents out in 8 frames, wait 1 s, 8 in, twice", WheelBursts());
            yield return Measure("near-hover-order", "x64 (k 6) at the start board: the pointer swept across the view (a new place every frame), rested on 8 hexes, a click order, Esc", NearHover());
            yield return Measure("continent-jumps", "J six times then Shift+J twice (k 21), 1.5 s each", Jumps());
            yield return Measure("hover-land-k21", "on Wim (J), k 21: the pointer swept over the land and sea for 3 s, then rested on 6 places", HoverSweep(3f));
            yield return Measure("pan-relief-k21", "on Wim, k 21: W, D, S, A held 1 s each (pans over the mountains)", Pan(21));
            yield return Measure("pan-relief-k16", "on Wim, k 16: W, D, S, A held 1 s each", Pan(16));
            yield return Measure("turn-tilt-k20", "on Wim, k 20: Q x6, E x6, PageUp x4, PageDown x4 (one press every 0.2 s)", TurnTilt(20));
            yield return Measure("hover-far-k24", "the whole planet (k 24): the pointer swept over the planet, the sky and the Ring for 3 s; a click on far ground", HoverFar());
            yield return Measure("overlay-on-k21", "the overlay turned ON with G; on Wim, k 21: pan W 1 s and hover 2 s; G again (off)", OverlayOn());
            // round 38 review: the free camera's own motions, and the overlay's feature switching
            yield return Measure("free-camera-k20", "on Wim, k 20: T; X held 1 s; W, D, S, A 0.6 s each; Q x3, E x3; PageDown x8 (to the 2 degree floor); the wheel in to k 14 and back out to k 20; Z held 1.5 s; T off", FreeCam());
            yield return Measure("overlay-features-k21", "on Wim, k 21: G on; the digits 1 to 9 and ] x3, [ x3, one every 0.4 s; G off", OverlayFeatures());
            if (!_skipWalk)
                yield return Measure("long-walk-then-x64", "the round 37 b10 stall's path: at k 24 an order ~2,000 km out (click + Enter until it arrives), then the wheel in to x64 and a pointer sweep near the unit", LongWalk());
            // round 38 review: a run that logged an error or exception is not a measurement of the build that should have run (b4's perf
            // runs logged KeyNotFoundExceptions and still ended DONE)
            if (_report.errorsLogged.Count > 0) Finish(1, $"{_report.errorsLogged.Count} error(s) or exception(s) logged: {_report.errorsLogged[0]}");
            else Finish(0, null);
        }

        private bool Wanted(string name) => _only == null || _only.Contains(name);

        private IEnumerator Measure(string name, string note, IEnumerator body)
        {
            if (!Wanted(name)) yield break;
            StepLog($"scenario {name}: {note}");
            var sc = new Scenario { name = name, note = note };
            _report.scenarios.Add(sc);
            Write();                         // a run ended by the watchdog shows which scenario it was in
            yield return null;
            VoxelFrameProbe.Take();
            ClearWaits();
            float t0 = Time.realtimeSinceStartup;
            yield return body;
            yield return null;
            var frames = VoxelFrameProbe.Take();
            Fill(sc, frames);
            FillWaits(sc);
            sc.notes.Add($"wall time {Time.realtimeSinceStartup - t0:0.00} s");
            Debug.Log(LogPrefix + name + ": " + sc.stats);
            Write();
        }

        private void Fill(Scenario sc, List<VoxelFrameProbe.FrameRecord> frames)
        {
            var s = FrameStats.Of(frames.Select(f => f.IntervalMs).ToList());
            sc.frames = s.Frames; sc.sampleSeconds = s.SampleSeconds; sc.p50Ms = s.P50Ms; sc.p95Ms = s.P95Ms; sc.p99Ms = s.P99Ms; sc.worstMs = s.WorstMs; sc.meanMs = s.MeanMs;
            sc.misses = s.Misses; sc.stalls = s.Stalls; sc.stats = s.Text();
            if (frames.Count == 0) return;
            var u = FrameStats.Of(frames.Select(f => f.UpdateMs).ToList());
            var r = FrameStats.Of(frames.Select(f => f.RenderMs).ToList());
            sc.updateP50Ms = u.P50Ms; sc.updateP95Ms = u.P95Ms; sc.updateWorstMs = u.WorstMs;
            sc.renderP50Ms = r.P50Ms; sc.renderP95Ms = r.P95Ms; sc.renderWorstMs = r.WorstMs;
            var x = FrameStats.Of(frames.Select(f => f.ExternalMs).ToList());
            sc.externalP95Ms = x.P95Ms; sc.externalWorstMs = x.WorstMs;
            sc.gcFrames = frames.Count(f => f.GcCollections > 0);
            for (int p = 0; p < VoxelFrameProbe.PhaseCount; p++)
            {
                sc.phaseMeanMs.Add(new PhaseMs { phase = VoxelFrameProbe.Names[p], ms = frames.Average(f => f.PhaseMs[p]) });
                sc.phaseWorstMs.Add(new PhaseMs { phase = VoxelFrameProbe.Names[p], ms = frames.Max(f => f.PhaseMs[p]) });
            }
            foreach (var f in frames.OrderByDescending(f => f.IntervalMs).Take(6))
            {
                var w = new WorstFrame { index = f.Index, intervalMs = f.IntervalMs, updateMs = f.UpdateMs, renderMs = f.RenderMs, externalMs = f.ExternalMs, otherMs = f.IntervalMs - f.UpdateMs - f.RenderMs - f.ExternalMs, gc = f.GcCollections, zoom = f.Zoom, level = f.Level, faces = f.Faces };
                for (int p = 0; p < VoxelFrameProbe.PhaseCount; p++) if (f.PhaseMs[p] >= 1.0) w.phases.Add(new PhaseMs { phase = VoxelFrameProbe.Names[p], ms = f.PhaseMs[p] });
                sc.worstFrames.Add(w);
            }
        }

        private void ClearWaits()
        {
            _demo.TerrainWaitMs.Clear(); _demo.TerrainBuildMs.Clear(); _demo.PreviewWaitMs.Clear(); _demo.PreviewPlanMs.Clear(); _demo.ClickPlanMs.Clear();
        }

        private static string WaitText(List<double> ms)
        {
            if (ms.Count == 0) return "none";
            var s = FrameStats.Of(ms);
            return $"{s.Frames}: p50 {s.P50Ms:0.0} ms, p95 {s.P95Ms:0.0}, worst {s.WorstMs:0.0}";
        }

        private void FillWaits(Scenario sc)
        {
            sc.terrainWait = WaitText(_demo.TerrainWaitMs); sc.terrainBuild = WaitText(_demo.TerrainBuildMs);
            sc.previewWait = WaitText(_demo.PreviewWaitMs); sc.previewPlan = WaitText(_demo.PreviewPlanMs); sc.clickPlan = WaitText(_demo.ClickPlanMs);
            var t = FrameStats.Of(_demo.TerrainWaitMs); var p = FrameStats.Of(_demo.PreviewWaitMs); var c = FrameStats.Of(_demo.ClickPlanMs);
            sc.terrainWaits = t.Frames; sc.terrainWaitP50Ms = t.P50Ms; sc.terrainWaitP95Ms = t.P95Ms; sc.terrainWaitWorstMs = t.WorstMs;
            sc.previewWaits = p.Frames; sc.previewWaitP50Ms = p.P50Ms; sc.previewWaitP95Ms = p.P95Ms; sc.previewWaitWorstMs = p.WorstMs;
            sc.clickPlans = c.Frames; sc.clickPlanWorstMs = c.WorstMs;
            _allTerrainWaits.AddRange(_demo.TerrainWaitMs); _allTerrainBuilds.AddRange(_demo.TerrainBuildMs);
            _allPreviewWaits.AddRange(_demo.PreviewWaitMs); _allPreviewPlans.AddRange(_demo.PreviewPlanMs); _allClickPlans.AddRange(_demo.ClickPlanMs);
            _report.waitsAllScenes = $"terrain wait {WaitText(_allTerrainWaits)}; terrain build {WaitText(_allTerrainBuilds)}; preview wait {WaitText(_allPreviewWaits)}; preview search {WaitText(_allPreviewPlans)}; click plans on the spot {WaitText(_allClickPlans)}";
            ClearWaits();
        }
        private readonly List<double> _allTerrainWaits = new List<double>(), _allTerrainBuilds = new List<double>(), _allPreviewWaits = new List<double>(),
                                      _allPreviewPlans = new List<double>(), _allClickPlans = new List<double>();

        // ------------------------------------------------------------------ scenarios (queued input only)

        private IEnumerator Idle(float seconds) { yield return WaitReal(seconds); }

        private IEnumerator WheelPaced(int k, float every)
        {
            int guard = 0;
            while (_demo.ZoomLevel != k && guard++ < 400)
            {
                yield return Notch(_demo.ZoomLevel > k ? 1f : -1f);
                yield return WaitReal(every);
            }
            yield return Settle();
        }

        private IEnumerator WheelBursts()
        {
            yield return Reset();
            for (int rep = 0; rep < 2; rep++)
            {
                for (int i = 0; i < 8; i++) { QueueMouse(_pointer, scroll: -1f); yield return null; QueueMouse(_pointer); yield return null; }
                yield return WaitReal(1f);
                for (int i = 0; i < 8; i++) { QueueMouse(_pointer, scroll: 1f); yield return null; QueueMouse(_pointer); yield return null; }
                yield return WaitReal(1f);
            }
            yield return Settle();
        }

        private IEnumerator NearHover()
        {
            yield return Reset();
            yield return WheelTo(6);
            yield return Sweep(2f, 0.2f, 0.8f);
            for (int i = 0; i < 8; i++) { yield return MoveTo(new Vector2(Width * (0.3f + 0.05f * i), Height * (0.35f + 0.03f * i))); yield return Frames(4); }
            yield return MoveTo(new Vector2(Width * 0.55f, Height * 0.45f));
            yield return Frames(4);
            yield return Click();
            yield return Frames(10);
            yield return Press(Key.Escape);
            yield return Frames(10);
        }

        private IEnumerator Jumps()
        {
            yield return MoveTo(new Vector2(-10f, -10f));
            for (int i = 0; i < 6; i++) { yield return Press(Key.J); yield return WaitReal(1.5f); }
            for (int i = 0; i < 2; i++) { yield return Chord(Key.LeftShift, Key.J); yield return WaitReal(1.5f); }
        }

        private IEnumerator ToWim(int k)
        {
            yield return MoveTo(new Vector2(-10f, -10f));
            if (_ov != null)
            {
                // the view returns to Wim even when the strip already names it (an earlier scenario panned away): back one, then on
                if (_ov.Site == 8) { yield return Chord(Key.LeftShift, Key.J); yield return Settle(); }
                int guard = 0; while (_ov.Site != 8 && guard++ < 14) { yield return Press(Key.J); yield return Settle(); }
            }
            yield return WheelTo(k);
        }

        private IEnumerator HoverSweep(float seconds)
        {
            yield return ToWim(21);
            yield return Sweep(seconds, 0.1f, 0.9f);
            for (int i = 0; i < 6; i++) { yield return MoveTo(new Vector2(Width * (0.2f + 0.12f * i), Height * (0.3f + 0.07f * i))); yield return Frames(6); }
            yield return MoveTo(new Vector2(-10f, -10f));
        }

        private IEnumerator Pan(int k)
        {
            yield return ToWim(k);
            foreach (var key in new[] { Key.W, Key.D, Key.S, Key.A }) { Keys(key); yield return WaitReal(1f); Keys(); yield return Frames(2); }
            yield return Settle();
        }

        private IEnumerator TurnTilt(int k)
        {
            yield return ToWim(k);
            foreach (var key in new[] { Key.Q, Key.E, Key.PageUp, Key.PageDown })
                for (int i = 0; i < (key == Key.Q || key == Key.E ? 6 : 4); i++) { yield return Press(key); yield return WaitReal(0.2f); }
            yield return Settle();
        }

        private IEnumerator HoverFar()
        {
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return WheelTo(24);
            yield return Sweep(3f, 0.0f, 1.0f);
            yield return MoveTo(new Vector2(Width * 0.62f, Height * 0.55f));
            yield return Frames(4);
            yield return Click();
            yield return Frames(10);
            yield return Press(Key.Escape);
            yield return Frames(5);
        }

        private IEnumerator OverlayOn()
        {
            yield return ToWim(21);
            yield return Press(Key.G);
            yield return Frames(10);
            Keys(Key.W); yield return WaitReal(1f); Keys(); yield return Frames(2);
            yield return Sweep(2f, 0.1f, 0.9f);
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Press(Key.G);
            yield return Frames(10);
        }

        private IEnumerator FreeCam()
        {
            yield return ToWim(20);
            yield return Press(Key.T);
            Keys(Key.X); yield return WaitReal(1f); Keys(); yield return Frames(2);
            foreach (var key in new[] { Key.W, Key.D, Key.S, Key.A }) { Keys(key); yield return WaitReal(0.6f); Keys(); yield return Frames(2); }
            for (int i = 0; i < 3; i++) { yield return Press(Key.Q); yield return WaitReal(0.2f); }
            for (int i = 0; i < 3; i++) { yield return Press(Key.E); yield return WaitReal(0.2f); }
            for (int i = 0; i < 8; i++) { yield return Press(Key.PageDown); yield return WaitReal(0.2f); }
            yield return WheelTo(14);
            yield return WheelTo(20);
            Keys(Key.Z); yield return WaitReal(1.5f); Keys(); yield return Frames(2);
            _report.scenarios.Last().notes.Add($"free camera {_demo.FreeCamera}; tilt {_demo.TiltDeg:0.0} deg; pivot raised by the clamp {_demo.FreeCameraRaises} frames, lowered by the ceiling {_demo.FreeCameraLowers} frames so far");
            yield return Press(Key.T);
            yield return Settle();
        }

        private IEnumerator OverlayFeatures()
        {
            yield return ToWim(21);
            yield return Press(Key.G);
            yield return Frames(10);
            for (int i = 0; i < 9; i++) { yield return Press(Key.Digit1 + i); yield return WaitReal(0.4f); }
            for (int i = 0; i < 3; i++) { yield return Press(Key.RightBracket); yield return WaitReal(0.4f); }
            for (int i = 0; i < 3; i++) { yield return Press(Key.LeftBracket); yield return WaitReal(0.4f); }
            if (_ov != null) _report.scenarios.Last().notes.Add($"overlay rebuilds so far {_ov.Rebuilds}; feature now {_ov.FeatureName}");
            yield return Press(Key.G);
            yield return Frames(10);
        }

        private IEnumerator LongWalk()
        {
            yield return Reset();
            yield return WheelTo(24);
            yield return Settle();
            // the place round 37's self-test walked to: (1,049 km, 1,573 km) in plan, on the northern face
            var P = _demo.Planet;
            double x = 1049e3, z = 1573e3, r = Math.Sqrt(x * x + z * z);
            var ground = new OVec(x, P.SurfaceHeight(r), z);
            _demo.Pose(out var pos, out var target, out var upHint);
            var fwd = (target - pos).Normalized(); var right = upHint.Cross(fwd).Normalized(); var up = fwd.Cross(right).Normalized();
            double focal = (Height / 2.0) / Math.Tan(VoxelZoom.FovDeg * 0.5 * Math.PI / 180.0);
            var d = ground - pos; double zf = d.Dot(fwd);
            if (zf <= 0) { _report.scenarios.Last().notes.Add("the walk's target was behind the camera; walk skipped"); yield break; }
            var at = new Vector2((float)(Width / 2.0 + d.Dot(right) / zf * focal), (float)(Height / 2.0 + d.Dot(up) / zf * focal));
            yield return MoveTo(at);
            yield return Frames(6);
            var before = _demo.Walker.Position;
            yield return Click();
            yield return Frames(6);
            _report.scenarios.Last().notes.Add($"order: pointer ({at.x:0}, {at.y:0}); the unit at {before}; order {(_demo.Walker.HasOrder ? "to " + _demo.Walker.Destination : "none")}");
            for (int turn = 0; turn < 6 && _demo.Walker.HasOrder; turn++) { yield return Press(Key.Enter); yield return WaitWalk(); }
            _report.scenarios.Last().notes.Add($"after the walk the unit is at {_demo.Walker.Position} (order left {_demo.Walker.HasOrder})");
            yield return Press(Key.F);                    // centre on the unit
            yield return Frames(4);
            yield return WheelTo(6);
            yield return Settle();
            yield return Sweep(3f, 0.2f, 0.8f);
            for (int i = 0; i < 6; i++) { yield return MoveTo(new Vector2(Width * (0.3f + 0.08f * i), Height * (0.4f + 0.04f * i))); yield return Frames(6); }
            yield return MoveTo(new Vector2(-10f, -10f));
        }

        // ------------------------------------------------------------------ input helpers (queued events, as the hand's)

        private IEnumerator Reset()
        {
            yield return MoveTo(new Vector2(-10f, -10f));
            yield return Press(Key.R);
            yield return Settle();
        }

        private IEnumerator Sweep(float seconds, float lo, float hi)
        {
            float until = Time.realtimeSinceStartup + seconds; int i = 0;
            while (Time.realtimeSinceStartup < until)
            {
                float u = (i * 0.0137f) % 1f, v = (i * 0.0071f) % 1f;
                QueueMouse(new Vector2(Width * (lo + (hi - lo) * u), Height * (lo + (hi - lo) * v)));
                i++;
                yield return null;
            }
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

        private IEnumerator WheelTo(int k)
        {
            int guard = 0;
            while (_demo.ZoomLevel != k && guard++ < 400) yield return Notch(_demo.ZoomLevel > k ? 1f : -1f);
            yield return Settle();
        }

        private IEnumerator Settle()
        {
            yield return Frames(3);
            float until = Time.realtimeSinceStartup + 60f;
            while ((_demo.Gliding || _demo.Settling) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(8);
        }

        private IEnumerator WaitWalk()
        {
            float until = Time.realtimeSinceStartup + 30f;
            yield return Frames(3);
            while (_demo.Animating && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(3);
        }

        private void Write()
        {
            _report.realtimeSeconds = Time.realtimeSinceStartup;
            _report.longFramesSeenByWatchdog = VoxelFrameWatchdog.LongFrames;
            if (string.IsNullOrEmpty(_outPath)) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_outPath))); File.WriteAllText(_outPath, JsonUtility.ToJson(_report, true)); } catch (Exception e) { Debug.LogWarning(LogPrefix + "could not write the report: " + e.Message); }
        }

        private void Finish(int exitCode, string reason)
        {
            if (_finished) return;
            _finished = true;
            _report.exitCode = exitCode;
            _report.result = exitCode == 0 ? "DONE" : "FAIL";
            _report.failureReason = reason;
            Write();
            Debug.Log(LogPrefix + (exitCode == 0 ? "DONE" : "FAIL " + reason) + $"; scenarios {_report.scenarios.Count}");
            Application.Quit(exitCode);
        }
    }
}
