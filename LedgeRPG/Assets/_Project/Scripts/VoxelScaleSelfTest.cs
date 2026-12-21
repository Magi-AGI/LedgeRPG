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

namespace Magi.LedgeRPG
{
    /// LANE 3: the in-player test of the scale bars (VoxelScaleBar, VoxelScales). Hidden runs only; never in a command for the owner.
    ///
    /// Flags: --lane3-scales-selftest VIEW and --lane3-scales-selftest-out FILE, beside --cube-planet --scaled --lane3-scales. VIEW:
    ///   fresh  - a fresh start (no --lane3-travel), both followers locked:
    ///            the wheel out from camera level 0 to the order cap and back, one detent at a time (GAME and TIME at every decimal
    ///            boundary; VISUAL's tape at every detent); the wheel's approach to a level and back at camera level 13, mid-scroll frame;
    ///            what VISUAL drives (drawn and ordered hexes) and the order inside the highlighted hex at camera levels 11, 13, 14 and 17;
    ///            an order, then six GAME presses with the pointer back on the same ground each time (hexes, target, highlight, preview,
    ///            order forecast and walk compared whole); TIME +, Enter; the wheel across 13 -> 14 and back with one follower locked and
    ///            the other unlocked, both ways; a right-click on the panel; VISUAL's - and +;
    ///   launch - with --lane3-travel 3600: TIME starts unlocked, marked as the launch's, while GAME follows the view; the wheel across
    ///            13 -> 14; TIME locked and unlocked again; Enter;
    ///   budget - the owner's report of 2026-12-20 (a far order moving in one turn after zooming out and back in): the turn's movement
    ///            after the wheel's round trip without and with an End Turn out there, an order in flight across a round trip, TIME
    ///            unlocked, and one 1 m/s rate at three TIME values; every number in the report's `budget` rows;
    ///   playback - how long each walk's picture plays (the approved TIME-paced playback): TIME locked at several camera levels, TIME
    ///            high at camera 0, TIME low at a coarse view, 1 h and 2 h at a fixed camera level, a zoom and a retime during a picture,
    ///            a joined walk; every walk timed (seconds and frames) and the walker's whole state recorded in the `playback` rows;
    ///   reach - (measurement only) what playback cannot reach: a whole 1 h and 2 h turn's reach shown at camera level 0 (the route given
    ///            from a coarse view), live mode (L) under the scale bars, and TIME at the top of its ladder at camera 0 (an arrival).
    /// Every panel button is clicked through the real pointer path (a virtual mouse: the panel's own Update sees the press, and so does
    /// the demo's, which must ignore it). The zoom is the real wheel (virtual scroll events, one detent at a time). Turns end by the
    /// demo's own Enter. Frames are saved (full view and the panel alone) when there is a graphics device and a report path.
    public sealed class VoxelScaleSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--lane3-scales-selftest", OutArg = "--lane3-scales-selftest-out";
        private const string LogPrefix = "[ScaleSelfTest] ";
        private const float ReadySeconds = 120f, SettleSeconds = 60f, LimitSeconds = 420f;
        /// The decimal boundary crossed with one follower locked: camera levels 13 -> 14 (n 3 -> 4, 1 h 40 min -> 16 h 40 min; the .NET
        /// record view-bands.txt). The full sweep crosses all seven up to the order cap (3, 6, 9, 13, 16, 19 and 23 -> +1).
        public const int Below = 13, Above = 14;
        public const int SweepTop = 24;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        [Serializable] public class Row { public string label, walker, scales, panel; public int camera; }
        [Serializable] public class Report
        {
            public string result = "RUNNING", failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, view, body, boundary;
            public int exitCode, panelClicks, wheelDetents;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<Row> rows = new List<Row>();
            public List<string> frames = new List<string>();
            public List<string> clicks = new List<string>();
            public List<string> sweep = new List<string>();
            public List<string> hexes = new List<string>();
            public List<string> gameIsolation = new List<string>();
            public List<BudgetRow> budget = new List<BudgetRow>();
            public List<PlaybackRow> playback = new List<PlaybackRow>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        private readonly Report _report = new Report();
        private string _outPath, _view, _exception;
        private bool _finished, _manualPump, _pumpPending, _aimed;
        private Vector2 _aimPoint;
        private VoxelPlanetDemo _demo;
        private VoxelScaleBar _bar;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private readonly List<string> _leaks = new List<string>();
        private static readonly Vector2 Parked = new Vector2(-10f, -10f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, FlagArg);
            if (i < 0) return; // every other launch: nothing happens
            var go = new GameObject(nameof(VoxelScaleSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<VoxelScaleSelfTest>();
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

        /// The walker's state that no scale change may touch: everything but the length of the turns still to begin.
        private string Walk()
        {
            var w = _demo.Walker;
            string point = w.TryTravelPoint(out double x, out double y, out double z)
                ? x.ToString("R", CultureInfo.InvariantCulture) + " " + y.ToString("R", CultureInfo.InvariantCulture) + " " + z.ToString("R", CultureInfo.InvariantCulture)
                : "on a cell";
            return $"pos {w.Position} turn {w.Turn} this turn {w.CurrentTurnSeconds} s budget {w.BudgetDm} spent {w.SpentDm} total {w.TotalSpentDm} steps {w.Steps} " +
                   $"clock {w.SimulatedSeconds} s order {w.Order.Count}{(w.HasOrder ? " to " + w.Destination : "")} into {w.IntoStepDm} point {point}";
        }

        private string Route() => string.Join(",", _demo.Walker.Order.Select(c => c.ToString()));

        /// The unit's movement alone: where it is, how far into its step, what it has walked in all, its order - what no change of TIME may move.
        private string Moved()
        {
            var w = _demo.Walker;
            return $"pos {w.Position} into {w.IntoStepDm} total {w.TotalSpentDm} steps {w.Steps} turn {w.Turn} clock {w.SimulatedSeconds} order {w.Order.Count}{(w.HasOrder ? " to " + w.Destination : "")}";
        }

        private string _movedAfter6 = "";
        private string moved0After6() => _movedAfter6;

        private void Record(string label)
        {
            _report.rows.Add(new Row { label = label, walker = _demo.Walker.StateKey(), scales = _bar.StateLine(), panel = _bar.Shown, camera = _demo.ZoomLevel });
            StepLog($"{label}: {_bar.StateLine()} | panel: {_bar.Shown}");
        }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            _report.unityVersion = Application.unityVersion;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            _report.boundary = $"camera level {Below} -> {Above}";
            if (_view != "fresh" && _view != "launch" && _view != "budget" && _view != "playback" && _view != "reach") { Finish(2, FlagArg + " needs a view after it: fresh, launch, budget, playback or reach (got '" + _view + "')"); yield break; }
            while (_demo == null || !_demo.Ready)
            {
                if (Time.realtimeSinceStartup > ReadySeconds) { Finish(3, $"no cube planet was ready after {ReadySeconds:0} s"); yield break; }
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                yield return null;
            }
            _report.body = _demo.Planet.BodyLabel;
            float until = Time.realtimeSinceStartup + 30f;
            while ((VoxelScaleBar.Current == null || !VoxelScaleBar.Current.Ready) && Time.realtimeSinceStartup < until) yield return null;
            _bar = VoxelScaleBar.Current;
            if (_bar == null || !_bar.Ready) { Finish(1, "the scale bars did not start (is " + VoxelScaleBar.FlagArg + " in the launch?)"); yield break; }
            yield return InputSetUp();
            SetUpFrames();
            if (_view == "fresh") yield return Fresh(); else if (_view == "budget") yield return Budget(); else if (_view == "playback") yield return Playback(); else if (_view == "reach") yield return Reach(); else yield return Launch();
            if (_finished) yield break;
            Add("P1 every panel click was the panel's: none ordered, cancelled or selected anything on the map, or changed the demo's message, and each was taken by the button under it",
                _leaks.Count == 0 && _report.panelClicks > 0, _leaks.Count == 0 ? $"{_report.panelClicks} clicks" : string.Join("; ", _leaks));
            Conclude();
        }

        // ------------------------------------------------------------------ VIEW fresh

        private IEnumerator Fresh()
        {
            var w = _demo.Walker;
            var s = _bar.Scales;
            Add("F1 a fresh start: GAME and TIME locked to the view (n 0, 6 s at camera level 0); the unit travels by distance, and its first turn is as long as before (6 s, 6 m)",
                s.Game.Locked && s.Time.Locked && s.LaunchSeconds == 0 && _demo.ZoomLevel == 0 && s.GameScale(0) == 0 && w.TravelMode && w.Turn == 1 &&
                w.CurrentTurnSeconds == VoxelLedger.TurnSeconds(0) && w.BudgetDm == VoxelLedger.TurnBudgetDm(0) && w.SpentDm == 0 && w.SimulatedSeconds == 0 &&
                Count(_bar.Shown, "UNLOCKED") == 0 && Count(_bar.Shown, "LOCKED") == 2 && _bar.Shown.Contains("SOURCE: the scroll wheel") &&
                _bar.Shown.Contains(VoxelScales.GameText(0)) && _bar.Shown.Contains(VoxelScales.GameGoverns),
                $"{_bar.StateLine()} | {_bar.Shown}");
            Record("fresh start");

            // ---- the wheel out from 0 to the order cap and back, both followers locked, one detent at a time
            yield return Sweep(+1, SweepTop);
            yield return Sweep(-1, 0);
            Add("W1 both locked, at every one of the detents out to camera level 24 and back: GAME is the power of ten of TIME's turn (TIME = 6 x 10^GAME s), both the view's, the turn IN PROGRESS lasts that TIME too (its budget 10 dm a second of it), and the panel shows both",
                _syncWrong.Count == 0 && _sweepDetents > 150, _syncWrong.Count == 0 ? $"{_sweepDetents} detents, {_levelSwitches} level switches" : string.Join("; ", _syncWrong.Take(6)));
            Add("W2 at each of the seven decimal boundaries (3, 6, 9, 13, 16, 19, 23 -> +1), out and back in, GAME and TIME stepped by exactly one power of ten in the same detent; between them neither moved",
                _decimalWrong.Count == 0 && _decimalOut == 7 && _decimalIn == 7 && _levelSwitches == 2 * SweepTop,
                _decimalWrong.Count == 0 ? $"decimal steps out {_decimalOut}, in {_decimalIn}; level switches {_levelSwitches}" : string.Join("; ", _decimalWrong.Take(6)));
            Add("V1 VISUAL's tape, at every detent both ways: the wheel moved exactly a quarter level in the scroll direction, the needle showed it, the level switched only where the tape marked it (one step after the panel said one was left), and every tick moved by the same quarter level across a switch as elsewhere (no jump)",
                _tapeWrong.Count == 0 && _sweepDetents > 150, _tapeWrong.Count == 0 ? $"{_sweepDetents} detents, {_ticksCompared} tick moves compared" : string.Join("; ", _tapeWrong.Take(6)));

            // ---- the approach to a level and back, at camera level 13, with a frame mid-scroll
            _demo.SetZoom(Below);
            yield return Settle();
            var approach = new List<string>();
            bool approachOk = _demo.ZoomTarget == Below;
            (int dir, double wheel, int level, string next)[] script =
            {
                (-1, 12.75, 13, "to 12: 2"), (-1, 12.50, 13, "to 12: 1"), (+1, 12.75, 13, "to 12: 2"), (+1, 13.00, 13, "to 12: 3"),
                (-1, 12.75, 13, "to 12: 2"), (-1, 12.50, 13, "to 12: 1"), (-1, 12.25, 12, "to 13: 2 wheel steps"), (+1, 12.50, 12, "to 13: 1 wheel step"),
                (+1, 12.75, 13, "to 12: 2"),
            };
            for (int i = 0; i < script.Length; i++)
            {
                var e = script[i];
                QueueMouse(Parked, false, scroll: e.dir < 0 ? 1f : -1f); yield return Frames(1);
                QueueMouse(Parked, false); yield return Frames(1);
                _report.wheelDetents++;
                bool ok = _demo.ZoomTarget == e.wheel && _demo.ZoomLevel == e.level && _bar.TapeWheel == e.wheel && _bar.TapeLevel == e.level && _bar.Shown.Contains(e.next);
                approach.Add($"{(e.dir < 0 ? "in " : "out")} -> wheel {_demo.ZoomTarget:0.00} level {_demo.ZoomLevel} | tape {_bar.TapeTicksShown} | {(ok ? "as expected" : "EXPECTED wheel " + e.wheel + " level " + e.level + " '" + e.next + "'")}");
                approachOk &= ok;
                if (i == 1) yield return Capture("scales-3-mid-scroll"); // half way from 13 toward 12, one step before the switch
            }
            _report.sweep.AddRange(approach.Select(a => "approach at 13: " + a));
            Add("V2 at camera level 13 the wheel's approach shows before the switch: scrolling in, the needle advanced 12.75, 12.50 with 'to 12: 2', '1' and no switch; scrolling out it unwound to 13.00 ('to 12: 3'); scrolling in again it switched to 12 at the marked step; scrolling out it came back to 13 at its own mark",
                approachOk, string.Join(" || ", approach));
            yield return Wheel(Below);

            // ---- what VISUAL drives, and the order inside the highlighted hex, at four camera levels
            var probe = new Vector2(640f + 170f, 360f - 110f);
            var outlined = new Dictionary<int, int>();
            var hexWrong = new List<string>();
            foreach (int k in new[] { 11, Below, Above, 17 })
            {
                _demo.SetZoom(k);
                yield return Settle();
                yield return OutlinesDone();
                QueueMouse(probe, false); yield return Frames(6);
                int drawn = _demo.DrawnLevel, order = _demo.RouteLevelNow;
                var hex = _demo.HoverHex; var target = _demo.HoverTarget;
                double off = double.NaN;
                if (hex.HasValue && target.HasValue)
                {
                    VoxelPlanet.FloorPoint(hex.Value, out double hx, out double hy, out double hz);
                    VoxelPlanet.FloorPoint(target.Value, out double tx, out double ty, out double tz);
                    off = Math.Sqrt((hx - tx) * (hx - tx) + (hy - ty) * (hy - ty) + (hz - tz) * (hz - tz));
                }
                double edge = VoxelPlanet.CubeEdge(drawn);
                bool same = hex.HasValue && target.HasValue && hex.Value == target.Value;
                bool inside = !double.IsNaN(off) && off <= edge;
                string words = VoxelScales.HexesText(drawn, _demo.OutlinedHexes, order);
                bool ok = drawn == VoxelZoom.DrawnLevel(_demo.Planet, k) && order == VoxelRoute.RouteLevel(_demo.Planet, k) && hex.HasValue && hex.Value.Level == drawn &&
                          target.HasValue && target.Value.Level == order && (drawn == order ? same : inside) && _bar.Shown.Contains(words);
                outlined[k] = _demo.OutlinedHexes;
                string line = $"camera {k}: drawn L{drawn} ({VoxelLedger.Metres(VoxelLedger.HexWidthM(drawn) * 10)} hexes), orders L{order}, outlined {_demo.OutlinedHexes}; highlight {hex}, order target {target}; " +
                              $"{(drawn == order ? (same ? "the target IS the highlighted hex" : "the target is NOT the highlighted hex") : $"the target is {off / 1000.0:0.###} km from the hex's centre (cube edge {edge / 1000.0:0.###} km): {(inside ? "inside" : "OUTSIDE")}")}; panel '{words}'";
                _report.hexes.Add(line);
                if (!ok) hexWrong.Add(line);
                QueueMouse(Parked, false); yield return Frames(2);
            }
            Add("H1 VISUAL drives the hexes: at camera levels 11, 13, 14 and 17 the drawn hexes and the order cells are the view's own (L10/10, L11/10, L12/12, L14/14), the outlined count changes with the level, and the VISUAL bar names them",
                hexWrong.Count == 0 && outlined.Values.Distinct().Count() > 1, string.Join(" || ", _report.hexes));
            Add("H2 the order target lies in the highlighted hex at every one of those levels: it IS that hex where the two levels match (11, 14, 17), and inside it at 13 (the old mismatch with GAME set apart from the view is gone: GAME no longer touches the hexes)",
                hexWrong.Count == 0, hexWrong.Count == 0 ? $"{_report.hexes.Count} levels" : string.Join(" || ", hexWrong));

            // ---- camera level 13, locked: the frame, Enter, an order
            _demo.SetZoom(Below);
            yield return Settle();
            Add($"F2 locked at camera level {Below}: GAME n 3 (x1,000) and TIME 1 h 40 min, both the view's, shown with their units",
                s.GameScale(Below) == 3 && w.TravelTurnSeconds == 6000 && _bar.Shown.Contains("n 3  ·  x1,000 (10^3)") && _bar.Shown.Contains("1 h 40 min a turn  ·  6,000 m") &&
                Count(_bar.Shown, "follows the view") == 2 && _bar.Shown.Contains("in step with TIME"), $"{_bar.StateLine()} | {_bar.Shown}");
            yield return OutlinesDone(); yield return Capture("scales-1-locked");
            Record("locked at camera level 13");
            yield return Press(Key.Enter);
            Add("F3 Enter: turn 2 lasts TIME's 6,000 s (60,000 dm at 1 m/s); the clock added turn 1's own length, which had followed TIME to 6,000 s at camera level 13 (nothing walked in it)",
                w.Turn == 2 && w.CurrentTurnSeconds == 6000 && w.BudgetDm == 60000 && w.SpentDm == 0 && w.SimulatedSeconds == 6000, Walk());
            // the hex drawn 40 km east (level 11 here) and what a click on it orders (the demo's own OrderTargetOf: the level-10 cell at its middle)
            var hex1 = TargetAt(_demo.DrawnLevel, 40_000);
            var target1 = hex1.HasValue ? _demo.OrderTargetOf(hex1.Value) : null;
            if (!target1.HasValue) { Add("F4 a target 40 km east", false, "none"); yield break; }
            yield return PointAt(target1.Value);
            var plan1 = _demo.HoverPlan;
            bool previewed = _aimed && plan1 != null && plan1.Ok && plan1.To == target1.Value;
            int issued = w.OrdersIssued;
            if (_aimed) { QueueMouse(_aimPoint, true); yield return Frames(1); QueueMouse(_aimPoint, false); yield return Frames(3); }
            QueueMouse(Parked, false); yield return Frames(2);
            Add("F4 a ground click at camera level 13 orders the level-10 cell there (the view's order level); turn 2 walks its own 60,000 dm",
                previewed && plan1.RouteLevel == 10 && w.OrdersIssued == issued + 1 && w.HasOrder && w.SpentDm == 60000 &&
                _demo.LastMessage.StartsWith("Order to " + target1.Value + ":", StringComparison.Ordinal),
                $"plan to {(plan1 != null ? plan1.To.ToString() : "none")} over level {(plan1 != null ? plan1.RouteLevel : -1)}; {Walk()}; the demo says: {_demo.LastMessage}");
            if (!w.HasOrder) yield break;

            // ---- six GAME presses, the pointer back on the same ground after each: nothing VISUAL drives, and nothing of the walk, moves
            yield return RestOn(probe);
            string baseline = Snapshot();
            long turnLength = w.TravelTurnSeconds;
            var expectGame = new (string button, bool locked, int n)[]
            {
                ("game+", false, 4), ("game+", false, 5), ("game-", false, 4), ("game-lock", true, 3), ("game-lock", false, 3), ("game-", false, 2),
            };
            var gameWrong = new List<string>();
            int presses = 0;
            foreach (var e in expectGame)
            {
                yield return Click(e.button);
                yield return RestOn(probe);
                presses++;
                string now = Snapshot();
                bool ok = s.Game.Locked == e.locked && s.GameScale(Below) == e.n && now == baseline && w.TravelTurnSeconds == turnLength && _bar.Shown.Contains(VoxelScales.GameText(e.n));
                _report.gameIsolation.Add($"after {e.button}: GAME {(s.Game.Locked ? "locked" : "unlocked")} n {s.GameScale(Below)}; state {(now == baseline ? "IDENTICAL" : "CHANGED: " + now)}");
                if (!ok) gameWrong.Add($"after {e.button}: {_bar.StateLine()} | {(now == baseline ? "state identical" : "state changed")}");
                if (presses == 2) yield return OutlinesDone(); yield return Capture("scales-2-game-unlocked");
            }
            _report.gameIsolation.Insert(0, "baseline: " + baseline);
            Add("G1 six GAME presses (+, +, -, lock, unlock, -) each set GAME as the rules say (4, 5, 4, locked 3, held 3, 2), and after each the hexes drawn and ordered, the outlined count, the highlight, the order target, the preview's route and turn stops, the order's forecast and the walk were byte-identical to before; TIME and the turn length did not move",
                gameWrong.Count == 0, gameWrong.Count == 0 ? $"6 presses; one {baseline.Length}-character state compared each time" : string.Join(" || ", gameWrong));
            Record("after the GAME presses");
            yield return Click("game-lock"); // back to locked: n 3 at camera level 13

            // ---- TIME +: the turn in progress keeps its budget; Enter starts the next at TIME's value
            string moved0 = Moved();
            long spent0 = w.SpentDm;
            yield return Click("time+");
            Add("F5 TIME + unlocks TIME alone and holds the next step up, 2 h; GAME stays locked at n 3; the turn in progress takes the 2 h too (72,000 dm: the 60,000 walked stay spent, 12,000 left) and the unit does not move",
                !s.Time.Locked && s.Game.Locked && s.GameScale(Below) == 3 && w.TravelTurnSeconds == 7200 && w.CurrentTurnSeconds == 7200 && w.BudgetDm == 72000 &&
                w.SpentDm == spent0 && w.RemainingDm == 72000 - spent0 && Moved() == moved0 && _bar.Shown.Contains("2 h a turn  ·  7,200 m") && _bar.Shown.Contains("set by you"),
                $"{_bar.StateLine()} | {_bar.Shown}");
            long total = w.TotalSpentDm, left5 = w.RemainingDm;
            yield return Press(Key.Enter);
            Add("F6 Enter: the order walks what turn 2 still had (12,000 dm) and then turn 3's 7,200 s (72,000 dm); the clock added turn 2's own 7,200 s",
                w.Turn == 3 && w.CurrentTurnSeconds == 7200 && w.BudgetDm == 72000 && w.SimulatedSeconds == 6000 + 7200 && w.TotalSpentDm - total == left5 + 72000 && left5 == 12000 && w.HasOrder,
                Walk());
            Record("turn 3");
            _movedAfter6 = Moved();

            // ---- the wheel across 13 -> 14 with GAME locked and TIME unlocked, and back with them swapped
            string before = Walk();
            yield return Wheel(Above);
            Add($"F7 the wheel out across {Below} -> {Above} with GAME locked and TIME unlocked: GAME follows the view to n 4, TIME stays 2 h; the turn and the walk untouched",
                _demo.ZoomLevel == Above && s.GameScale(Above) == 4 && w.TravelTurnSeconds == 7200 && Walk() == before && _bar.Shown.Contains("n 4  ·  x10,000 (10^4)") &&
                _bar.Shown.Contains("2 h a turn"), $"{_bar.StateLine()} | {_bar.Shown}");
            yield return Click("game-lock");
            yield return Click("time-lock");
            Add("F8 GAME's lock unlocks it at the n it showed (4); TIME's lock re-syncs it to the view's 16 h 40 min at camera level 14, and the turn in progress with it (600,000 dm; the 72,000 walked stay spent); the unit does not move",
                !s.Game.Locked && s.GameScale(Above) == 4 && s.Time.Locked && w.TravelTurnSeconds == 60000 && w.CurrentTurnSeconds == 60000 && w.BudgetDm == 600000 &&
                w.SpentDm == 72000 && Moved() == moved0After6(), _bar.StateLine());
            yield return Wheel(Below);
            Add($"F9 the wheel back across {Above} -> {Below} with GAME unlocked and TIME locked: TIME follows the view to 1 h 40 min, GAME stays n 4 (the view's is 3); the turn in progress comes back down but not under the 2 h it has walked (72,000 dm, 0 left), and the panel says so; the unit does not move",
                _demo.ZoomLevel == Below && s.GameScale(Below) == 4 && s.ViewGameScale(Below) == 3 && w.TravelTurnSeconds == 6000 && w.CurrentTurnSeconds == 7200 && w.BudgetDm == 72000 &&
                w.RemainingDm == 0 && Walk() == before && _bar.Shown.Contains("n 4  ·  x10,000 (10^4)") && _bar.Shown.Contains("1 h 40 min a turn") && _bar.Shown.Contains("this turn 2 h (walked)"),
                $"{_bar.StateLine()} | {_bar.Shown}");
            yield return OutlinesDone(); yield return Capture("scales-4-mixed");
            Record("wheel in: GAME unlocked, TIME locked");

            // ---- the right button on the panel is not the map's cancel; Esc is
            int cancelled = w.OrdersCancelled;
            var panelAt = _bar.ButtonCentre("time-lock") + new Vector2(0f, -40f);
            QueueMouse(panelAt, false); yield return Frames(3);
            bool claimed = _demo.PointerOnControls && !_demo.HoverHex.HasValue && !_demo.HoverTarget.HasValue;
            QueueMouse(panelAt, false, right: true); yield return Frames(1);
            QueueMouse(panelAt, false); yield return Frames(3);
            Add("F10 the pointer on the panel picks nothing, and a right-click there keeps the order (the map's right-click would drop it)",
                claimed && w.HasOrder && w.OrdersCancelled == cancelled, $"claimed {claimed}; {Walk()}");
            yield return Press(Key.Escape);
            Add("F11 Esc, the demo's own key, drops the order", !w.HasOrder && w.OrdersCancelled == cancelled + 1, Walk());

            // ---- VISUAL's own buttons: one camera level in and out; the followers' locks are not touched
            bool gameLocked = s.Game.Locked, timeLocked = s.Time.Locked;
            yield return Click("visual-");
            yield return Settle();
            int inAt = _demo.ZoomLevel;
            yield return Click("visual+");
            yield return Settle();
            Add("F12 VISUAL - and + zoom one camera level in and out (the wheel still works as ever); they change no lock",
                inAt == Below - 1 && _demo.ZoomLevel == Below && s.Game.Locked == gameLocked && s.Time.Locked == timeLocked && w.TravelTurnSeconds == 6000,
                $"in to {inAt}, back to {_demo.ZoomLevel}; {_bar.StateLine()}");
        }

        // ---- the sweep's findings
        private readonly List<string> _syncWrong = new List<string>(), _decimalWrong = new List<string>(), _tapeWrong = new List<string>();
        private int _sweepDetents, _levelSwitches, _decimalOut, _decimalIn, _ticksCompared;

        /// The wheel one detent at a time toward camera-level position `to` (out: dir +1), both followers locked; after every detent the
        /// level, the wheel, GAME, the TIME in force (the walker's own next-turn length), the panel's words and VISUAL's tape are read and
        /// held to the rules.
        private IEnumerator Sweep(int dir, double to)
        {
            var s = _bar.Scales;
            var w = _demo.Walker;
            int guard = 0;
            while ((dir > 0 ? _demo.ZoomTarget < to : _demo.ZoomTarget > to) && guard++ < 200)
            {
                int k0 = _demo.ZoomLevel; double z0 = _demo.ZoomTarget; int n0 = s.GameScale(k0); long t0 = w.TravelTurnSeconds;
                int left = dir > 0 ? VoxelScales.StepsUp(k0, z0, _demo.DetentsPerLevel) : VoxelScales.StepsDown(k0, z0, _demo.DetentsPerLevel);
                var ticks0 = Ticks(_bar.TapeTicksShown);
                QueueMouse(Parked, false, scroll: dir > 0 ? -1f : 1f); yield return Frames(1);
                QueueMouse(Parked, false); yield return Frames(1);
                _sweepDetents++; _report.wheelDetents++;
                int k = _demo.ZoomLevel; double z = _demo.ZoomTarget; int n = s.GameScale(k); long t = w.TravelTurnSeconds;
                string at = $"{(dir > 0 ? "out" : "in ")} wheel {z0:0.00}->{z:0.00} level {k0}->{k} GAME n {n0}->{n} TIME {t0}->{t} s";
                // GAME and TIME: in sync, the view's, shown
                int viewN = VoxelLedger.TierAt(Math.Min(k, _demo.OrderCap));
                if (n != viewN || t != VoxelLedger.TurnSeconds(viewN) || t != 6 * VoxelLedger.Pow10(n) || w.CurrentTurnSeconds != t || w.BudgetDm != 10 * t ||
                    !_bar.Shown.Contains(VoxelScales.GameText(n)) || !_bar.Shown.Contains(VoxelScales.Duration(t) + " a turn"))
                    _syncWrong.Add(at + " | panel: " + _bar.Shown);
                // a decimal boundary: both by exactly one power of ten, the same detent; elsewhere neither
                bool decimalEdge = VoxelLedger.TierAt(Math.Min(k, _demo.OrderCap)) != VoxelLedger.TierAt(Math.Min(k0, _demo.OrderCap));
                if (decimalEdge)
                {
                    if (n - n0 != dir || (dir > 0 ? t != t0 * 10 : t * 10 != t0)) _decimalWrong.Add(at);
                    if (dir > 0) _decimalOut++; else _decimalIn++;
                }
                else if (n != n0 || t != t0) _decimalWrong.Add(at + " (moved inside a band)");
                // the tape: a quarter level a detent, the needle on it, the switch where marked, every tick by the same amount
                if (Math.Abs(z - z0 - dir * 0.25) > 1e-9) _tapeWrong.Add(at + ": the wheel did not move a quarter level");
                if (_bar.TapeWheel != z || _bar.TapeLevel != k) _tapeWrong.Add(at + $": the tape showed wheel {_bar.TapeWheel} level {_bar.TapeLevel}");
                if (k != k0)
                {
                    _levelSwitches++;
                    bool marked = dir > 0 ? z >= VoxelScales.SwitchUp(k0) && z0 < VoxelScales.SwitchUp(k0) : z <= VoxelScales.SwitchDown(k0) && z0 > VoxelScales.SwitchDown(k0);
                    if (k != k0 + dir || !marked || left != 1) _tapeWrong.Add(at + $": switched with {left} step(s) said to be left, mark {(dir > 0 ? VoxelScales.SwitchUp(k0) : VoxelScales.SwitchDown(k0))}");
                }
                else if (left <= 1 && (dir > 0 ? k0 < _demo.Planet.Top : k0 > 0)) _tapeWrong.Add(at + $": no switch though {left} step was said to be left");
                var ticks = Ticks(_bar.TapeTicksShown);
                foreach (var kv in ticks)
                    if (ticks0.TryGetValue(kv.Key, out double a0))
                    {
                        _ticksCompared++;
                        double moved = kv.Value - a0, want = -dir * 0.25 / VoxelScales.TapeLevels;
                        if (Math.Abs(moved - want) > 0.0011) _tapeWrong.Add(at + $": tick {kv.Key} moved {moved:0.000} (want {want:0.000})");
                    }
                _report.sweep.Add(at + " | tape " + _bar.TapeTicksShown);
            }
            yield return Frames(2);
        }

        private static Dictionary<int, double> Ticks(string shown)
        {
            var d = new Dictionary<int, double>();
            foreach (var part in shown.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int at = part.IndexOf('@');
                if (at <= 0) continue;
                string level = part.Substring(0, at).TrimEnd('*');
                if (int.TryParse(level, NumberStyles.Integer, CultureInfo.InvariantCulture, out int L) &&
                    double.TryParse(part.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double a)) d[L] = a;
            }
            return d;
        }

        /// Everything a GAME change must not move, in one string: what VISUAL drives (drawn and order levels, the outlined count), the
        /// highlight and the order target under the pointer, the preview's route and turn stops, the order's forecast, and the walk.
        private string Snapshot()
        {
            var c = CultureInfo.InvariantCulture;
            var plan = _demo.HoverPlan;
            string Stops(IReadOnlyList<VoxelTurnStop> stops) => string.Join(";", stops.Select(t => t.Turn.ToString(c) + ":" + t.Cell + ":" + t.Along.ToString("R", c) + ":" + t.SpentDm.ToString(c)));
            return $"drawn L{_demo.DrawnLevel} orders L{_demo.RouteLevelNow} outlined {_demo.OutlinedHexes} | highlight {_demo.HoverHex} target {_demo.HoverTarget} | " +
                   $"preview {(plan != null ? plan.To + " " + plan.RouteLevel.ToString(c) + " " + string.Join(",", plan.Path.Select(x => x.ToString())) : "none")} stops {Stops(_demo.HoverStops)} | " +
                   $"order stops {Stops(_demo.OrderStops)} | walk {Walk()} route {Route()}";
        }

        /// The pointer on `at` until the preview there is planned and the outlines are built.
        private IEnumerator RestOn(Vector2 at)
        {
            QueueMouse(at, false);
            yield return Frames(4);
            float until = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < until && _demo.HoverTarget.HasValue && (_demo.HoverPlan == null || _demo.HoverPlan.To != _demo.HoverTarget.Value)) yield return null;
            yield return OutlinesDone();
            yield return Frames(3);
        }

        private IEnumerator OutlinesDone()
        {
            float until = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < until && (_demo.OutlineHexesPending > 0 || _demo.TerrainBusy || _demo.Settling)) yield return null;
            yield return Frames(2);
        }

        // ------------------------------------------------------------------ VIEW launch

        private IEnumerator Launch()
        {
            var w = _demo.Walker;
            var s = _bar.Scales;
            Add("L1 a launch override (--lane3-travel 3600): TIME starts UNLOCKED at 3,600 s and is marked as the launch's; GAME locked at the view's n 0; the unit's first turn is the launch's hour",
                !s.Time.Locked && s.Time.Source == ScaleSource.Launch && s.LaunchSeconds == 3600 && s.Game.Locked && s.GameScale(0) == 0 && w.TravelMode &&
                w.Turn == 1 && w.CurrentTurnSeconds == 3600 && w.TravelTurnSeconds == 3600 && w.BudgetDm == 36000 &&
                _bar.Shown.Contains("set at launch (--lane3-travel)") && Count(_bar.Shown, "UNLOCKED") == 1,
                $"{_bar.StateLine()} | {_bar.Shown}");
            Record("launch override");
            _demo.SetZoom(Below);
            yield return Settle();
            Add($"L2 camera level {Below}: GAME follows the view (n 3); TIME holds the launch's 1 h (the view's would be 1 h 40 min)",
                s.GameScale(Below) == 3 && w.TravelTurnSeconds == 3600 && s.ViewTurnSeconds(Below) == 6000 &&
                _bar.Shown.Contains("n 3  ·  x1,000 (10^3)") && _bar.Shown.Contains("1 h a turn  ·  3,600 m"), _bar.StateLine());
            yield return OutlinesDone(); yield return Capture("scales-launch-1");
            string before = Walk();
            yield return Wheel(Above);
            Add($"L3 the wheel across {Below} -> {Above}: GAME follows to n 4; TIME stays at the launch's 3,600 s; the turn untouched",
                _demo.ZoomLevel == Above && s.GameScale(Above) == 4 && w.TravelTurnSeconds == 3600 && s.Time.Source == ScaleSource.Launch && Walk() == before,
                _bar.StateLine());
            string movedL = Moved();
            yield return Click("time-lock");
            Add("L4 locking TIME hands it to the view: 16 h 40 min at camera level 14, 'follows the view', in step with GAME's n 4 again; the launch's mark is gone; the turn in progress follows too (nothing walked in it yet: 600,000 dm)",
                s.Time.Locked && s.Time.Source == ScaleSource.View && w.TravelTurnSeconds == 60000 && w.TravelTurnSeconds == 6 * VoxelLedger.Pow10(s.GameScale(Above)) &&
                w.CurrentTurnSeconds == 60000 && w.BudgetDm == 600000 && Moved() == movedL && !_bar.Shown.Contains("set at launch") && _bar.Shown.Contains("16 h 40 min a turn"), $"{_bar.StateLine()} | {_bar.Shown}");
            yield return Click("time-lock");
            Add("L5 unlocking it again holds the view's 16 h 40 min, now 'set by you'",
                !s.Time.Locked && s.Time.Source == ScaleSource.Player && w.TravelTurnSeconds == 60000 && _bar.Shown.Contains("set by you"), _bar.StateLine());
            yield return OutlinesDone(); yield return Capture("scales-launch-2");
            yield return Press(Key.Enter);
            Add("L6 Enter: turn 2 lasts the 60,000 s now in force; the clock added turn 1's own length, 60,000 s (it followed TIME)",
                w.Turn == 2 && w.CurrentTurnSeconds == 60000 && w.BudgetDm == 600000 && w.SimulatedSeconds == 60000, Walk());
            Record("launch view, turn 2");
        }

        // ------------------------------------------------------------------ VIEW budget: a turn's movement after the wheel's round trip
        // The owner (2026-12-20): "when I zoom all the way out and then I zoom back in ... I can click very far away off the base platform,
        // even at scale zero ... but I can move that far in one turn very quickly". Every number here is read from the real walker and the
        // real panel; the target is one fixed world cell (the hex drawn 120 m east of the start, as a click there orders it).

        [Serializable] public class BudgetRow
        {
            public string label, panelTime, readout;
            public int camera, turn, forecastTurns;
            public long turnSeconds, budgetDm, spentDm, remainingDm, nextTurnSeconds, totalSpentDm, clockSeconds, routeCostDm;
            public double pictureSeconds, pictureMetres;
            public int pictureTier;
        }
        private readonly List<BudgetRow> _budget = new List<BudgetRow>();
        public const double FarMetres = 120;

        private BudgetRow Snap(string label, int forecastTurns = -1, long routeCost = -1)
        {
            var w = _demo.Walker;
            string time = _bar.Shown.Split('|').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("TIME:", StringComparison.Ordinal)) ?? "";
            var r = new BudgetRow
            {
                label = label, panelTime = time, readout = _demo.TimeReadout, camera = _demo.ZoomLevel, turn = w.Turn, forecastTurns = forecastTurns,
                turnSeconds = w.CurrentTurnSeconds, budgetDm = w.BudgetDm, spentDm = w.SpentDm, remainingDm = w.RemainingDm, nextTurnSeconds = w.TravelTurnSeconds,
                totalSpentDm = w.TotalSpentDm, clockSeconds = w.SimulatedSeconds, routeCostDm = routeCost,
                pictureSeconds = _demo.LastWalkSeconds, pictureMetres = _demo.LastWalkMetres, pictureTier = _demo.LastWalkPictureTier,
            };
            _budget.Add(r);
            _report.steps.Add($"budget '{label}': camera {r.camera}, turn {r.turn} of {r.turnSeconds} s, budget {r.budgetDm} dm, spent {r.spentDm}, left {r.remainingDm}, next turns {r.nextTurnSeconds} s, " +
                              $"walked in all {r.totalSpentDm} dm, clock {r.clockSeconds} s, forecast {r.forecastTurns} turn(s), route {r.routeCostDm} dm; panel '{r.panelTime}'; readout '{r.readout}'");
            return r;
        }

