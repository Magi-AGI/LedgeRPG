using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Magi.LedgeRPG
{
    /// Round 38: a frame watchdog for bounded reproductions. With `--frame-watchdog <file>` a background thread watches the demo's
    /// frame (VoxelFrameProbe): a frame still running after ReportMs is written to the file (one line per second it lasts, with the
    /// phase the main thread is in), so a freeze names its own hot path without a debugger. `--frame-watchdog-kill-s N` ends THIS
    /// process when one frame has run N seconds (the record is written first), so a hung run never lingers. Nothing else changes.
    public sealed class VoxelFrameWatchdog : MonoBehaviour
    {
        public const string FlagArg = "--frame-watchdog", KillArg = "--frame-watchdog-kill-s";
        public const double ReportMs = 1000.0;
        private static string _path;
        private static double _killSeconds;
        private static Thread _thread;
        private static volatile bool _stop;
        public static int LongFrames { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, FlagArg);
            if (i < 0) return;
            Start(i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : null, ArgDouble(args, KillArg, 0));
        }

        private static double ArgDouble(string[] args, string name, double fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length && double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : fallback;
        }

        /// Starts the watchdog thread (once); `path` may be null (log only), `killSeconds` 0 never ends the process.
        public static void Start(string path, double killSeconds)
        {
            if (_thread != null) return;
            _path = path; _killSeconds = killSeconds;
            if (!string.IsNullOrEmpty(_path)) { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))); File.AppendAllText(_path, $"{{\"event\":\"start\",\"killSeconds\":{killSeconds}}}\n"); }
            _thread = new Thread(Watch) { IsBackground = true, Name = "VoxelFrameWatchdog" };
            _thread.Start();
            UnityEngine.Debug.Log($"[FrameWatchdog] watching frames longer than {ReportMs:0} ms" + (killSeconds > 0 ? $"; ends the process after {killSeconds:0} s in one frame" : ""));
        }

        private void OnApplicationQuit() => _stop = true;

        private static void Watch()
        {
            long reportedFrame = -1; int reportedSecond = 0;
            while (!_stop)
            {
                Thread.Sleep(25);
                long start = VoxelFrameProbe.CurrentFrameStartTicks;
                if (start == 0) continue;
                long frame = VoxelFrameProbe.FrameIndex;
                double ms = VoxelFrameProbe.MsSince(start);
                if (ms < ReportMs) continue;
                int second = (int)(ms / 1000.0);
                if (frame == reportedFrame && second <= reportedSecond) continue;
                if (frame != reportedFrame) LongFrames++;
                reportedFrame = frame; reportedSecond = second;
                int phase = VoxelFrameProbe.CurrentPhase;
                string name = phase >= 0 && phase < VoxelFrameProbe.PhaseCount ? VoxelFrameProbe.Names[phase] : "between phases";
                string detail = (VoxelFrameProbe.Detail ?? "").Replace("\"", "'");
                string line = $"{{\"event\":\"long-frame\",\"frame\":{frame},\"ms\":{ms:0},\"phase\":\"{name}\",\"t\":{VoxelFrameProbe.Seconds:0.0},\"detail\":\"{detail}\"}}";
                try { if (!string.IsNullOrEmpty(_path)) File.AppendAllText(_path, line + "\n"); } catch { }
                UnityEngine.Debug.Log("[FrameWatchdog] " + line);
                if (_killSeconds > 0 && ms >= _killSeconds * 1000.0)
                {
                    try { if (!string.IsNullOrEmpty(_path)) File.AppendAllText(_path, $"{{\"event\":\"kill\",\"frame\":{frame},\"ms\":{ms:0},\"phase\":\"{name}\"}}\n"); } catch { }
                    Process.GetCurrentProcess().Kill();
                }
            }
        }
    }
}
