using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Profiling;

namespace Magi.LedgeRPG
{
    /// Round 24, Stage 1 (and Stage 2's identity half, Stage 3's peaks) of the round-23 plan, IN THE BUILT PLAYER. Inert unless launched
    /// with --planet-selftest (and the planet itself with --planet). Everything is driven through PRODUCTION INPUT: a virtual Input
    /// System mouse whose queued events the demo reads exactly as a real one (BrickChunkBootstrap.Update: the wheel, the pointer, the
    /// left button); no handler is called directly. The view camera renders explicitly into a 1280 x 720 RenderTexture (a batchmode
    /// player renders nothing by itself), so each sampled frame is a real render, and captures are read back from it.
    /// The route: a real overview click (x16) gives the unit a multi-turn order; zoom in to x1 (BEFORE: the state, the jitter
    /// reference, a ground capture); the wheel out one notch at a time, through x128 and every planet step to orbit, each step settled
    /// (the glide done, no tile waiting); captures at x128, mid-way and in orbit (the globe measured: round, no holes); back in the
    /// same way to x1 (AFTER: the same state, the jitter, a return capture). Then the 65-probe pick replay at x1 (the production pick
    /// against the float64 reference and the Stage 0 rebase math) and a fast dive (a notch a frame out and back: the peaks).
    /// Also (Stage 2's crack half): after every notch one extra render with a magenta background, checked against the sphere's
    /// analytic disc, and once a control render with tiles hidden that must show holes; a no-trip control pair of x1 frames; peaks
    /// for the start-up and a hold in orbit. With --planet-selftest-dive-first the run is the route and then the fast dive at once
    /// (a cold cache: nothing loaded by a careful pass first).
    /// Writes JSON to the path after --planet-selftest-out and PNGs to the folder after --planet-selftest-capture; exit 0 when every
    /// check passed, 1 when one failed, 2-4 when the run could not be made.
    [DefaultExecutionOrder(-10000)]
    public sealed class BrickPlanetSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--planet-selftest";
        public const string OutArg = "--planet-selftest-out";
        public const string CaptureArg = "--planet-selftest-capture";
        /// Stage 3's cold rapid descent: with this flag the run is the route, then the fast dive straight away (no tile loaded by a careful
        /// pass first), then nothing else: a separate process, so its peaks are a cold cache's.
        public const string DiveFirstArg = "--planet-selftest-dive-first";
        /// Stage 3's sustained orbit: with this flag the run is the route, then out to planet step 16 and a middle-drag (production
        /// input) turning the view all the way round over 720 frames, then R and back to x1: its own process.
        public const string OrbitModeArg = "--planet-selftest-orbit";
        private const int OrbitPlanetStep = 16, OrbitFrames = 720;
        private const float OrbitDragPxPerFrame = 2f; // with BrickOrbit.DragDegPerPixel 0.25: half a degree a frame, 360 in 720 frames

        private const string LogPrefix = "[BrickPlanetSelfTest] ";
        private const float TimeoutSeconds = 1500f;
        private const int Width = 1280, Height = 720;
        private const int SettleMaxFrames = 900;
        private const double EdgeThreshold = 0.001;        // m: a replayed pick may differ only this close to a pick boundary
        private const double MarkerJitterLimit = 0.001;    // m (illustrative, plan section 5 Stage 1)
        private const double CornerJitterLimitPx = 0.5;    // px (illustrative, plan section 5 Stage 1)
        private static readonly Vector2 Parked = new Vector2(-40f, -40f);

        [Serializable] private sealed class Check { public string name; public bool pass; public string detail = ""; }

        [Serializable]
        private sealed class CaptureRecord
        {
            public string name, file;
            public int visualStep, planetStep;
            public double zoom, altitudeM;
            public int distinctColours;
            public double meanLuma, lumaStdDev;
            public bool spaceBackground;
            public double nonBackgroundFraction;
            // the globe (space background only):
            public double globeCentreX, globeCentreY, globeRadiusPx, globeFill, globeSpill;
            public int globeHolePixels;
            // the state the frame was drawn in (to explain any difference between two frames of one pose):
            public int frameCount;
            public float realtime, nearClip, farClip;
            public string clearFlags = "", drawnSetFingerprint = "";
            public int planetDrawn, planetPending, planetFallbacks, planetMinLevel, planetMaxLevel, planetResident;
            public Vector3 cameraPosition;
            public Quaternion cameraRotation;
        }

        /// Round 24, Stage 2's crack check in the player: one render with a magenta background, against the sphere's analytic disc.
        [Serializable]
        private sealed class CrackRow
        {
            public string pass = "";
            public int visualStep, planetStep;
            public double altitudeM;
            public bool fullFrame;                 // every pixel's ray meets the inner sphere: the planet must fill the frame
            public int mustBePlanetPixels, sentinelPixels, holePixels, outsideNonSentinelPixels;
            public int facesInView, drawn, minLevel, maxLevel;
            public double centreScreenErrorPx;     // this check's projection of the planet's centre vs Unity's WorldToScreenPoint
            public string hiddenTiles = "";        // the control only
        }

        /// Round 24 review (Codex 1): the DRAWN zoom exponent frame by frame over one leg of a zoom (beyond x128 the glide's exponent,
        /// at or below it the board's visual step). The glide moves at most PlanetZoomRate x the frame's own dt
        /// (BrickChunkBootstrap.AdvancePlanetZoom), a board notch exactly one step; a frame that moved more is a jump (a teleport).
        [Serializable]
        private sealed class ZoomLeg
        {
            public string leg = "";
            public int frames, movingFrames, violations;
            public double startZoom, endZoom, seconds;
            public double maxGlideStep, maxGlideStepRatio, maxBoardStep, maxStep;
            public string firstViolation = "";
            public string bandsDrawn = "";
            [NonSerialized] public ulong bandMask;
            [NonSerialized] public float startTime;

            public void Mark(double z)
            {
                int band = Math.Max(0, Math.Min(63, (int)Math.Floor(z + 1e-9)));
                bandMask |= 1UL << band;
            }
        }

        /// Two frames of one pose compared pixel by pixel.
        [Serializable]
        private sealed class FramePair
        {
            public string what = "", a = "", b = "";
            public int framesApart;
            public double secondsApart;
            public int differingPixels, over8Pixels, maxChannelDifference;
            public bool sameDrawnSet, sameCameraPose, sameClipPlanes;
        }

        [Serializable]
        private sealed class StepRow
        {
            public string pass;
            public int askedVisualStep, askedPlanetStep;
            public double zoom, altitudeM;
            public bool reached;
            public int framesToSettle, nonIntegerZoomFrames;
            public int drawn, minLevel, maxLevel, selected, visited, pending, resident;
            public double peakFrameMs, peakRenderMs, peakTickMs, peakSelectionMs, peakBuildMs;
            public int peakPending, peakBuiltPerFrame;
            public double cleanPeakFrameMs; // as Peaks.cleanFrameMs: frames with the self-test's own heavy work left out
        }

        [Serializable]
        private sealed class State
        {
            public bool unitSelected;
            public string unitCell = "";
            public List<string> orderPath = new List<string>();
            public bool hasOrder;
            public int turn, remainingTenths, allowanceTenths, turnTier, nextTurnTier, visualStep, ordersIssued, ordersArrived, ordersCancelled;
            public List<string> bridgeColumnCells = new List<string>();
            public string deckHover = "";
            public string forecast = "";
        }

        [Serializable]
        private sealed class Jitter
        {
            public Vector3 cameraPositionBefore, cameraPositionAfter;
            public double cameraPositionDelta, cameraRotationDeltaDeg;
            public Vector3 markerCameraRelativeBefore, markerCameraRelativeAfter;
            public double markerCameraRelativeDelta;
            public List<Vector2> cornersBefore = new List<Vector2>(), cornersAfter = new List<Vector2>();
            public double cornersMaxDeltaPx;
        }

        [Serializable]
        private sealed class Peaks
        {
            public string pass;
            public int frames;
            public double frameMs, renderMs, tickMs, selectionMs, buildMs;
            public int pending, builtPerFrame, drawn, visited, resident, fallbacks, framesDrawingAFallback;
            public int framesToSettleAtTop, framesToSettleAtBottom;
            public double secondsToSettleAtTop, secondsToSettleAtBottom, phaseSeconds;
            public long gcBytes, unityAllocatedBytes, unityReservedBytes, workingSetBytes, osPeakWorkingSetBytes, osPrivateBytes;
            // Frame time per frame (recorded at the end of each frame; a frame's length is known at the next): frameMs above is the
            // raw peak, including frames where this self-test did its own heavy work (a capture's PNG, a crack check's pixel loop);
            // cleanFrameMs excludes those frames, and worstFrames are the longest clean frames with what each frame did.
            public double cleanFrameMs;
            public int notedFrames, framesWithSelfTestWork;
            public long tilesBuilt, tilesEvicted;      // over the phase (the dives and the orbit)
            public double turnedDeg;                   // the orbit: the view's heading turned, summed frame by frame
            public int framesTurning;
            public List<FrameNote> worstFrames = new List<FrameNote>();
        }

        [Serializable]
        private sealed class FrameNote
        {
            public int frame;
            public double frameMs, renderMs, tickMs, selectionMs, buildMs;
            public int builtThisFrame, pending, drawn, visualStep, planetStep;
            public double zoom;
            public bool selfTestWork;
        }

        [Serializable]
        private sealed class PickRow
        {
            public string what;
            public int probes, same, different, differentBeyond1mm;
            public double maxBoundaryDistanceOfDifferenceM;
        }

