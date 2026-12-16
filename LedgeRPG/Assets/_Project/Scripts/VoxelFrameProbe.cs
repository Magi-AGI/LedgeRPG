using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Magi.LedgeRPG
{
    /// Round 38 (the owner: "minimize those freezes ... a nice steady framerate of say 30 fps"): non-invasive per-frame phase timings
    /// of the cube planet demo. The demo calls Begin at the top of its Update, Mark at each phase boundary and End after its last
    /// phase; the render pipeline's own begin/end events add the render's CPU time. A completed frame's record holds the interval
    /// from its Begin to the next frame's Begin (the player's real cadence), the milliseconds of each phase, the render's, and the
    /// garbage collections that ran. The current phase and the frame's start are readable from another thread (the watchdog).
    /// Pure C# (the .NET tests link this file); with nobody reading the records it costs a few timestamp reads a frame.
    public static class VoxelFrameProbe
    {
        public const int Input = 0, ViewKeys = 1, Camera = 2, TerrainDecide = 3, TerrainCollect = 4, TerrainFill = 5, TerrainBook = 6,
                         PointerRay = 7, PointerFar = 8, PointerPick = 9, PointerPlan = 10, ClickPhase = 11, Walk = 12, Overlays = 13,
                         LabelsHud = 14, PhaseCount = 15;
        public static readonly string[] Names =
        {
            "input", "view keys", "camera", "terrain: decide", "terrain: collect faces", "terrain: fill meshes", "terrain: bookkeeping",
            "pointer: ray", "pointer: far ground", "pointer: pick and target", "pointer: route plan", "click", "walk", "overlays",
            "labels and HUD",
        };

        public sealed class FrameRecord
        {
            public long Index;
            public double IntervalMs;                       // Begin of this frame to Begin of the next (the cadence)
            public double UpdateMs;                         // Begin to End (the demo's Update)
            public double RenderMs;                         // the render pipeline's begin to end events inside this frame
            public readonly double[] PhaseMs = new double[PhaseCount];
            public int GcCollections;
            public double StartSeconds;                     // since the probe's clock started
            public int Zoom = -1, Level = -1, Faces = -1;   // the camera level, the drawn level and the drawn faces (Note)
            public double ExternalMs;                       // round 38 review: other scripts' timed work inside this frame's interval (External)
        }

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static long _frameStart, _phaseStart, _renderStart, _lastEnd;
        private static int _gcAtStart;
        private static FrameRecord _open;
        private static readonly object Gate = new object();
        private static readonly List<FrameRecord> Done = new List<FrameRecord>();

        /// What the main thread is building now (set by the demo before a terrain build; the watchdog writes it with a long frame).
        public static volatile string Detail = "";
        /// Recording completed frames (false: only the phase and the frame start are kept, for the watchdog).
        public static bool Recording;
        /// The phase the main thread is in now, -1 between frames (read by the watchdog thread).
        public static volatile int CurrentPhase = -1;
        private static long _currentStartTicks;
        private static long _frameIndex;
        public static long FrameIndex => Interlocked.Read(ref _frameIndex);
        /// The tick (Stopwatch) the current frame's Update began at; 0 between frames.
        public static long CurrentFrameStartTicks => Interlocked.Read(ref _currentStartTicks);
        public static double Seconds => Clock.Elapsed.TotalSeconds;
        public static double MsSince(long ticks) => (Clock.ElapsedTicks - ticks) * 1000.0 / Stopwatch.Frequency;
        public static long Now => Clock.ElapsedTicks;

        public static void Begin()
        {
            long now = Clock.ElapsedTicks;
            if (_open != null)
            {
                _open.IntervalMs = (now - _frameStart) * 1000.0 / Stopwatch.Frequency;
                _open.GcCollections = GC.CollectionCount(0) - _gcAtStart;
                if (Recording) lock (Gate) { if (Done.Count < 200_000) Done.Add(_open); }
            }
            _frameStart = now; _phaseStart = now; _gcAtStart = GC.CollectionCount(0);
            long index = Interlocked.Increment(ref _frameIndex);
            _open = new FrameRecord { Index = index, StartSeconds = now / (double)Stopwatch.Frequency };
            Interlocked.Exchange(ref _currentStartTicks, now);
            CurrentPhase = Input;
        }

        /// Close the current phase and open `next`.
        public static void Mark(int next)
        {
            if (_open == null) return;
            long now = Clock.ElapsedTicks;
            int p = CurrentPhase;
            if (p >= 0 && p < PhaseCount) _open.PhaseMs[p] += (now - _phaseStart) * 1000.0 / Stopwatch.Frequency;
            _phaseStart = now;
            CurrentPhase = next;
        }

        /// The frame's context, for reading its record later (the demo calls it before End).
        public static void Note(int zoom, int level, int faces) { if (_open != null) { _open.Zoom = zoom; _open.Level = level; _open.Faces = faces; } }

        public static void End()
        {
            if (_open == null) return;
            Mark(-1);
            long now = Clock.ElapsedTicks;
            _open.UpdateMs = (now - _frameStart) * 1000.0 / Stopwatch.Frequency;
            _lastEnd = now;
            Interlocked.Exchange(ref _currentStartTicks, 0);
        }

        /// Round 38 review: time another script spent inside the current frame's interval (the Wheel overlay's Update and its rebuild,
        /// which run outside the demo's phases and were otherwise only the frame's unexplained rest). Whatever the scripts' order, the
        /// open record is the frame whose interval holds that work: it is closed at the next Begin.
        public static void External(double ms) { if (_open != null && ms > 0) _open.ExternalMs += ms; }

        public static void RenderBegin() => _renderStart = Clock.ElapsedTicks;
        public static void RenderEnd() { if (_open != null && _renderStart != 0) _open.RenderMs += (Clock.ElapsedTicks - _renderStart) * 1000.0 / Stopwatch.Frequency; _renderStart = 0; }

        /// Completed frames recorded so far (a copy); Take clears them.
        public static List<FrameRecord> Take()
        {
            lock (Gate) { var list = new List<FrameRecord>(Done); Done.Clear(); return list; }
        }
    }

    /// Round 38: the statistics the owner's frame-rate target is judged by - from the actual intervals, never an average alone.
    public static class FrameStats
    {
        public const double MissMs = 1000.0 / 30.0;     // a frame slower than 30 per second
        public const double StallMs = 250.0;            // a pause a hand on the mouse feels as a freeze

        public sealed class Summary
        {
            public int Frames;
            public double SampleSeconds, MeanMs, P50Ms, P95Ms, P99Ms, WorstMs, FpsFromMedian;
            public int Misses, Stalls;
            public string Text() => Frames == 0 ? "no frames" :
                $"{Frames} frames over {SampleSeconds:0.00} s: p50 {P50Ms:0.0} ms, p95 {P95Ms:0.0}, p99 {P99Ms:0.0}, worst {WorstMs:0.0} (mean {MeanMs:0.0}); " +
                $"over {MissMs:0.0} ms (below 30 per second) {Misses}; over {StallMs:0} ms (stalls) {Stalls}";
        }

        /// Nearest-rank percentile of an ascending array (q in 0..1).
        public static double Percentile(double[] sorted, double q)
        {
            if (sorted.Length == 0) return double.NaN;
            int rank = (int)Math.Ceiling(q * sorted.Length);
            return sorted[Math.Max(0, Math.Min(sorted.Length - 1, rank - 1))];
        }

        public static Summary Of(IReadOnlyList<double> intervalsMs)
        {
            var s = new Summary { Frames = intervalsMs.Count };
            if (intervalsMs.Count == 0) return s;
            var a = new double[intervalsMs.Count];
            double sum = 0;
            for (int i = 0; i < a.Length; i++) { a[i] = intervalsMs[i]; sum += a[i]; if (a[i] > MissMs) s.Misses++; if (a[i] > StallMs) s.Stalls++; }
            Array.Sort(a);
            s.SampleSeconds = sum / 1000.0; s.MeanMs = sum / a.Length;
            s.P50Ms = Percentile(a, 0.50); s.P95Ms = Percentile(a, 0.95); s.P99Ms = Percentile(a, 0.99); s.WorstMs = a[a.Length - 1];
            s.FpsFromMedian = 1000.0 / s.P50Ms;
            return s;
        }
    }
}
