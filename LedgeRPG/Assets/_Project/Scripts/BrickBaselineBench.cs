using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace Magi.LedgeRPG
{
    /// Round 19 (Deliverable 3): the first terrain BASELINE, measurement only, on the shipped mesh path (A0: the brick demo's own
    /// meshes, unchanged; no renderer swap). Inert unless the player was launched with --brickbench. It wheels the demo's own view
    /// out through the real input path (a virtual mouse, the pointer parked off the view so nothing is hovered) to x1, x8, x64 and
    /// x128, and at each: the step change's own spot timing, the first frames after it, then a warm-up and a fixed number of
    /// sampled frames. A batchmode player does not render its cameras by itself (round 19's first run measured frames with no
    /// render at all), so each sampled frame renders the view camera explicitly into a fixed 1280 x 720 RenderTexture and times
    /// that: the Camera.Render() call alone (main-thread wall time: culling, submission and any wait inside the driver; the GPU
    /// may still be busy after it), and the call plus a 1-pixel
    /// ReadPixels (which waits for the GPU to finish the frame: a synchronised CPU+GPU proxy that includes the readback's own
    /// stall). It also records what this route can actually read: frame-to-frame time (Time.unscaledDeltaTime), the profiler
    /// counters a release player exposes (each with an availability flag: a counter that is not valid, or reads only zeros, is
    /// reported unavailable, never filled in), FrameTimingManager when the build enables it, managed and process memory, and what
    /// is drawn (active mesh renderers, their triangles and vertices, counted on the CPU). No thresholds, no comparisons, no frame
    /// rate claims: a batchmode player has no window and presents nothing, so these are offscreen frame times on this machine.
    /// Writes JSON to the path after --brickbench-out; quits with 0 when it finished, nonzero if it could not.
    ///
    /// Round 22 (bench v3, still measurement only; the meshes, renderers and project settings are unchanged):
    /// - The warm-up RENDERS, through the very path the sampled frames use (RenderAndReadback: Camera.Render() into the same
    ///   RenderTexture, then the 1-pixel ReadPixels). Round 19's warm-up only waited for frames, and a batchmode player renders
    ///   nothing by itself, so the first render at each step fell into the samples. The transition frames before it (no explicit
    ///   render) have their render counters read too: they show what the old warm-up drew.
    /// - The warm-up is proven to have rendered, or the run fails (exit 4). The proof has two parts.
    ///   - The render counters (SetPass calls, triangles, vertices) read above zero for every warm-up frame.
    ///   - The warm-up's last frame differs from an empty render of the same pose (culling mask 0: background only) in at least
    ///     MinForegroundFraction of the pixels. The target is cleared to a sentinel colour before the empty render, and none
    ///     may be left after it. Two empty renders are also compared with each other: the metric's own noise floor.
    /// - Schema /4 (the round-22 review; source only, NOT in the player that produced round 22's numbers). v3 decided on the
    ///   difference and the empty render's sentinel alone, so a uniform (blank) or stale frame could have passed. The proof now
    ///   also requires: a sentinel prefill before the last warm-up frame, gone from the frame it reads (fresh, not an earlier
    ///   step's image); at least MinDistinctColours colour buckets in that frame (not blank); and the two empty renders within
    ///   MaxControlDifference of each other (a repeatable control). A sentinel shows only that a render reached the target:
    ///   with this project's URP settings the camera renders through an intermediate texture, whose final copy overwrites the
    ///   whole target whatever was drawn. These are checks on the proof's validity, not performance thresholds.
    /// - The conditions are fixed and recorded: the exact camera pose per step, the device and its ids, the pipeline and its
    ///   settings, and a fixed random seed. Nothing on the measured path draws random numbers; the seed is set anyway.
    /// - Every sampled frame's raw times are kept, so runs can be pooled. Independent repeats are separate player processes,
    ///   launched by the harness, not more frames here.
    [DefaultExecutionOrder(-10000)]
    public sealed class BrickBaselineBench : MonoBehaviour
    {
        public const string FlagArg = "--brickbench";
        public const string OutArg = "--brickbench-out";

        private const string LogPrefix = "[BrickBaselineBench] ";
        private const float TimeoutSeconds = 900f;
        private const int Width = 1280;
        private const int Height = 720;
        private const int TransitionFrames = 10;
        private const int WarmupFrames = 120;
        private const int SampleFrames = 600;
        private const int RewarmFrames = 10;                 // round 22: rendered frames between the proof's control renders and the samples
        private const int Seed = 20261212;                   // round 22: fixed (nothing on the measured path draws random numbers)
        private const int PixelTolerance = 8;                // round 22: a pixel differs when any channel differs by more than this (of 255)
        private const double MinForegroundFraction = 0.01;   // round 22: the warm-up frame must differ from the empty render in >= 1% of pixels
        private const int MinDistinctColours = 8;            // schema /4: the frame the proof reads is not blank (round 22 saw 26-273; a cleared frame has 1)
        private const double MaxControlDifference = 0.01;    // schema /4: two empty renders differ in at most 1% of pixels (round 22 saw 0)
        private static readonly Color32 Sentinel = new Color32(255, 0, 255, 255);
        private static readonly string[] Targets = { "x1", "x8", "x64", "x128" };
        private static readonly Vector2 Parked = new Vector2(-40f, -40f);

        [Serializable]
        private sealed class Stat
        {
            public string name;
            public string unit;
            public bool available;
            public string note = "";
            public int samples;
            public double min, p50, p95, p99, max, mean;
        }

        [Serializable]
        private sealed class StepRecord
        {
            public string step;
            public int visualStep;
            public bool stepChangeTimed;
            public double stepChangeMs;
            public List<double> transitionFrameMs = new List<double>();
            public Stat frameTime;
            public Stat renderCallMs;
            public Stat renderAndReadbackMs;
            public Stat frameTimingCpu;
            public Stat frameTimingGpu;
            public List<Stat> counters = new List<Stat>();
            public long unityTotalAllocatedBytes, unityTotalReservedBytes, monoUsedBytes, gcTotalMemoryBytes;
            public long processWorkingSetBytes, processPrivateBytes;
            public int activeMeshRenderers;
            public long activeMeshTriangles, activeMeshVertices;
            public string camera = "";
            // Round 22:
            public CameraPose pose;
            public int frustumMeshRenderers;      // enabled mesh renderers whose bounds meet the camera frustum (a CPU-side count, not draw calls)
            public WarmupRecord warmup;
            public List<double> rawFrameMs = new List<double>();
            public List<double> rawRenderCallMs = new List<double>();
            public List<double> rawRenderAndReadbackMs = new List<double>();
        }

        /// Round 22: the exact camera pose a step was measured from, so a later run can be shown to match it.
        [Serializable]
        private sealed class CameraPose
        {
            public Vector3 position;
            public Vector3 eulerAngles;
            public Quaternion rotation;
            public float fieldOfView, nearClipPlane, farClipPlane, aspect;
            public bool orthographic;
            public int pixelWidth, pixelHeight, cullingMask;
            public string clearFlags = "";
        }

        /// Round 22: the warm-up, rendered and proven.
        [Serializable]
        private sealed class WarmupRecord
        {
            public string method = "";
            public int framesRendered;
            public double firstFrameMs;                   // render + readback of the warm-up's first frame: the first render at this step
            public Stat renderAndReadbackMs;              // the whole warm-up, its first frame included
            public List<double> rawRenderAndReadbackMs = new List<double>();
            public int framesWithSetPass;                 // warm-up frames whose render counters read SetPass > 0 (read one frame later: they lag)
            public double setPassMin, setPassMax, trianglesMin, trianglesMax, verticesMin, verticesMax;
            public int transitionFramesRead, transitionFramesWithSetPass; // the transition frames before it: no explicit render
            public double transitionSetPassMax, transitionTrianglesMax;
            public double foregroundFraction;             // the warm-up's last frame vs an empty render of the same pose
            public double controlDifferenceFraction;      // two consecutive empty renders vs each other: the metric's noise floor
            public double emptySentinelFraction;          // pixels still the sentinel colour after an empty render (expected 0)
            public double frameSentinelFraction;          // schema /4: sentinel left in the frame the proof reads, after the prefill before it (expected 0)
            public int distinctColorsWarmupFrame, distinctColorsEmptyFrame; // 5 bits per channel
            public int rewarmFrames;
            public bool proofPassed;
            public string proof = "";
        }

        [Serializable]
        private sealed class Report
        {
            public string schema = "brickbench-baseline/4"; // /3 round 22: a rendered, proven warm-up; /4: the stricter proof (class doc)
            public string result = "FAIL";
            public int exitCode = -1;
            public string failureReason = "";
            public string what = "A0 as shipped: the brick demo's own meshes, measured only. No thresholds, no comparisons. Bench v3 " +
                                 "(round 22): the warm-up renders through the sampled frames' own path and is proven to have rendered; " +
                                 "schema /4: the proof also requires a fresh, non-uniform frame and a repeatable control.";
            public int randomSeed = Seed;
            public string graphicsDeviceVendor;
            public int graphicsDeviceVendorID;
            public int graphicsDeviceID;
            public bool graphicsMultiThreaded;
            public string renderPipelineType = "";
            public string renderPipelineSettings = "";
            public int antiAliasing;
            public string warmupMethod = "";
            public int rewarmFrames = RewarmFrames;
            public int pixelTolerance = PixelTolerance;
            public double minForegroundFraction = MinForegroundFraction;
            public int minDistinctColours = MinDistinctColours;
            public double maxControlDifference = MaxControlDifference;
            public string unityVersion;
            public bool isBatchMode;
            public string commandLine;
            public string graphicsDevice;
            public string graphicsDeviceVersion;
            public int graphicsMemorySizeMB;
            public string processor;
            public int processorCount;
            public int systemMemorySizeMB;
            public string screen = "";
            public string renderTarget = "";
            public string quality = "";
            public int vSyncCount;
            public int targetFrameRate;
            public string renderPipeline = "";
            public bool frameTimingFeatureEnabled;
            public string inputPump = "";
            public int transitionFrames = TransitionFrames;
            public int warmupFrames = WarmupFrames;
            public int sampleFrames = SampleFrames;
            public List<StepRecord> steps = new List<StepRecord>();
            public List<string> unavailable = new List<string>();
            public List<string> observations = new List<string>();
            public List<string> errorsLogged = new List<string>();
            public float realtimeSeconds;
        }

        private readonly Report _report = new Report();
        private string _outPath;
        private bool _finished;
        private bool _manualPump;
        private bool _pumpPending;
        private float _deadline;
        private BrickChunkBootstrap _boot;
        private Camera _cam;
        private Mouse _mouse;
        private RenderTexture _target;
        private Texture2D _probe;
        private Texture2D _full;                                  // round 22: whole-frame readbacks for the warm-up proof
        private readonly System.Diagnostics.Stopwatch _watch = new System.Diagnostics.Stopwatch();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // normal launches: nothing happens
            var go = new GameObject(nameof(BrickBaselineBench));
            DontDestroyOnLoad(go);
            var bench = go.AddComponent<BrickBaselineBench>();
            int i = Array.IndexOf(args, OutArg);
            bench._outPath = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            bench._report.commandLine = string.Join(" ", args);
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
            if (type != LogType.Log && _report.errorsLogged.Count < 20) _report.errorsLogged.Add(type + ": " + condition);
        }

        private void Update()
        {
            if (_manualPump && _pumpPending)
            {
                _pumpPending = false;
                InputSystem.Update();
            }
            if (!_finished && Time.realtimeSinceStartup > _deadline) Finish(3, $"timed out after {TimeoutSeconds}s");
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;      // fixed condition: uncapped (batchmode presents nothing anyway)
            Application.targetFrameRate = -1;
            UnityEngine.Random.InitState(Seed);  // round 22: fixed condition (nothing measured draws random numbers; set anyway)
            Conditions();
            while (!_finished)
            {
                _boot = FindAnyObjectByType<BrickChunkBootstrap>();
                if (_boot != null && _boot.Grid != null && _boot.ViewCamera != null) break;
                yield return null;
            }
            if (_finished) yield break;
            if (_boot.EncounterSliceOn) { Finish(2, "launch without --encounter-slice: the baseline is the demo as shipped"); yield break; }
            _cam = _boot.ViewCamera;
            _mouse = InputSystem.AddDevice<Mouse>("BrickBaselineBenchMouse");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0)
            {
                _manualPump = true;
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}";
            // Fixed condition: the view camera renders into one 1280 x 720 RenderTexture (ARGB32, 24-bit depth), batchmode or not.
            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            _target.Create();
            _cam.targetTexture = _target;
            _probe = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            _report.renderTarget = $"the view camera retargeted to a {Width}x{Height} ARGB32 RenderTexture with 24-bit depth, rendered " +
                                   "explicitly (Camera.Render) once per warm-up and sampled frame; the HUD (a screen-space overlay) is not part of it";
            _report.warmupMethod = $"{WarmupFrames} frames per step, each rendered by RenderAndReadback, the sampled frames' own path " +
                                   "(Camera.Render() into the same RenderTexture + 1-pixel ReadPixels), then proven (see each step's warmup record)";
            QueueWheel(0f);
            yield return null;
            yield return null;

            foreach (var name in Targets)
            {
                int k = Enumerable.Range(0, BrickScaleLadder.VisualSteps).First(s => BrickScaleLadder.VisualName(s) == name);
                double before = _boot.LastStepChangeMs;
                int guard = 0;
                while (_boot.VisualStep < k && guard++ < 16 && !_finished)
                {
                    QueueWheel(-1f); // a notch towards you: one step out
                    yield return null;
                    yield return null;
                    QueueWheel(0f);
                    yield return null;
                    yield return null;
                }
                if (_finished) yield break;
                if (_boot.VisualStep != k) { Finish(1, $"the wheel did not reach {name} (at step {_boot.VisualStep})"); yield break; }
                var rec = new StepRecord { step = name, visualStep = k };
                rec.stepChangeTimed = k >= BrickScaleLadder.InteractiveVisualSteps;
                rec.stepChangeMs = rec.stepChangeTimed ? _boot.LastStepChangeMs : 0.0;
                if (rec.stepChangeTimed && _boot.LastStepChangeMs == before)
                    _report.observations.Add($"{name}: the step change's spot timing did not change (an earlier visit may have built it)");
                // Round 22: the render counters run from here, so the transition frames (no explicit render) and the warm-up (rendered)
                // are both read. They lag one frame: a frame's totals are read at the start of the next.
                var warm = new WarmupRecord { method = _report.warmupMethod, rewarmFrames = RewarmFrames };
                rec.warmup = warm;
                var drawn = WarmupCounters.Select(c => ProfilerRecorder.StartNew(c.category, c.name)).ToArray();
                try
                {
                    for (int f = 0; f < TransitionFrames; f++)
                    {
                        yield return null;
                        rec.transitionFrameMs.Add(Math.Round(Time.unscaledDeltaTime * 1000.0, 3));
                        ReadTransition(drawn, warm);
                    }
                    yield return WarmUp(warm, drawn);
                }
                finally
                {
                    foreach (var r in drawn) r.Dispose();
                }
                if (_finished) yield break;
                if (!Proof(warm)) { Finish(4, $"{name}: the warm-up was not proven to have rendered: {warm.proof}"); yield break; }
                for (int f = 0; f < RewarmFrames && !_finished; f++)
                {
                    yield return null;
                    RenderAndReadback(out _); // after the proof's control renders, the samples' own frames again
                }
                yield return Sample(rec);
                if (_finished) yield break;
                Snapshot(rec);
                _report.steps.Add(rec);
                Log(string.Format(CultureInfo.InvariantCulture, "{0}: warm-up first frame {1:0.###} ms ({2}); render+readback p50 {3:0.###} ms, " +
                                  "p95 {4:0.###} ms, max {5:0.###} ms; {6} renderers, {7} triangles",
                                  name, warm.firstFrameMs, warm.proofPassed ? "proven rendered" : "NOT proven", rec.renderAndReadbackMs.p50,
                                  rec.renderAndReadbackMs.p95, rec.renderAndReadbackMs.max, rec.activeMeshRenderers, rec.activeMeshTriangles));
            }
            Unavailable();
            Finish(0, "");
        }

        private static readonly (ProfilerCategory category, string categoryName, string name, string unit)[] Counters =
        {
            (ProfilerCategory.Internal, "Internal", "Main Thread", "ns"),
            (ProfilerCategory.Render, "Render", "Batches Count", "count"),
            (ProfilerCategory.Render, "Render", "Draw Calls Count", "count"),
            (ProfilerCategory.Render, "Render", "SetPass Calls Count", "count"),
            (ProfilerCategory.Render, "Render", "Triangles Count", "count"),
            (ProfilerCategory.Render, "Render", "Vertices Count", "count"),
            (ProfilerCategory.Memory, "Memory", "Total Used Memory", "bytes"),
            (ProfilerCategory.Memory, "Memory", "Total Reserved Memory", "bytes"),
            (ProfilerCategory.Memory, "Memory", "GC Used Memory", "bytes"),
            (ProfilerCategory.Memory, "Memory", "Gfx Used Memory", "bytes"),
            (ProfilerCategory.Memory, "Memory", "System Used Memory", "bytes"),
            // Round 22: more candidates; each is reported with its availability flag, never filled in.
            (ProfilerCategory.Internal, "Internal", "Render Thread", "ns"),
            (ProfilerCategory.Internal, "Internal", "CPU Main Thread Frame Time", "ns"),
            (ProfilerCategory.Internal, "Internal", "CPU Render Thread Frame Time", "ns"),
            (ProfilerCategory.Internal, "Internal", "GPU Frame Time", "ns"),
        };

        /// Round 22: the render counters read during the transition frames and the warm-up (they are valid in this release player).
        private static readonly (ProfilerCategory category, string name)[] WarmupCounters =
        {
            (ProfilerCategory.Render, "SetPass Calls Count"),
            (ProfilerCategory.Render, "Triangles Count"),
            (ProfilerCategory.Render, "Vertices Count"),
        };

        private IEnumerator Sample(StepRecord rec)
        {
            var recorders = Counters.Select(c => ProfilerRecorder.StartNew(c.category, c.name)).ToArray();
            var values = Counters.Select(_ => new List<double>()).ToArray();
            var frame = new List<double>();
            var renderCall = new List<double>();
            var renderSync = new List<double>();
            var cpu = new List<double>();
            var gpu = new List<double>();
            var timings = new FrameTiming[1];
            try
            {
                for (int f = 0; f < SampleFrames && !_finished; f++)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    frame.Add(Time.unscaledDeltaTime * 1000.0);
                    double sync = RenderAndReadback(out double call); // round 22: the one path, shared with the warm-up
                    renderCall.Add(call);
                    renderSync.Add(sync);
                    for (int i = 0; i < recorders.Length; i++)
                        if (recorders[i].Valid) values[i].Add(recorders[i].LastValue);
                    if (FrameTimingManager.GetLatestTimings(1, timings) > 0)
                    {
                        if (timings[0].cpuFrameTime > 0) cpu.Add(timings[0].cpuFrameTime);
                        if (timings[0].gpuFrameTime > 0) gpu.Add(timings[0].gpuFrameTime);
                    }
                }
                rec.rawFrameMs = frame.Select(v => Math.Round(v, 4)).ToList();            // round 22: raw samples, for pooling runs
                rec.rawRenderCallMs = renderCall.Select(v => Math.Round(v, 4)).ToList();
                rec.rawRenderAndReadbackMs = renderSync.Select(v => Math.Round(v, 4)).ToList();
                rec.frameTime = Describe("frame-to-frame time (Time.unscaledDeltaTime; includes the explicit render below)", "ms", frame, true, "");
                rec.renderCallMs = Describe("Camera.Render() call into the RenderTexture (main-thread wall time: culling, submission and any wait inside the driver)",
                                            "ms", renderCall, true, "");
                rec.renderAndReadbackMs = Describe("Camera.Render() + 1-pixel ReadPixels (waits for the GPU: CPU+GPU proxy incl. the readback stall)",
                                                   "ms", renderSync, true, "");
                rec.frameTimingCpu = Describe("FrameTimingManager cpuFrameTime", "ms", cpu, cpu.Count > 0,
                    cpu.Count > 0 ? "" : "no timings returned (Frame Timing Stats is off in this build's Player Settings)");
                rec.frameTimingGpu = Describe("FrameTimingManager gpuFrameTime", "ms", gpu, gpu.Count > 0,
                    gpu.Count > 0 ? "" : "no GPU timings returned (Frame Timing Stats is off in this build's Player Settings)");
                for (int i = 0; i < recorders.Length; i++)
                {
                    var (_, categoryName, name, unit) = Counters[i];
                    bool valid = recorders[i].Valid;
                    bool nonZero = values[i].Any(v => v != 0);
                    var series = unit == "ns" ? values[i].Select(v => v / 1e6).ToList() : values[i];
                    rec.counters.Add(Describe($"{categoryName} / {name}", unit == "ns" ? "ms" : unit, series, valid && nonZero,
                        !valid ? "not a valid recorder in this player" : !nonZero ? "valid, but read only zeros in this player: reported unavailable" : ""));
                }
            }
            finally
            {
                foreach (var r in recorders) r.Dispose();
            }
        }

        /// Round 22: the ONE render path, used by the warm-up and the sampled frames alike: Camera.Render() into the fixed
        /// RenderTexture, then a 1-pixel ReadPixels that waits for the GPU. Returns the render + readback time; call is the
        /// Camera.Render() call alone (round 19's timing, unchanged).
        private double RenderAndReadback(out double call)
        {
            _watch.Restart();
            _cam.Render();
            call = _watch.Elapsed.TotalMilliseconds;
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = previous;
            return _watch.Elapsed.TotalMilliseconds;
        }

        /// Round 22: a transition frame (no explicit render): what the render counters say was drawn in the frame before.
        private static void ReadTransition(ProfilerRecorder[] drawn, WarmupRecord warm)
        {
            warm.transitionFramesRead++;
            double setPass = drawn[0].Valid ? drawn[0].LastValue : 0, triangles = drawn[1].Valid ? drawn[1].LastValue : 0;
            if (setPass > 0) warm.transitionFramesWithSetPass++;
            warm.transitionSetPassMax = Math.Max(warm.transitionSetPassMax, setPass);
            warm.transitionTrianglesMax = Math.Max(warm.transitionTrianglesMax, triangles);
        }

        /// Round 22: the warm-up, rendered. WarmupFrames frames, each through RenderAndReadback, the sampled frames' own path. The
        /// counters for a frame's render are read at the start of the next frame, and once more after the last.
        private IEnumerator WarmUp(WarmupRecord warm, ProfilerRecorder[] drawn)
        {
            var setPass = new List<double>();
            var triangles = new List<double>();
            var vertices = new List<double>();
            for (int f = 0; f < WarmupFrames && !_finished; f++)
            {
                yield return null;
                if (f > 0) ReadDrawn(drawn, setPass, triangles, vertices); // the previous warm-up frame's render
                if (f == WarmupFrames - 1) FillTarget(Sentinel);           // schema /4: a known prefill under the frame the proof reads
                warm.rawRenderAndReadbackMs.Add(Math.Round(RenderAndReadback(out _), 4));
                warm.framesRendered++;
            }
            if (_finished) yield break;
            yield return null;
            ReadDrawn(drawn, setPass, triangles, vertices);                  // the last warm-up frame's render
            warm.firstFrameMs = warm.rawRenderAndReadbackMs.Count > 0 ? warm.rawRenderAndReadbackMs[0] : 0.0;
            warm.renderAndReadbackMs = Describe("warm-up: Camera.Render() + 1-pixel ReadPixels, the sampled frames' own path (first frame included)",
                                                "ms", warm.rawRenderAndReadbackMs, true, "");
            warm.framesWithSetPass = setPass.Count(v => v > 0);
            if (setPass.Count > 0) { warm.setPassMin = setPass.Min(); warm.setPassMax = setPass.Max(); }
            if (triangles.Count > 0) { warm.trianglesMin = triangles.Min(); warm.trianglesMax = triangles.Max(); }
            if (vertices.Count > 0) { warm.verticesMin = vertices.Min(); warm.verticesMax = vertices.Max(); }
        }

        private static void ReadDrawn(ProfilerRecorder[] drawn, List<double> setPass, List<double> triangles, List<double> vertices)
        {
            setPass.Add(drawn[0].Valid ? drawn[0].LastValue : 0);
            triangles.Add(drawn[1].Valid ? drawn[1].LastValue : 0);
            vertices.Add(drawn[2].Valid ? drawn[2].LastValue : 0);
        }

        /// Round 22: proves the warm-up rendered, from the frame it left in the target (the class comment says how).
        private bool Proof(WarmupRecord warm)
        {
            var last = ReadAll();                 // the target still holds the warm-up's last frame, drawn over the prefill
            warm.frameSentinelFraction = Math.Round(SentinelFraction(last), 6); // schema /4: none left = drawn after the prefill
            int mask = _cam.cullingMask;
            try
            {
                _cam.cullingMask = 0;             // an empty render: the background only, same pose, same target
                FillTarget(Sentinel);
                _cam.Render();
                var empty = ReadAll();
                _cam.Render();
                var emptyAgain = ReadAll();
                warm.foregroundFraction = Math.Round(DifferentFraction(last, empty), 6);
                warm.controlDifferenceFraction = Math.Round(DifferentFraction(empty, emptyAgain), 6);
                warm.emptySentinelFraction = Math.Round(SentinelFraction(empty), 6);
                warm.distinctColorsWarmupFrame = DistinctColors(last);
                warm.distinctColorsEmptyFrame = DistinctColors(empty);
            }
            finally
            {
                _cam.cullingMask = mask;
            }
            bool counted = warm.framesRendered == WarmupFrames && warm.framesWithSetPass == warm.framesRendered &&
                           warm.setPassMin > 0 && warm.trianglesMin > 0;
            // Schema /4: the frame must also be fresh (no prefill left), not blank (enough colour buckets) and compared against a
            // repeatable control. v3 used only the first and last terms below, so a uniform or stale frame could have passed.
            bool drawn = warm.foregroundFraction >= MinForegroundFraction && warm.frameSentinelFraction <= 0.01 &&
                         warm.distinctColorsWarmupFrame >= MinDistinctColours &&
                         warm.controlDifferenceFraction <= MaxControlDifference && warm.emptySentinelFraction <= 0.01;
            warm.proofPassed = counted && drawn;
            warm.proof = string.Format(CultureInfo.InvariantCulture,
                "{0} of {1} warm-up frames rendered with SetPass > 0 (SetPass min {2}, triangles min {3}); the last warm-up frame, drawn " +
                "over a sentinel prefill (left: {4:0.####%}), has {5} colour buckets (at least {6}) and differs from an empty render of " +
                "the same pose in {7:0.####%} of pixels (empty vs empty: {8:0.####%}, at most {9:0.####%}; sentinel left after the empty " +
                "render: {10:0.####%}; its colour buckets: {11}): {12}",
                warm.framesWithSetPass, warm.framesRendered, warm.setPassMin, warm.trianglesMin, warm.frameSentinelFraction,
                warm.distinctColorsWarmupFrame, MinDistinctColours, warm.foregroundFraction, warm.controlDifferenceFraction,
                MaxControlDifference, warm.emptySentinelFraction, warm.distinctColorsEmptyFrame,
                warm.proofPassed ? "PROVEN" : "NOT PROVEN");
            return warm.proofPassed;
        }

        private void FillTarget(Color32 colour)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            GL.Clear(true, true, colour);
            RenderTexture.active = previous;
        }

        private Color32[] ReadAll()
        {
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            RenderTexture.active = previous;
            return _full.GetPixels32();
        }

        private static double DifferentFraction(Color32[] a, Color32[] b)
        {
            int n = Math.Min(a.Length, b.Length), different = 0;
            for (int i = 0; i < n; i++)
                if (Math.Abs(a[i].r - b[i].r) > PixelTolerance || Math.Abs(a[i].g - b[i].g) > PixelTolerance ||
                    Math.Abs(a[i].b - b[i].b) > PixelTolerance) different++;
            return n == 0 ? 0.0 : (double)different / n;
        }

        private static double SentinelFraction(Color32[] a)
        {
            int left = 0;
            foreach (var c in a) if (c.r == Sentinel.r && c.g == Sentinel.g && c.b == Sentinel.b) left++;
            return a.Length == 0 ? 0.0 : (double)left / a.Length;
        }

        private static int DistinctColors(Color32[] a)
        {
            var buckets = new HashSet<int>();
            foreach (var c in a) buckets.Add(((c.r >> 3) << 10) | ((c.g >> 3) << 5) | (c.b >> 3));
            return buckets.Count;
        }

        private CameraPose Pose() => new CameraPose
        {
            position = _cam.transform.position,
            eulerAngles = _cam.transform.eulerAngles,
            rotation = _cam.transform.rotation,
            fieldOfView = _cam.fieldOfView,
            nearClipPlane = _cam.nearClipPlane,
            farClipPlane = _cam.farClipPlane,
            aspect = _cam.aspect,
            orthographic = _cam.orthographic,
            pixelWidth = _cam.pixelWidth,
            pixelHeight = _cam.pixelHeight,
            cullingMask = _cam.cullingMask,
            clearFlags = _cam.clearFlags.ToString(),
        };

        private static Stat Describe(string name, string unit, List<double> values, bool available, string note)
        {
            var s = new Stat { name = name, unit = unit, available = available && values.Count > 0, note = note, samples = values.Count };
            if (!s.available) return s;
            var sorted = values.OrderBy(v => v).ToArray();
            double Pct(double p) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
            s.min = Math.Round(sorted[0], 4);
            s.p50 = Math.Round(Pct(0.50), 4);
            s.p95 = Math.Round(Pct(0.95), 4);
            s.p99 = Math.Round(Pct(0.99), 4);
            s.max = Math.Round(sorted[sorted.Length - 1], 4);
            s.mean = Math.Round(sorted.Average(), 4);
            return s;
        }

        private void Snapshot(StepRecord rec)
        {
            rec.unityTotalAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
            rec.unityTotalReservedBytes = Profiler.GetTotalReservedMemoryLong();
            rec.monoUsedBytes = Profiler.GetMonoUsedSizeLong();
            rec.gcTotalMemoryBytes = GC.GetTotalMemory(false);
            using (var p = System.Diagnostics.Process.GetCurrentProcess())
            {
                rec.processWorkingSetBytes = p.WorkingSet64;
                rec.processPrivateBytes = p.PrivateMemorySize64;
            }
            int renderers = 0, inFrustum = 0;
            long triangles = 0, vertices = 0;
            var planes = GeometryUtility.CalculateFrustumPlanes(_cam); // round 22: which of them the camera's frustum meets
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var mr = mf.GetComponent<MeshRenderer>();
                var mesh = mf.sharedMesh;
                if (mr == null || !mr.enabled || mesh == null) continue;
                renderers++;
                if (GeometryUtility.TestPlanesAABB(planes, mr.bounds)) inFrustum++;
                vertices += mesh.vertexCount;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    if (mesh.GetTopology(sub) == MeshTopology.Triangles) triangles += (long)mesh.GetIndexCount(sub) / 3;
            }
            rec.activeMeshRenderers = renderers;
            rec.activeMeshTriangles = triangles;
            rec.activeMeshVertices = vertices;
            rec.frustumMeshRenderers = inFrustum;
            rec.camera = $"pos {_cam.transform.position}, far {_cam.farClipPlane}, target {(_cam.targetTexture != null ? "RenderTexture" : "back buffer")}";
            rec.pose = Pose();
        }

        private void Conditions()
        {
            _report.unityVersion = Application.unityVersion;
            _report.isBatchMode = Application.isBatchMode;
            _report.graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName;
            _report.graphicsDeviceVersion = SystemInfo.graphicsDeviceVersion;
            _report.graphicsMemorySizeMB = SystemInfo.graphicsMemorySize;
            _report.processor = SystemInfo.processorType;
            _report.processorCount = SystemInfo.processorCount;
            _report.systemMemorySizeMB = SystemInfo.systemMemorySize;
            _report.quality = QualitySettings.names[QualitySettings.GetQualityLevel()];
            _report.vSyncCount = QualitySettings.vSyncCount;
            _report.targetFrameRate = Application.targetFrameRate;
            _report.renderPipeline = GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "built-in";
            _report.frameTimingFeatureEnabled = FrameTimingManager.IsFeatureEnabled();
            // Round 22: enough to show a later run used the same device, pipeline and settings.
            _report.graphicsDeviceVendor = SystemInfo.graphicsDeviceVendor;
            _report.graphicsDeviceVendorID = SystemInfo.graphicsDeviceVendorID;
            _report.graphicsDeviceID = SystemInfo.graphicsDeviceID;
            _report.graphicsMultiThreaded = SystemInfo.graphicsMultiThreaded;
            _report.antiAliasing = QualitySettings.antiAliasing;
            var pipeline = GraphicsSettings.currentRenderPipeline;
            _report.renderPipelineType = pipeline != null ? pipeline.GetType().FullName : "built-in";
            if (pipeline != null)
                _report.renderPipelineSettings = string.Join("; ", new[] { "msaaSampleCount", "renderScale", "supportsHDR", "shadowDistance",
                        "shadowCascadeCount", "supportsMainLightShadows", "useSRPBatcher", "supportsDynamicBatching" }
                    .Select(n => { var p = pipeline.GetType().GetProperty(n); return p != null ? n + " " + Convert.ToString(p.GetValue(pipeline), CultureInfo.InvariantCulture) : null; })
                    .Where(s => s != null));
        }

        private void Unavailable()
        {
            var u = _report.unavailable;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                u.Add("everything drawn: launched with -nographics (no graphics device); run without it for a device");
            if (!_report.steps.Any(s => s.frameTimingGpu.available))
                u.Add("GPU time per frame: FrameTimingManager returned no GPU timings (Frame Timing Stats is off in Player Settings; " +
                      "turning it on is a project-settings change not made in this measurement-only round: Player Settings > Other " +
                      "Settings > Frame Timing Stats, PlayerSettings.enableFrameTimingStats, the owner's decision)");
            bool CounterAvailable(string suffix) => _report.steps.Any(s => s.counters.Any(c => c.name.EndsWith(suffix, StringComparison.Ordinal) && c.available));
            if (!CounterAvailable("Draw Calls Count") || !CounterAvailable("Batches Count"))
                u.Add("draw calls and batches: 'Draw Calls Count' and 'Batches Count' are not valid recorders in this release player. The " +
                      "Editor's Profiler or a Development build (BuildOptions.Development) exposes them; a development build would change " +
                      "the player being measured, so none was made. SetPass calls, triangles and vertices are the render counters this " +
                      "player gives; 'frustumMeshRenderers' is a CPU-side count of renderers in view, not a draw-call count");
            u.Add("the GPU driver version: Unity does not report it for this device type; the round-22 harness records it from the " +
                  "system (Win32_VideoController) beside each run");
            u.Add("VRAM in use: no player API reports this process's video memory use; graphicsMemorySizeMB is the adapter's reported " +
                  "size, not use; 'Gfx Used Memory' (if available above) is only Unity's own tracked graphics allocations");
            u.Add("a presented frame rate: a batchmode player has no window and no present or vsync; the frame times are offscreen, " +
                  "on this machine, while other programs run; they are not a player-experience FPS");
            u.Add("GPU time on its own: the render + readback figure includes CPU submission and the readback's stall; it bounds the GPU's " +
                  "share from above, it does not isolate it");
            u.Add("GPU Resident Drawer: not applicable to A0 as shipped (every terrain draw uses a MaterialPropertyBlock, which makes it " +
                  "ineligible), so nothing here measures it");
            u.Add("a 10^9-cube world: not measured or claimed; the demo's world is what it draws at these four steps");
            if (_report.steps.All(s => s.processWorkingSetBytes == 0 && s.processPrivateBytes == 0))
                u.Add("process working set and private bytes (System.Diagnostics.Process): read 0 in this player; the 'System Used Memory' " +
                      "counter above is the process memory figure this route gives");
            if (_report.steps.All(s => s.unityTotalAllocatedBytes == 0))
                u.Add("Unity's own allocated/reserved memory (Profiler.GetTotalAllocatedMemoryLong): read 0 in this player");
        }

        private void QueueWheel(float scrollY)
        {
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = Parked, scroll = new Vector2(0f, scrollY) });
            if (_manualPump) _pumpPending = true;
        }

        private void Finish(int exitCode, string reason)
        {
            if (_finished) return;
            _finished = true;
            _report.exitCode = exitCode;
            _report.result = exitCode == 0 ? "DONE" : "FAIL";
            _report.failureReason = reason;
            _report.realtimeSeconds = Time.realtimeSinceStartup;
            string json = JsonUtility.ToJson(_report, true);
            try
            {
                if (!string.IsNullOrEmpty(_outPath))
                {
                    var dir = Path.GetDirectoryName(_outPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_outPath, json);
                }
            }
            catch (Exception e) { Debug.LogError(LogPrefix + "could not write the report: " + e.Message); }
            Log($"{_report.result} exit {exitCode} {reason}");
            if (_target != null && _cam != null) { _cam.targetTexture = null; _target.Release(); }
            Application.Quit(exitCode);
        }

        private static void Log(string message) => Debug.Log(LogPrefix + message);
    }
}