        [Serializable]
        private sealed class Report
        {
            public string schema = "planet-selftest/1";
            public string result = "FAIL";
            public int exitCode = -1;
            public string failureReason = "";
            public string what = "Round 24 Stage 1 orbit-and-return through production input (a virtual Input System mouse), offscreen " +
                                 "renders into a 1280x720 RenderTexture; Stage 2 identity half (the pick replay) and Stage 3 peaks. " +
                                 "Numbers marked illustrative are the plan's placeholders, not targets.";
            public string unityVersion, graphicsDeviceType, graphicsDeviceVersion, graphicsDeviceName, commandLine, screen, inputPump;
            public bool usesReversedZBuffer, isBatchMode, graphicsMultiThreaded;
            public string planet = "";
            public List<Check> checks = new List<Check>();
            public List<CaptureRecord> captures = new List<CaptureRecord>();
            public List<StepRow> steps = new List<StepRow>();
            public List<double> firstGlideZooms = new List<double>();
            public State before, after;
            public Jitter jitter = new Jitter();
            public List<PickRow> pickReplay = new List<PickRow>();
            public List<Peaks> peaks = new List<Peaks>();
            public double x128ReturnPixelDifferenceFraction = -1;
            public List<CrackRow> cracks = new List<CrackRow>();
            public CrackRow crackControl;
            public List<FramePair> framePairs = new List<FramePair>();
            public List<ZoomLeg> zoomLegs = new List<ZoomLeg>();
            public List<string> observations = new List<string>();
            public List<string> errorsLogged = new List<string>();
            public float realtimeSeconds;
        }

        private readonly Report _report = new Report();
        private string _outPath, _captureDir;
        private bool _finished, _manualPump, _pumpPending, _diveFirst, _orbitMode;
        private Keyboard _keyboard;
        private float _deadline;
        private BrickChunkBootstrap _boot;
        private BrickPlanetView _planet;
        private Camera _cam;
        private Mouse _mouse;
        private RenderTexture _target;
        private Texture2D _probe, _full;
        private readonly System.Diagnostics.Stopwatch _watch = new System.Diagnostics.Stopwatch();
        private Peaks _peak;
        /// Phase peaks sampled once a frame in LateUpdate (after the bootstrap's Update and the planet's Tick): start-up and the hold.
        private Peaks _phasePeak;
        private double _lastRenderMs;
        /// Frame notes: the phase being noted, the note of this frame (closed next frame, when its length is known), the step row
        /// it belongs to, the frame in which this self-test last did heavy work, and the render time summed over this frame.
        private Peaks _recording;
        private StepRow _recordingRow;
        private FrameNote _openNote;
        private Peaks _openNotePeaks;
        private StepRow _openNoteRow;
        private int _workFrame = -1, _renderAccFrame = -1;
        private double _renderAcc;
        private const int WorstFramesKept = 5;
        private ZoomLeg _zoomLeg;
        private double _lastDrawnZoom = double.NaN;
        private readonly Dictionary<string, (Color32[] px, CaptureRecord rec)> _kept = new Dictionary<string, (Color32[] px, CaptureRecord rec)>();
        private static readonly string[] KeptCaptures =
            { "1-ground-x1", "1b-ground-x1-again", "8-return-x1", "2-x128-out", "7-x128-in", "3-planet-step14-out", "6-planet-step14-in" };
        private static readonly Color SentinelColour = new Color(1f, 0f, 1f, 1f);
        /// A ray that meets this sphere must meet the terrain: the planet's own terrain never dips below sea level (radius R) and the
        /// patch's sunk flat world only tens of metres below it.
        private const double InnerSphereMarginM = 200.0;
        private const double MaskInsetPx = 3.0;
        private const int ControlPlanetStep = 15;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return;
            var go = new GameObject(nameof(BrickPlanetSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<BrickPlanetSelfTest>();
            t._outPath = Arg(args, OutArg);
            t._captureDir = Arg(args, CaptureArg);
            t._diveFirst = Array.IndexOf(args, DiveFirstArg) >= 0;
            t._orbitMode = Array.IndexOf(args, OrbitModeArg) >= 0;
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

        private void LateUpdate()
        {
            if (_planet == null) return;
            double drawn = DrawnZoom();
            if (_zoomLeg != null && !double.IsNaN(_lastDrawnZoom)) NoteZoomStep(_zoomLeg, _lastDrawnZoom, drawn, Time.unscaledDeltaTime, Time.frameCount);
            _lastDrawnZoom = drawn;
            if (_phasePeak != null) PeakInto(_phasePeak, Time.unscaledDeltaTime * 1000.0, _lastRenderMs);
            // Last frame's length is known now (this frame's delta): close its note.
            if (_openNote != null)
            {
                _openNote.frameMs = Time.unscaledDeltaTime * 1000.0;
                CloseNote(_openNotePeaks, _openNoteRow, _openNote);
                _openNote = null;
            }
            var recording = _phasePeak ?? _recording;
            if (recording == null) return;
            _openNote = new FrameNote
            {
                frame = Time.frameCount,
                renderMs = _renderAccFrame == Time.frameCount ? _renderAcc : 0,
                tickMs = _planet.TickMs, selectionMs = _planet.SelectionMs, buildMs = _planet.BuildMs,
                builtThisFrame = _planet.BuiltThisFrame, pending = _planet.Pending, drawn = _planet.Drawn,
                visualStep = _boot.VisualStep, planetStep = _boot.PlanetStep, zoom = _boot.BeyondBoard ? _boot.PlanetZoom : _boot.VisualStep,
                selfTestWork = _workFrame == Time.frameCount,
            };
            _openNotePeaks = recording;
            _openNoteRow = _recordingRow;
        }

        /// The zoom exponent the camera is drawn at: the glide's beyond x128, the board's visual step at or below it.
        private double DrawnZoom() => _boot.BeyondBoard ? _boot.PlanetZoom : _boot.VisualStep;

        /// One frame of a zoom leg. The bound follows from the code: AdvancePlanetZoom moves the exponent by at most
        /// PlanetZoomRate x max(dt, 1 ms) a frame, and a board notch is exactly one visual step, so a frame may move the drawn zoom by
        /// at most (the glide's step, if the frame is beyond x128 at either end) + (1, if it ends at or below x128).
        private static void NoteZoomStep(ZoomLeg leg, double from, double to, float dt, int frame)
        {
            const double top = BrickScaleLadder.TopVisualStep;
            double glideBound = BrickChunkBootstrap.PlanetZoomRate * Math.Max(dt, 1e-3);
            bool glide = from > top || to > top;
            double allowed = (glide ? glideBound : 0) + (to <= top ? 1.0 : 0);
            double step = Math.Abs(to - from);
            leg.frames++;
            leg.endZoom = to;
            leg.Mark(to);
            if (step == 0) return;
            leg.movingFrames++;
            leg.maxStep = Math.Max(leg.maxStep, step);
            if (from > top && to > top)
            {
                leg.maxGlideStep = Math.Max(leg.maxGlideStep, step);
                leg.maxGlideStepRatio = Math.Max(leg.maxGlideStepRatio, step / glideBound);
            }
            else if (from <= top && to <= top) leg.maxBoardStep = Math.Max(leg.maxBoardStep, step);
            if (step > allowed + 1e-9)
            {
                leg.violations++;
                if (leg.firstViolation.Length == 0)
                    leg.firstViolation = Inv($"frame {frame}: drawn zoom {from:0.####} -> {to:0.####} in one frame (dt {dt * 1000:0.#} ms; allowed {allowed:0.####})");
            }
        }

        private ZoomLeg StartZoomLeg(string name)
        {
            var leg = new ZoomLeg { leg = name, startZoom = DrawnZoom(), endZoom = DrawnZoom(), startTime = Time.realtimeSinceStartup };
            leg.Mark(leg.startZoom);
            _report.zoomLegs.Add(leg);
            _zoomLeg = leg;
            return leg;
        }

        /// Closes a leg and adds its check: no frame moved the drawn zoom more than its bound. Bands drawn are recorded (not judged:
        /// a long frame mid-glide can legitimately step over a whole band, the glide being timed).
        private void EndZoomLeg(ZoomLeg leg)
        {
            // This frame's LateUpdate has not run yet: note its step now, so a leg ends at the zoom it really reached.
            double now = DrawnZoom();
            if (_zoomLeg == leg && !double.IsNaN(_lastDrawnZoom) && now != _lastDrawnZoom)
            {
                NoteZoomStep(leg, _lastDrawnZoom, now, Time.unscaledDeltaTime, Time.frameCount);
                _lastDrawnZoom = now;
            }
            if (_zoomLeg == leg) _zoomLeg = null;
            leg.seconds = Time.realtimeSinceStartup - leg.startTime;
            var bands = Enumerable.Range(0, 24).Where(b => (leg.bandMask & (1UL << b)) != 0).ToList();
            leg.bandsDrawn = string.Join(",", bands);
            Add($"zoom never jumped ({leg.leg}): no frame moved the drawn zoom more than the glide's own step beyond x128 (PlanetZoomRate {BrickChunkBootstrap.PlanetZoomRate} doublings a second x that frame's dt) plus one board step at or below it",
                leg.frames > 0 && leg.violations == 0,
                Inv($"{leg.frames} frames over {leg.seconds:0.00} s, zoom {leg.startZoom:0.##} -> {leg.endZoom:0.##}; largest glide step {leg.maxGlideStep:0.#####} ({leg.maxGlideStepRatio:0.###} of its bound); largest board step {leg.maxBoardStep:0.##}; largest step {leg.maxStep:0.####}; violations {leg.violations}") +
                (leg.violations > 0 ? "; first: " + leg.firstViolation : "") + "; whole steps drawn: " + leg.bandsDrawn);
        }

        private static void CloseNote(Peaks p, StepRow row, FrameNote note)
        {
            p.notedFrames++;
            if (note.selfTestWork) { p.framesWithSelfTestWork++; return; }
            p.cleanFrameMs = Math.Max(p.cleanFrameMs, note.frameMs);
            if (row != null) row.cleanPeakFrameMs = Math.Max(row.cleanPeakFrameMs, note.frameMs);
            p.worstFrames.Add(note);
            p.worstFrames.Sort((a, b) => b.frameMs.CompareTo(a.frameMs));
            if (p.worstFrames.Count > WorstFramesKept) p.worstFrames.RemoveAt(p.worstFrames.Count - 1);
        }

        /// This frame did the self-test's own heavy work (its length is left out of the clean frame peaks).
        private void MarkSelfTestWork() => _workFrame = Time.frameCount;

        // The process's memory from Windows itself (Mono's Environment.WorkingSet and Process.WorkingSet64 read 0 in this player).
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct ProcessMemoryCounters
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
                           QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
        private static extern bool K32GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCounters counters, uint size);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        private static bool _osMemoryUnavailable;

        private static bool TryOsMemory(out long workingSet, out long peakWorkingSet, out long privateBytes)
        {
            workingSet = peakWorkingSet = privateBytes = 0;
            if (_osMemoryUnavailable) return false;
            try
            {
                var c = new ProcessMemoryCounters { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(ProcessMemoryCounters)) };
                if (!K32GetProcessMemoryInfo(GetCurrentProcess(), ref c, c.cb)) return false;
                workingSet = (long)c.WorkingSetSize.ToUInt64();
                peakWorkingSet = (long)c.PeakWorkingSetSize.ToUInt64();
                privateBytes = (long)c.PagefileUsage.ToUInt64();
                return true;
            }
            catch (Exception) { _osMemoryUnavailable = true; return false; }
        }

