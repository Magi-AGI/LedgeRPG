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
    /// LANE 3 (narrow 4X loop): the lane's in-player self-test, in two modes chosen by the launch.
    ///
    /// SLICE 2 MODE (the launch names no scaling): plays VoxelLoopSelfTestPlan's script beside the cube planet's own unit. A thin driver:
    /// the script, what each input must do, the recording and the verdict are the plan's, tested in .NET. What is left here:
    ///   - the wheel to the camera level the script names, then Enter, both as queued events of a virtual mouse and keyboard, so every turn
    ///     ends on the demo's own path (its Update, its EndTurn, VoxelWalker.AdvanceTurn);
    ///   - telling the loop, once, that the turn ended, and at which tier it began (read before the key goes down);
    ///   - handing the script's Invest and Draw inputs to the plan (no key is bound to them).
    ///
    /// FIRST-CITY MODE (the launch also names a scaling, VoxelLoopPanel.FlagArg RULE, which installs VoxelCityHud): plays the city test
    /// the way a player would, through the HUD's own buttons and the demo's own ground clicks, with queued events of a virtual mouse
    /// (VoxelLoopSelfTestCity.cs). With a graphics device and a report path, frames of it are drawn offscreen (both canvases drawn by the
    /// camera into a 1280 x 720 target, read back, saved as PNG beside the report, in a folder named after it with "-captures" added).
    ///
    /// Flags: --lane3-loop-selftest, --lane3-loop-selftest-out FILE, beside --cube-planet (and --scaled, as in play). Without FlagArg
    /// nothing here exists. Exit 0 only if every check passes.
    public sealed partial class VoxelLoopSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--lane3-loop-selftest", OutArg = "--lane3-loop-selftest-out";
        private const string LogPrefix = "[LoopSelfTest] ";
        private const float ReadySeconds = 120f, SettleSeconds = 60f, TurnWaitSeconds = 10f, LimitSeconds = 420f;

        [Serializable] public class Check { public string name; public bool pass; public string detail; }
        /// The script played once, under one placeholder scaling: the turn-by-turn record.
        [Serializable] public class Game
        {
            public string scaling, site1, site2, panelAtTheEnd;
            public long investCostUnit;
            public List<LoopPlanRow> rows = new List<LoopPlanRow>();
        }
        [Serializable] public class Report
        {
            public string result = "RUNNING", failureReason, commandLine, unityVersion, graphicsDeviceType, inputPump, body, mode;
            public int exitCode;
            public float realtimeSeconds;
            public List<Check> checks = new List<Check>();
            public List<Game> games = new List<Game>();
            public CityGame city;
            public List<Frame> frames = new List<Frame>();
            public List<string> steps = new List<string>();
            public List<string> errorsLogged = new List<string>();
        }

        public const int Width = 1280, Height = 720;
        private readonly Report _report = new Report();
        private string _outPath, _exception;
        private bool _finished, _manualPump, _pumpPending;
        private VoxelPlanetDemo _demo;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private static readonly Vector2 Parked = new Vector2(-10f, -10f); // off the screen: nothing is pointed at

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // every other launch: nothing happens
            var go = new GameObject(nameof(VoxelLoopSelfTest));
            DontDestroyOnLoad(go);
            var t = go.AddComponent<VoxelLoopSelfTest>();
            t._outPath = Arg(args, OutArg);
            t._report.commandLine = string.Join(" ", args);
        }

        private static string Arg(string[] args, string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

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
            if (_target != null) KeepCanvasesInFront();
            if (_finished) return;
            // an exception ends a coroutine where it stands: stop then, rather than wait for the time limit
            if (_exception != null) Finish(1, "an exception was logged: " + _exception);
            else if (Time.realtimeSinceStartup > LimitSeconds) Finish(3, $"timed out after {LimitSeconds:0} s");
        }

        private void Add(string name, bool pass, string detail)
        {
            _report.checks.Add(new Check { name = name, pass = pass, detail = detail });
            Debug.Log(LogPrefix + (pass ? "PASS " : "FAIL ") + name + " :: " + detail);
        }

        private void StepLog(string what) { _report.steps.Add($"[{Time.realtimeSinceStartup:0.0}s] {what}"); Debug.Log(LogPrefix + "STEP " + what); }

        private IEnumerator Run()
        {
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            _report.unityVersion = Application.unityVersion;
            _report.graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString();
            while (_demo == null || !_demo.Ready)
            {
                if (Time.realtimeSinceStartup > ReadySeconds) { Finish(3, $"no cube planet was ready after {ReadySeconds:0} s: launch with {VoxelPlanetDemo.FlagArg}"); yield break; }
                _demo = FindAnyObjectByType<VoxelPlanetDemo>();
                yield return null;
            }
            _report.body = _demo.Planet.BodyLabel;
            _mouse = InputSystem.AddDevice<Mouse>("LoopTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("LoopTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (updates == 0) { _manualPump = true; InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually; }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            QueueMouse(0f);

            if (Array.IndexOf(Environment.GetCommandLineArgs(), VoxelLoopPanel.FlagArg) >= 0)
            {
                _report.mode = "first city (" + VoxelLoopPanel.FlagArg + " in the launch: VoxelCityHud, played through its buttons)";
                yield return CityRun();
            }
            else
            {
                _report.mode = "slice 2 (the plan's script; no city HUD)";
                yield return Settle();
                foreach (var plan in VoxelLoopSelfTestPlan.Cases) yield return Play(plan);
            }

            Add("no error or exception was logged during the run", _report.errorsLogged.Count == 0,
                _report.errorsLogged.Count == 0 ? "errorsLogged empty" : $"{_report.errorsLogged.Count} logged; the first: {_report.errorsLogged[0]}");
            bool all = _report.checks.All(c => c.pass);
            Finish(all ? 0 : 1, all ? null : "a check failed: " + string.Join("; ", _report.checks.Where(c => !c.pass).Select(c => c.name)));
        }

        /// The script once, against a loop of its own. Each case must reach its verdict: every way out of here adds a check.
        private IEnumerator Play(LoopPlanCase plan)
        {
            var unit = _demo.Walker;
            StepLog($"the script under {plan.Scaling} (a placeholder): {plan.Script.Count} queued inputs, from turn {unit.Turn}, tier {unit.TurnTier}");
            var run = new LoopPlanRun(plan, _demo.Planet, unit);
            if (run.Problem != null) { Add(plan.Scaling + ": two sites were founded on real cells", false, run.Problem); yield break; }
            var game = new Game { scaling = plan.Scaling, investCostUnit = plan.InvestCostUnit, site1 = run.Loop.Sites[0].Cell.ToString(), site2 = run.Loop.Sites[1].Cell.ToString() };
            _report.games.Add(game);

            int firstTurn = unit.Turn, presses = 0;
            string stuck = null;
            while (stuck == null && run.Next(out var input))
            {
                LoopPlanRow row;
                if (input.Kind == LoopInputKind.EndTurn)
                {
                    yield return WheelToLevel(input.CameraLevel);
                    int turn = unit.Turn, tier = unit.TurnTier; // before the key: the turn about to end, and the tier it began at
                    yield return Press(Key.Enter);
                    presses++;
                    float until = Time.realtimeSinceStartup + TurnWaitSeconds;
                    while (unit.Turn == turn && Time.realtimeSinceStartup < until) yield return null;
                    if (unit.Turn != turn + 1) { stuck = $"Enter at k {_demo.ZoomLevel} in turn {turn}: the unit is in turn {unit.Turn}; the demo says: {_demo.LastMessage}"; break; }
                    row = run.TurnEnded(tier);
                }
                else row = run.PlayAction();
                if (row == null) { stuck = $"the queue gave '{input}' but nothing took it"; break; }
                game.rows.Add(row);
                StepLog($"{row.step}. {row.input}: {(row.taken ? "taken" : "REFUSED")} {row.amount}{(row.note.Length > 0 ? " (" + row.note + ")" : "")}; sites {row.sites}; loop {row.loopSeconds} s, unit {row.unitSeconds} s");
                yield return Frames(2);
            }
            Add(plan.Scaling + ": each queued Enter ended exactly one turn, on the demo's own path", stuck == null && presses > 0 && unit.Turn - firstTurn == presses,
                stuck ?? $"{presses} presses, turn {firstTurn} to {unit.Turn}");
            foreach (var c in VoxelLoopSelfTestPlan.Evaluate(plan, run.Rows)) Add(plan.Scaling + ": " + c.name, c.pass, c.detail);

            var words = new VoxelLoopPanel(plan.Scaling);
            words.Refresh(run.Loop, unit);
            game.panelAtTheEnd = words.Text;
        }

        // ------------------------------------------------------------------ queued input, as VoxelCameraSelfTest queues it

        private IEnumerator WheelToLevel(int k)
        {
            int guard = 0;
            while (_demo.ZoomLevel != k && guard++ < 200)
            {
                QueueMouse(_demo.ZoomLevel > k ? 1f : -1f); yield return Frames(1);
                QueueMouse(0f); yield return Frames(2);
            }
            yield return Settle();
        }

        /// Until the view rests and its ground is drawn: the demo ends no turn before that.
        private IEnumerator Settle()
        {
            yield return Frames(3);
            float until = Time.realtimeSinceStartup + SettleSeconds;
            while ((_demo.Gliding || _demo.Settling || _demo.TerrainBusy || _demo.Animating) && Time.realtimeSinceStartup < until) yield return null;
            yield return Frames(4);
        }

        private void QueueMouse(float scroll)
        {
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = Parked, scroll = new Vector2(0f, scroll) });
            if (_manualPump) _pumpPending = true;
        }

        /// The virtual mouse at a screen point, its left button down or up (no scroll).
        private void QueuePointer(Vector2 at, bool down)
        {
            _mouse.MakeCurrent();
            var state = new MouseState { position = at };
            if (down) state = state.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        private void Keys(params Key[] keys)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, keys.Length > 0 ? new KeyboardState(keys) : new KeyboardState());
            if (_manualPump) _pumpPending = true;
        }

        private IEnumerator Press(Key key) { Keys(key); yield return Frames(1); Keys(); yield return Frames(2); }
        private IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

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