        /// The turns a fresh session at the minimum TIME needs for a route of `cost` dm: its first turn and every later one walk 60 dm
        /// (6 s at 1 m/s), and a turn ends where its time runs out (VoxelTravel's rule).
        private static int FreshTurns(long cost, long allowance) => cost <= allowance ? 1 : 1 + (int)((cost - allowance + allowance - 1) / allowance);

        /// The wheel, a detent at a time, to camera level `level` (out or in), then the view settles.
        private IEnumerator WheelTo(int level)
        {
            int guard = 0;
            while (_demo.ZoomLevel != level && guard++ < 400)
            {
                QueueMouse(Parked, false, scroll: level > _demo.ZoomLevel ? -1f : 1f); yield return Frames(1);
                QueueMouse(Parked, false); yield return Frames(1);
                _report.wheelDetents++;
            }
            yield return Settle();
            yield return OutlinesDone();
        }

        private IEnumerator OrderAt(VoxelCellId target)
        {
            yield return PointAt(target);
            if (_aimed) { QueueMouse(_aimPoint, true); yield return Frames(1); QueueMouse(_aimPoint, false); yield return Frames(3); }
            QueueMouse(Parked, false); yield return Frames(2);
            float until = Time.realtimeSinceStartup + 90f;
            while (_demo.Animating && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(2);
        }

        private IEnumerator Budget()
        {
            var w = _demo.Walker;
            var s = _bar.Scales;
            const long Min = 6, MinDm = 60;
            int top = _demo.Planet.Top;
            var fresh = Snap("fresh start, camera level 0");
            Add("B0 a fresh start at camera level 0: VISUAL, TIME and GAME at their minimum (level 0, 6 s, n 0); turn 1 lasts 6 s with 60 dm (6 m) to walk",
                _demo.ZoomLevel == 0 && s.Time.Locked && s.Game.Locked && s.TurnSeconds(0) == Min && s.GameScale(0) == 0 && w.Turn == 1 && w.CurrentTurnSeconds == Min &&
                w.BudgetDm == MinDm && w.SpentDm == 0 && _bar.Shown.Contains("6 s a turn") && _bar.Shown.Contains("n 0  ·  x1"), _bar.StateLine());

            // the fixed world target X, and its forecast in this fresh session (pointer only: nothing moves)
            var hex = TargetAt(_demo.DrawnLevel, FarMetres);
            var X = hex.HasValue ? _demo.OrderTargetOf(hex.Value) : null;
            if (!X.HasValue) { Add("B1 a target 120 m east", false, "none"); yield break; }
            yield return PointAt(X.Value);
            var planFresh = _demo.HoverPlan;
            int turnsFresh = _demo.HoverStops.Count > 0 ? _demo.HoverStops[_demo.HoverStops.Count - 1].Turn : -1;
            long costFresh = planFresh != null && planFresh.Ok ? planFresh.CostDm : -1;
            Snap("fresh: the pointer on X (forecast only)", turnsFresh, costFresh);
            QueueMouse(Parked, false); yield return Frames(2);

            // ---- P1, the packet's repro: out to the top and back in, then the first ground order to X, NO End Turn
            yield return WheelTo(top);
            Snap($"P1 wheel out to camera level {top}");
            yield return WheelTo(0);
            var back = Snap("P1 wheel back in to camera level 0");
            bool minimum = _demo.ZoomLevel == 0 && s.TurnSeconds(0) == Min && s.GameScale(0) == 0 && _bar.Shown.Contains("6 s a turn") && _bar.Shown.Contains("n 0  ·  x1") &&
                           _bar.Shown.Contains("level 0  ·  x1");
            yield return PointAt(X.Value);
            var planRt = _demo.HoverPlan;
            int turnsRt = _demo.HoverStops.Count > 0 ? _demo.HoverStops[_demo.HoverStops.Count - 1].Turn : -1;
            long total0 = w.TotalSpentDm;
            yield return OrderAt(X.Value);
            int orderTurns1 = _demo.OrderStops.Count > 0 ? _demo.OrderStops[_demo.OrderStops.Count - 1].Turn : 0;
            var r1 = Snap("P1 the order to X at camera level 0, no End Turn", orderTurns1, planRt != null ? planRt.CostDm : -1);
            long walked1 = w.TotalSpentDm - total0;
            Add($"B1 the packet's repro, NO End Turn (fresh, wheel out to {top} and back to 0, first ground order to X, {costFresh} dm away): the panel reads the minimum, the turn in progress still lasts 6 s with 60 dm, and the order walks 60 dm this turn; X takes as many turns as in the fresh session",
                minimum && back.turnSeconds == Min && back.budgetDm == MinDm && turnsRt == turnsFresh && orderTurns1 == turnsFresh && walked1 == Math.Min(MinDm, costFresh) && w.Turn == 1,
                $"panel at minimum {minimum}; turn {back.turn} of {back.turnSeconds} s, budget {back.budgetDm} dm; X forecast fresh {turnsFresh} turns, after the round trip {turnsRt}; the order: {orderTurns1} turns, walked {walked1} dm this turn ({w.TotalSpentDm / 10.0:0.#} m in all); picture {_demo.LastWalkSeconds:0.00} s for {_demo.LastWalkMetres:0.#} m at tier {_demo.LastWalkPictureTier}");

            // ---- P2, the same with one End Turn while zoomed out (camera level 24, where TIME is 694.4 days)
            yield return Press(Key.Escape);
            yield return WheelTo(_demo.OrderCap);
            yield return Press(Key.Enter);
            var out2 = Snap($"P2 End Turn at camera level {_demo.OrderCap}");
            yield return WheelTo(0);
            var back2 = Snap("P2 wheel back in to camera level 0");
            bool minimum2 = _demo.ZoomLevel == 0 && s.TurnSeconds(0) == Min && _bar.Shown.Contains("6 s a turn") && _bar.Shown.Contains("n 0  ·  x1");
            yield return PointAt(X.Value);
            var plan2 = _demo.HoverPlan;
            long cost2 = plan2 != null && plan2.Ok ? plan2.CostDm : -1;
            int turns2 = _demo.HoverStops.Count > 0 ? _demo.HoverStops[_demo.HoverStops.Count - 1].Turn : -1;
            int fresh2 = cost2 > 0 ? FreshTurns(cost2, MinDm) : -1;
            long total2 = w.TotalSpentDm;
            yield return OrderAt(X.Value);
            long walked2 = w.TotalSpentDm - total2;
            int orderTurns2 = _demo.OrderStops.Count > 0 ? _demo.OrderStops[_demo.OrderStops.Count - 1].Turn : (w.HasOrder ? 0 : 1);
            var r2 = Snap("P2 the order to X at camera level 0 after the End Turn out there", orderTurns2, cost2);
            Add($"B2 after an End Turn at camera level {_demo.OrderCap} and the wheel back to 0, the turn in progress lasts the 6 s the panel shows (60 dm): X ({cost2} dm away) forecasts the turns a fresh 6-s session needs ({fresh2}) and the order walks 60 dm this turn",
                minimum2 && back2.turnSeconds == Min && back2.budgetDm == MinDm && turns2 == fresh2 && walked2 == Math.Min(MinDm, cost2) && w.HasOrder,
                $"End Turn at {out2.camera}: turn {out2.turn} of {out2.turnSeconds} s ({out2.budgetDm} dm); back at 0: panel at minimum {minimum2}, turn {back2.turn} of {back2.turnSeconds} s, budget {back2.budgetDm} dm, left {back2.remainingDm} dm, readout '{back2.readout}'; " +
                $"X forecast {turns2} turn(s) (a fresh 6-s session: {fresh2}); the order walked {walked2} dm this turn, arrived {!w.HasOrder}; picture {_demo.LastWalkSeconds:0.00} s for {_demo.LastWalkMetres:0.#} m at tier {_demo.LastWalkPictureTier}");

            // ---- P3, End Turn at camera level 0: the next turn
            long beforeEnd = w.TotalSpentDm;
            yield return Press(Key.Enter);
            var r3 = Snap("P3 End Turn at camera level 0");
            Add("B3 End Turn at camera level 0 starts a 6 s turn (60 dm)", w.CurrentTurnSeconds == Min && w.BudgetDm == MinDm,
                $"turn {r3.turn} of {r3.turnSeconds} s, walked {w.TotalSpentDm - beforeEnd} dm at its start; order still on: {w.HasOrder}");

            // ---- P4, the order in flight across a round trip to camera level 13 (TIME 1 h 40 min) and back
            if (!w.HasOrder) Add("B4 an order in flight across the wheel's round trip", false, "no order in flight: the unit had already arrived");
            else
            {
                var a = Snap("P4 order in flight, camera level 0");
                yield return WheelTo(13);
                var b = Snap("P4 wheel out to camera level 13, the order in flight");
                yield return WheelTo(0);
                var c = Snap("P4 wheel back to camera level 0");
                var stopsBefore = new List<VoxelTurnStop>(_demo.OrderStops);
                var path = new List<VoxelCellId> { w.Position }; path.AddRange(w.Order);
                long into0 = w.IntoStepDm; var pos0 = w.Position;
                yield return Press(Key.Enter);
                var d = Snap("P4 End Turn at camera level 0");
                bool sums = new[] { a, b, c, d }.All(x => x.spentDm + x.remainingDm == x.budgetDm);
                bool recomputed = b.turnSeconds == Math.Max(6000, (b.spentDm + 9) / 10) && b.budgetDm == 10 * b.turnSeconds && c.turnSeconds == Math.Max(Min, (c.spentDm + 9) / 10);
                bool unitStill = b.totalSpentDm == a.totalSpentDm && c.totalSpentDm == a.totalSpentDm;
                // where the unit stands after the End Turn against the forecast made just before it (the forecast's turn 2)
                string atForecast = "n/a";
                bool agrees = false;
                if (stopsBefore.Count >= 2)
                {
                    var st = stopsBefore[1];
                    st.Point(path, out double fx, out double fy, out double fz);
                    OVec real;
                    if (w.TryTravelPoint(out double x, out double y, out double z)) real = new OVec(x, y, z);
                    else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); real = new OVec(x, y, z); }
                    double off = (real - new OVec(fx, fy, fz)).Length;
                    agrees = off < 0.01 && w.Position == st.Cell;
                    atForecast = $"{off:0.000} m from the forecast's turn-2 end";
                }
                Add("B4 an order in flight across the wheel's round trip to camera level 13: consumed + left = the turn's budget at every point; the turn's budget follows TIME there and back (6,000 s at 13, 6 s again at 0, never under what was walked) and the unit does not move with the zoom; after End Turn the unit stands exactly where the forecast said",
                    sums && recomputed && unitStill && agrees,
                    $"at 0: turn {a.turnSeconds} s, spent {a.spentDm} + left {a.remainingDm} = {a.budgetDm}; at 13: turn {b.turnSeconds} s, {b.spentDm} + {b.remainingDm} = {b.budgetDm}; back at 0: turn {c.turnSeconds} s, {c.spentDm} + {c.remainingDm} = {c.budgetDm}; " +
                    $"walked in all {a.totalSpentDm}/{b.totalSpentDm}/{c.totalSpentDm} dm; after End Turn: turn {d.turnSeconds} s, walked {d.spentDm} dm at its start, {atForecast}");
            }