        private void Add(string name, bool pass, string detail) => _report.checks.Add(new Check { name = name, pass = pass, detail = detail });

        // ------------------------------------------------------------------ the run

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            _report.unityVersion = Application.unityVersion;
            _report.isBatchMode = Application.isBatchMode;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _report.graphicsDeviceVersion = SystemInfo.graphicsDeviceVersion;
            _report.graphicsDeviceName = SystemInfo.graphicsDeviceName;
            _report.graphicsMultiThreaded = SystemInfo.graphicsMultiThreaded;
            _report.usesReversedZBuffer = SystemInfo.usesReversedZBuffer;
            while (!_finished)
            {
                _boot = FindAnyObjectByType<BrickChunkBootstrap>();
                if (_boot != null && _boot.Grid != null && _boot.ViewCamera != null) break;
                yield return null;
            }
            if (_finished) yield break;
            if (!_boot.PlanetOn) { Finish(2, $"launch with {BrickChunkBootstrap.PlanetArg}: the planet layer is off"); yield break; }
            _planet = _boot.Planet;
            _cam = _boot.ViewCamera;
            _report.planet = $"PlanetPatch.Default R {_planet.Patch.Radius} m; anchor {_planet.Patch.AnchorDirection}; leaf tiles {BrickPlanetView.LeafTileEdge} m " +
                             $"(max level {_planet.Selector.MaxLevel}); SSE threshold {_planet.ThresholdPx} px (illustrative); budget " +
                             $"{BrickPlanetView.BuildBudgetTiles} tiles and {BrickPlanetView.BuildBudgetMs} ms a frame; resident cap {BrickPlanetView.ResidentCap}";
            _mouse = InputSystem.AddDevice<Mouse>("BrickPlanetSelfTestMouse");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            _target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            _target.Create();
            _cam.targetTexture = _target;
            _probe = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _full = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera retargeted to a {Width}x{Height} RenderTexture; pixelRect {_cam.pixelRect}";
            Queue(Parked, 0f, false);
            // Stage 3, cold start: peaks from here (the planet's first tiles loading) through the route to the first settle at x1.
            _phasePeak = NewPeaks("start-up: the first frames (the planet's first tiles), the route at x16, back to x1 and settled");
            for (int i = 0; i < 3; i++) { yield return null; RenderFrame(); }

            // 1. A multi-turn order through a real click on the overview (x16).
            yield return WheelTo(4);
            bool ordered = false;
            // Destinations chosen on SCREEN (points near the view's edges, far from the unit): the pointer goes there, the demo's own
            // hover decides what is under it, and only a hover with a destination is clicked.
            foreach (var (fx, fy) in new[] { (0.80f, 0.80f), (0.20f, 0.80f), (0.80f, 0.25f), (0.20f, 0.25f), (0.50f, 0.88f), (0.90f, 0.50f), (0.10f, 0.50f) })
            {
                var at = new Vector2(Width * fx, Height * fy);
                Queue(at, 0f, false);
                for (int i = 0; i < 3; i++) { yield return null; RenderFrame(); }
                var hovered = _boot.OverviewHovered;
                if (!hovered.HasValue || !hovered.Value.Destination.HasValue)
                {
                    _report.observations.Add(Inv($"route attempt at screen ({at.x:0},{at.y:0}): no destination under the pointer (hovered {hovered.HasValue})"));
                    continue;
                }
                int issued = _boot.OrdersIssued;
                Queue(at, 0f, true);
                for (int i = 0; i < 2; i++) { yield return null; RenderFrame(); }
                Queue(at, 0f, false);
                for (int i = 0; i < 2; i++) { yield return null; RenderFrame(); }
                Queue(Parked, 0f, false);
                for (int i = 0; i < 600 && _boot.MarkerAnimating; i++) { yield return null; RenderFrame(); }
                _report.observations.Add(Inv($"route attempt at screen ({at.x:0},{at.y:0}) -> {Name(hovered.Value.Destination.Value)}: orders issued {issued} -> {_boot.OrdersIssued}, has order {_boot.HasOrder}; last move: {_boot.LastMove}"));
                if (_boot.OrdersIssued > issued && _boot.HasOrder) { ordered = true; break; }
            }
            Add("route: a real overview click (x16) gave the unit a multi-turn order", ordered,
                ordered ? $"order of {_boot.OrderPath.Count} cells, turn {_boot.Turn}" : "no on-screen destination gave a kept order");
            if (!ordered) { Finish(4, "could not set up an order through the pointer"); yield break; }

