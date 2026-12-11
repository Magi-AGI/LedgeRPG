using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using LedgeRPG.Core.Determinism;
using LedgeRPG.Core.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Track B standalone-player self-test. Round 1 proved one turn through the real
    /// keyboard path. Round 4 adds the mouse path the owner asked for, plus a rendering
    /// leg, because round 3 shipped a build nobody had seen drawn, and it rendered pink.
    ///
    /// The test is inert unless the process was launched with --ledgerpg-selftest:
    /// InstallIfRequested() returns before creating anything, so a normal player, or
    /// Play Mode in the Editor, never gets this component.
    ///
    /// Legs, in order:
    ///  1. Setup: the live episode equals an independently seeded Core World, and
    ///     every renderer the scene built uses the shipped URP material.
    ///  2. Render (only when a graphics device exists, i.e. not under -nographics):
    ///     the real game camera renders into a RenderTexture, read back to PNG. The
    ///     frame is sampled at the unit, a tile, food and a rock, and scanned for
    ///     magenta, the colour Unity draws for a missing or unsupported shader.
    ///  3. Keyboard regression, round 1's plan unchanged: key events from a virtual
    ///     Keyboard -> KeyboardInputHandler -> LedgeRPGBootstrap.TryApply -> Submit.
    ///  4. Mouse: pointer events from a virtual Mouse device
    ///     (InputSystem.QueueStateEvent(MouseState{position, buttons})) ->
    ///     Mouse.current -> UnitMouseController (camera ray; unit, food and rock
    ///     colliders, or the board plane) -> TryApply -> Submit. The self-test only
    ///     aims the pointer (Camera.WorldToScreenPoint) and reads results; it never
    ///     calls the picker or Submit. It does cast a physics ray of its own to
    ///     choose click targets that nothing else stands in front of. That is plan
    ///     selection only; it never produces a result.
    ///  5. Control (render runs only): one primitive left on Unity's default material
    ///     is rendered the same way, to show what round 3's scene was drawing.
    ///
    /// Expected states come from an "oracle" World, advanced in lock-step by the
    /// action each input should produce (none for a refused click). After every
    /// input, the live episode must be structurally identical to the oracle.
    ///
    /// Writes a JSON report to the path after --ledgerpg-selftest-out; PNGs go to the
    /// directory after --ledgerpg-selftest-capture. Logs the report, then quits with
    /// exit code 0 on PASS, or nonzero if any check failed.
    [DefaultExecutionOrder(-10000)]
    public sealed class LedgeRPGSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--ledgerpg-selftest";
        public const string OutArg = "--ledgerpg-selftest-out";
        public const string CaptureArg = "--ledgerpg-selftest-capture";

        private const string LogPrefix = "[LedgeRPGSelfTest] ";
        private const float TimeoutSeconds = 120f;
        private const int ProbeFrames = 5;
        private const float PositionTolerance = 1e-4f;
        private const int CaptureWidth = 1280;
        private const int CaptureHeight = 720;

        private const int ExitPass = 0;
        private const int ExitCheckFailed = 1;
        private const int ExitSetupFailed = 2;
        private const int ExitTimeout = 3;
        private const int ExitException = 4;

        private enum StepKind
        {
            LegalMove,
            BlockedMove,
            EndTurn,
            MoveAgain
        }

        private sealed class PlannedStep
        {
            public string Name;
            public StepKind Kind;
            public RPGActionKind Action;
            public Key Key;
            public HexCoord From;
            public HexCoord To;
        }

        private enum MouseKind
        {
            SelectUnit,
            MoveValid,
            RefuseFar,
            RefuseBlocked,
            MoveAgain,
            ActInPlace,
            Deselect,
            ClickWhileUnselected
        }

        private sealed class MouseStep
        {
            public string Name;
            public MouseKind Kind;
            public HexCoord Target;
            public bool AimAtUnit;
            public bool RightButton;
            public RPGActionKind? Expected;
        }

        private static readonly MouseKind[] MouseSequence =
        {
            MouseKind.SelectUnit, MouseKind.MoveValid, MouseKind.RefuseFar, MouseKind.RefuseBlocked,
            MouseKind.MoveAgain, MouseKind.ActInPlace, MouseKind.Deselect, MouseKind.ClickWhileUnselected
        };

        // On screen (camera south of the board, looking north): SE right, NW left,
        // SW down-left, S down-right, NE up-right, N up-left. The lower and
        // sideways neighbours come first, because the unit's capsule can't hide them.
        private static readonly RPGActionKind[] ScreenSafeOrder =
        {
            RPGActionKind.MoveSE, RPGActionKind.MoveNW, RPGActionKind.MoveSW,
            RPGActionKind.MoveS, RPGActionKind.MoveNE, RPGActionKind.MoveN
        };

        private static readonly RPGActionKind[] Moves = RPGActions.All.Where(RPGActions.IsMove).ToArray();

        [Serializable]
        private sealed class CheckRecord
        {
            public string step;
            public string name;
            public bool pass;
            public string detail;
        }

        [Serializable]
        private sealed class SampleRecord
        {
            public string what;
            public string expected;
            public int x;
            public int y;
            public float r;
            public float g;
            public float b;
            public string colourClass;
            public bool matches;
        }

        [Serializable]
        private sealed class FrameRecord
        {
            public string label;
            public string sceneFile;
            public string hudFile;
            public int width;
            public int height;
            public int magentaPixels;
            public int distinctColours;
            public List<SampleRecord> samples = new List<SampleRecord>();
        }

        [Serializable]
        private sealed class ControlRecord
        {
            public string shaderName = "";
            public bool shaderSupported;
            public string file = "";
            public float r;
            public float g;
            public float b;
            public string colourClass = "";
        }

        [Serializable]
        private sealed class MaterialRecord
        {
            public string source = "";
            public string baseShader = "";
            public bool baseShaderSupported;
            public int renderersChecked;
            public List<string> renderersNotOnPaperMaterial = new List<string>();
        }

        [Serializable]
        private sealed class Report
        {
            public string schema = "ledgerpg-selftest/2";
            public string result = "FAIL";
            public int exitCode = -1;
            public string failureReason = "";
            public string unityVersion;
            public bool isBatchMode;
            public string graphicsDevice;
            public string commandLine;
            public string scenePath;
            public long seed;
            public int gridSize;
            public int foodCount;
            public int obstacleCount;
            public int stepLimit;
            public string screen = "";
            public string plan;
            public string mousePlan = "";
            public string inputPath =
                "InputSystem.QueueStateEvent(virtual Keyboard) -> Keyboard.current.<key>.wasPressedThisFrame -> " +
                "KeyboardInputHandler.ReadActionThisFrame -> LedgeRPGBootstrap.Update -> TryApply -> " +
                "IRpgActionSubmitter.Submit -> World.ApplyAction";
            public string mousePath =
                "InputSystem.QueueStateEvent(virtual Mouse, MouseState{position, buttons}) -> Mouse.current -> " +
                "UnitMouseController.ReadActionThisFrame (Camera.ScreenPointToRay; Physics.Raycast against the unit/" +
                "food/rock colliders, else the board plane -> HexLayout.FromWorld) -> LedgeRPGBootstrap.Update -> " +
                "TryApply -> IRpgActionSubmitter.Submit -> World.ApplyAction";
            public string inputPump;
            public int inputUpdatesInProbe;
            public string inputUpdateMode;
            public string backgroundBehavior;
            public bool runInBackground;
            public string[] devicesBeforeVirtualDevices = new string[0];
            public string virtualKeyboard;
            public string virtualMouse;
            public int keyPresses;
            public int mouseClicks;
            public MaterialRecord material = new MaterialRecord();
            public bool renderCaptured;
            public string renderSkippedReason = "";
            public List<FrameRecord> frames = new List<FrameRecord>();
            public ControlRecord control = new ControlRecord();
            public int checksPassed;
            public int checksFailed;
            public List<CheckRecord> checks = new List<CheckRecord>();
            public List<CheckRecord> observations = new List<CheckRecord>();
            public List<string> errorsLogged = new List<string>();
            public string finalState;
            public int framesElapsed;
            public float realtimeSeconds;
        }

        private readonly Report _report = new Report();
        private readonly List<PlannedStep> _steps = new List<PlannedStep>();

        private string _outPath;
        private string _captureDir;
        private float _deadline;
        private bool _finished;
        private bool _stepFailed;
        private bool _manualPump;
        private bool _pumpPending;
        private string _pendingFatal;
        private string _step = "setup";
        private int _frames;

        private LedgeRPGBootstrap _boot;
        private AgentView _agent;
        private HexGridRenderer _grid;
        private HudView _hud;
        private UnitMouseController _picker;
        private Text _hudText;
        private Text _hudHelp;
        private Camera _cam;
        private RenderTexture _pickingTarget;
        private Keyboard _keyboard;
        private Mouse _virtualMouse;
        private World _oracle;
        private World _before;
        private World _afterPress;
        private Vector3 _agentBefore;
        private MouseStep _mouseStep;
        private HexCoord _mouseOrigin;
        private Vector2 _aim;

        private static bool CanRender =>
            SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // normal launches: nothing happens

            var go = new GameObject(nameof(LedgeRPGSelfTest));
            DontDestroyOnLoad(go);
            var selfTest = go.AddComponent<LedgeRPGSelfTest>();
            selfTest._outPath = ArgValue(args, OutArg);
            selfTest._captureDir = ArgValue(args, CaptureArg);
            selfTest._report.commandLine = string.Join(" ", args);
        }

        private static string ArgValue(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            Application.logMessageReceived += OnLogMessage;
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnLogMessage;
        }

        private void Update()
        {
            _frames++;

            // Manual-pump fallback only (see Run): process the queued input event
            // before LedgeRPGBootstrap.Update reads it. DefaultExecutionOrder(-10000)
            // runs this Update first.
            if (_manualPump && _pumpPending)
            {
                _pumpPending = false;
                InputSystem.Update();
            }

            if (_finished) return;
            if (_pendingFatal != null)
                Finish(ExitException, _pendingFatal);
            else if (Time.realtimeSinceStartup > _deadline)
                Finish(ExitTimeout, $"timed out after {TimeoutSeconds}s in step '{_step}'");
        }

        private void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (_finished || condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            if ((type == LogType.Exception || type == LogType.Assert) && _pendingFatal == null)
                _pendingFatal = $"{type} logged during step '{_step}': {condition}";
            else if ((type == LogType.Error || type == LogType.Warning) && _report.errorsLogged.Count < 20)
                _report.errorsLogged.Add(type + ": " + condition);
        }

        private IEnumerator Run()
        {
            _report.unityVersion = Application.unityVersion;
            _report.isBatchMode = Application.isBatchMode;
            _report.graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName;
            Log($"enabled; unity={Application.unityVersion} batchmode={Application.isBatchMode} " +
                $"gfx={_report.graphicsDevice} out={_outPath ?? "(none)"} capture={_captureDir ?? "(none)"}");

            // Headless-run accommodations, applied ONLY under --ledgerpg-selftest.
            // A -batchmode player has no focused window. With the shipped settings
            // (runInBackground: 0, default BackgroundBehavior), Input System 1.19
            // discards queued events while unfocused (InputManager.
            // ShouldFlushEventBuffer) and disables newly added non-background devices
            // (InputManager.AddDevice). Neither knob changes the device -> control ->
            // handler path.
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _report.runInBackground = Application.runInBackground;
            _report.backgroundBehavior = InputSystem.settings.backgroundBehavior.ToString();

            // 1. Wait for LedgeRPGBootstrap.Start() to build the episode.
            _step = "wait-for-bootstrap";
            while (true)
            {
                if (_finished) yield break;
                _boot = FindAnyObjectByType<LedgeRPGBootstrap>(); // the scene has exactly one
                if (_boot != null && _boot.SnapshotWorld() != null) break;
                yield return null;
            }
            if (!Guard(Setup, ExitSetupFailed)) yield break;

            // 2. Attach a virtual keyboard and mouse (AddDevice makes each the
            //    current one), and find out whether the player loop pumps Input
            //    System updates.
            _step = "input-probe";
            _report.devicesBeforeVirtualDevices =
                InputSystem.devices.Select(d => $"{d.layout}:{d.name}#{d.deviceId}").ToArray();
            _keyboard = InputSystem.AddDevice<Keyboard>("LedgeRPGSelfTestKeyboard");
            _virtualMouse = InputSystem.AddDevice<Mouse>("LedgeRPGSelfTestMouse");
            _report.virtualKeyboard = $"{_keyboard.layout}:{_keyboard.name}#{_keyboard.deviceId}";
            _report.virtualMouse = $"{_virtualMouse.layout}:{_virtualMouse.name}#{_virtualMouse.deviceId}";

            int updates = 0;
            Action countUpdate = () => updates++;
            InputSystem.onAfterUpdate += countUpdate;
            for (int i = 0; i < ProbeFrames && !_finished; i++)
                yield return null;
            InputSystem.onAfterUpdate -= countUpdate;
            if (_finished) yield break;

            _report.inputUpdatesInProbe = updates;
            if (updates == 0)
            {
                // Fallback, reported in the result: nothing pumps Input System
                // updates in this player loop, so this component calls
                // InputSystem.Update() once per input event, before
                // LedgeRPGBootstrap.Update. The device -> control -> handler path
                // is unchanged; only the trigger of the input update differs.
                _manualPump = true;
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            }
            _report.inputPump = _manualPump
                ? "manual fallback: InputSystem.Update() from LedgeRPGSelfTest.Update, ordered before LedgeRPGBootstrap.Update"
                : "player loop: Input System dynamic update before MonoBehaviour.Update";
            _report.inputUpdateMode = InputSystem.settings.updateMode.ToString();
            Log($"input probe: {updates} input update(s) in {ProbeFrames} frames -> {_report.inputPump}");

            if (!Guard(CheckIdle, ExitCheckFailed)) yield break;

            // 3. Render the opening frame, if there is a graphics device to render with.
            if (CanRender && !string.IsNullOrEmpty(_captureDir))
            {
                _step = "render-start";
                if (!Guard(() => CaptureFrame("start"), ExitCheckFailed)) yield break;
            }
            else
            {
                _report.renderSkippedReason = !CanRender
                    ? "no graphics device (launched with -nographics): nothing is drawn, so this run cannot check colour"
                    : "no " + CaptureArg + " directory was given";
                Log("render leg skipped: " + _report.renderSkippedReason);
            }

            // 4. Keyboard regression: round 1's one-turn sequence. One key-down (one
            //    input update), then one key-up (the next input update), per action.
            foreach (var step in _steps)
            {
                _step = step.Name;
                if (!Guard(() => BeginStep(step), ExitCheckFailed)) yield break;

                QueueKey(step.Key);
                yield return null; // next frame: input update -> wasPressedThisFrame -> bootstrap acts
                if (_finished) yield break;
                if (!Guard(() => CheckAfterPress(step), ExitCheckFailed)) yield break;

                QueueKey(null);
                yield return null; // following frame: key-up processed; must not act again
                if (_finished) yield break;
                if (!Guard(CheckAfterRelease, ExitCheckFailed)) yield break;
            }

            // 5. Mouse. Each click is three input updates: pointer moves onto the
            //    target (hover), button down (the controller acts), button up (it
            //    must not act again).
            _step = "mouse-setup";
            if (!Guard(MouseSetup, ExitCheckFailed)) yield break;
            foreach (var kind in MouseSequence)
            {
                _step = "mouse-plan-" + kind;
                if (!Guard(() => PlanMouse(kind), ExitCheckFailed)) yield break;
                var ms = _mouseStep;
                if (ms == null) continue; // optional case not available on this seed (recorded)
                _step = ms.Name;

                if (!Guard(() => AimAt(ms), ExitCheckFailed)) yield break;
                QueueMouse(_aim, false, false);
                yield return null;
                if (_finished) yield break;
                if (!Guard(() => CheckHover(ms), ExitCheckFailed)) yield break;

                if (!Guard(() => BeginMouseStep(ms), ExitCheckFailed)) yield break;
                QueueMouse(_aim, !ms.RightButton, ms.RightButton);
                yield return null;
                if (_finished) yield break;
                if (!Guard(() => CheckAfterMouse(ms), ExitCheckFailed)) yield break;

                QueueMouse(_aim, false, false);
                yield return null;
                if (_finished) yield break;
                if (!Guard(CheckAfterMouseRelease, ExitCheckFailed)) yield break;

                if (ms.Kind == MouseKind.SelectUnit && CanRender && !string.IsNullOrEmpty(_captureDir))
                {
                    _step = "render-selected";
                    if (!Guard(() => CaptureFrame("selected"), ExitCheckFailed)) yield break;
                }
            }

            // 6. The HUD must describe the controls the build actually has.
            _step = "hud-controls";
            if (!Guard(CheckHudControls, ExitCheckFailed)) yield break;

            // 7. Control: what an untouched CreatePrimitive looks like in this player.
            if (CanRender && !string.IsNullOrEmpty(_captureDir))
            {
                _step = "render-control";
                if (!Guard(RenderControl, ExitCheckFailed)) yield break;
            }

            _step = "done";
            Finish(ExitPass, "");
        }

        // ------------------------------------------------------------------ setup

        private bool Setup()
        {
            _step = "setup";
            var scene = SceneManager.GetActiveScene();
            _report.scenePath = scene.path;
            _report.seed = _boot.Seed;
            _report.gridSize = _boot.GridSize;
            _report.foodCount = _boot.FoodCount;
            _report.obstacleCount = _boot.ObstacleCount;
            _report.stepLimit = _boot.StepLimit;

            _agent = _boot.GetComponentInChildren<AgentView>(true);
            _grid = _boot.GetComponentInChildren<HexGridRenderer>(true);
            _hud = _boot.GetComponentInChildren<HudView>(true);
            _picker = _boot.GetComponentInChildren<UnitMouseController>(true);
            var texts = _hud != null ? _hud.GetComponentsInChildren<Text>(true) : new Text[0];
            _hudText = texts.FirstOrDefault(t => t.name == "HudText");
            _hudHelp = texts.FirstOrDefault(t => t.name == "HudHelp");
            _cam = Camera.main;

            Check("active scene is LedgeRPGMain.unity",
                (scene.path ?? "").EndsWith("LedgeRPGMain.unity", StringComparison.Ordinal), scene.path);
            Check("AgentView, HexGridRenderer, UnitMouseController, both HUD texts and Camera.main exist",
                _agent != null && _grid != null && _picker != null && _hudText != null && _hudHelp != null && _cam != null,
                $"agent={_agent != null} grid={_grid != null} picker={_picker != null} " +
                $"hudText={_hudText != null} hudHelp={_hudHelp != null} camera={_cam != null}");
            if (_stepFailed) return false;

            // Oracle: an independent Core World seeded from the bootstrap's public fields.
            _oracle = new World(_boot.Seed, _boot.GridSize, _boot.FoodCount, _boot.ObstacleCount, _boot.StepLimit);
            var live = _boot.SnapshotWorld();
            var diff = Diff(live, _oracle);
            Check("live episode equals an independently seeded Core World", diff.Count == 0, Changed(diff));
            Check("episode starts fresh", live.Step == 0 && live.Energy == 1.0 && !live.Done, Describe(live));

            CheckMaterials();
            if (!BuildPlan(live)) return false;
            CheckHud(live);
            CheckAgentOnTile(live.AgentPos);
            return true;
        }

        /// The pink fix, checked inside the shipped player: the base material came
        /// from Resources (so URP/Lit is in this build), and every renderer the
        /// scene built uses it.
        private void CheckMaterials()
        {
            var baseMaterial = PaperMaterials.Base;
            var m = _report.material;
            m.source = PaperMaterials.Source;
            m.baseShader = baseMaterial.shader != null ? baseMaterial.shader.name : "null";
            m.baseShaderSupported = baseMaterial.shader != null && baseMaterial.shader.isSupported;

            var renderers = _boot.GetComponentsInChildren<Renderer>(true);
            m.renderersChecked = renderers.Length;
            foreach (var r in renderers)
                if (r.sharedMaterial != baseMaterial)
                    m.renderersNotOnPaperMaterial.Add(
                        r.name + ": " + (r.sharedMaterial != null && r.sharedMaterial.shader != null
                            ? r.sharedMaterial.shader.name : "no material"));

            Check("base material ships in the player under Resources (not the Shader.Find fallback)",
                m.source.StartsWith("Resources/", StringComparison.Ordinal), m.source);
            Check("base material uses Universal Render Pipeline/Lit",
                m.baseShader == PaperMaterials.UrpLitShaderName, m.baseShader);
            Check("every renderer the scene built uses the shared URP material",
                renderers.Length > 0 && m.renderersNotOnPaperMaterial.Count == 0,
                $"{renderers.Length} renderers; not on it: " +
                (m.renderersNotOnPaperMaterial.Count == 0 ? "none" : string.Join("; ", m.renderersNotOnPaperMaterial)));
            if (CanRender)
                Check("URP/Lit is supported on this graphics device", m.baseShaderSupported,
                    SystemInfo.graphicsDeviceType.ToString());
        }

        /// Mirrors OneTurnPlan.Find(world, BlockKind.Obstacle) in
        /// LedgeRPG.Core.Tests/OneTurnProofTests.cs line for line, so both legs
        /// derive the same moves from the same seeded grid.
        private bool BuildPlan(World w)
        {
            var moves = RPGActions.All.Where(RPGActions.IsMove).ToList();
            var start = w.AgentPos;
            foreach (var first in moves)
            {
                var reached = Target(start, first);
                if (!Passable(w, reached)) continue;

                RPGActionKind? blocked = null;
                foreach (var m in moves)
                {
                    var t = Target(reached, m);
                    if (w.InBounds(t) && w.TileAt(t) == TileType.Obstacle) { blocked = m; break; }
                }
                if (blocked == null) continue;

                RPGActionKind? second = null;
                foreach (var m in moves)
                {
                    var t = Target(reached, m);
                    if (Passable(w, t) && t != start) { second = m; break; }
                }
                if (second == null) continue;

                AddStep("1-legal-move", StepKind.LegalMove, first, start, reached);
                AddStep("2-illegal-move-blocked", StepKind.BlockedMove, blocked.Value, reached, Target(reached, blocked.Value));
                AddStep("3-end-turn-rest", StepKind.EndTurn, RPGActionKind.Rest, reached, reached);
                AddStep("4-move-again-from-reached-hex", StepKind.MoveAgain, second.Value, reached, Target(reached, second.Value));
                _report.plan = string.Join("; ", _steps.Select(s => $"{s.Name}: key {s.Key} -> {s.Action} {s.From}->{s.To}"));
                Check("one-turn plan derived from the seeded grid", true, _report.plan);
                return true;
            }
            Check("one-turn plan derived from the seeded grid", false,
                "no legal first move whose reached hex has an obstacle neighbour and a legal second move");
            return false;
        }

        private void AddStep(string name, StepKind kind, RPGActionKind action, HexCoord from, HexCoord to)
            => _steps.Add(new PlannedStep { Name = name, Kind = kind, Action = action, Key = KeyFor(action), From = from, To = to });

        private bool CheckIdle()
        {
            _step = "idle";
            var live = _boot.SnapshotWorld();
            var diff = Diff(live, _oracle);
            Check("no key pressed -> no action applied", diff.Count == 0 && live.Step == 0, Describe(live));
            Check("Keyboard.current is the self-test keyboard", Keyboard.current == _keyboard,
                Keyboard.current != null ? Keyboard.current.name : "null");
            return true;
        }

        // ------------------------------------------------------------------ keyboard steps

        private bool BeginStep(PlannedStep step)
        {
            _before = _boot.SnapshotWorld();
            _agentBefore = _agent.transform.position;
            Check("starts from the expected hex", _before.AgentPos == step.From,
                $"expected {step.From}, live {_before.AgentPos}");
            // The oracle takes the action this key is expected to produce.
            _oracle.ApplyAction(step.Action);
            return true;
        }

        private bool CheckAfterPress(PlannedStep step)
        {
            var after = _boot.SnapshotWorld();
            _afterPress = after;
            var agentAfter = _agent.transform.position;
            var changed = Diff(_before, after);
            var vsOracle = Diff(after, _oracle);

            Check($"key {step.Key} produced exactly {step.Action} (live episode == oracle)", vsOracle.Count == 0,
                vsOracle.Count == 0 ? Describe(after) : "differs from oracle in " + Changed(vsOracle) + "; live " + Describe(after));
            Check("Keyboard.current is the self-test keyboard", Keyboard.current == _keyboard,
                Keyboard.current != null ? Keyboard.current.name : "null");

            switch (step.Kind)
            {
                case StepKind.LegalMove:
                case StepKind.MoveAgain:
                {
                    Check("moved to the expected neighbour hex", after.AgentPos == step.To && after.AgentPos != _before.AgentPos,
                        $"{_before.AgentPos} -> {after.AgentPos}, expected {step.To}");
                    Check("spent exactly MoveEnergyCost", after.Energy == _before.Energy - World.MoveEnergyCost,
                        $"{Fmt(_before.Energy)} -> {Fmt(after.Energy)}");
                    Check("step advanced by one", after.Step == _before.Step + 1, $"{_before.Step} -> {after.Step}");
                    Check("changed members == AgentPos, Energy, Step, _visited",
                        SameMembers(changed, "AgentPos", "Energy", "Step", "_visited"), Changed(changed));
                    var expectedShift = HexLayout.ToWorld(step.To, _agent.TileSize) - HexLayout.ToWorld(step.From, _agent.TileSize);
                    var shift = agentAfter - _agentBefore;
                    Check("agent transform moved by the HexLayout offset", (shift - expectedShift).magnitude < PositionTolerance,
                        $"moved {V(shift)}, expected {V(expectedShift)}");
                    CheckAgentOnTile(after.AgentPos);
                    break;
                }
                case StepKind.BlockedMove:
                    Check("target hex is an obstacle", after.InBounds(step.To) && after.TileAt(step.To) == TileType.Obstacle,
                        step.To.ToString());
                    Check("position unchanged", after.AgentPos == _before.AgentPos, after.AgentPos.ToString());
                    Check("energy unchanged (bit-for-bit)", after.Energy == _before.Energy, Fmt(after.Energy));
                    Check("step advanced by one (a blocked move consumes a step: Core rule, see handoff correction)",
                        after.Step == _before.Step + 1, $"{_before.Step} -> {after.Step}");
                    Check("changed members == Step", SameMembers(changed, "Step"), Changed(changed));
                    Check("agent transform did not move", Same(agentAfter, _agentBefore), V(agentAfter));
                    CheckAgentOnTile(after.AgentPos);
                    break;
                case StepKind.EndTurn:
                    Check("changed members == Step (Rest advances Step only)", SameMembers(changed, "Step"), Changed(changed));
                    Check("energy not replenished", after.Energy == _before.Energy && after.Energy < 1.0, Fmt(after.Energy));
                    Check("agent transform did not move", Same(agentAfter, _agentBefore), V(agentAfter));
                    break;
            }

            CheckHud(after);
            return true;
        }

        private bool CheckAfterRelease()
        {
            var live = _boot.SnapshotWorld();
            var diff = Diff(_afterPress, live);
            Check("key release produced no further action (edge-triggered)", diff.Count == 0, Changed(diff));
            return true;
        }

        // ------------------------------------------------------------------ mouse steps

        private bool MouseSetup()
        {
            if (_cam == null) _cam = Camera.main;
            Check("Camera.main exists for picking", _cam != null, _cam != null ? _cam.name : "null");
            if (_cam == null) return false;

            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}";
            if (_cam.pixelWidth < 16 || _cam.pixelHeight < 16)
            {
                // A batch player may have no screen. Give the camera a target with a
                // size so pointer coordinates mean something. Production picking
                // still uses Camera.ScreenPointToRay unchanged.
                _pickingTarget = new RenderTexture(CaptureWidth, CaptureHeight, 24);
                _cam.targetTexture = _pickingTarget;
                _report.screen += $" -> camera retargeted to a {CaptureWidth}x{CaptureHeight} RenderTexture for picking";
            }
            Log("screen: " + _report.screen);

            Check("the unit starts unselected", !_picker.Selected && !_agent.IsSelectedShown,
                $"selected={_picker.Selected} disc={_agent.IsSelectedShown}");
            return true;
        }

        private bool PlanMouse(MouseKind kind)
        {
            _mouseStep = PlanMouseStep(kind);
            if (_mouseStep != null)
                _report.mousePlan += (_report.mousePlan.Length > 0 ? "; " : "") +
                    $"{_mouseStep.Name}: {(_mouseStep.RightButton ? "right" : "left")}-click " +
                    $"{(_mouseStep.AimAtUnit ? "unit at " : "hex ")}{_mouseStep.Target} -> " +
                    (_mouseStep.Expected.HasValue ? _mouseStep.Expected.Value.ToString() : "nothing submitted");
            return true;
        }

        private MouseStep PlanMouseStep(MouseKind kind)
        {
            var w = _boot.SnapshotWorld();
            var at = w.AgentPos;
            switch (kind)
            {
                case MouseKind.SelectUnit:
                    return new MouseStep { Name = "m1-click-unit-selects-it", Kind = kind, Target = at, AimAtUnit = true };

                case MouseKind.MoveValid:
                {
                    // Prefer a neighbour that has a rock next to it (so the blocked
                    // click can be shown from the hex reached) and another open
                    // neighbour (so the repeat move is possible from there).
                    _mouseOrigin = at;
                    HexCoord? best = null;
                    bool bestHasRock = false;
                    foreach (var m in ScreenSafeOrder)
                    {
                        var t = Target(at, m);
                        if (!Passable(w, t) || !ClickReaches(t)) continue;
                        bool hasNext = Moves.Any(m2 => { var t2 = Target(t, m2); return Passable(w, t2) && t2 != at; });
                        if (!hasNext) continue;
                        bool hasRock = Moves.Any(m2 => { var t2 = Target(t, m2); return w.InBounds(t2) && w.TileAt(t2) == TileType.Obstacle; });
                        if (best == null || (hasRock && !bestHasRock))
                        {
                            best = t;
                            bestHasRock = hasRock;
                            if (hasRock) break;
                        }
                    }
                    Check("mouse plan: a clickable open neighbour exists", best.HasValue, at.ToString());
                    if (!best.HasValue) return null;
                    return new MouseStep
                    {
                        Name = "m2-click-neighbour-moves", Kind = kind, Target = best.Value,
                        Expected = MoveTo(at, best.Value)
                    };
                }

                case MouseKind.RefuseFar:
                    foreach (var m in ScreenSafeOrder)
                    {
                        var t = Target(Target(at, m), m); // two hexes away in a straight line
                        if (Passable(w, t) && ClickReaches(t))
                            return new MouseStep { Name = "m3-click-hex-two-away-is-refused", Kind = kind, Target = t };
                    }
                    Check("mouse plan: a clickable open hex two steps away exists", false, at.ToString());
                    return null;

                case MouseKind.RefuseBlocked:
                    foreach (var m in ScreenSafeOrder)
                    {
                        var t = Target(at, m);
                        if (w.InBounds(t) && w.TileAt(t) == TileType.Obstacle && ClickReaches(t))
                            return new MouseStep { Name = "m4-click-adjacent-rock-is-refused", Kind = kind, Target = t };
                    }
                    Observe("mouse plan: a clickable rock next to the hex reached (otherwise the blocked click is skipped on this seed)",
                        false, at.ToString());
                    return null;

                case MouseKind.MoveAgain:
                    foreach (var m in ScreenSafeOrder)
                    {
                        var t = Target(at, m);
                        if (Passable(w, t) && t != _mouseOrigin && ClickReaches(t))
                            return new MouseStep
                            {
                                Name = "m5-click-neighbour-moves-again-from-hex-reached", Kind = kind, Target = t,
                                Expected = MoveTo(at, t)
                            };
                    }
                    Check("mouse plan: a second clickable open neighbour exists", false, at.ToString());
                    return null;

                case MouseKind.ActInPlace:
                    return new MouseStep
                    {
                        Name = "m6-click-selected-unit-acts-in-place", Kind = kind, Target = at, AimAtUnit = true,
                        Expected = w.TileAt(at) == TileType.Food ? RPGActionKind.Examine : RPGActionKind.Rest
                    };

                case MouseKind.Deselect:
                    return new MouseStep
                    {
                        Name = "m7-right-click-deselects", Kind = kind, Target = at, AimAtUnit = true, RightButton = true
                    };

                case MouseKind.ClickWhileUnselected:
                    foreach (var m in ScreenSafeOrder)
                    {
                        var t = Target(at, m);
                        if (Passable(w, t) && ClickReaches(t))
                            return new MouseStep { Name = "m8-click-hex-while-unselected-does-nothing", Kind = kind, Target = t };
                    }
                    Check("mouse plan: a clickable open neighbour exists for the unselected click", false, at.ToString());
                    return null;
            }
            return null;
        }

        /// Plan selection only: true when nothing but the intended hex (or its own
        /// food or rock) is under that hex's centre from the camera.
        private bool ClickReaches(HexCoord target)
        {
            Physics.SyncTransforms();
            var sp = _cam.WorldToScreenPoint(HexTop(target));
            if (sp.z <= 0f) return false;
            var ray = _cam.ScreenPointToRay(sp);
            if (!Physics.Raycast(ray, out var hit, 500f, ~0, QueryTriggerInteraction.Ignore)) return true;
            if (_agent.IsBody(hit.collider)) return false;
            return _grid.TryGetDecorationHex(hit.collider.gameObject, out var at) && at == target;
        }

        private bool AimAt(MouseStep ms)
        {
            Physics.SyncTransforms();
            Vector3 world = ms.AimAtUnit ? _agent.BodyRenderer.bounds.center : HexTop(ms.Target);
            var sp = _cam.WorldToScreenPoint(world);
            _aim = new Vector2(sp.x, sp.y);
            Check("aim point is in front of the camera and inside its pixel rect",
                sp.z > 0f && sp.x >= 0f && sp.y >= 0f && sp.x <= _cam.pixelWidth && sp.y <= _cam.pixelHeight,
                $"{V2(_aim)} in {_cam.pixelWidth}x{_cam.pixelHeight}");
            return true;
        }

        private bool BeginMouseStep(MouseStep ms)
        {
            _before = _boot.SnapshotWorld();
            _agentBefore = _agent.transform.position;
            if (ms.Expected.HasValue) _oracle.ApplyAction(ms.Expected.Value);
            return true;
        }

        private bool CheckHover(MouseStep ms)
        {
            var live = _boot.SnapshotWorld();
            Check("moving the pointer alone changed nothing", Diff(live, _oracle).Count == 0, Describe(live));
            Check("Mouse.current is the self-test mouse", Mouse.current == _virtualMouse,
                Mouse.current != null ? Mouse.current.name : "null");
            var hovered = _picker.Hovered;
            Check($"production picking maps the pointer to {ms.Target}",
                hovered.HasValue && hovered.Value == ms.Target,
                "hovered " + (hovered.HasValue ? hovered.Value.ToString() : "nothing") + $" at pointer {V2(_aim)}");

            switch (ms.Kind)
            {
                case MouseKind.MoveValid:
                case MouseKind.MoveAgain:
                    Check("the hovered move target is drawn in the hover colour",
                        SameColour(TileColour(ms.Target), HexGridRenderer.HoverColor), C(TileColour(ms.Target)));
                    break;
                case MouseKind.RefuseFar:
                {
                    var c = TileColour(ms.Target);
                    Check("the hovered far hex is not highlighted as a move target",
                        !SameColour(c, HexGridRenderer.HoverColor) && !SameColour(c, HexGridRenderer.TargetColor), C(c));
                    break;
                }
            }
            return true;
        }

        private bool CheckAfterMouse(MouseStep ms)
        {
            var after = _boot.SnapshotWorld();
            _afterPress = after;
            var changed = Diff(_before, after);
            var vsOracle = Diff(after, _oracle);
            string expected = ms.Expected.HasValue ? ms.Expected.Value.ToString() : "nothing";

            Check("Mouse.current is the self-test mouse", Mouse.current == _virtualMouse,
                Mouse.current != null ? Mouse.current.name : "null");
            Check($"click produced exactly {expected} (live episode == oracle)", vsOracle.Count == 0,
                vsOracle.Count == 0 ? Describe(after) : "differs from oracle in " + Changed(vsOracle) + "; live " + Describe(after));

            switch (ms.Kind)
            {
                case MouseKind.SelectUnit:
                {
                    Check("clicking the unit selected it", _picker.Selected, "");
                    Check("the yellow selection disc is shown", _agent.IsSelectedShown, "");
                    Check("selecting does not advance the episode (Step, Energy and position unchanged)",
                        changed.Count == 0, Changed(changed) + "; " + Describe(after));
                    Check("the click hit the unit's capsule collider", _picker.LastPick.StartsWith("unit", StringComparison.Ordinal),
                        _picker.LastPick);
                    var open = OpenNeighbours(after);
                    Check("every open neighbour is highlighted as a move target, and nothing else",
                        _grid.HighlightedTargetCount == open.Count && open.All(IsHighlighted),
                        $"{_grid.HighlightedTargetCount} highlighted; open neighbours: {string.Join(" ", open)}");
                    Check("HUD shows the unit as selected", (_hudText.text ?? "").Contains("Unit: selected"), Shown(_hudText.text));
                    break;
                }
                case MouseKind.MoveValid:
                case MouseKind.MoveAgain:
                {
                    var agentAfter = _agent.transform.position;
                    Check("the unit moved to the clicked neighbour", after.AgentPos == ms.Target && after.AgentPos != _before.AgentPos,
                        $"{_before.AgentPos} -> {after.AgentPos}, expected {ms.Target}");
                    Check("spent exactly MoveEnergyCost", after.Energy == _before.Energy - World.MoveEnergyCost,
                        $"{Fmt(_before.Energy)} -> {Fmt(after.Energy)}");
                    Check("step advanced by one", after.Step == _before.Step + 1, $"{_before.Step} -> {after.Step}");
                    var expectedShift = HexLayout.ToWorld(ms.Target, _agent.TileSize) - HexLayout.ToWorld(_before.AgentPos, _agent.TileSize);
                    var shift = agentAfter - _agentBefore;
                    Check("agent transform moved by the HexLayout offset", (shift - expectedShift).magnitude < PositionTolerance,
                        $"moved {V(shift)}, expected {V(expectedShift)}");
                    CheckAgentOnTile(after.AgentPos);
                    Check("the unit stays selected after moving", _picker.Selected && _agent.IsSelectedShown, "");
                    Check("the click was picked as the target hex", _picker.LastPick.Contains(ms.Target.ToString()), _picker.LastPick);
                    break;
                }
                case MouseKind.RefuseFar:
                case MouseKind.RefuseBlocked:
                {
                    bool far = ms.Kind == MouseKind.RefuseFar;
                    Check(far
                            ? "a hex two steps away is refused: nothing submitted (Step, Energy and position unchanged)"
                            : "a rock next to the unit is refused: nothing submitted, so no Step is spent (a keyboard bump would spend one)",
                        changed.Count == 0, Changed(changed) + "; " + Describe(after));
                    if (!far)
                        Check("the clicked hex is a rock", after.InBounds(ms.Target) && after.TileAt(ms.Target) == TileType.Obstacle,
                            ms.Target.ToString());
                    Check("the click was picked as the target hex", _picker.LastPick.Contains(ms.Target.ToString()), _picker.LastPick);
                    Check("HUD explains the refusal", (_hudHelp.text ?? "").Contains(far ? "Too far" : "Blocked"), Shown(_hudHelp.text));
                    Check("the unit stays selected", _picker.Selected, "");
                    break;
                }
                case MouseKind.ActInPlace:
                {
                    if (ms.Expected == RPGActionKind.Rest)
                    {
                        Check("clicking the selected unit rested: Step +1 and nothing else",
                            SameMembers(changed, "Step") && after.Step == _before.Step + 1, Changed(changed));
                        Check("energy not replenished", after.Energy == _before.Energy, Fmt(after.Energy));
                    }
                    else
                    {
                        Check("clicking the selected unit on food ate it: Energy back to 1.000",
                            after.Energy == 1.0 && after.FoodRemaining == _before.FoodRemaining - 1, Describe(after));
                    }
                    Check("the click hit the unit's capsule collider", _picker.LastPick.StartsWith("unit", StringComparison.Ordinal),
                        _picker.LastPick);
                    break;
                }
                case MouseKind.Deselect:
                    Check("right-click deselected the unit", !_picker.Selected && !_agent.IsSelectedShown, "");
                    Check("no hex is highlighted after deselecting", _grid.HighlightedTargetCount == 0,
                        _grid.HighlightedTargetCount.ToString());
                    Check("deselecting does not advance the episode", changed.Count == 0, Changed(changed));
                    Check("HUD shows the unit as not selected", (_hudText.text ?? "").Contains("Unit: not selected"),
                        Shown(_hudText.text));
                    break;
                case MouseKind.ClickWhileUnselected:
                    Check("a hex click with no unit selected does nothing", changed.Count == 0 && !_picker.Selected,
                        Changed(changed));
                    Check("HUD says to select the unit first", (_hudHelp.text ?? "").Contains("to select it"), Shown(_hudHelp.text));
                    break;
            }

            CheckHud(after);
            return true;
        }

        private bool CheckAfterMouseRelease()
        {
            var live = _boot.SnapshotWorld();
            var diff = Diff(_afterPress, live);
            Check("button release produced no further action (edge-triggered)", diff.Count == 0, Changed(diff));
            return true;
        }

        private bool CheckHudControls()
        {
            string status = _hudText.text ?? "";
            string help = _hudHelp.text ?? "";
            string all = status + "\n" + help;
            Check("HUD advertises the mouse controls",
                help.Contains("Click your unit") && help.Contains("highlighted hex"), Shown(help));
            Check("HUD no longer advertises Q/W/E/A/S/D hex-stepping",
                !all.Contains("Q/W/E/A/S/D") && !all.Contains("QWEASD"), Shown(all));
            Check("HUD says how to eat and how to rest", help.Contains("eat") && help.Contains("rest"), Shown(help));
            return true;
        }

        // ------------------------------------------------------------------ rendering

        private bool CaptureFrame(string label)
        {
            var frame = new FrameRecord { label = label, width = CaptureWidth, height = CaptureHeight };
            var rt = new RenderTexture(CaptureWidth, CaptureHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var canvas = _hud.GetComponentInChildren<Canvas>(true);
            var prevTarget = _cam.targetTexture;
            bool canvasWasEnabled = canvas.enabled;
            var prevMode = canvas.renderMode;
            var prevCamera = canvas.worldCamera;
            float prevDistance = canvas.planeDistance;
            Texture2D scene = null;
            Texture2D withHud = null;
            try
            {
                _cam.targetTexture = rt;
                var samples = PlanSamples(label); // texture pixel coordinates, because the camera targets rt

                canvas.enabled = false;
                _cam.Render();
                scene = ReadBack(rt);

                canvas.enabled = true;
                canvas.renderMode = RenderMode.ScreenSpaceCamera; // draw the HUD into the same texture
                canvas.worldCamera = _cam;
                canvas.planeDistance = 1f;
                Canvas.ForceUpdateCanvases();
                _cam.Render();
                withHud = ReadBack(rt);

                frame.sceneFile = WritePng(scene, $"frame-{label}-scene.png");
                frame.hudFile = WritePng(withHud, $"frame-{label}-hud.png");
                Analyse(scene, frame, samples);
            }
            finally
            {
                canvas.renderMode = prevMode;
                canvas.worldCamera = prevCamera;
                canvas.planeDistance = prevDistance;
                canvas.enabled = canvasWasEnabled;
                _cam.targetTexture = prevTarget;
                RenderTexture.active = null;
                rt.Release();
                Destroy(rt);
                if (scene != null) Destroy(scene);
                if (withHud != null) Destroy(withHud);
            }

            _report.frames.Add(frame);
            _report.renderCaptured = true;
            Check($"render '{label}': the frame has content (not a flat fill)", frame.distinctColours > 50,
                frame.distinctColours + " distinct colours");
            Check($"render '{label}': no magenta pixels (Unity's colour for a missing or unsupported shader)",
                frame.magentaPixels == 0, frame.magentaPixels + " of " + (CaptureWidth * CaptureHeight) + " pixels");
            return true;
        }

        private List<SampleRecord> PlanSamples(string label)
        {
            var list = new List<SampleRecord>();
            var live = _boot.SnapshotWorld();
            AddSample(list, "unit (capsule body)", "blue", _agent.BodyRenderer.bounds.center);

            var quiet = QuietTile(live);
            if (quiet.HasValue) AddSample(list, "open tile " + quiet.Value, "sand", HexTop(quiet.Value));

            var food = _grid.FoodHexes.OrderBy(h => h).ToList();
            if (food.Count > 0 && _grid.TryGetFood(food[0], out var foodGo))
                AddSample(list, "food " + food[0], "green", foodGo.GetComponent<Renderer>().bounds.center);

            var rocks = _grid.ObstacleHexes.OrderBy(h => h).ToList();
            if (rocks.Count > 0 && _grid.TryGetObstacle(rocks[0], out var rockGo))
                AddSample(list, "rock " + rocks[0], "grey", rockGo.GetComponent<Renderer>().bounds.center);

            if (label == "selected")
            {
                // On the disc's top, between the capsule (radius 0.22) and the disc
                // rim (radius 0.37), on the camera's side of the unit.
                var feet = HexLayout.ToWorld(live.AgentPos, _agent.TileSize) + new Vector3(0f, 0.075f, -0.30f);
                AddSample(list, "selection disc", "yellow", feet);
                foreach (var m in ScreenSafeOrder)
                {
                    var t = Target(live.AgentPos, m);
                    if (Passable(live, t) && ClickReaches(t))
                    {
                        AddSample(list, "highlighted move target " + t, "light blue|blue", HexTop(t));
                        break;
                    }
                }
            }

            list.Add(new SampleRecord { what = "background (top centre)", expected = "", x = CaptureWidth / 2, y = CaptureHeight - 6 });
            return list;
        }

        private void AddSample(List<SampleRecord> list, string what, string expected, Vector3 world)
        {
            var sp = _cam.WorldToScreenPoint(world);
            list.Add(new SampleRecord
            {
                what = what,
                expected = expected,
                x = Mathf.Clamp(Mathf.RoundToInt(sp.x), 0, CaptureWidth - 1),
                y = Mathf.Clamp(Mathf.RoundToInt(sp.y), 0, CaptureHeight - 1)
            });
        }

        private void Analyse(Texture2D tex, FrameRecord frame, List<SampleRecord> samples)
        {
            var pixels = tex.GetPixels32();
            int magenta = 0;
            var distinct = new HashSet<int>();
            foreach (var c in pixels)
            {
                if (IsMagenta(c)) magenta++;
                if (distinct.Count < 200000) distinct.Add((c.r << 16) | (c.g << 8) | c.b);
            }
            frame.magentaPixels = magenta;
            frame.distinctColours = distinct.Count;

            foreach (var s in samples)
            {
                var c = Average(tex, s.x, s.y, 1);
                s.r = c.r;
                s.g = c.g;
                s.b = c.b;
                s.colourClass = Classify(c);
                s.matches = string.IsNullOrEmpty(s.expected) || s.expected.Split('|').Contains(s.colourClass);
                frame.samples.Add(s);
                if (!string.IsNullOrEmpty(s.expected))
                    Observe($"render '{frame.label}': {s.what} reads as {s.expected}", s.matches,
                        $"rgb({F(c.r)}, {F(c.g)}, {F(c.b)}) at ({s.x},{s.y}) -> {s.colourClass}");
            }
        }

        private bool RenderControl()
        {
            var control = GameObject.CreatePrimitive(PrimitiveType.Cube);
            control.name = "SelfTestControl-DefaultMaterial";
            DestroyImmediate(control.GetComponent<Collider>());
            control.transform.SetPositionAndRotation(_cam.transform.position + _cam.transform.forward * 2.5f,
                _cam.transform.rotation);
            var material = control.GetComponent<Renderer>().sharedMaterial;
            _report.control.shaderName = material != null && material.shader != null ? material.shader.name : "no material";
            _report.control.shaderSupported = material != null && material.shader != null && material.shader.isSupported;

            var rt = new RenderTexture(CaptureWidth, CaptureHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var canvas = _hud.GetComponentInChildren<Canvas>(true);
            bool canvasWasEnabled = canvas.enabled;
            var prevTarget = _cam.targetTexture;
            Texture2D tex = null;
            try
            {
                canvas.enabled = false;
                _cam.targetTexture = rt;
                _cam.Render();
                tex = ReadBack(rt);
                _report.control.file = WritePng(tex, "control-default-material.png");
                var c = Average(tex, CaptureWidth / 2, CaptureHeight / 2, 2);
                _report.control.r = c.r;
                _report.control.g = c.g;
                _report.control.b = c.b;
                _report.control.colourClass = Classify(c);
            }
            finally
            {
                _cam.targetTexture = prevTarget;
                canvas.enabled = canvasWasEnabled;
                RenderTexture.active = null;
                rt.Release();
                Destroy(rt);
                if (tex != null) Destroy(tex);
                DestroyImmediate(control);
            }

            Observe("control: a primitive left on Unity's default material is drawn magenta in this player (round 3's symptom)",
                _report.control.colourClass == "magenta",
                $"shader '{_report.control.shaderName}' supported={_report.control.shaderSupported}; centre " +
                $"rgb({F(_report.control.r)}, {F(_report.control.g)}, {F(_report.control.b)}) -> {_report.control.colourClass}");
            return true;
        }

        private static Texture2D ReadBack(RenderTexture rt)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            return tex;
        }

        private string WritePng(Texture2D tex, string fileName)
        {
            Directory.CreateDirectory(_captureDir);
            string path = Path.Combine(_captureDir, fileName);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            return path;
        }

        private static Color Average(Texture2D tex, int x, int y, int radius)
        {
            float r = 0f, g = 0f, b = 0f;
            int n = 0;
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int px = Mathf.Clamp(x + dx, 0, tex.width - 1);
                int py = Mathf.Clamp(y + dy, 0, tex.height - 1);
                var c = tex.GetPixel(px, py);
                r += c.r;
                g += c.g;
                b += c.b;
                n++;
            }
            return new Color(r / n, g / n, b / n, 1f);
        }

        private static bool IsMagenta(Color32 c) => c.r > 153 && c.b > 153 && c.g < 90;

        /// Coarse colour name for a sample (sRGB 0..1), for the report and the
        /// soft checks. Lighting shifts brightness but not these hue families.
        private static string Classify(Color c)
        {
            float r = c.r, g = c.g, b = c.b;
            float max = Mathf.Max(r, Mathf.Max(g, b));
            float min = Mathf.Min(r, Mathf.Min(g, b));
            if (r > 0.6f && b > 0.6f && g < 0.35f) return "magenta";
            if (max - min < 0.10f) return max < 0.08f ? "black" : max > 0.92f ? "white" : "grey";
            if (g > r + 0.08f && g > b + 0.08f) return "green";
            if (b > r + 0.10f && b >= g - 0.02f) return b > 0.75f && r > 0.45f ? "light blue" : "blue";
            if (r >= g && g >= b && r - b > 0.12f) return (r - b > 0.45f && g > 0.6f) ? "yellow" : "sand";
            return "other";
        }

        // ------------------------------------------------------------------ plumbing

        private void QueueKey(Key? key)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, key.HasValue ? new KeyboardState(key.Value) : new KeyboardState());
            if (key.HasValue) _report.keyPresses++;
            if (_manualPump) _pumpPending = true;
        }

        private void QueueMouse(Vector2 position, bool left, bool right)
        {
            _virtualMouse.MakeCurrent();
            var state = new MouseState { position = position };
            if (left) state = state.WithButton(MouseButton.Left);
            if (right) state = state.WithButton(MouseButton.Right);
            InputSystem.QueueStateEvent(_virtualMouse, state);
            if (left || right) _report.mouseClicks++;
            if (_manualPump) _pumpPending = true;
        }

        private void Check(string name, bool pass, string detail)
        {
            _report.checks.Add(new CheckRecord { step = _step, name = name, pass = pass, detail = detail ?? "" });
            if (pass)
            {
                _report.checksPassed++;
            }
            else
            {
                _report.checksFailed++;
                _stepFailed = true;
            }
            Log($"CHECK {(pass ? "PASS" : "FAIL")} [{_step}] {name} :: {detail}");
        }

        /// Recorded and logged, but does not fail the run (colour classes under
        /// lighting, optional cases a seed may not offer).
        private void Observe(string name, bool ok, string detail)
        {
            _report.observations.Add(new CheckRecord { step = _step, name = name, pass = ok, detail = detail ?? "" });
            Log($"OBSERVE {(ok ? "OK" : "NOT-MET")} [{_step}] {name} :: {detail}");
        }

        private bool Guard(Func<bool> body, int failExitCode)
        {
            try
            {
                if (body() && !_stepFailed) return true;
                Finish(failExitCode, $"check(s) failed in step '{_step}'");
            }
            catch (Exception e)
            {
                Finish(ExitException, $"exception in step '{_step}': {e}");
            }
            return false;
        }

        private void Finish(int exitCode, string reason)
        {
            if (_finished) return;
            _finished = true;

            _report.exitCode = exitCode;
            _report.result = exitCode == ExitPass ? "PASS" : "FAIL";
            _report.failureReason = reason ?? "";
            _report.framesElapsed = _frames;
            _report.realtimeSeconds = Time.realtimeSinceStartup;
            try
            {
                if (_boot != null) _report.finalState = Describe(_boot.SnapshotWorld());
            }
            catch (Exception e)
            {
                _report.finalState = "unavailable: " + e.Message;
            }
            if (_pickingTarget != null && _cam != null && _cam.targetTexture == _pickingTarget)
                _cam.targetTexture = null;

            string json = JsonUtility.ToJson(_report, true);
            if (!string.IsNullOrEmpty(_outPath))
            {
                try
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(_outPath));
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_outPath, json);
                    Log("report written to " + _outPath);
                }
                catch (Exception e)
                {
                    Log("ERROR could not write report to " + _outPath + ": " + e.Message);
                }
            }
            Log("REPORT " + json);
            Log($"RESULT {_report.result} exitCode={exitCode} checks={_report.checksPassed}/{_report.checks.Count} " +
                $"observations={_report.observations.Count(o => o.pass)}/{_report.observations.Count} reason={_report.failureReason}");
            Application.Quit(exitCode);
        }

        private static void Log(string message) => Debug.Log(LogPrefix + message);

        // ------------------------------------------------------------------ helpers

        private static Key KeyFor(RPGActionKind action)
        {
            // Inverse of KeyboardInputHandler.ReadActionThisFrame. If the two ever
            // drift, the "live episode == oracle" check fails on the first press.
            switch (action)
            {
                case RPGActionKind.MoveN: return Key.W;
                case RPGActionKind.MoveS: return Key.S;
                case RPGActionKind.MoveNE: return Key.E;
                case RPGActionKind.MoveNW: return Key.Q;
                case RPGActionKind.MoveSE: return Key.D;
                case RPGActionKind.MoveSW: return Key.A;
                case RPGActionKind.Examine: return Key.X;
                case RPGActionKind.Rest: return Key.Space;
                default: throw new ArgumentOutOfRangeException(nameof(action), action, null);
            }
        }

        private static HexCoord Target(HexCoord from, RPGActionKind move)
            => from.Translate(Directions.Offset(RPGActions.ToDirection(move)));

        private static RPGActionKind? MoveTo(HexCoord from, HexCoord to)
        {
            foreach (var m in Moves)
                if (Target(from, m) == to) return m;
            return null;
        }

        private static bool Passable(World w, HexCoord c) => w.InBounds(c) && w.TileAt(c) != TileType.Obstacle;

        private static int Distance(HexCoord a, HexCoord b)
        {
            int dq = a.Q - b.Q, dr = a.R - b.R;
            return (Math.Abs(dq) + Math.Abs(dr) + Math.Abs(dq + dr)) / 2;
        }

        private List<HexCoord> OpenNeighbours(World w)
            => Moves.Select(m => Target(w.AgentPos, m)).Where(t => Passable(w, t)).ToList();

        /// An empty tile at least two hexes from the unit, with no rock or food next
        /// to it, so nothing shades or hides its centre.
        private HexCoord? QuietTile(World w)
        {
            foreach (var cell in w.GridSnapshot().OrderBy(c => c.Coord))
            {
                var h = cell.Coord;
                if (cell.Type != TileType.Empty || Distance(h, w.AgentPos) < 2) continue;
                bool quiet = Moves.All(m =>
                {
                    var n = Target(h, m);
                    return !w.InBounds(n) || w.TileAt(n) == TileType.Empty;
                });
                if (quiet && ClickReaches(h)) return h;
            }
            return null;
        }

        private Vector3 HexTop(HexCoord h) => HexLayout.ToWorld(h, _agent.TileSize) + Vector3.up * 0.05f;

        private Color TileColour(HexCoord h)
            => _grid.TryGetTileRenderer(h, out var r) ? PaperMaterials.GetColor(r) : new Color(-1f, -1f, -1f, -1f);

        private bool IsHighlighted(HexCoord h)
        {
            var c = TileColour(h);
            return SameColour(c, HexGridRenderer.TargetColor) || SameColour(c, HexGridRenderer.HoverColor);
        }

        private static bool SameColour(Color a, Color b)
            => Mathf.Abs(a.r - b.r) < 1e-4f && Mathf.Abs(a.g - b.g) < 1e-4f && Mathf.Abs(a.b - b.b) < 1e-4f;

        private void CheckHud(World w)
        {
            string text = _hudText.text ?? "";
            // Same formatting HudView.Refresh uses (Energy is "F3" in the current culture).
            string step = $"Step: {w.Step}/{w.StepLimit}\n";
            string energy = $"Energy: {w.Energy.ToString("F3")}\n";
            string agent = $"Agent: ({w.AgentPos.Q}, {w.AgentPos.R})\n";
            string shown = Shown(text);
            Check("HUD shows " + step.Trim(), text.Contains(step), shown);
            Check("HUD shows " + energy.Trim(), text.Contains(energy), shown);
            Check("HUD shows " + agent.Trim(), text.Contains(agent), shown);
        }

        private void CheckAgentOnTile(HexCoord at)
        {
            var tile = _grid.transform.Find($"Tile {at.Q},{at.R}");
            if (tile == null)
            {
                Check($"agent stands on HexGridRenderer tile {at}", false, "tile not found");
                return;
            }
            var a = _agent.transform.position;
            var t = tile.position;
            bool ok = Mathf.Abs(a.x - t.x) < PositionTolerance && Mathf.Abs(a.z - t.z) < PositionTolerance;
            Check($"agent stands on HexGridRenderer tile {at}", ok, $"agent {V(a)}, tile {V(t)}");
        }

        private static string Shown(string text)
        {
            text = text ?? "";
            if (text.Length > 140) text = text.Substring(0, 140);
            return text.Replace("\n", " | ");
        }

        private static bool Same(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;

        private static string Fmt(double d) => d.ToString("R", CultureInfo.InvariantCulture);

        private static string F(float f) => f.ToString("0.000", CultureInfo.InvariantCulture);

        private static string C(Color c) => $"rgb({F(c.r)}, {F(c.g)}, {F(c.b)})";

        private static string V(Vector3 v)
            => "(" + v.x.ToString("R", CultureInfo.InvariantCulture) + ", " +
               v.y.ToString("R", CultureInfo.InvariantCulture) + ", " +
               v.z.ToString("R", CultureInfo.InvariantCulture) + ")";

        private static string V2(Vector2 v)
            => "(" + v.x.ToString("0.0", CultureInfo.InvariantCulture) + ", " +
               v.y.ToString("0.0", CultureInfo.InvariantCulture) + ")";

        private static string Describe(World w)
            => w == null
                ? "null"
                : $"step={w.Step} energy={Fmt(w.Energy)} agent={w.AgentPos} food={w.FoodRemaining} " +
                  $"visited={w.VisitedCount} done={w.Done} terminal={w.TerminalReason}";

        private static bool SameMembers(List<string> actual, params string[] expected)
            => actual.SequenceEqual(expected.OrderBy(s => s, StringComparer.Ordinal));

        private static string Changed(List<string> members)
            => members.Count == 0 ? "(none)" : string.Join(", ", members);

        // Mechanical whole-state comparison, mirroring WorldState.Diff in
        // LedgeRPG.Core.Tests: every instance field World declares, by reflection.
        private static readonly FieldInfo[] WorldFields = typeof(World)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .OrderBy(MemberName, StringComparer.Ordinal)
            .ToArray();

        private static List<string> Diff(World a, World b)
        {
            var changed = new List<string>();
            foreach (var f in WorldFields)
                if (!ValueEquals(f.GetValue(a), f.GetValue(b)))
                    changed.Add(MemberName(f));
            var gridA = a.GridSnapshot().Select(c => (c.Coord, c.Type));
            var gridB = b.GridSnapshot().Select(c => (c.Coord, c.Type));
            if (!gridA.SequenceEqual(gridB))
                changed.Add("GridSnapshot()");
            changed.Sort(StringComparer.Ordinal);
            return changed;
        }

        private static string MemberName(FieldInfo f)
        {
            var n = f.Name;
            int close = n.IndexOf('>');
            return n.StartsWith("<", StringComparison.Ordinal) && close > 1 ? n.Substring(1, close - 1) : n;
        }

        private static bool ValueEquals(object x, object y)
        {
            if (x == null || y == null) return x == null && y == null;
            if (x is IDictionary dx && y is IDictionary dy)
            {
                if (dx.Count != dy.Count) return false;
                foreach (DictionaryEntry e in dx)
                    if (!dy.Contains(e.Key) || !ValueEquals(e.Value, dy[e.Key])) return false;
                return true;
            }
            if (x is HashSet<HexCoord> sx && y is HashSet<HexCoord> sy)
                return sx.SetEquals(sy);
            var t = x.GetType();
            if (t.IsPrimitive || t.IsEnum || t == typeof(HexCoord) || t == typeof(string))
                return x.Equals(y);
            throw new NotSupportedException($"LedgeRPGSelfTest cannot compare a World field of type {t}");
        }
    }
}