            // ---- P5, TIME unlocked: the wheel alone does not touch the turn's movement
            yield return Click("time-lock");
            string w5 = Walk() + " next " + w.TravelTurnSeconds + " s";
            yield return WheelTo(_demo.OrderCap);
            string w5out = Walk() + " next " + w.TravelTurnSeconds + " s";
            yield return WheelTo(0);
            string w5back = Walk() + " next " + w.TravelTurnSeconds + " s";
            Add($"B5 TIME unlocked (held at 6 s): the wheel out to {_demo.OrderCap} and back changes nothing of the turn's length, budget, spent, left or the next turns' length (the walker's state compared whole)",
                !s.Time.Locked && w5 == w5out && w5 == w5back, $"before: {w5} || out: {w5out} || back: {w5back}");
            yield return Click("time-lock");

            // ---- P6, one rate at several TIME values: an order 200 km east given at camera level 13; End Turn at 13, at 14 and at 0
            yield return WheelTo(13);
            var hex6 = TargetAt(_demo.DrawnLevel, 200_000);
            var Y = hex6.HasValue ? _demo.OrderTargetOf(hex6.Value) : null;
            var rate = new List<string>();
            bool rateOk = Y.HasValue;
            if (Y.HasValue)
            {
                long t0 = w.TotalSpentDm;
                yield return OrderAt(Y.Value);
                rate.Add($"order at 13: walked {w.TotalSpentDm - t0} dm at once; turn {w.CurrentTurnSeconds} s");
                foreach (int k in new[] { 13, 14, 0 })
                {
                    if (_demo.ZoomLevel != k) yield return WheelTo(k);
                    long left = w.RemainingDm, ending = w.CurrentTurnSeconds, clock = w.SimulatedSeconds, total = w.TotalSpentDm;
                    var stops = new List<VoxelTurnStop>(_demo.OrderStops);
                    var p6 = new List<VoxelCellId> { w.Position }; p6.AddRange(w.Order);
                    yield return Press(Key.Enter);
                    long dClock = w.SimulatedSeconds - clock, dWalk = w.TotalSpentDm - total;
                    bool arrived = !w.HasOrder;
                    bool ok = dClock == ending && (arrived ? dWalk <= left + w.BudgetDm : dWalk == left + 10 * w.CurrentTurnSeconds && w.SpentDm == w.BudgetDm);
                    double off = double.NaN;
                    if (!arrived && stops.Count >= 2)
                    {
                        stops[1].Point(p6, out double fx, out double fy, out double fz);
                        OVec real;
                        if (w.TryTravelPoint(out double x, out double y, out double z)) real = new OVec(x, y, z);
                        else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); real = new OVec(x, y, z); }
                        off = (real - new OVec(fx, fy, fz)).Length;
                        ok &= off < 0.01;
                    }
                    rateOk &= ok;
                    rate.Add($"End Turn at {k}: the ending turn {ending} s (clock +{dClock} s); walked {dWalk} dm = left {left} + the new turn's {w.CurrentTurnSeconds} s x 10 = {left + 10 * w.CurrentTurnSeconds}; arrived {arrived}; {(double.IsNaN(off) ? "" : $"{off:0.000} m from the forecast; ")}{(ok ? "ok" : "WRONG")}");
                    Snap($"P6 End Turn at camera level {k}");
                    if (arrived) break;
                }
            }
            Add("B6 one rate, 1 m/s, at TIME 1 h 40 min, 16 h 40 min and 6 s: every End Turn adds the ending turn's own length to the clock, walks what that turn had left plus 10 dm a second of the new turn, and leaves the unit exactly where the forecast said",
                rateOk, string.Join(" || ", rate));

            _report.budget = _budget;
        }

        // ------------------------------------------------------------------ VIEW playback: how long a walk's picture plays (the owner, 2026-12-20)
        // Approved: "playback speed could follow each turn's own length, instead of stepping by tens, so every turn shows in about 1 second
        // whatever its length". Display only. Every walk here is timed by the demo's own instrumentation (LastWalkSeconds, LastWalkFrames,
        // LastWalkMetres) once its picture has played to its end, and each step records the walker's whole state, so a run of this view on
        // two builds can be compared state for state while only the pictures' durations differ.

        [Serializable] public class PlaybackRow
        {
            public string label, kind, state, forecast;
            public int camera, cameraAtStart, frames, pictureTier;
            public long turnSeconds, walkedDm;
            public double pictureSeconds, pictureMetres, expectedSeconds, plannedSeconds, toleranceSeconds;
            /// the drawn unit's fastest frame along the ground (its motion across the local up removed) over the picture's mean speed:
            /// near 1 for a picture shown at one rate; a leg drawn faster than the rest, or a jump, shows as a larger figure
            public double maxSpeedRatio;
            public bool timed, withinNewRule, endpointExact;
        }
        private readonly List<PlaybackRow> _playback = new List<PlaybackRow>();

        /// The demo's planned duration of its last picture where the build reports it (LastWalkPlannedSeconds), else the rule it paced by
        /// before the change (the picture's tier: VoxelPace.MetresPerWallSecond).
        private double PlannedSeconds()
        {
            var p = typeof(VoxelPlanetDemo).GetProperty("LastWalkPlannedSeconds");
            if (p != null) return (double)p.GetValue(_demo);
            return _demo.LastWalkPictureTier >= 0 ? _demo.LastWalkMetres / VoxelPace.MetresPerWallSecond(_demo.LastWalkPictureTier) : double.NaN;
        }

        private string StateLine()
        {
            var w = _demo.Walker;
            var stops = _demo.OrderStops;
            return $"pos {w.Position} into {w.IntoStepDm} turn {w.Turn} length {w.CurrentTurnSeconds} next {w.TravelTurnSeconds} budget {w.BudgetDm} spent {w.SpentDm} " +
                   $"total {w.TotalSpentDm} steps {w.Steps} clock {w.SimulatedSeconds} order {w.Order.Count}{(w.HasOrder ? " to " + w.Destination : "")} " +
                   $"forecast {(stops.Count > 0 ? stops[stops.Count - 1].Turn : 0)}";
        }

        /// One row: the last walk's picture (if `timed`) against the approved rule - metres shown / (the walk's turn length x 1 m/s) x
        /// TurnPlaySeconds - within two of its own frames plus 0.02 s; and the walker's whole state after it.
        private PlaybackRow PRow(string label, string kind, bool timed, long walkedDm, long walkTurnSeconds = 0, int cameraAtStart = -1)
        {
            var w = _demo.Walker;
            double sec = _demo.LastWalkSeconds; int frames = _demo.LastWalkFrames;
            long ts = walkTurnSeconds > 0 ? walkTurnSeconds : w.CurrentTurnSeconds;  // the length of the turn the walk belongs to, at its start
            double expected = _demo.LastWalkMetres / (ts * (VoxelWalker.TravelDmPerSecond / 10.0)) * VoxelPace.TurnPlaySeconds;
            double tol = 2.0 * (frames > 0 ? sec / frames : 1.0 / 60.0) + 0.02;
            OVec real;
            if (w.TryTravelPoint(out double x, out double y, out double z)) real = new OVec(x, y, z);
            else { VoxelPlanet.FloorPoint(w.Position, out x, out y, out z); real = new OVec(x, y, z); }
            var r = new PlaybackRow
            {
                label = label, kind = kind, state = StateLine(), camera = _demo.ZoomLevel, cameraAtStart = cameraAtStart >= 0 ? cameraAtStart : _demo.ZoomLevel,
                frames = timed ? frames : 0, pictureTier = timed ? _demo.LastWalkPictureTier : -1,
                maxSpeedRatio = timed && sec > 0 && _demo.LastWalkMetres > 0 ? _maxGroundSpeed / (_demo.LastWalkMetres / sec) : 0,
                turnSeconds = ts, walkedDm = walkedDm, pictureSeconds = timed ? sec : 0, pictureMetres = timed ? _demo.LastWalkMetres : 0,
                expectedSeconds = timed ? expected : 0, plannedSeconds = timed ? PlannedSeconds() : 0, toleranceSeconds = timed ? tol : 0, timed = timed,
                withinNewRule = timed && Math.Abs(sec - expected) <= tol,
                endpointExact = !_demo.Animating && _demo.UnitPoint.Equals(real),      // the travel test's own rest check (T4)
            };
            _playback.Add(r);
            _report.steps.Add($"playback '{label}' ({kind}): camera {r.camera}, turn {ts} s; walked {walkedDm} dm; picture {(timed ? $"{sec:0.000} s in {frames} frames for {r.pictureMetres:0.#} m at tier {r.pictureTier}; the approved rule {expected:0.000} s (+/- {tol:0.000}); planned {r.plannedSeconds:0.000} s" : "none")}; unit drawn at its walker point {r.endpointExact}; state {r.state}");
            return r;
        }

        /// The cell a click on the hex drawn `metresEast` east of the UNIT orders (the demo's own OrderTargetOf).
        private VoxelCellId? EastOfUnit(double metresEast)
        {
            var p = _demo.Planet;
            VoxelPlanet.FloorPoint(_demo.Walker.Position, out double sx, out double _, out double sz);
            int level = _demo.DrawnLevel;
            double x = sx + metresEast, z = sz, ground = p.GroundOver(level, x, z);
            if (double.IsNaN(ground)) return null;
            var hex = p.NearestCellAt(level, x, ground, z, 4 * VoxelPlanet.CubeEdge(level));
            return hex.HasValue ? _demo.OrderTargetOf(hex.Value) : null;
        }

        private IEnumerator Picture()
        {
            float until = Time.realtimeSinceStartup + 90f;
            while (_demo.Animating && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(2);
            _sampling = false;
        }

        /// The drawn unit sampled once a frame (after the demo's Update) from just before a timed action until its picture ends: the
        /// fastest frame's speed along the ground, its motion along the local up removed (the drawing lifts the unit onto the drawn level's
        /// ground, which is not the walk's pace). Display only: it reads the unit's drawn point and the clock, nothing else.
        private bool _sampling, _sampleWasAnimating;
        private OVec _sampleLast;
        private float _sampleT;
        private double _maxGroundSpeed;
        private void BeginSampling() { _sampling = true; _sampleWasAnimating = false; _maxGroundSpeed = 0; _sampleLast = _demo.UnitPoint; _sampleT = Time.unscaledTime; }
        private void LateUpdate()
        {
            if (!_sampling || _demo == null || _demo.Planet == null) return;
            OVec now = _demo.UnitPoint;
            float t = Time.unscaledTime;
            bool animating = _demo.Animating;
            if (t > _sampleT && (animating || _sampleWasAnimating))
            {
                _demo.Planet.LocalUp(now.X, now.Y, now.Z, out double ux, out double uy, out double uz, out double _);
                var up = new OVec(ux, uy, uz);
                var d = now - _sampleLast;
                var flat = d - up * d.Dot(up);
                _maxGroundSpeed = Math.Max(_maxGroundSpeed, flat.Length / (t - _sampleT));
            }
            _sampleLast = now; _sampleT = t; _sampleWasAnimating = animating;
        }

        /// An order to `target` by a ground click; its picture timed to its end.
        private IEnumerator TimedOrder(string label, VoxelCellId? target)
        {
            if (!target.HasValue) { PRow(label + " (no target)", "order", false, 0); yield break; }
            long total = _demo.Walker.TotalSpentDm;
            int shown = _demo.WalksShown;
            yield return PointAt(target.Value);
            int cam0 = _demo.ZoomLevel;
            BeginSampling();
            if (_aimed) { QueueMouse(_aimPoint, true); yield return Frames(1); QueueMouse(_aimPoint, false); yield return Frames(1); }
            long length = _demo.Walker.CurrentTurnSeconds;
            QueueMouse(Parked, false);
            yield return Picture();
            long walked = _demo.Walker.TotalSpentDm - total;
            PRow(label + (_aimed ? "" : " (NOT AIMED)"), "order", _demo.WalksShown > shown && walked > 0, walked, length, cam0);
        }

        /// Enter; if `zoom` is +1 (out) or -1 (in), wheel detents one every other frame WHILE the walk's picture plays until the camera
        /// level has moved one level that way (the wheel moves a quarter level a detent and the level switches at its band's edge, so
        /// the number of detents depends on where the wheel stood); the picture timed to its end.
        private IEnumerator TimedEnter(string label, int zoom = 0)
        {
            long total = _demo.Walker.TotalSpentDm;
            int shown = _demo.WalksShown;
            yield return Settle();
            int cam0 = _demo.ZoomLevel;
            BeginSampling();
            QueueMouse(Parked, false); Keys(Key.Enter); yield return Frames(1); Keys(); yield return Frames(1);
            bool playing = _demo.Animating;
            long length = _demo.Walker.CurrentTurnSeconds;                    // the new turn's length, before any detent can retime it
            int detents = 0;
            while (zoom != 0 && _demo.ZoomLevel != cam0 + zoom && detents < 8)
            {
                QueueMouse(Parked, false, scroll: zoom > 0 ? -1f : 1f); yield return Frames(1);
                QueueMouse(Parked, false); yield return Frames(1);
                _report.wheelDetents++; detents++;
            }
            bool stillPlaying = _demo.Animating, moved = _demo.ZoomLevel == cam0 + zoom;
            yield return Picture();
            long walked = _demo.Walker.TotalSpentDm - total;
            string how = zoom == 0 ? "" : $" ({detents} wheel detent(s) {(zoom > 0 ? "out" : "in")}, camera level {cam0} -> {_demo.ZoomLevel}: " +
                                          $"{(moved && playing && stillPlaying ? "the level changed while the picture played" : "NOT a level change during the picture")})";
            var r = PRow(label + how, zoom != 0 ? "enter+zoom" : "enter", _demo.WalksShown > shown && walked > 0, walked, length, cam0);
            if (zoom != 0 && !(moved && playing && stillPlaying)) r.kind = "enter+zoom (missed)";
            yield return Settle();
        }

        private IEnumerator Clicks(string button, int times) { for (int i = 0; i < times; i++) yield return Click(button); }

        private IEnumerator Playback()
        {
            var w = _demo.Walker;
            var s = _bar.Scales;
            PRow("fresh start, camera level 0", "state", false, 0);

            // S1a: TIME locked at camera level 0 (6 s turns): an order 120 m east of the unit; one full turn's 6 m
            yield return TimedOrder("S1 TIME locked, camera 0 (6 s turns): order 120 m east, a full turn's walk", EastOfUnit(120));
            yield return Press(Key.Escape);

            // S2: TIME unlocked high (6.9 d) with the camera back at level 0
            yield return WheelTo(17);
            yield return Click("time-lock");                                  // unlocked, held at the view's 600,000 s
            yield return WheelTo(0);
            PRow("S2 TIME unlocked at 6.9 d, camera back at 0", "state", false, 0);
            yield return TimedOrder("S2 TIME 6.9 d, camera 0: order 120 m east (a sliver of the turn's 600 km)", EastOfUnit(120));
            yield return Clicks("time-", 10);                                  // 600,000 s down the ladder to 60 s
            yield return TimedOrder("S2b TIME 1 min, camera 0: order 120 m east (the turn in progress has walked more than a minute: nothing walks now)", EastOfUnit(120));
            yield return TimedEnter("S2b TIME 1 min, camera 0: End Turn, a full turn's 60 m");

            // S3: TIME unlocked low (6 s) against a coarse view (camera level 14, 8 km hexes)
            yield return Clicks("time-", 2);                                   // 60 -> 30 -> 6 s
            yield return WheelTo(14);
            var far = EastOfUnit(300_000);                                    // far enough for every walk after it (about 225 km)
            yield return far.HasValue
                ? TimedOrder("S3 TIME 6 s, camera 14: order 300 km east (tens of thousands of turns)", far)
                : TimedOrder("S3 TIME 6 s, camera 14: order 200 km east (no target at 300 km; tens of thousands of turns)", EastOfUnit(200_000));
            yield return TimedEnter("S3 TIME 6 s, camera 14: End Turn 1, a full turn's 6 m");
            yield return TimedEnter("S3 TIME 6 s, camera 14: End Turn 2, a full turn's 6 m");

            // S4: 1 h and 2 h at camera level 11, held fixed
            yield return WheelTo(11);
            yield return Clicks("time+", 6);                                   // 6 -> 30 -> 60 -> 300 -> 600 -> 1,800 -> 3,600 s
            yield return TimedEnter("S4 TIME 1 h, camera 11: End Turn (the rest of the lengthened turn, then a full hour)");
            yield return TimedEnter("S4 TIME 1 h, camera 11: End Turn, a full turn's 3,600 m");
            yield return Click("time+");                                       // 3,600 -> 7,200 s
            yield return TimedEnter("S4 TIME 2 h, camera 11: End Turn (the rest of the lengthened turn, then two full hours)");
            yield return TimedEnter("S4 TIME 2 h, camera 11: End Turn, a full turn's 7,200 m");

            // S6: a zoom during a picture, TIME unlocked (no retime): the wheel in, across camera levels 11 -> 10
            yield return TimedEnter("S6 TIME 2 h: End Turn with the wheel in during the picture", -1);
            yield return WheelTo(11);

            // S7 + S8: TIME locked at camera 13; End Turn with the wheel out across 13 -> 14 during the picture (the turn in progress
            // retimed under the running picture), then End Turn: what the lengthened turn had left, joined to the next turn's walk
            yield return WheelTo(13);
            yield return Click("time-lock");                                   // locked: the view's 6,000 s
            yield return TimedEnter("S7 TIME locked at 13: End Turn (the walk-out of the 2 h turn's rest, if any, then 6,000 s)");
            yield return TimedEnter("S7 TIME locked: End Turn with the wheel out across 13 -> 14 during the picture", +1);
            PRow("S7 after the picture: the turn in progress retimed to 60,000 s under it", "state", false, 0);
            yield return TimedEnter("S8 TIME locked at 14: End Turn, the turn's rest joined to the next turn's walk");
            yield return TimedEnter("S1 TIME locked at 14: End Turn, a full turn's 60 km");

            // the checks (the approved rule; on a build before the change, the old pacing fails them where it differs)
            var timed = _playback.Where(r => r.timed && !r.kind.Contains("missed")).ToList();
            var full = timed.Where(r => r.walkedDm == 10 * r.turnSeconds && r.walkedDm == (long)Math.Round(r.pictureMetres * 10)).ToList();
            string Show(IEnumerable<PlaybackRow> rs) => string.Join(" || ", rs.Select(r => $"{r.label}: {r.pictureSeconds:0.000} s / {r.frames} frames for {r.pictureMetres:0.#} m of a {r.turnSeconds} s turn (rule {r.expectedSeconds:0.000} +/- {r.toleranceSeconds:0.000})"));
            Add("PB1 every full turn's walk plays in about TurnPlaySeconds (1 s), whatever its length or the zoom: 6 s and 1 min at camera 0, 6 s at 14, 1 h and 2 h at 11, 6,000 s and 60,000 s locked",
                full.Count >= 6 && full.All(r => r.withinNewRule && Math.Abs(r.pictureSeconds - VoxelPace.TurnPlaySeconds) <= r.toleranceSeconds), Show(full));
            var partial = timed.Where(r => !full.Contains(r)).ToList();
            Add("PB2 a walk other than one full turn's reach plays in proportion (metres shown / the turn's reach x 1 s): an arrival, a sliver of a long turn, a turn's rest joined to the next turn's walk",
                partial.Count > 0 && partial.All(r => r.withinNewRule), Show(partial));
            var s2 = timed.FirstOrDefault(r => r.label.StartsWith("S2 TIME 6.9 d", StringComparison.Ordinal));
            Add("PB3 TIME high at camera 0: the 120 m walk of a 6.9-day turn is shown fast (the rule: a sliver of a second), not at the close view's 6 m/s",
                s2 != null && s2.withinNewRule && s2.pictureSeconds < 1.0, s2 == null ? "not reached" : Show(new[] { s2 }));
            var s4 = timed.Where(r => r.label.Contains("a full turn's 3,600 m") || r.label.Contains("a full turn's 7,200 m")).ToList();
            Add("PB4 at camera 11, held fixed: a full 1-hour turn and a full 2-hour turn both play in about 1 s",
                s4.Count == 2 && s4.All(r => r.withinNewRule), Show(s4));
            var zoomed = _playback.Where(r => r.kind.StartsWith("enter+zoom", StringComparison.Ordinal)).ToList();
            Add("PB5 a zoom during a picture (S6) and a retime during one (S7) neither re-pace the running picture nor move where it ends: it plays its planned time and the unit ends drawn on the walker's own point",
                zoomed.Count == 2 && zoomed.All(r => r.kind == "enter+zoom" && r.camera != r.cameraAtStart && Math.Abs(r.pictureSeconds - r.plannedSeconds) <= r.toleranceSeconds && r.endpointExact),
                Show(zoomed) + " | cameras " + string.Join(", ", zoomed.Select(r => r.cameraAtStart + " -> " + r.camera)));
            var s7 = _playback.FirstOrDefault(r => r.label.StartsWith("S7 after the picture", StringComparison.Ordinal));
            Add("PB6 the retime under the running picture still happened as before: after it the turn in progress lasts 60,000 s, budget 600,000 dm",
                s7 != null && s7.state.Contains("length 60000 ") && s7.state.Contains("budget 600000 "), s7 == null ? "not reached" : s7.state);
            Add("PB7 every timed picture ends with the unit drawn exactly on the walker's own point (the travel test's rest check)", timed.Count > 0 && timed.All(r => r.endpointExact),
                string.Join("; ", timed.Where(r => !r.endpointExact).Select(r => r.label)));
            Add("PB8 every timed picture moves at one rate: no frame moves the drawn unit along the ground faster than 1.5 x the picture's mean speed (no jump, no leg drawn faster than the rest; the joined walk included)",
                timed.Count > 0 && timed.All(r => r.maxSpeedRatio > 0 && r.maxSpeedRatio <= 1.5),
                string.Join("; ", timed.Select(r => $"{r.label.Substring(0, Math.Min(40, r.label.Length))}: {r.maxSpeedRatio:0.000}")));
            _report.playback = _playback;
        }

        // ------------------------------------------------------------------ VIEW reach (measurement only, 2026-12-20)

        /// What the playback view could not reach. (1) A whole long turn's reach SHOWN at camera level 0: an order from camera 0 reaches a
        /// few hundred metres, so the route is given from camera level 14 with TIME unlocked and stepped to 1 h; the camera then comes back
        /// to level 0 and End Turn walks whole 1 h and 2 h turns there. (2) Live mode (L) under the scale bars: turns that end themselves,
        /// one after another, at camera 0. (3) TIME at the top of its ladder at camera 0: the rest of the route in one turn (an arrival).
        private IEnumerator Reach()
        {
            var w = _demo.Walker;
            PRow("fresh start, camera level 0", "state", false, 0);

            yield return WheelTo(14);
            yield return Click("time-lock");                                  // unlocked, held at the view's 60,000 s
            yield return Clicks("time-", 4);                                   // 60,000 -> 43,200 -> 21,600 -> 7,200 -> 3,600 s
            var far = EastOfUnit(300_000);
            yield return far.HasValue
                ? TimedOrder("R0 TIME 1 h, camera 14: order 300 km east (the turn in progress walks its hour at once)", far)
                : TimedOrder("R0 TIME 1 h, camera 14: order 200 km east (no target at 300 km; the turn in progress walks its hour at once)", EastOfUnit(200_000));

            yield return WheelTo(0);
            PRow("R1 TIME 1 h unlocked, camera back at 0", "state", false, 0);
            yield return TimedEnter("R1 TIME 1 h, camera 0: End Turn, a whole turn's 3,600 m at the closest view");
            yield return Click("time+");                                       // 3,600 -> 7,200 s
            yield return TimedEnter("R2 TIME 2 h, camera 0: End Turn (the rest of the lengthened turn, then two full hours)");
            yield return TimedEnter("R2 TIME 2 h, camera 0: End Turn, a whole turn's 7,200 m at the closest view");

            yield return Clicks("time-", 5);                                   // 7,200 -> 3,600 -> 1,800 -> 600 -> 300 -> 60 s
            yield return LiveTurns("R3 live mode, TIME 1 min, camera 0: live turn", 3);

            int guard = 0;
            while (w.TravelTurnSeconds < 600_000 && guard++ < 20) yield return Click("time+");
            yield return TimedEnter($"R4 TIME {VoxelScales.Duration(w.TravelTurnSeconds)}, camera 0: End Turn, the rest of the route at once (an arrival)");

            var timed = _playback.Where(r => r.timed && !r.kind.Contains("missed")).ToList();
            string Show(IEnumerable<PlaybackRow> rs) => string.Join(" || ", rs.Select(r => $"{r.label}: {r.pictureSeconds:0.000} s / {r.frames} frames for {r.pictureMetres:0.#} m of a {r.turnSeconds} s turn at camera {r.cameraAtStart} (rule {r.expectedSeconds:0.000} +/- {r.toleranceSeconds:0.000})"));
            PlaybackRow Find(string start) => timed.FirstOrDefault(r => r.label.StartsWith(start, StringComparison.Ordinal));
            var r1 = Find("R1 TIME 1 h, camera 0");
            Add("R1 TIME 1 h unlocked at camera 0: a whole turn's 3,600 m is shown in about TurnPlaySeconds (1 s), not at the close view's 6 m/s",
                r1 != null && r1.cameraAtStart == 0 && r1.walkedDm == 36_000 && r1.withinNewRule && Math.Abs(r1.pictureSeconds - VoxelPace.TurnPlaySeconds) <= r1.toleranceSeconds,
                r1 == null ? "not reached" : Show(new[] { r1 }));
            var r2 = timed.Where(r => r.label.StartsWith("R2 ", StringComparison.Ordinal)).ToList();
            Add("R2 TIME 2 h at camera 0: the joined walk and the whole 7,200 m turn each play by the rule (metres shown / the turn's reach x 1 s)",
                r2.Count == 2 && r2.All(r => r.cameraAtStart == 0 && r.withinNewRule) && r2[1].walkedDm == 72_000, Show(r2));
            var live = _playback.Where(r => r.kind == "live").ToList();
            Add("R3 live mode under the scale bars at camera 0: live mode ended the turns itself, one after another, each a whole 60 m turn shown by the rule (about 1 s), and never stalled",
                live.Count == 3 && live.All(r => r.timed && r.withinNewRule && Math.Abs(r.pictureMetres - 60) < 1e-6) && _liveEnded == live.Count + 1 && !_liveStalledSeen,
                Show(live) + $" | live mode ended {_liveEnded} turn(s) itself (3 timed, then the one playing when L was pressed again); stalled seen {_liveStalledSeen}");
            var r4 = Find("R4 ");
            Add("R4 TIME at the top of its ladder at camera 0: the rest of the route (an arrival) plays by the rule and the order is done",
                r4 != null && r4.cameraAtStart == 0 && r4.withinNewRule && !w.HasOrder, r4 == null ? "not reached" : Show(new[] { r4 }) + $" | order left: {w.HasOrder}");
            var ends = timed.Where(r => r.kind != "live").ToList();
            Add("R5 every timed picture outside live mode, and the last live one, ends with the unit drawn exactly on the walker's own point",
                ends.Count > 0 && ends.All(r => r.endpointExact), string.Join("; ", ends.Where(r => !r.endpointExact).Select(r => r.label)));
            Add("R6 every timed picture moves at one rate: no frame moves the drawn unit along the ground faster than 1.5 x the picture's mean speed",
                timed.Count > 0 && timed.All(r => r.maxSpeedRatio > 0 && r.maxSpeedRatio <= 1.5),
                string.Join("; ", timed.Select(r => $"{r.label.Substring(0, Math.Min(40, r.label.Length))}: {r.maxSpeedRatio:0.000}")));
            _report.playback = _playback;
        }

        private int _liveEnded;
        private bool _liveStalledSeen;

        /// Live mode on (L) with an order under way: live mode ends each turn itself when its picture ends, and the next picture starts in
        /// that same frame. Times `n` of those pictures one by one (rows of kind "live": the next one is already playing when a row is
        /// taken, so their endpoints are not checked; their ground speed is the whole live stretch's), then L again (back to turn-based),
        /// and the picture still playing is timed to its end as a row of kind "live-last", whose endpoint is checked.
        private IEnumerator LiveTurns(string label, int n)
        {
            var w = _demo.Walker;
            yield return Settle();
            int live0 = _demo.LiveTurns;
            _liveStalledSeen = false;
            BeginSampling();
            QueueMouse(Parked, false); Keys(Key.L); yield return Frames(1); Keys(); yield return Frames(1);
            for (int i = 0; i < n; i++)
            {
                int shown = _demo.WalksShown;
                float until = Time.realtimeSinceStartup + 60f;
                while (_demo.WalksShown == shown && Time.realtimeSinceStartup < until)
                {
                    if (_demo.LiveStalled) _liveStalledSeen = true;
                    yield return null;
                }
                bool done = _demo.WalksShown > shown;
                PRow($"{label} {i + 1}", "live", done, done ? (long)Math.Round(_demo.LastWalkMetres * 10) : 0, w.TravelTurnSeconds);
            }
            long length = w.CurrentTurnSeconds;
            long total = w.TotalSpentDm - w.SpentDm;                           // the walk of the turn now playing is its SpentDm
            QueueMouse(Parked, false); Keys(Key.L); yield return Frames(1); Keys(); yield return Frames(1);
            _liveEnded = _demo.LiveTurns - live0;
            int shownLast = _demo.WalksShown;
            yield return Picture();
            long walked = w.TotalSpentDm - total;
            PRow($"{label} {n + 1}, playing when L was pressed again (turn-based from here)", "live-last", _demo.WalksShown > shownLast && walked > 0, walked, length);
            yield return Settle();
        }

        private static int Count(string text, string word)
        {
            int n = 0;
            for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal))
                if (word != "LOCKED" || i == 0 || text[i - 1] != 'N') n++; // "LOCKED" inside "UNLOCKED" is not counted
            return n;
        }

        private void Conclude()
        {
            Add("no error or exception was logged during the run", _report.errorsLogged.Count == 0,
                _report.errorsLogged.Count == 0 ? "errorsLogged empty" : $"{_report.errorsLogged.Count} logged; the first: {_report.errorsLogged[0]}");
            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? null : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        // ------------------------------------------------------------------ the pointer, the wheel, the keys

        /// A click on one of the panel's buttons through the virtual mouse. What the map must not do with it is checked every time.
        private IEnumerator Click(string button)
        {
            var w = _demo.Walker;
            var at = _bar.ButtonCentre(button);
            int issued = w.OrdersIssued, cancelled = w.OrdersCancelled, clicks = _bar.Clicks, seen = _bar.PressesSeen;
            var pinned = _demo.PinnedHex;
            var dest = w.Destination;
            string message = _demo.LastMessage;
            QueueMouse(at, false); yield return Frames(2);
            bool claimed = _demo.PointerOnControls && !_demo.HoverHex.HasValue;
            QueueMouse(at, true); yield return Frames(1);
            QueueMouse(at, false); yield return Frames(2);
            _report.panelClicks++;
            var problems = new List<string>();
            if (!claimed) problems.Add("the pointer on it was the map's");
            if (_bar.Clicks != clicks + 1 || _bar.LastChange != button)
                problems.Add($"the panel took {_bar.Clicks - clicks} click(s), the last '{_bar.LastChange}'; it saw {_bar.PressesSeen - seen} press(es){(_bar.LastMiss.Length > 0 ? "; " + _bar.LastMiss : "")}");
            if (w.OrdersIssued != issued) problems.Add("an order was given");
            if (w.OrdersCancelled != cancelled) problems.Add("an order was dropped");
            if (_demo.PinnedHex != pinned) problems.Add("a hex was selected");
            if (w.Destination != dest) problems.Add("the destination changed");
            if (_demo.LastMessage != message) problems.Add($"the demo's message changed to '{_demo.LastMessage}'");
            string line = $"{button} at ({at.x:0}, {at.y:0}): " + (problems.Count == 0 ? "the panel's" : string.Join(", ", problems));
            _report.clicks.Add(line);
            if (problems.Count > 0) _leaks.Add(line);
            StepLog("click " + line + " | " + _bar.StateLine());
            QueueMouse(Parked, false); yield return Frames(1);
        }

        /// The real wheel: one detent a frame (out: away from the ground) until the camera level is `level`.
        private IEnumerator Wheel(int level)
        {
            int guard = 0;
            float y = level > _demo.ZoomLevel ? -1f : 1f;
            while (_demo.ZoomLevel != level && guard++ < 48)
            {
                QueueMouse(Parked, false, scroll: y); yield return Frames(1);
                QueueMouse(Parked, false); yield return Frames(1);
                _report.wheelDetents++;
            }
            yield return Settle();
            StepLog($"wheel to camera level {_demo.ZoomLevel} after {guard} detent(s)");
        }

        private IEnumerator InputSetUp()
        {
            _mouse = InputSystem.AddDevice<Mouse>("ScaleTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("ScaleTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            QueueMouse(Parked, false);
        }

        private void QueueMouse(Vector2 at, bool down, bool right = false, float scroll = 0f)
        {
            _mouse.MakeCurrent();
            var state = new MouseState { position = at, scroll = new Vector2(0f, scroll) };
            if (down) state = state.WithButton(MouseButton.Left, true);
            if (right) state = state.WithButton(MouseButton.Right, true);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        private void Keys(params Key[] keys)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, keys.Length > 0 ? new KeyboardState(keys) : new KeyboardState());
            if (_manualPump) _pumpPending = true;
        }

        private IEnumerator Press(Key key)
        {
            QueueMouse(Parked, false); Keys(key); yield return Frames(1); Keys(); yield return Frames(2);
            float until = Time.realtimeSinceStartup + 60f;
            while (_demo.Animating && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(2);
        }

        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator Settle()
        {
            yield return Frames(3);
            float until = Time.realtimeSinceStartup + SettleSeconds;
            while ((_demo.Gliding || _demo.Settling || _demo.TerrainBusy) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(4);
        }

        /// The `level` cell nearest the ground `metresEast` east of the start's floor point.
        private VoxelCellId? TargetAt(int level, double metresEast)
        {
            var p = _demo.Planet;
            VoxelPlanet.FloorPoint(_demo.StartCell, out double sx, out double _, out double sz);
            double x = sx + metresEast, z = sz, ground = p.GroundOver(level, x, z);
            if (double.IsNaN(ground)) return null;
            return p.NearestCellAt(level, x, ground, z, 4 * VoxelPlanet.CubeEdge(level));
        }

        /// Puts the pointer on the ground where the demo's click would order `cell` (the travel self-test's search).
        private IEnumerator PointAt(VoxelCellId cell)
        {
            _aimed = false;
            VoxelPlanet.FloorPoint(cell, out double x, out double y, out double z);
            var world = new OVec(x, y, z);
            _demo.SetFocus(world);
            yield return Settle();
            var cam = _demo.ViewCamera;
            var sp = cam.WorldToScreenPoint(_demo.ToUnity(world));
            var centre = new Vector2(sp.x, sp.y);
            int tries = 0;
            for (float r = 0f; r <= 90f && !_aimed; r += 5f)
            {
                int n = r == 0f ? 1 : Mathf.Max(8, Mathf.RoundToInt(2f * Mathf.PI * r / 5f));
                for (int i = 0; i < n && !_aimed; i++)
                {
                    float a = Mathf.PI * 0.5f + 2f * Mathf.PI * i / n;
                    var at = centre + new Vector2(Mathf.Round(r * Mathf.Cos(a)), Mathf.Round(r * Mathf.Sin(a)));
                    if (sp.z <= 0 || !cam.pixelRect.Contains(at) || _bar.PointerOnControls(at)) continue;
                    tries++;
                    QueueMouse(at, false);
                    yield return Frames(2);
                    if (_demo.HoverTarget.HasValue && _demo.HoverTarget.Value == cell)
                    {
                        yield return Frames(4);
                        if (_demo.HoverTarget.HasValue && _demo.HoverTarget.Value == cell) { _aimed = true; _aimPoint = at; }
                    }
                }
            }
            float until = Time.realtimeSinceStartup + 10f;
            while (_aimed && (_demo.HoverPlan == null || _demo.HoverPlan.To != cell) && Time.realtimeSinceStartup < until) yield return null;
            StepLog($"aimed at {cell} after {tries} tries: {(_aimed ? $"({_aimPoint.x:0}, {_aimPoint.y:0})" : "NOT FOUND")}; hover {_demo.HoverTarget}");
        }

        // ------------------------------------------------------------------ frames: the whole view, and the panel alone

        private Camera _cam;
        private RenderTexture _target;
        private Texture2D _full;
        private string _captureDir;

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
            foreach (var c in new[] { _demo.HudCanvas, _bar.PanelCanvas })
            {
                c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = _cam; c.planeDistance = 1f;
            }
        }

        /// The demo's canvas drawn by the camera sits in front of it (VoxelCameraSelfTest's rule); the panel's a little nearer still.
        private void KeepCanvasInFront()
        {
            if (_cam == null) return;
            var eye = _demo.CameraWorld;
            _demo.Planet.LocalUp(eye.X, eye.Y, eye.Z, out double _, out double _, out double _, out double height);
            double ground = Math.Max(eye.Length - _demo.Planet.BoundingRadius, height);
            float d = (float)Math.Max(1.0, Math.Min(_cam.transform.position.magnitude * 1e-3, 0.25 * ground));
            _demo.HudCanvas.planeDistance = d;
            _bar.PanelCanvas.planeDistance = Mathf.Max(_cam.nearClipPlane * 1.5f, d * 0.97f);
        }

        private IEnumerator Capture(string name)
        {
            if (_target == null) yield break;
            KeepCanvasInFront();
            yield return null;
            KeepCanvasInFront();
            Canvas.ForceUpdateCanvases();
            _cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = _target;
            _full.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0, false);
            _full.Apply(false);
            RenderTexture.active = previous;
            Directory.CreateDirectory(_captureDir);
            string path = Path.Combine(_captureDir, name + ".png");
            File.WriteAllBytes(path, _full.EncodeToPNG());
            _report.frames.Add(path);
            // the panel alone, where the panel's own pointer test places it
            var pr = _bar.PanelScreenRect;
            Vector2 lo = pr.min, hi = pr.max;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(lo.x) - 4, 0, 1279), y0 = Mathf.Clamp(Mathf.FloorToInt(lo.y) - 4, 0, 719);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(hi.x) + 4, x0 + 1, 1280), y1 = Mathf.Clamp(Mathf.CeilToInt(hi.y) + 4, y0 + 1, 720);
            var crop = new Texture2D(x1 - x0, y1 - y0, TextureFormat.RGBA32, false);
            crop.SetPixels(_full.GetPixels(x0, y0, x1 - x0, y1 - y0));
            crop.Apply(false);
            string panelPath = Path.Combine(_captureDir, name + "-panel.png");
            File.WriteAllBytes(panelPath, crop.EncodeToPNG());
            Destroy(crop);
            _report.frames.Add(panelPath + $" (pixels {x0}-{x1} x {y0}-{y1})");
            StepLog("frame " + name);
        }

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