            // 2. Back to x1; settle; BEFORE.
            yield return WheelTo(0);
            yield return Settle();
            _phasePeak.phaseSeconds = Time.realtimeSinceStartup; // since the player started
            _report.peaks.Add(_phasePeak);
            _phasePeak = null;
            if (_orbitMode)
            {
                yield return SustainedOrbit();
                yield break;
            }
            if (_diveFirst)
            {
                // Stage 3, cold: the fast dive with nothing loaded beyond what x1 itself needed.
                _report.what += " MODE: dive-first (a cold rapid descent; the careful pass is not run in this process).";
                var coldBefore = Snapshot();
                yield return CaptureNamed("c1-ground-x1-before-cold-dive");
                yield return FastDive();
                if (_finished) yield break;
                yield return Settle();
                var coldAfter = Snapshot();
                yield return CaptureNamed("c2-ground-x1-after-cold-dive");
                _report.before = coldBefore;
                _report.after = coldAfter;
                Add("cold dive: the order, turn, movement and unit unchanged by the dive",
                    coldBefore.orderPath.SequenceEqual(coldAfter.orderPath) && coldBefore.turn == coldAfter.turn &&
                    coldBefore.remainingTenths == coldAfter.remainingTenths && coldBefore.unitCell == coldAfter.unitCell, "");
                Finish(_report.checks.All(c => c.pass) ? 0 : 1, _report.checks.All(c => c.pass) ? "" : "a check failed: " +
                       string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
                yield break;
            }
            var before = Snapshot();
            yield return HoverDeck(before);
            _report.before = before;
            RecordJitter(true);
            yield return CaptureNamed("1-ground-x1");
            // The no-trip control: the same pose, nothing done, 120 frames later (what a frame of this scene varies by on its own).
            for (int i = 0; i < 120 && !_finished; i++) { yield return null; RenderFrame(); }
            yield return CaptureNamed("1b-ground-x1-again");
            _report.cracks.Add(CrackCheck("x1 before", null));

            // 3. Out: every step, one notch at a time, settled, through x128 to the top planet step.
            _peak = NewPeaks("careful zoom, out and back (one notch, then settled)");
            _recording = _peak;
            var carefulOut = StartZoomLeg("careful out, a notch then settled, x1 to the top planet step");
            int firstGlide = -1;
            var controlPoints = new[]
            {
                new Vector2(Width * 0.15f, Height * 0.15f), new Vector2(Width * 0.85f, Height * 0.15f),
                new Vector2(Width * 0.15f, Height * 0.85f), new Vector2(Width * 0.85f, Height * 0.85f),
            };
            while (_boot.VisualStep < BrickScaleLadder.TopVisualStep || _boot.PlanetStep < BrickChunkBootstrap.TopPlanetStep)
            {
                bool intoPlanet = _boot.VisualStep == BrickScaleLadder.TopVisualStep && _boot.PlanetStep == 0;
                if (intoPlanet) firstGlide = 0;
                yield return Notch(-1f, "out", firstGlide == 0);
                firstGlide = 1;
                if (_finished) yield break;
                if (_boot.VisualStep == BrickScaleLadder.TopVisualStep && _boot.PlanetStep == 0) yield return CaptureNamed("2-x128-out");
                if (_boot.PlanetStep == 14) yield return CaptureNamed("3-planet-step14-out");
                if (_boot.PlanetStep == 20) yield return CaptureNamed("4-planet-step20-out");
                _report.cracks.Add(CrackCheck("out", null));
                if (_boot.PlanetStep == ControlPlanetStep && _report.crackControl == null)
                    _report.crackControl = CrackCheck("CONTROL: the drawn tiles under four screen points hidden for this one render", controlPoints);
                if (_report.steps.Count > 40) break;
            }
            yield return CaptureNamed("5-orbit-top");
            EndZoomLeg(carefulOut);
            // Stage 3: the hold in orbit, no input (the steady-state cost at the top step). The sustained 360-degree orbit through
            // production input is its own mode (--planet-selftest-orbit, SustainedOrbit).
            _phasePeak = NewPeaks("hold at the top planet step: 300 frames, no input");
            float holdStart = Time.realtimeSinceStartup;
            for (int i = 0; i < 300 && !_finished; i++) { yield return null; RenderFrame(); }
            _phasePeak.phaseSeconds = Time.realtimeSinceStartup - holdStart;
            _report.peaks.Add(_phasePeak);
            _phasePeak = null;
            var orbit = _report.captures.Last();
            bool round = orbit.spaceBackground && orbit.nonBackgroundFraction > 0.002 && orbit.nonBackgroundFraction < 0.95 &&
                         orbit.globeFill >= 0.97 && orbit.globeSpill <= 0.03;
            Add("orbit: a visibly spherical body (space round it; the lit and unlit disc is round: filled and no spill past the fitted circle)", round,
                Inv($"planet pixels {orbit.nonBackgroundFraction:P2} of the frame; fitted radius {orbit.globeRadiusPx:0.0} px; fill {orbit.globeFill:0.0000}; spill {orbit.globeSpill:0.0000}"));
            Add("orbit: no holes in the disc (no space pixel inside the fitted circle less 3 px: no crack at any tile seam in view)", orbit.globeHolePixels == 0,
                $"hole pixels {orbit.globeHolePixels}");

            // 4. Back in, the same way, to x1.
            var carefulIn = StartZoomLeg("careful in, a notch then settled, the top planet step to x1");
            while (_boot.BeyondBoard || _boot.VisualStep > 0)
            {
                yield return Notch(1f, "in", false);
                if (_finished) yield break;
                if (_boot.PlanetStep == 14) yield return CaptureNamed("6-planet-step14-in");
                if (!_boot.BeyondBoard && _boot.VisualStep == BrickScaleLadder.TopVisualStep) yield return CaptureNamed("7-x128-in");
                _report.cracks.Add(CrackCheck("in", null));
                if (_report.steps.Count > 90) break;
            }
            yield return Settle();
            EndZoomLeg(carefulIn);
            _report.peaks.Add(_peak);
            _recording = null;
            var after = Snapshot();
            yield return HoverDeck(after);
            _report.after = after;
            RecordJitter(false);
            yield return CaptureNamed("8-return-x1");
            ComparePair("no trip (control): x1, the same pose 120 frames later, nothing done", "1-ground-x1", "1b-ground-x1-again");
            ComparePair("round trip: x1 before vs x1 after", "1-ground-x1", "8-return-x1");
            ComparePair("x128 out vs x128 in", "2-x128-out", "7-x128-in");
            ComparePair("planet step 14 out vs in", "3-planet-step14-out", "6-planet-step14-in");

            // The zoom crossed every scale both ways.
            var outRows = _report.steps.Where(s => s.pass == "out").ToList();
            var inRows = _report.steps.Where(s => s.pass == "in").ToList();
            int expected = BrickScaleLadder.TopVisualStep + (BrickChunkBootstrap.TopPlanetStep - BrickScaleLadder.TopVisualStep);
            Add("zoom: every step out from x1 to the top planet step was reached and settled (no tile left waiting)",
                outRows.Count == expected && outRows.All(r => r.reached && r.pending == 0),
                $"{outRows.Count} notches out (expected {expected}); unsettled {outRows.Count(r => !r.reached || r.pending > 0)}");
            Add("zoom: every step back to x1 was reached and settled", inRows.Count == expected && inRows.All(r => r.reached && r.pending == 0),
                $"{inRows.Count} notches in; unsettled {inRows.Count(r => !r.reached || r.pending > 0)}");
            int nonInteger = _report.firstGlideZooms.Count(z => Math.Abs(z - Math.Round(z)) > 1e-6);
            Add("zoom: continuous, not a cut: the first planet notch was drawn over frames at in-between zoom values", nonInteger >= 3,
                $"{_report.firstGlideZooms.Count} frames in the x128 -> step-8 glide, {nonInteger} at non-integer zoom; glide frames in all {_boot.PlanetGlideFrames}");

            // Held across the round trip.
            Add("held: the selected unit and its cell", before.unitSelected == after.unitSelected && before.unitCell == after.unitCell,
                $"{before.unitSelected}/{before.unitCell} -> {after.unitSelected}/{after.unitCell}");
            Add("held: the route (the kept order, cell by cell, and its forecast)",
                before.hasOrder && after.hasOrder && before.orderPath.SequenceEqual(after.orderPath) && before.forecast == after.forecast,
                $"{before.orderPath.Count} cells -> {after.orderPath.Count}; forecast '{before.forecast}' -> '{after.forecast}'");
            Add("held: the turn, its movement left and its allowance and tier",
                before.turn == after.turn && before.remainingTenths == after.remainingTenths && before.allowanceTenths == after.allowanceTenths &&
                before.turnTier == after.turnTier && before.nextTurnTier == after.nextTurnTier,
                $"turn {before.turn} -> {after.turn}; left {before.remainingTenths} -> {after.remainingTenths}; tier {before.turnTier}/{before.nextTurnTier} -> {after.turnTier}/{after.nextTurnTier}");
            Add("held: no order issued, walked or cancelled by the views",
                before.ordersIssued == after.ordersIssued && before.ordersArrived == after.ordersArrived && before.ordersCancelled == after.ordersCancelled, "");
            Add("held: the bridge deck and the road under it, two surfaces of one column [1,2], distinct and unchanged",
                before.bridgeColumnCells.Count == 2 && before.bridgeColumnCells.Distinct().Count() == 2 && before.bridgeColumnCells.SequenceEqual(after.bridgeColumnCells),
                string.Join(" and ", before.bridgeColumnCells) + " -> " + string.Join(" and ", after.bridgeColumnCells));
            Add("held: the pointer on the deck picks the deck (production hover), before and after",
                before.deckHover.Length > 0 && before.deckHover == after.deckHover && before.deckHover.EndsWith("f5"),
                $"{before.deckHover} -> {after.deckHover}");
            var j = _report.jitter;
            Add("no jitter (numeric): the camera pose at x1 is the same after the round trip", j.cameraPositionDelta <= 1e-6 && j.cameraRotationDeltaDeg <= 1e-4,
                Inv($"position delta {j.cameraPositionDelta:0.######} m; rotation delta {j.cameraRotationDeltaDeg:0.######} deg"));
            Add("no jitter (numeric): the unit's camera-relative position matches within 1 mm (illustrative)", j.markerCameraRelativeDelta <= MarkerJitterLimit,
                Inv($"{j.markerCameraRelativeDelta:0.######} m"));
            Add("no jitter (numeric): the unit cell's six corners on screen match within 0.5 px (illustrative)", j.cornersMaxDeltaPx <= CornerJitterLimitPx && j.cornersBefore.Count == 6,
                Inv($"max corner delta {j.cornersMaxDeltaPx:0.######} px"));
            var ground = _report.captures.First(c => c.name == "1-ground-x1");
            var back = _report.captures.First(c => c.name == "8-return-x1");
            Add("captures: ground, orbit and return are real frames (not blank: at least 8 colour buckets and some contrast)",
                new[] { ground, orbit, back }.All(c => c.distinctColours >= 8 && c.lumaStdDev > 2.0),
                string.Join("; ", new[] { ground, orbit, back }.Select(c => Inv($"{c.name}: {c.distinctColours} colours, luma sd {c.lumaStdDev:0.0}"))));
            Add("budget: no frame built more tiles than its budget", _peak.builtPerFrame <= BrickPlanetView.BuildBudgetTiles,
                $"peak {_peak.builtPerFrame} (budget {BrickPlanetView.BuildBudgetTiles})");

            // Stage 2's crack check (in the player): every notch out and in, plus x1 before the trip.
            int expectedCracks = 1 + 2 * expected;
            int holeTotal = _report.cracks.Sum(c => c.holePixels);
            var holed = _report.cracks.Where(c => c.holePixels > 0).Select(c => Inv($"{c.pass} k{c.visualStep}/p{c.planetStep}: {c.holePixels}"));
            Add("no crack (in the player): at x1 and after every notch out and in, nothing missing where the planet must be (magenta background; the sphere's disc inset 3 px)",
                _report.cracks.Count == expectedCracks && holeTotal == 0,
                Inv($"{_report.cracks.Count} renders checked (expected {expectedCracks}); hole pixels {holeTotal}") +
                (holeTotal > 0 ? " at " + string.Join(", ", holed) : "") +
                Inv($"; full-frame renders {_report.cracks.Count(c => c.fullFrame)}; renders drawing two or more tile levels {_report.cracks.Count(c => c.maxLevel > c.minLevel)}"));
            var control = _report.crackControl;
            Add("crack check control: with the drawn tiles under four screen points hidden for one render (planet step 15), the check sees holes",
                control != null && control.hiddenTiles.Length > 0 && control.holePixels > 0,
                control == null ? "no control render" : Inv($"hidden {control.hiddenTiles}; hole pixels {control.holePixels}"));
            var faceRows = _report.cracks.Where(c => c.facesInView >= 2).ToList();
            Add("crack check covered cube-face edges: renders with two or more cube faces inside the disc, all without holes",
                faceRows.Count > 0 && faceRows.All(c => c.holePixels == 0),
                Inv($"{faceRows.Count} renders with 2+ faces (most {(_report.cracks.Count > 0 ? _report.cracks.Max(c => c.facesInView) : 0)}), from planet step {(faceRows.Count > 0 ? faceRows.Min(c => c.planetStep) : -1)}"));
            double worstCentre = _report.cracks.Count > 0 ? _report.cracks.Max(c => c.centreScreenErrorPx) : -1;
            Add("crack check's mask uses Unity's camera: the planet's centre projects within 0.5 px of WorldToScreenPoint at every checked render",
                _report.cracks.Count > 0 && _report.cracks.All(c => c.centreScreenErrorPx >= 0 && c.centreScreenErrorPx <= 0.5),
                Inv($"worst {worstCentre:0.####} px"));

            // 5. The pick replay at x1 (Stage 2's identity half, in the player).
            yield return PickReplay();
            if (_finished) yield break;

            // 6. The fast dive: a notch a frame out to the top, then in to x1 (Stage 3's peaks).
            yield return FastDive();
            if (_finished) yield break;

            Finish(_report.checks.All(c => c.pass) ? 0 : 1, _report.checks.All(c => c.pass) ? "" : "a check failed: " +
                   string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ input (production: queued device events)

        private void Queue(Vector2 position, float scrollY, bool leftDown, bool middleDown = false)
        {
            _mouse.MakeCurrent();
            var state = new MouseState { position = position, scroll = new Vector2(0f, scrollY) };
            if (leftDown) state = state.WithButton(MouseButton.Left);
            if (middleDown) state = state.WithButton(MouseButton.Middle);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        private IEnumerator WheelTo(int k)
        {
            int guard = 0;
            while ((_boot.VisualStep != k || _boot.BeyondBoard) && guard++ < 40 && !_finished)
            {
                Queue(Parked, _boot.BeyondBoard || _boot.VisualStep > k ? 1f : -1f, false);
                yield return null; RenderFrame();
                yield return null; RenderFrame();
                Queue(Parked, 0f, false);
                yield return null; RenderFrame();
                yield return null; RenderFrame();
                for (int i = 0; i < 400 && _boot.BeyondBoard && _boot.PlanetStep == 0; i++) { yield return null; RenderFrame(); }
            }
            if (_boot.VisualStep != k) Finish(4, $"the wheel did not reach step {k} (at {_boot.VisualStep})");
        }

        /// One wheel notch (production input), then frames until settled: the step asked for reached, the glide done, nothing waiting.
        private IEnumerator Notch(float scroll, string pass, bool recordGlide)
        {
            var row = new StepRow { pass = pass };
            _recordingRow = row;
            Queue(Parked, scroll, false);
            yield return null; Sample(row, recordGlide);
            yield return null; Sample(row, recordGlide);
            Queue(Parked, 0f, false);
            row.askedVisualStep = _boot.VisualStep;
            row.askedPlanetStep = _boot.PlanetStep;
            int frames = 2;
            while (frames < SettleMaxFrames && !_finished)
            {
                double goal = _boot.PlanetStep > 0 ? _boot.PlanetStep : BrickScaleLadder.TopVisualStep;
                bool glideDone = !_boot.PlanetOn || _boot.PlanetZoom == goal;
                if (glideDone && _planet.Pending == 0 && frames >= 4) break;
                yield return null;
                Sample(row, recordGlide);
                frames++;
            }
            double goalNow = _boot.PlanetStep > 0 ? _boot.PlanetStep : BrickScaleLadder.TopVisualStep;
            row.reached = _boot.PlanetZoom == goalNow && _planet.Pending == 0;
            row.framesToSettle = frames;
            row.zoom = _boot.BeyondBoard ? _boot.PlanetZoom : _boot.VisualStep;
            row.altitudeM = _planet.AltitudeM;
            row.drawn = _planet.Drawn;
            row.minLevel = _planet.MinLevelDrawn;
            row.maxLevel = _planet.MaxLevelDrawn;
            row.selected = _planet.Selected;
            row.visited = _planet.Visited;
            row.pending = _planet.Pending;
            row.resident = _planet.Resident;
            _report.steps.Add(row);
            _recordingRow = null;
        }

        private void Sample(StepRow row, bool recordGlide)
        {
            double renderMs = RenderFrame();
            double frameMs = Time.unscaledDeltaTime * 1000.0;
            row.peakFrameMs = Math.Max(row.peakFrameMs, frameMs);
            row.peakRenderMs = Math.Max(row.peakRenderMs, renderMs);
            row.peakTickMs = Math.Max(row.peakTickMs, _planet.TickMs);
            row.peakSelectionMs = Math.Max(row.peakSelectionMs, _planet.SelectionMs);
            row.peakBuildMs = Math.Max(row.peakBuildMs, _planet.BuildMs);
            row.peakPending = Math.Max(row.peakPending, _planet.Pending);
            row.peakBuiltPerFrame = Math.Max(row.peakBuiltPerFrame, _planet.BuiltThisFrame);
            if (Math.Abs(_boot.PlanetZoom - Math.Round(_boot.PlanetZoom)) > 1e-6) row.nonIntegerZoomFrames++;
            if (recordGlide && _report.firstGlideZooms.Count < 400) _report.firstGlideZooms.Add(Math.Round(_boot.PlanetZoom, 6));
            Peak(frameMs, renderMs);
        }

        private Peaks NewPeaks(string pass) => new Peaks { pass = pass };

        private void Peak(double frameMs, double renderMs)
        {
            if (_peak != null) PeakInto(_peak, frameMs, renderMs);
        }

        private void PeakInto(Peaks p, double frameMs, double renderMs)
        {
            p.frames++;
            p.frameMs = Math.Max(p.frameMs, frameMs);
            p.renderMs = Math.Max(p.renderMs, renderMs);
            p.tickMs = Math.Max(p.tickMs, _planet.TickMs);
            p.selectionMs = Math.Max(p.selectionMs, _planet.SelectionMs);
            p.buildMs = Math.Max(p.buildMs, _planet.BuildMs);
            p.pending = Math.Max(p.pending, _planet.Pending);
            p.builtPerFrame = Math.Max(p.builtPerFrame, _planet.BuiltThisFrame);
            p.drawn = Math.Max(p.drawn, _planet.Drawn);
            p.visited = Math.Max(p.visited, _planet.SelectionSkipped ? 0 : _planet.Visited);
            p.resident = Math.Max(p.resident, _planet.Resident);
            p.fallbacks = Math.Max(p.fallbacks, _planet.Fallbacks);
            if (_planet.Fallbacks > 0) p.framesDrawingAFallback++;
            p.gcBytes = Math.Max(p.gcBytes, GC.GetTotalMemory(false));
            p.unityAllocatedBytes = Math.Max(p.unityAllocatedBytes, Profiler.GetTotalAllocatedMemoryLong());
            p.unityReservedBytes = Math.Max(p.unityReservedBytes, Profiler.GetTotalReservedMemoryLong());
            if (TryOsMemory(out long ws, out long peakWs, out long priv))
            {
                p.workingSetBytes = Math.Max(p.workingSetBytes, ws);
                p.osPeakWorkingSetBytes = Math.Max(p.osPeakWorkingSetBytes, peakWs);
                p.osPrivateBytes = Math.Max(p.osPrivateBytes, priv);
            }
        }

        private IEnumerator Settle()
        {
            for (int i = 0; i < SettleMaxFrames && !_finished; i++)
            {
                yield return null;
                RenderFrame();
                if (!_boot.MarkerAnimating && _planet.Pending == 0 && i >= 3) break;
            }
        }

        // ------------------------------------------------------------------ state, jitter

        private State Snapshot()
        {
            var s = new State
            {
                unitSelected = _boot.UnitSelected,
                unitCell = _boot.World != null ? Name(_boot.MarkerCell) : "",
                hasOrder = _boot.HasOrder,
                turn = _boot.Turn,
                remainingTenths = _boot.RemainingTenths,
                allowanceTenths = _boot.TurnAllowanceTenths,
                turnTier = _boot.TurnTier,
                nextTurnTier = _boot.NextTurnTier,
                visualStep = _boot.VisualStep,
                ordersIssued = _boot.OrdersIssued,
                ordersArrived = _boot.OrdersArrived,
                ordersCancelled = _boot.OrdersCancelled,
                forecast = _boot.OrderForecast != null
                    ? $"turns {_boot.OrderForecast.Turns}; step costs {string.Join(",", _boot.OrderForecast.StepCosts)}; {_boot.OrderForecast.NoForecastReason}"
                    : "",
            };
            s.orderPath.AddRange(_boot.OrderPath.Select(Name));
            s.bridgeColumnCells.AddRange(_boot.BoardGrid.CellsIn(new BrickChunk(1, 2)).Select(Name));
            return s;
        }

        private static string Name(WalkCell c) => $"[{c.Column.Column},{c.Column.Row}] f{c.Floor}";

        private IEnumerator HoverDeck(State into)
        {
            var deck = _boot.BoardGrid.CellsIn(new BrickChunk(1, 2)).OrderBy(c => c.Floor).LastOrDefault();
            var world = BrickChunkBootstrap.CellCentreAt(deck, _boot.DisplayHeightOf(deck));
            var sp = _cam.WorldToScreenPoint(world);
            Queue(new Vector2(sp.x, sp.y), 0f, false);
            for (int i = 0; i < 3; i++) { yield return null; RenderFrame(); }
            into.deckHover = _boot.HoveredCell.HasValue ? Name(_boot.HoveredCell.Value) : "";
            Queue(Parked, 0f, false);
            for (int i = 0; i < 3; i++) { yield return null; RenderFrame(); }
        }

        private void RecordJitter(bool beforeTrip)
        {
            var t = _cam.transform;
            var marker = _boot.MarkerPosition - t.position;
            var cell = _boot.MarkerCell;
            var corners = BrickScaleLadder.VisualCorners(0, cell.Column.Column, cell.Column.Row);
            float y = (float)_boot.DisplayHeightOf(cell) * BrickChunkBootstrap.Pitch;
            var screen = corners.Select(c =>
            {
                var p = _cam.WorldToScreenPoint(new Vector3((float)c.x * BrickChunkBootstrap.Pitch, y, (float)c.z * BrickChunkBootstrap.Pitch));
                return new Vector2(p.x, p.y);
            }).ToList();
            var j = _report.jitter;
            if (beforeTrip)
            {
                j.cameraPositionBefore = t.position;
                _rotBefore = t.rotation;
                j.markerCameraRelativeBefore = marker;
                j.cornersBefore = screen;
            }
            else
            {
                j.cameraPositionAfter = t.position;
                j.cameraPositionDelta = (t.position - j.cameraPositionBefore).magnitude;
                j.cameraRotationDeltaDeg = Quaternion.Angle(_rotBefore, t.rotation);
                j.markerCameraRelativeAfter = marker;
                j.markerCameraRelativeDelta = (marker - j.markerCameraRelativeBefore).magnitude;
                j.cornersAfter = screen;
                j.cornersMaxDeltaPx = j.cornersBefore.Zip(j.cornersAfter, (a, b) => (double)(a - b).magnitude).DefaultIfEmpty(double.MaxValue).Max();
            }
        }

        private Quaternion _rotBefore;

        // ------------------------------------------------------------------ the pick replay (Stage 2's identity half)

        private IEnumerator PickReplay()
        {
            var rows = new Dictionary<string, PickRow>();
            PickRow Row(string what)
            {
                if (!rows.TryGetValue(what, out var r)) rows[what] = r = new PickRow { what = what };
                return r;
            }
            var patch = _planet.Patch;
            var grid = _boot.Grid;
            for (int row = 0; row < 5; row++)
                for (int col = 0; col < 13; col++)
                {
                    var screen = new Vector2(Width * (col + 0.5f) / 13f, Height * (row + 0.5f) / 5f);
                    Queue(screen, 0f, false);
                    for (int i = 0; i < 2; i++) { yield return null; RenderFrame(); }
                    var production = _boot.HoveredCell;
                    // The float64 reference from the production ray (Unity's float32 Vector3 origin and direction, as given).
                    var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
                    double ox = ray.origin.x / BrickChunkBootstrap.Pitch, oy = ray.origin.y / BrickChunkBootstrap.Pitch, oz = ray.origin.z / BrickChunkBootstrap.Pitch;
                    var reference = BrickWalkPicking.Pick(grid, ox, oy, oz, ray.direction.x, ray.direction.y, ray.direction.z, _boot.CutawayLayer, out var refHit, out bool refAny);
                    double boundary = refAny ? BoundaryDistance(refHit) : double.MaxValue;
                    Tally(Row("production hover (the demo's own pick) vs the float64 pick of the same ray"), Nullable.Equals(production, reference), boundary);
                    // The same ray replayed through the Stage 0 rebase math (PlanetFrame): held camera-relative after a forced rebase.
                    var camPlanet = patch.ToPlanet(ox, oy, oz);
                    var dirPlanet = patch.DirectionToPlanet(ray.direction.x, ray.direction.y, ray.direction.z);
                    var ground = patch.OnSphere(ox, oz);
                    var frames = new (string, PlanetFrame)[]
                    {
                        ("replay: forced rebase to the camera's ground point", PlanetFrame.Tangent(ground, new PlanetVector(0, 0, 1))),
                        ("replay: forced rebase 1 km away (the illustrative bound B)", PlanetFrame.Tangent((ground + patch.Frame.East * 1000.0).Normalized() * patch.Radius, new PlanetVector(0, 0, 1))),
                        ("NEGATIVE CONTROL replay: planet-centred float32", PlanetFrame.PlanetCentred),
                    };
                    foreach (var (what, frame) in frames)
                    {
                        var (fx, fy, fz) = frame.ToLocal(camPlanet);
                        var (ex, ey, ez) = frame.DirectionToLocal(dirPlanet);
                        var d = new Vector3((float)ex, (float)ey, (float)ez).normalized;
                        var (bx, by, bz) = patch.ToBoard(frame.FromLocal(fx, fy, fz));
                        var (bdx, bdy, bdz) = patch.DirectionToBoard(frame.DirectionFromLocal(d.x, d.y, d.z));
                        var got = BrickWalkPicking.Pick(grid, bx, by, bz, bdx, bdy, bdz, _boot.CutawayLayer, out var gotHit, out bool gotAny);
                        Tally(Row(what), Nullable.Equals(got, reference), refAny ? boundary : gotAny ? BoundaryDistance(gotHit) : double.MaxValue);
                    }
                }
            Queue(Parked, 0f, false);
            for (int i = 0; i < 3; i++) { yield return null; RenderFrame(); }
            _report.pickReplay.AddRange(rows.Values);
            foreach (var r in rows.Values.Where(r => !r.what.StartsWith("NEGATIVE")))
                Add($"pick replay at x1: {r.what}: the same cell for all 65 probes, or a difference only within 1 mm of a pick boundary",
                    r.differentBeyond1mm == 0, $"{r.same}/{r.probes} same; different {r.different} (beyond 1 mm {r.differentBeyond1mm})");
            var control = rows.Values.First(r => r.what.StartsWith("NEGATIVE"));
            Add("pick replay at x1: the planet-centred control is shown failing (it must, or the replay could not fail)", control.differentBeyond1mm > 0,
                $"{control.same}/{control.probes} same; different {control.different} (beyond 1 mm {control.differentBeyond1mm})");
        }

        private static void Tally(PickRow r, bool same, double boundary)
        {
            r.probes++;
            if (same) { r.same++; return; }
            r.different++;
            if (boundary < double.MaxValue) r.maxBoundaryDistanceOfDifferenceM = Math.Max(r.maxBoundaryDistanceOfDifferenceM, boundary);
            if (boundary > EdgeThreshold) r.differentBeyond1mm++;
        }

        /// The distance (m) from a ray hit to the nearest pick boundary: its cube face's edges, and on a top face the fine hex's edges.
        private static double BoundaryDistance(BrickRayHit hit)
        {
            double Frac(double c) => Math.Abs(c - Math.Round(c));
            double cube = hit.NormalX != 0 ? Math.Min(Frac(hit.PointY), Frac(hit.PointZ))
                        : hit.NormalY != 0 ? Math.Min(Frac(hit.PointX), Frac(hit.PointZ))
                        : Math.Min(Frac(hit.PointX), Frac(hit.PointY));
            if (!hit.IsTopFace) return cube;
            var chunk = BrickHexGrid.Pick(hit.PointX, hit.PointZ);
            var corners = BrickScaleLadder.VisualCorners(0, chunk.Column, chunk.Row);
            double best = cube;
            for (int k = 0; k < 6; k++)
            {
                var a = corners[k];
                var b = corners[(k + 1) % 6];
                double vx = b.x - a.x, vz = b.z - a.z, wx = hit.PointX - a.x, wz = hit.PointZ - a.z;
                double t = Math.Max(0, Math.Min(1, (wx * vx + wz * vz) / (vx * vx + vz * vz)));
                double dx = hit.PointX - (a.x + t * vx), dz = hit.PointZ - (a.z + t * vz);
                best = Math.Min(best, Math.Sqrt(dx * dx + dz * dz));
            }
            return best;
        }

        // ------------------------------------------------------------------ the sustained orbit (Stage 3, its own process)

        private IEnumerator SustainedOrbit()
        {
            _report.what += " MODE: sustained orbit (out to planet step 16, a middle-drag turning the view all the way round, R, back to x1).";
            var before = Snapshot();
            _report.before = before;
            int guard = 0;
            var orbitOut = StartZoomLeg("orbit mode out, a notch every frame, x1 to planet step 16");
            while ((_boot.VisualStep < BrickScaleLadder.TopVisualStep || _boot.PlanetStep < OrbitPlanetStep) && guard++ < 100 && !_finished)
            {
                Queue(Parked, -1f, false);
                yield return null;
                RenderFrame();
            }
            Queue(Parked, 0f, false);
            for (int i = 0; i < SettleMaxFrames && !_finished && !(_boot.PlanetZoom == OrbitPlanetStep && _planet.Pending == 0); i++) { yield return null; RenderFrame(); }
            EndZoomLeg(orbitOut);
            Add("orbit mode: out at planet step 16 and settled", _boot.PlanetStep == OrbitPlanetStep && _boot.PlanetZoom == OrbitPlanetStep && _planet.Pending == 0,
                Inv($"step {_boot.PlanetStep}, zoom {_boot.PlanetZoom}, pending {_planet.Pending}, altitude {_planet.AltitudeM:0} m"));
            yield return CaptureNamed("o1-step16-before-turn");

            _planet.ResetPeaks();
            _peak = NewPeaks("sustained orbit at planet step 16: a middle-drag (production input) turning the view all the way round, 720 frames, then settled");
            _recording = _peak;
            long built0 = _planet.TilesBuiltTotal, evicted0 = _planet.TilesEvictedTotal;
            float start = Time.realtimeSinceStartup;
            var from = new Vector2(0f, Height * 0.5f);
            Vector3 Heading() { var f = _cam.transform.forward; f.y = 0f; return f; }
            var heading = Heading();
            var rotation = _cam.transform.rotation;
            Queue(from, 0f, false, middleDown: true);
            yield return null;
            Sample(new StepRow(), false);
            for (int i = 1; i <= OrbitFrames && !_finished; i++)
            {
                Queue(from + new Vector2(OrbitDragPxPerFrame * i, 0f), 0f, false, middleDown: true);
                yield return null;
                Sample(new StepRow(), false);
                var h = Heading();
                _peak.turnedDeg += Vector3.SignedAngle(heading, h, Vector3.up);
                heading = h;
                if (_cam.transform.rotation != rotation) _peak.framesTurning++;
                rotation = _cam.transform.rotation;
            }
            Queue(from + new Vector2(OrbitDragPxPerFrame * OrbitFrames, 0f), 0f, false);
            int settle = 0;
            while (settle < SettleMaxFrames && !_finished && _planet.Pending > 0) { yield return null; Sample(new StepRow(), false); settle++; }
            _peak.framesToSettleAtTop = settle;
            _peak.phaseSeconds = Time.realtimeSinceStartup - start;
            _peak.tilesBuilt = _planet.TilesBuiltTotal - built0;
            _peak.tilesEvicted = _planet.TilesEvictedTotal - evicted0;
            _report.peaks.Add(_peak);
            _recording = null;
            Add("orbit mode: the view turned all the way round through production input (a middle-drag)",
                Math.Abs(_peak.turnedDeg) >= 350 && _peak.framesTurning >= OrbitFrames / 2,
                Inv($"heading turned {_peak.turnedDeg:0.0} deg over {_peak.framesTurning} frames of {OrbitFrames}"));
            Add("orbit mode: settled after the turn (no tile left waiting)", settle < SettleMaxFrames && _planet.Pending == 0, $"frames to settle {settle}");
            Add("orbit mode: no frame built more tiles than its budget", _peak.builtPerFrame <= BrickPlanetView.BuildBudgetTiles,
                $"peak {_peak.builtPerFrame} (budget {BrickPlanetView.BuildBudgetTiles})");
            yield return CaptureNamed("o2-step16-after-full-turn");

            // R (production keyboard) resets the turn; then back in to x1, a notch a frame.
            _keyboard = InputSystem.AddDevice<Keyboard>("BrickPlanetSelfTestKeyboard");
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.R));
            if (_manualPump) _pumpPending = true;
            yield return null; RenderFrame();
            yield return null; RenderFrame();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null; RenderFrame();
            guard = 0;
            var orbitIn = StartZoomLeg("orbit mode in, a notch every frame, planet step 16 to x1");
            while ((_boot.BeyondBoard || _boot.VisualStep > 0) && guard++ < 3000 && !_finished)
            {
                Queue(Parked, 1f, false);
                yield return null;
                RenderFrame();
            }
            Queue(Parked, 0f, false);
            yield return Settle();
            EndZoomLeg(orbitIn);
            var after = Snapshot();
            _report.after = after;
            yield return CaptureNamed("o3-ground-x1-after-orbit");
            Add("orbit mode: back at x1 and settled", _boot.VisualStep == 0 && !_boot.BeyondBoard && _planet.Pending == 0, "");
            Add("orbit mode: the order, turn, movement and unit unchanged by the orbit",
                before.orderPath.SequenceEqual(after.orderPath) && before.turn == after.turn && before.remainingTenths == after.remainingTenths &&
                before.unitCell == after.unitCell && before.ordersIssued == after.ordersIssued, "");
            Finish(_report.checks.All(c => c.pass) ? 0 : 1, _report.checks.All(c => c.pass) ? "" : "a check failed: " +
                   string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ the fast dive (Stage 3's peaks)

        private IEnumerator FastDive()
        {
            _planet.ResetPeaks();
            _peak = NewPeaks("fast dive: a wheel notch every frame from x1 out to the top planet step, then in to x1");
            _recording = _peak;
            long diveBuilt0 = _planet.TilesBuiltTotal, diveEvicted0 = _planet.TilesEvictedTotal;
            var diveOut = StartZoomLeg("fast dive out, a notch every frame, x1 to the top planet step");
            int guard = 0;
            while ((_boot.VisualStep < BrickScaleLadder.TopVisualStep || _boot.PlanetStep < BrickChunkBootstrap.TopPlanetStep) && guard++ < 200 && !_finished)
            {
                Queue(Parked, -1f, false);
                yield return null;
                Sample(new StepRow(), false);
            }
            Queue(Parked, 0f, false);
            int settleTop = 0;
            float topStart = Time.realtimeSinceStartup;
            while (settleTop < SettleMaxFrames && !_finished && !(_boot.PlanetZoom == BrickChunkBootstrap.TopPlanetStep && _planet.Pending == 0))
            {
                yield return null;
                Sample(new StepRow(), false);
                settleTop++;
            }
            _peak.framesToSettleAtTop = settleTop;
            _peak.secondsToSettleAtTop = Time.realtimeSinceStartup - topStart;
            EndZoomLeg(diveOut);
            var diveIn = StartZoomLeg("fast dive in, a notch every frame, the top planet step to x1");
            guard = 0;
            // (A notch every frame for as long as the view is not back at x1: the glide down takes 16 doublings / PlanetZoomRate = 4 s.)
            while ((_boot.BeyondBoard || _boot.VisualStep > 0) && guard++ < 3000 && !_finished)
            {
                Queue(Parked, 1f, false);
                yield return null;
                Sample(new StepRow(), false);
            }
            Queue(Parked, 0f, false);
            int settleBottom = 0;
            float bottomStart = Time.realtimeSinceStartup;
            while (settleBottom < SettleMaxFrames && !_finished && !(_planet.Pending == 0 && !_boot.BeyondBoard && _boot.VisualStep == 0))
            {
                yield return null;
                Sample(new StepRow(), false);
                settleBottom++;
            }
            _peak.framesToSettleAtBottom = settleBottom;
            _peak.secondsToSettleAtBottom = Time.realtimeSinceStartup - bottomStart;
            EndZoomLeg(diveIn);
            _peak.tilesBuilt = _planet.TilesBuiltTotal - diveBuilt0;
            _peak.tilesEvicted = _planet.TilesEvictedTotal - diveEvicted0;
            _report.peaks.Add(_peak);
            _recording = null;
            Add("fast dive: reached the top planet step and settled", _peak.framesToSettleAtTop < SettleMaxFrames, $"frames to settle at the top {_peak.framesToSettleAtTop}");
            Add("fast dive: back at x1 and settled", _boot.VisualStep == 0 && !_boot.BeyondBoard && _peak.framesToSettleAtBottom < SettleMaxFrames,
                $"frames to settle at x1 {_peak.framesToSettleAtBottom}");
            Add("fast dive: no frame built more tiles than its budget", _peak.builtPerFrame <= BrickPlanetView.BuildBudgetTiles,
                $"peak {_peak.builtPerFrame} (budget {BrickPlanetView.BuildBudgetTiles})");
        }

        // ------------------------------------------------------------------ rendering and captures

        /// One explicit render of the view camera into the RenderTexture plus a 1-pixel readback (which waits for the GPU): its time.
        private double RenderFrame()
        {
            if (_cam == null || _target == null) return 0;
            _watch.Restart();
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _probe.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = previous;
            _lastRenderMs = _watch.Elapsed.TotalMilliseconds;
            if (_renderAccFrame != Time.frameCount) { _renderAccFrame = Time.frameCount; _renderAcc = 0; }
            _renderAcc += _lastRenderMs;
            return _lastRenderMs;
        }

        /// Reads the whole RenderTexture back (row 0 is the bottom, as Unity's screen coordinates).
        private Color32[] ReadFull()
        {
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            return _full.GetPixels32();
        }

        private IEnumerator CaptureNamed(string name)
        {
            yield return null;
            RenderFrame();
            MarkSelfTestWork();
            var px = ReadFull();
            bool space = _cam.clearFlags == CameraClearFlags.SolidColor && _cam.backgroundColor == BrickPlanetView.SpaceColor;
            var rec = new CaptureRecord
            {
                name = name, visualStep = _boot.VisualStep, planetStep = _boot.PlanetStep, zoom = _boot.BeyondBoard ? _boot.PlanetZoom : _boot.VisualStep,
                altitudeM = _planet.AltitudeM, spaceBackground = space,
                frameCount = Time.frameCount, realtime = Time.realtimeSinceStartup, nearClip = _cam.nearClipPlane, farClip = _cam.farClipPlane,
                clearFlags = _cam.clearFlags.ToString(), drawnSetFingerprint = _planet.DrawnSetFingerprint().ToString("X16"),
                planetDrawn = _planet.Drawn, planetPending = _planet.Pending, planetFallbacks = _planet.Fallbacks,
                planetMinLevel = _planet.MinLevelDrawn, planetMaxLevel = _planet.MaxLevelDrawn, planetResident = _planet.Resident,
                cameraPosition = _cam.transform.position, cameraRotation = _cam.transform.rotation,
            };
            if (Array.IndexOf(KeptCaptures, name) >= 0) _kept[name] = (px, rec);
            var buckets = new HashSet<int>();
            double sum = 0, sum2 = 0;
            long planetCount = 0;
            double sx = 0, sy = 0;
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                buckets.Add((c.r >> 3) << 10 | (c.g >> 3) << 5 | (c.b >> 3));
                double l = 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
                sum += l; sum2 += l * l;
                if (IsPlanet(c)) { planetCount++; sx += i % Width; sy += i / Width; }
            }
            rec.distinctColours = buckets.Count;
            rec.meanLuma = sum / px.Length;
            rec.lumaStdDev = Math.Sqrt(Math.Max(0, sum2 / px.Length - rec.meanLuma * rec.meanLuma));
            if (space && planetCount > 0)
            {
                rec.nonBackgroundFraction = (double)planetCount / px.Length;
                double cx = sx / planetCount, cy = sy / planetCount, r = Math.Sqrt(planetCount / Math.PI);
                rec.globeCentreX = cx; rec.globeCentreY = cy; rec.globeRadiusPx = r;
                long inside = 0, insidePlanet = 0, outsidePlanet = 0;
                int holes = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    double dx = i % Width + 0.5 - (cx + 0.5), dy = i / Width + 0.5 - (cy + 0.5);
                    double d = Math.Sqrt(dx * dx + dy * dy);
                    bool p = IsPlanet(px[i]);
                    if (d <= r) { inside++; if (p) insidePlanet++; }
                    else if (p) outsidePlanet++;
                    if (d <= r - 3 && !p) holes++;
                }
                rec.globeFill = inside > 0 ? (double)insidePlanet / inside : 0;
                rec.globeSpill = (double)outsidePlanet / planetCount;
                rec.globeHolePixels = holes;
            }
            if (!string.IsNullOrEmpty(_captureDir))
            {
                Directory.CreateDirectory(_captureDir);
                rec.file = Path.Combine(_captureDir, name + ".png");
                File.WriteAllBytes(rec.file, _full.EncodeToPNG());
            }
            _report.captures.Add(rec);
            if (name == "7-x128-in")
            {
                var outShot = _report.captures.FirstOrDefault(c => c.name == "2-x128-out");
                if (outShot != null && _x128Out != null)
                {
                    int differ = 0;
                    for (int i = 0; i < px.Length; i++)
                        if (Math.Abs(px[i].r - _x128Out[i].r) > 8 || Math.Abs(px[i].g - _x128Out[i].g) > 8 || Math.Abs(px[i].b - _x128Out[i].b) > 8) differ++;
                    _report.x128ReturnPixelDifferenceFraction = (double)differ / px.Length;
                }
            }
            if (name == "2-x128-out") _x128Out = px;
            Log($"capture {name}: {rec.distinctColours} colours, luma {rec.meanLuma:0.0} sd {rec.lumaStdDev:0.0}" +
                (space ? Inv($", planet {rec.nonBackgroundFraction:P2}, r {rec.globeRadiusPx:0.0} px, fill {rec.globeFill:0.000}, spill {rec.globeSpill:0.000}, holes {rec.globeHolePixels}") : ""));
        }

        private Color32[] _x128Out;

        /// A pixel that is not the space background (pure black): any channel above 2 of 255.
        private static bool IsPlanet(Color32 c) => c.r > 2 || c.g > 2 || c.b > 2;

        /// The magenta background as read back (tolerant of tonemapping and dithering); no terrain band colour comes near it.
        private static bool IsSentinel(Color32 c) => c.r > 150 && c.b > 150 && c.g < 90;

        /// Two kept frames compared pixel by pixel, with the state each was drawn in.
        private void ComparePair(string what, string a, string b)
        {
            if (!_kept.TryGetValue(a, out var fa) || !_kept.TryGetValue(b, out var fb)) return;
            MarkSelfTestWork();
            var p = new FramePair { what = what, a = a, b = b, framesApart = fb.rec.frameCount - fa.rec.frameCount, secondsApart = fb.rec.realtime - fa.rec.realtime };
            for (int i = 0; i < fa.px.Length; i++)
            {
                int d = Math.Max(Math.Abs(fa.px[i].r - fb.px[i].r), Math.Max(Math.Abs(fa.px[i].g - fb.px[i].g), Math.Abs(fa.px[i].b - fb.px[i].b)));
                if (d > 0) p.differingPixels++;
                if (d > 8) p.over8Pixels++;
                p.maxChannelDifference = Math.Max(p.maxChannelDifference, d);
            }
            p.sameDrawnSet = fa.rec.drawnSetFingerprint == fb.rec.drawnSetFingerprint && fa.rec.planetDrawn == fb.rec.planetDrawn;
            p.sameCameraPose = fa.rec.cameraPosition == fb.rec.cameraPosition && fa.rec.cameraRotation == fb.rec.cameraRotation;
            p.sameClipPlanes = fa.rec.nearClip == fb.rec.nearClip && fa.rec.farClip == fb.rec.farClip && fa.rec.clearFlags == fb.rec.clearFlags;
            _report.framePairs.Add(p);
            Log(Inv($"frames {a} vs {b}: {p.differingPixels} differ, {p.over8Pixels} over 8, max {p.maxChannelDifference}; drawn set same {p.sameDrawnSet}, pose same {p.sameCameraPose}, planes same {p.sameClipPlanes}"));
        }

        /// The planet-frame direction of the inner sphere's point under a screen point, or null when the ray misses it.
        private PlanetVector? PlanetDirectionUnder(Vector2 screen, double innerRadius)
        {
            var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
            double pitch = BrickChunkBootstrap.Pitch, R = _planet.Patch.Radius;
            double ox = ray.origin.x, oy = ray.origin.y, oz = ray.origin.z;
            double dx = ray.direction.x, dy = ray.direction.y, dz = ray.direction.z;
            double cx = -ox, cy = -R * pitch - oy, cz = -oz;
            double dv = cx * dx + cy * dy + cz * dz;
            double disc = innerRadius * innerRadius - (cx * cx + cy * cy + cz * cz - dv * dv);
            if (dv <= 0 || disc < 0) return null;
            double th = dv - Math.Sqrt(disc);
            return _planet.Patch.ToPlanet((ox + th * dx) / pitch, (oy + th * dy) / pitch, (oz + th * dz) / pitch).Normalized();
        }

        /// Stage 2's crack check, in the player: one render with a magenta background (the scene's own background is put back at once),
        /// then every pixel whose ray must meet the planet (it meets the inner sphere, R - 200 m, with the disc inset by 3 px) is
        /// required to be something drawn. A crack at a cube-face edge or an LOD boundary, or a missing tile, shows magenta there.
        /// With hideUnder, the drawn tiles under those screen points are hidden for this one render: the control (it must show holes).
        private CrackRow CrackCheck(string pass, IList<Vector2> hideUnder)
        {
            MarkSelfTestWork();
            var row = new CrackRow
            {
                pass = pass, visualStep = _boot.VisualStep, planetStep = _boot.PlanetStep, altitudeM = _planet.AltitudeM,
                drawn = _planet.Drawn, minLevel = _planet.MinLevelDrawn, maxLevel = _planet.MaxLevelDrawn,
            };
            double pitch = BrickChunkBootstrap.Pitch, R = _planet.Patch.Radius;
            var t = _cam.transform;
            Vector3 C = t.position, F = t.forward, Rt = t.right, Up = t.up;
            double cx = -C.x, cy = -R * pitch - C.y, cz = -C.z; // the planet's centre from the camera (Unity metres)
            double dist = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            double rin = (R - InnerSphereMarginM) * pitch, rout = (R + PlanetTerrain.MaxHeight) * pitch;
            double tanV = Math.Tan(_cam.fieldOfView * Math.PI / 360.0), tanH = tanV * _cam.aspect;
            double inset = MaskInsetPx * 2.0 * tanV / Height; // 3 px of angle at the centre of the view (smaller towards its edges)
            double alphaIn = Math.Asin(Math.Min(1.0, rin / dist)), alphaOut = Math.Asin(Math.Min(1.0, rout / dist));
            double cosIn = alphaIn - inset > 0 ? Math.Cos(alphaIn - inset) : 2.0;
            double cosOut = Math.Cos(Math.Min(Math.PI, alphaOut + inset));
            double vx = cx / dist, vy = cy / dist, vz = cz / dist;
            // This check's own projection of the planet's centre against Unity's (the mask must use the camera Unity renders with).
            double xc = cx * Rt.x + cy * Rt.y + cz * Rt.z, yc = cx * Up.x + cy * Up.y + cz * Up.z, zc = cx * F.x + cy * F.y + cz * F.z;
            if (zc > 0)
            {
                double mx = (xc / zc / tanH + 1) * Width / 2, my = (yc / zc / tanV + 1) * Height / 2;
                var u = _cam.WorldToScreenPoint(new Vector3(0f, (float)(-R * pitch), 0f));
                row.centreScreenErrorPx = Math.Sqrt((mx - u.x) * (mx - u.x) + (my - u.y) * (my - u.y));
            }
            else row.centreScreenErrorPx = -1;

            var hidden = new List<PlanetCellId>();
            if (hideUnder != null)
                foreach (var sp in hideUnder)
                {
                    var dir = PlanetDirectionUnder(sp, rin);
                    if (!dir.HasValue) continue;
                    var id = _planet.HideDrawnTileAt(dir.Value);
                    if (id.HasValue && !hidden.Contains(id.Value)) hidden.Add(id.Value);
                }
            var flags = _cam.clearFlags;
            var background = _cam.backgroundColor;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = SentinelColour;
            RenderFrame();
            _cam.clearFlags = flags;
            _cam.backgroundColor = background;
            foreach (var id in hidden) _planet.ShowDrawnTile(id);
            row.hiddenTiles = string.Join("; ", hidden.Select(h => h.ToString()));
            var px = ReadFull();
            bool full = true;
            var faces = new HashSet<int>();
            for (int y = 0; y < Height; y++)
            {
                double sy = (2.0 * (y + 0.5) / Height - 1.0) * tanV;
                for (int x = 0; x < Width; x++)
                {
                    double sx = (2.0 * (x + 0.5) / Width - 1.0) * tanH;
                    double dx = F.x + sx * Rt.x + sy * Up.x, dy = F.y + sx * Rt.y + sy * Up.y, dz = F.z + sx * Rt.z + sy * Up.z;
                    double inv = 1.0 / Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    dx *= inv; dy *= inv; dz *= inv;
                    double cos = dx * vx + dy * vy + dz * vz;
                    bool must = cos > cosIn;
                    bool s = IsSentinel(px[y * Width + x]);
                    if (s) row.sentinelPixels++;
                    if (must) { row.mustBePlanetPixels++; if (s) row.holePixels++; }
                    else full = false;
                    if (cos < cosOut && !s) row.outsideNonSentinelPixels++;
                    if (must && (x & 3) == 0 && (y & 3) == 0)
                    {
                        double dv = cos * dist;
                        double th = dv - Math.Sqrt(Math.Max(0, rin * rin - (dist * dist - dv * dv)));
                        faces.Add(PlanetMapping.OwningFace(_planet.Patch.ToPlanet((C.x + th * dx) / pitch, (C.y + th * dy) / pitch, (C.z + th * dz) / pitch)));
                    }
                }
            }
            row.fullFrame = full;
            row.facesInView = faces.Count;
            return row;
        }

        // ------------------------------------------------------------------ finish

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
