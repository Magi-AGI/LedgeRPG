using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace Magi.LedgeRPG
{
    /// Round 18: the encounter slice's self-test, in the built player, through real input: virtual Input System devices drive the
    /// demo's own Update (hover, wheel, clicks, the end-turn keys, Space, L, H, Esc), exactly as a player's mouse and keyboard would.
    /// Inert unless the process was launched with --brickencounter-selftest; the slice itself needs --encounter-slice.
    /// Round 19: the end-turn key is Enter (BrickControls.EndTurnKey; the keypad's Enter too); Space is reserved and read by nothing.
    ///
    /// Legs, in order (the wanderer, rpg.npc.1, stands on [3,1] f3; the unit, rpg.unit.1, starts on [1,0] f2, selected):
    ///  1. Setup: two actors with distinct ids, the wanderer's pillar on its cell, the banner up, nothing raised.
    ///  2. Hover (previews), the wheel out and back (zoom), and idle frames: no request, no step checked.
    ///  3. Leg A, turn-based order to [4,4] f3: stops at [2,1] f3 (contact) with 5.0 left, ONE request; the port says unavailable.
    ///     Held: Enter, the keypad's Enter and Enter held down (each refused once), Space pressed and held (read by nothing), every
    ///     walker mutator called directly (D7: each refused, Held), a new click, a click on the unit itself (held: it stays
    ///     selected), live mode for over a second, H (the banner stays).
    ///     Esc AND a right-click in the same frame withdraw once and keep the route; a re-delivered result is refused; idle frames
    ///     raise nothing; a click on the destination again walks the route on in the SAME turn with the handed-back movement.
    ///  4. Leg B, live mode meets the wanderer with 6.0 left: held; Esc; live mode walks on in the SAME turn (no new turn).
    ///  5. Leg C, entered turn-based, L while held and not switched back, Esc: the return records live; live walks on.
    ///  6. Leg D, live mode meets it with 0.0 left: held; Esc; live mode starts the next turn because the next step does not fit.
    ///  7. Leg E (round 19), turn-based, met with 1.0 left; Esc; Enter ENDS the turn (the 1.0 is not spent first) and the route
    ///     walks on with the new turn's movement.
    ///  8. Leg F (round 19), the keys with no encounter open: Space pressed and held changes nothing; Enter held down, the keypad's
    ///     Enter, and both Enters in one frame each end exactly one turn.
    /// Round 21: without --encounter-resume the resume key (G) is read by nothing (checked in leg A with the encounter open, and in leg
    /// F). WITH --encounter-resume (the resume route: a second actor, rpg.npc.2 on [4,2] f3, and the G key) the run takes the resume
    /// leg instead of legs A-F, after the same setup, hover, zoom and idle steps:
    ///  R1. G with no order: refused by the director (NoOrder), nothing changes.
    ///  R2. A click on [4,4] f3 meets the wanderer on [2,1] f3 with 5.0 left: ONE request, rpg-encounter-0001; the map is held.
    ///  R3. G while it is open: refused Held by the director (counted), nothing changes.
    ///  R4. Esc withdraws: the map exactly as frozen (cell, turn 1, 5.0 left, the same route); the HUD names G.
    ///  R5. G resumes the kept order through the director in the SAME turn: one step, to [3,2] f3, where the second actor is met and
    ///      raised exactly once (rpg-encounter-0002: rpg.unit.1 on [3,2] f3 -> rpg.npc.2 on [4,2] f3), 4.0 left, the route kept, no
    ///      new order.
    ///  R6. G while rpg-encounter-0002 is open: Held, nothing changes.  R7. Esc withdraws: [3,2] f3, 4.0 left, the route kept.
    ///  R8. G walks the rest, [3,3] f3 and [4,4] f3, in turn 1: arrived with 2.0 left, nothing more raised, still no new order.
    ///  R9. G with nothing left: refused NoOrder, nothing changes; Enter still ends exactly one turn.
    /// Writes JSON to the path after --brickencounter-selftest-out. Quits with 0 on PASS, nonzero on any failed check.
    [DefaultExecutionOrder(-10000)]
    public sealed class BrickEncounterSelfTest : MonoBehaviour
    {
        public const string FlagArg = "--brickencounter-selftest";
        public const string OutArg = "--brickencounter-selftest-out";

        private const string LogPrefix = "[BrickEncounterSelfTest] ";
        private const float TimeoutSeconds = 300f;
        private const int CaptureWidth = 1280;
        private const int CaptureHeight = 720;
        private const float HoldSeconds = 1.5f;   // live mode is held at least this long (a live walk part is 0.9 s)
        private const int HoldFrames = 90;
        private const int KeyHoldFrames = 30;      // round 19: a key held down this many frames is still one press

        /// Round 19: the end-turn key's name (BrickControls.EndTurnKey: Enter), for the check labels and the report.
        private static string EK => BrickControls.EndTurnKey;
        /// Round 21: the resume key's name (BrickControls.ResumeKey: G).
        private static string GK => BrickControls.ResumeKey;

        private const int ExitPass = 0;
        private const int ExitCheckFailed = 1;
        private const int ExitSetupFailed = 2;
        private const int ExitTimeout = 3;
        private const int ExitException = 4;

        private static WalkCell C(int column, int row, int floor) => new WalkCell(new BrickChunk(column, row), floor);
        private static readonly WalkCell Destination = C(4, 4, 3);
        private static readonly WalkCell ContactCell = C(2, 1, 3);
        private static readonly WalkCell SecondContact = C(3, 2, 3);
        private static readonly WalkCell[] RouteLeftAtContact = { C(2, 1, 3), C(3, 2, 3), C(3, 3, 3), C(4, 4, 3) };
        private static readonly WalkCell[] RouteHomeLeftAtContact = { C(3, 2, 3), C(2, 1, 3), C(2, 0, 3), C(1, 0, 2) };
        /// Round 21: the route kept when the resumed walk meets the second actor on [3,2] f3.
        private static readonly WalkCell[] RouteLeftAtSecond = { C(3, 2, 3), C(3, 3, 3), C(4, 4, 3) };

        [Serializable]
        private sealed class CheckRecord
        {
            public string step;
            public string name;
            public bool pass;
            public string detail;
        }

        [Serializable]
        private sealed class Report
        {
            // Round 19: /3: the end-turn key is Enter (Space reserved), leg A resumes by a click, legs E and F added, D7 checked.
            // Round 19 review: /4: a click on the unit's own cell while the encounter is open is held too (the selection stays).
            // Round 21: /5: the resume route (--encounter-resume, its own leg R1-R9); without it, G is read by nothing (legs A and F).
            public string schema = "brickencounter-selftest/5";
            public string variant = "";
            public string result = "FAIL";
            public int exitCode = -1;
            public string failureReason = "";
            public string unityVersion;
            public bool isBatchMode;
            public string graphicsDevice;
            public string commandLine;
            public string screen = "";
            public string inputPump = "";
            public string inputPath =
                "InputSystem.QueueStateEvent(virtual Mouse / Keyboard) -> Mouse.current / Keyboard.current -> BrickChunkBootstrap.Update " +
                "(hover -> BrickWalker.Plan; wheel -> StepVisual; LMB -> Click -> BrickEncounters.Issue; Enter / keypad Enter -> " +
                "EndTurnPressed -> EndTurn -> BrickEncounters.AdvanceTurn; Space: reserved, read by nothing; live -> LiveAdvance -> " +
                "BrickEncounters.WalkOn (held while an encounter is open); Esc / RMB -> CancelOrder -> withdraw; round 21: G, read only " +
                "with --encounter-resume -> ResumeOrderByKey -> BrickEncounters.ResumeOrder)";
            public string rule = EncounterRule.Text;
            public string port = "";
            public List<string> requests = new List<string>();
            public List<string> results = new List<string>();
            public List<string> timeline = new List<string>();
            public List<string> observations = new List<string>();
            public int checksPassed;
            public int checksFailed;
            public List<CheckRecord> checks = new List<CheckRecord>();
            public List<string> errorsLogged = new List<string>();
            public int framesElapsed;
            public float realtimeSeconds;
        }

        private readonly Report _report = new Report();
        private string _outPath;
        private float _deadline;
        private bool _finished;
        private bool _stepFailed;
        private bool _manualPump;
        private bool _pumpPending;
        private string _pendingFatal;
        private string _step = "setup";
        private int _frames;

        private BrickChunkBootstrap _boot;
        private BrickEncounters _enc;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private Camera _cam;
        private RenderTexture _pickingTarget;
        private static readonly Vector2 Parked = new Vector2(-40f, -40f); // off the window: the demo points at nothing

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, FlagArg) < 0) return; // normal launches: nothing happens
            var go = new GameObject(nameof(BrickEncounterSelfTest));
            DontDestroyOnLoad(go);
            var selfTest = go.AddComponent<BrickEncounterSelfTest>();
            int i = Array.IndexOf(args, OutArg);
            selfTest._outPath = i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            selfTest._report.commandLine = string.Join(" ", args);
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            Application.logMessageReceived += OnLogMessage;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLogMessage;

        private void Update()
        {
            _frames++;
            if (_manualPump && _pumpPending)
            {
                _pumpPending = false;
                InputSystem.Update();
            }
            if (_finished) return;
            if (_pendingFatal != null) Finish(ExitException, _pendingFatal);
            else if (Time.realtimeSinceStartup > _deadline) Finish(ExitTimeout, $"timed out after {TimeoutSeconds}s in step '{_step}'");
        }

        private void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (_finished || condition.StartsWith(LogPrefix, StringComparison.Ordinal)) return;
            if ((type == LogType.Exception || type == LogType.Assert) && _pendingFatal == null)
                _pendingFatal = $"{type} logged during step '{_step}': {condition}";
            else if ((type == LogType.Error || type == LogType.Warning) && _report.errorsLogged.Count < 20)
                _report.errorsLogged.Add(type + ": " + condition);
        }

        // ------------------------------------------------------------------ the run

        private IEnumerator Run()
        {
            _report.unityVersion = Application.unityVersion;
            _report.isBatchMode = Application.isBatchMode;
            _report.graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName;
            Log($"enabled; unity={Application.unityVersion} batchmode={Application.isBatchMode} gfx={_report.graphicsDevice}");
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;

            _step = "wait-for-demo";
            while (true)
            {
                if (_finished) yield break;
                _boot = FindAnyObjectByType<BrickChunkBootstrap>();
                if (_boot != null && _boot.Grid != null && _boot.ViewCamera != null) break;
                yield return null;
            }
            yield return null;
            yield return null;
            _cam = _boot.ViewCamera;
            _enc = _boot.Encounters;
            if (!Guard(CheckSetup, ExitSetupFailed)) yield break;

            _step = "input";
            _mouse = InputSystem.AddDevice<Mouse>("BrickEncounterSelfTestMouse");
            _keyboard = InputSystem.AddDevice<Keyboard>("BrickEncounterSelfTestKeyboard");
            int updates = 0;
            Action count = () => updates++;
            InputSystem.onAfterUpdate += count;
            for (int i = 0; i < 5 && !_finished; i++) yield return null;
            InputSystem.onAfterUpdate -= count;
            if (_finished) yield break;
            if (updates == 0)
            {
                _manualPump = true;
                InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            }
            _report.inputPump = _manualPump ? "manual fallback" : "player loop";
            _report.screen = $"Screen {Screen.width}x{Screen.height}; camera pixelRect {_cam.pixelRect}";
            if (_cam.pixelWidth < 16 || _cam.pixelHeight < 16)
            {
                _pickingTarget = new RenderTexture(CaptureWidth, CaptureHeight, 24);
                _cam.targetTexture = _pickingTarget;
                _report.screen += $" -> camera retargeted to a {CaptureWidth}x{CaptureHeight} RenderTexture for picking";
            }
            QueueMouse(Parked);
            yield return null;
            yield return null;

            // 2. Previews, zoom, idle: nothing can start an encounter.
            _step = "hover";
            foreach (var target in new[] { BrickChunkBootstrap.WandererCell, ContactCell, SecondContact, Destination })
            {
                var aim = AimAt(target);
                if (!Guard(() => { Check($"{target} can be pointed at from the default camera", aim.HasValue, Point(aim)); return true; }, ExitCheckFailed)) yield break;
                QueueMouse(aim.Value);
                yield return null;
                yield return null;
                yield return null;
                if (_finished) yield break;
                var t = target;
                if (!Guard(() =>
                {
                    Check($"hovering {t}: the demo hovers it (a preview is planned)", Nullable.Equals(_boot.HoveredCell, t), Name(_boot.HoveredCell));
                    Check($"hovering {t}: no request, no step checked, the unit still", _enc.RequestsRaised == 0 && _enc.StepsChecked == 0 &&
                          _boot.MarkerCell == BrickChunkBootstrap.MarkerStart, Counts());
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            if (!Guard(() =>
            {
                var path = _boot.PathCellsDrawn;
                Check("the previewed route to [4,4] f3 is drawn through the contact cell [2,1] f3 (a preview, not a step)",
                      path.Contains(ContactCell) && path.Contains(Destination), string.Join(" > ", path));
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline("hovered the wanderer, the contact cells and the destination: nothing raised");

            _step = "zoom";
            QueueMouse(Parked);
            yield return null;
            yield return null;
            foreach (var (notch, expect) in new[] { (-1f, 1), (1f, 0) })
            {
                QueueMouseState(Parked, scrollY: notch);
                yield return null;
                yield return null;
                QueueMouseState(Parked);
                yield return null;
                yield return null;
                if (_finished) yield break;
                int e = expect;
                if (!Guard(() =>
                {
                    Check($"the wheel ({(e == 1 ? "out" : "back in")}) put the view at step {e}", _boot.VisualStep == e, "step " + _boot.VisualStep);
                    Check($"after the wheel ({(e == 1 ? "out" : "in")}): the wanderer's pillar redrawn on its cell, nothing raised",
                          Near(_boot.WandererMarker.transform.position, _boot.ActorPoint(BrickChunkBootstrap.WandererCell)) &&
                          _enc.RequestsRaised == 0 && _enc.StepsChecked == 0, $"{V(_boot.WandererMarker.transform.position)}; {Counts()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            Timeline("wheel out to x2 and back to x1: nothing raised");

            _step = "idle";
            for (int i = 0; i < 60 && !_finished; i++) yield return null;
            if (!Guard(() => { Check("60 idle frames: nothing raised", _enc.RequestsRaised == 0 && _enc.StepsChecked == 0, Counts()); return true; }, ExitCheckFailed)) yield break;

            // Round 21: the resume route (--encounter-resume) takes its own leg, R1-R9, instead of legs A-F (the default slice's).
            if (_boot.ResumeRouteOn)
            {
                yield return RunResumeRoute();
                yield break;
            }

            // 3. Leg A: a turn-based order that meets the wanderer with 5.0 left.
            _step = "order-turn-based";
            yield return ClickAt(Destination);
            if (_finished) yield break;
            if (!Guard(CheckFirstContact, ExitCheckFailed)) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            if (!Guard(CheckBannerClear, ExitCheckFailed)) yield break;
            var first = _enc.Open;
            var frozen = first.Resume;

            // 4. The hold. Round 19: each end-turn key (Enter, the keypad's Enter, Enter held down) is refused ONCE while the encounter is
            // open; the reserved key (Space), pressed and held, is read by nothing; every walker mutator, called directly, refuses (D7).
            _step = "held-end-turn-keys";
            int heldBefore = _enc.CommandsHeld;
            yield return PressKey(BrickChunkBootstrap.EndTurnKeys[0]);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"{EK} while the encounter is open: no new turn, nothing walked, one held refusal", frozen.Matches(_enc.Walker) && _boot.Turn == 1 &&
                      _enc.CommandsHeld == heldBefore + 1 && _boot.LastMove.StartsWith($"Held ({EK})", StringComparison.Ordinal), $"{Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;
            foreach (var key in BrickChunkBootstrap.EndTurnKeys.Skip(1))
            {
                int held = _enc.CommandsHeld;
                yield return PressKey(key);
                if (_finished) yield break;
                var k = key;
                if (!Guard(() =>
                {
                    Check($"{k} (an end-turn key) while the encounter is open: refused once, nothing changed",
                          frozen.Matches(_enc.Walker) && _boot.Turn == 1 && _enc.CommandsHeld == held + 1, $"{Counts()}; {_boot.LastMove}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            int heldBeforeHold = _enc.CommandsHeld;
            yield return HoldKeys(new[] { BrickChunkBootstrap.EndTurnKeys[0] }, KeyHoldFrames);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"{EK} held down {KeyHoldFrames} frames while the encounter is open: refused ONCE (a hold is one press), nothing changed",
                      frozen.Matches(_enc.Walker) && _boot.Turn == 1 && _enc.CommandsHeld == heldBeforeHold + 1, Counts());
                return true;
            }, ExitCheckFailed)) yield break;
            foreach (var key in BrickChunkBootstrap.ReservedKeys)
            {
                string before = KeyState();
                yield return PressKey(key);
                if (_finished) yield break;
                yield return HoldKeys(new[] { key }, KeyHoldFrames);
                if (_finished) yield break;
                var k = key;
                if (!Guard(() =>
                {
                    Check($"{k} (reserved) pressed, then held {KeyHoldFrames} frames, while the encounter is open: read by nothing: no refusal, no change, the HUD's last line kept",
                          frozen.Matches(_enc.Walker) && KeyState() == before, $"before {before}; after {KeyState()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            // Round 21: without the resume route, the resume key is read by nothing (here with the encounter open).
            foreach (var key in BrickChunkBootstrap.ResumeKeys)
            {
                string before = KeyState();
                yield return PressKey(key);
                if (_finished) yield break;
                var k = key;
                if (!Guard(() =>
                {
                    Check($"{k} (the resume key) while the encounter is open, without {BrickChunkBootstrap.EncounterResumeArg}: read by nothing: no refusal, no change, the HUD's last line kept",
                          frozen.Matches(_enc.Walker) && KeyState() == before, $"before {before}; after {KeyState()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            if (!Guard(CheckWalkerHeld, ExitCheckFailed)) yield break;

            _step = "held-click";
            int heldBeforeClick = _enc.CommandsHeld;
            yield return ClickAt(Destination);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("a new click order while the encounter is open: refused, nothing changed", frozen.Matches(_enc.Walker) &&
                      _enc.CommandsHeld == heldBeforeClick + 1 && _enc.RequestsRaised == 1 && _boot.LastMove.StartsWith("Held (click)", StringComparison.Ordinal),
                      $"{Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;

            // Round 19 review (Codex #2): a click on the unit itself while the encounter is open is held like any map click; it does
            // not deselect the unit (the hand-back's "click the destination again" needs it selected).
            _step = "held-click-on-unit";
            int heldBeforeUnitClick = _enc.CommandsHeld;
            yield return ClickAt(ContactCell);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("a click on the unit while the encounter is open: held, the unit stays selected, nothing changed",
                      _boot.UnitSelected && frozen.Matches(_enc.Walker) && _enc.CommandsHeld == heldBeforeUnitClick + 1 && _enc.RequestsRaised == 1 &&
                      _boot.LastMove.StartsWith("Held (click on the unit)", StringComparison.Ordinal),
                      $"selected {_boot.UnitSelected}; {Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;

            _step = "held-live";
            yield return PressKey(Key.L);
            if (_finished) yield break;
            int liveTurns = _boot.LiveTurns, liveResumes = _boot.LiveResumes;
            bool wouldAdvance = BrickLive.ShouldAdvance(_boot.Mode, _boot.HasOrder, _boot.MarkerAnimating, _boot.LiveStalled);
            yield return Hold();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("live mode while the encounter is open: held (live mode alone would walk on: ShouldAdvance was true)",
                      _boot.Mode == MoveMode.Live && wouldAdvance && _boot.LiveTurns == liveTurns && _boot.LiveResumes == liveResumes &&
                      frozen.Matches(_enc.Walker) && _enc.RequestsRaised == 1,
                      $"mode {_boot.Mode}, ShouldAdvance {wouldAdvance}, live turns {liveTurns} -> {_boot.LiveTurns}, resumes {liveResumes} -> {_boot.LiveResumes}; {Counts()}");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return PressKey(Key.L);
            if (_finished) yield break;

            _step = "held-hud-hidden";
            yield return PressKey(Key.H);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("H hides the info panels but not the encounter banner", !_boot.HudShown && _boot.EncounterBannerText.gameObject.activeInHierarchy &&
                      _boot.EncounterBannerText.text.Contains(first.RequestId) && _boot.EncounterBannerText.text.Contains("UNAVAILABLE"),
                      Shown(_boot.EncounterBannerText.text));
                return true;
            }, ExitCheckFailed)) yield break;
            yield return PressKey(Key.H);
            if (_finished) yield break;
            Timeline($"held: {EK} (pressed, keypad, held {KeyHoldFrames} frames: one refusal each), Space (pressed and held: read by nothing), " +
                     "every walker mutator called directly (Held), a click, live mode for " + HoldSeconds + " s, and H all left the map as frozen");

            // 5. Withdraw with Esc AND a right-click in the same frame: one intent, exactly one result, the route kept.
            _step = "withdraw-esc-and-right-click";
            int cancelled = _boot.OrdersCancelled;
            yield return PressEscAndRightClick();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var result = _enc.LastResult;
                Check("Esc and a right-click in one frame withdrew ONCE: one result, for the open request, the RPG's own outcome",
                      _enc.ResultsApplied == 1 && _enc.Open == null && result != null && result.RequestId == first.RequestId &&
                      result.Kind == EncounterResultKind.Withdrawn && result.Source == EncounterResult.WithdrawSource &&
                      _boot.LastMove.StartsWith("Withdrew from rpg-encounter-0001 (Esc and right-click)", StringComparison.Ordinal),
                      (result != null ? result.ToString() : "no result") + "; " + _boot.LastMove);
                Check("...and the second input did not cancel the handed-back route: cell, movement left, turn, tier and the order as frozen",
                      _boot.OrdersCancelled == cancelled && _enc.LastReturn.SameAs(frozen) && frozen.Matches(_enc.Walker) && _boot.MarkerCell == ContactCell &&
                      _boot.RemainingTenths == 50 && _boot.OrderPath.SequenceEqual(RouteLeftAtContact),
                      $"orders cancelled {cancelled} -> {_boot.OrdersCancelled}; {_enc.LastReturn} vs frozen {frozen}");
                Check($"the HUD says what moves it on, and with what: a click on the destination walks on with the 5.0; {EK} ends the turn instead (round 19)",
                      _boot.LastMove.Contains($"Click the destination again to walk on with the 5.0 left this turn; {EK} ends the turn instead (the 5.0 is not spent)."),
                      _boot.LastMove);
                Check("the banner says the map is back", _boot.EncounterBannerText.text.Contains($"Back on the map after {first.RequestId} (withdrawn)") &&
                      _boot.EncounterBannerPanel.GetComponent<Image>().color != BrickChunkBootstrap.EncounterOpenPanelColor, Shown(_boot.EncounterBannerText.text));
                _report.results.Add(result != null ? result.ToString() : "none");
                return true;
            }, ExitCheckFailed)) yield break;

            _step = "duplicate";
            if (!Guard(() =>
            {
                var again = _boot.DeliverEncounterResult(_enc.LastResult);
                var copy = _boot.DeliverEncounterResult(new EncounterResult(first.RequestId, EncounterResultKind.Withdrawn, "withdrawn", EncounterResult.WithdrawSource));
                Check("the same result delivered again, and an equal copy: refused as already applied, nothing changed",
                      again == EncounterApplyStatus.AlreadyApplied && copy == EncounterApplyStatus.AlreadyApplied && _enc.ResultsApplied == 1 &&
                      frozen.Matches(_enc.Walker), $"{again}, {copy}; {Counts()}");
                return true;
            }, ExitCheckFailed)) yield break;

            _step = "no-retrigger";
            QueueMouse(Parked);
            for (int i = 0; i < 60 && !_finished; i++) yield return null;
            if (!Guard(() =>
            {
                Check("60 idle frames next to the wanderer after the return: nothing raised (it stays disarmed until the unit walks away)",
                      _enc.RequestsRaised == 1 && !_enc.IsArmed(BrickChunkBootstrap.WandererId) && frozen.Matches(_enc.Walker), Counts());
                return true;
            }, ExitCheckFailed)) yield break;

            // Round 19: RESUME, not end the turn: a click on the destination again is a new order from where the unit stands, walked
            // with the movement handed back in the SAME turn (the end-turn key would end the turn instead: leg E).
            _step = "resume-by-click";
            int issuedBefore = _boot.OrdersIssued;
            yield return ClickAt(Destination);
            if (_finished) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("a click on the destination again walked on in the SAME turn with the handed-back movement: [3,2] (still in contact, not raised), [3,3], [4,4]; one new order",
                      _boot.MarkerCell == Destination && _boot.Turn == 1 && _boot.RemainingTenths == 20 && _enc.RequestsRaised == 1 &&
                      _enc.IsArmed(BrickChunkBootstrap.WandererId) && _boot.OrdersIssued == issuedBefore + 1 && !_boot.HasOrder,
                      $"on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left; orders {issuedBefore} -> {_boot.OrdersIssued}; {Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline("Esc + right-click withdrew once and kept the route; a click on [4,4] again spent the handed-back 5.0 on [3,2] > [3,3] > [4,4] in turn 1 (2.0 left)");

            // 6. Leg B: live mode meets the wanderer with movement left; held; Esc; live walks on in the SAME turn.
            _step = "live-contact-with-movement-left";
            yield return PressKey(BrickChunkBootstrap.EndTurnKeys[0]); // no order: a new turn (8.0)
            if (_finished) yield break;
            yield return PressKey(Key.L);
            if (_finished) yield break;
            if (!Guard(() => { Check($"{EK} with no order started turn 2 with 8.0; L switched to live", _boot.Turn == 2 && _boot.RemainingTenths == 80 &&
                                     _boot.Mode == MoveMode.Live, $"turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)}, {_boot.Mode}"); return true; }, ExitCheckFailed)) yield break;
            yield return ClickAt(BrickChunkBootstrap.MarkerStart);
            if (_finished) yield break;
            if (!Guard(() => CheckOpen("rpg-encounter-0002", MoveMode.Live, SecondContact, 2, 60, RouteHomeLeftAtContact), ExitCheckFailed)) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            var second = _enc.Open;
            yield return CheckHeldLive("live-held-with-movement-left", second);
            if (_finished) yield break;
            liveTurns = _boot.LiveTurns;
            liveResumes = _boot.LiveResumes;
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            yield return WaitArrive(BrickChunkBootstrap.MarkerStart);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("after Esc, live mode walked the kept route home in the SAME turn: turn 2, 2.0 left, no new turn started, [2,1] not raised again",
                      _enc.ResultsApplied == 2 && _boot.MarkerCell == BrickChunkBootstrap.MarkerStart && _boot.Turn == 2 && _boot.RemainingTenths == 20 &&
                      _boot.LiveTurns == liveTurns && _boot.LiveResumes == liveResumes + 1 && _enc.RequestsRaised == 2 && _enc.IsArmed(BrickChunkBootstrap.WandererId),
                      $"on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left, live turns {liveTurns} -> {_boot.LiveTurns}, resumes {liveResumes} -> {_boot.LiveResumes}; {Counts()}");
                Check("the HUD keeps the withdrawal and the walk on together", _boot.LastMove.StartsWith("Withdrew from rpg-encounter-0002 (Esc)", StringComparison.Ordinal) &&
                      _boot.LastMove.Contains("Turn 2 goes on (6.0 was left). Live mode walked on."), _boot.LastMove);
                _report.results.Add(_enc.LastResult.ToString());
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline("live: rpg-encounter-0002 at [3,2] with 6.0 left; held " + HoldSeconds + " s; Esc; live walked home in turn 2 (2.0 left), no new turn");

            // 7. Leg C: entered turn-based, switched to live while held and NOT switched back, withdrawn: the return records live.
            _step = "mode-switched-while-held";
            yield return PressKey(Key.L); // turn-based
            if (_finished) yield break;
            yield return PressKey(BrickChunkBootstrap.EndTurnKeys[0]); // no order: turn 3
            if (_finished) yield break;
            yield return ClickAt(Destination);
            if (_finished) yield break;
            if (!Guard(() => CheckOpen("rpg-encounter-0003", MoveMode.TurnBased, ContactCell, 3, 50, RouteLeftAtContact), ExitCheckFailed)) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            var third = _enc.Open;
            yield return PressKey(Key.L); // live, while held; not switched back
            if (_finished) yield break;
            yield return CheckHeldLive("held-after-switching-to-live", third);
            if (_finished) yield break;
            liveTurns = _boot.LiveTurns;
            liveResumes = _boot.LiveResumes;
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("the return records the mode ACTIVE at withdrawal (live); the request keeps the mode it was entered in (turn-based)",
                      _enc.LastClosed == third && _enc.LastReturn.Mode == MoveMode.Live && third.Resume.Mode == MoveMode.TurnBased &&
                      _enc.LastReturn.SameStateAs(third.Resume) && _boot.Mode == MoveMode.Live &&
                      _boot.EncounterBannerText.text.Contains("live (entered turn-based)"),
                      $"return {_enc.LastReturn}; entered {third.Resume}; banner {Shown(_boot.EncounterBannerText.text)}");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return WaitArrive(Destination);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("...and live mode, the active mode, walked the route on in the same turn: turn 3, 2.0 left on [4,4]",
                      _boot.MarkerCell == Destination && _boot.Turn == 3 && _boot.RemainingTenths == 20 && _boot.LiveTurns == liveTurns &&
                      _boot.LiveResumes == liveResumes + 1 && _enc.ResultsApplied == 3,
                      $"on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left; {Counts()}");
                _report.results.Add(_enc.LastResult.ToString());
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline("rpg-encounter-0003 entered turn-based, L while held (not switched back), Esc: return recorded live; live walked on in turn 3");

            // 8. Leg D: met with 0.0 left: live mode starts the next turn ONLY because the next step does not fit.
            _step = "live-contact-with-nothing-left";
            yield return ClickAt(BrickChunkBootstrap.MarkerStart);
            if (_finished) yield break;
            if (!Guard(() => CheckOpen("rpg-encounter-0004", MoveMode.Live, SecondContact, 3, 0, RouteHomeLeftAtContact), ExitCheckFailed)) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            var fourth = _enc.Open;
            yield return CheckHeldLive("live-held-with-nothing-left", fourth);
            if (_finished) yield break;
            liveTurns = _boot.LiveTurns;
            liveResumes = _boot.LiveResumes;
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            yield return WaitArrive(BrickChunkBootstrap.MarkerStart);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("after Esc with 0.0 left, live mode started turn 4 (the 2.0 step to [2,1] did not fit) and walked home",
                      _boot.MarkerCell == BrickChunkBootstrap.MarkerStart && _boot.Turn == 4 && _boot.RemainingTenths == 40 &&
                      _boot.LiveTurns == liveTurns + 1 && _boot.LiveResumes == liveResumes && _enc.RequestsRaised == 4,
                      $"on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left, live turns {liveTurns} -> {_boot.LiveTurns}; {Counts()}");
                Check("each request closed by exactly one result; the wanderer met four times", _enc.Applied.Count == 4 &&
                      _enc.Applied.Select(r => r.RequestId).SequenceEqual(new[] { "rpg-encounter-0001", "rpg-encounter-0002", "rpg-encounter-0003", "rpg-encounter-0004" }) &&
                      _enc.TimesMet(BrickChunkBootstrap.WandererId) == 4, string.Join("; ", _enc.Applied.Select(r => r.ToString())));
                _report.results.Add(_enc.LastResult.ToString());
                return true;
            }, ExitCheckFailed)) yield break;
            yield return PressKey(Key.L);
            if (_finished) yield break;
            Timeline("live: rpg-encounter-0004 at [3,2] with 0.0 left; held; Esc; live started turn 4 and walked home");

            // 9. Leg E (round 19): turn-based, met with movement left, withdrawn; the END-TURN key then ends the turn: a new turn (the
            // movement left is not spent first and, as at any end of turn, does not carry over) and the route walks on with its movement.
            _step = "end-turn-after-a-return";
            yield return ClickAt(Destination);
            if (_finished) yield break;
            if (!Guard(() => CheckOpen("rpg-encounter-0005", MoveMode.TurnBased, ContactCell, 4, 10, RouteLeftAtContact), ExitCheckFailed)) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            var fifth = _enc.Open;
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"withdrawn: back as frozen (1.0 left in turn 4, the route kept); the HUD offers both: a click walks on with the 1.0, {EK} ends the turn",
                      _enc.Open == null && _enc.LastReturn.SameAs(fifth.Resume) && fifth.Resume.Matches(_enc.Walker) && _boot.Turn == 4 && _boot.RemainingTenths == 10 &&
                      _boot.LastMove.Contains($"Click the destination again to walk on with the 1.0 left this turn; {EK} ends the turn instead (the 1.0 is not spent)."),
                      $"{_enc.LastReturn}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return PressKey(BrickChunkBootstrap.EndTurnKeys[0]);
            if (_finished) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"{EK} after the return ENDED the turn: turn 4 -> 5 exactly, a whole turn (8.0), the 1.0 left not spent first; the route walked on " +
                      "with turn 5's movement: [3,2], [3,3], [4,4] for 3.0, 5.0 left",
                      _boot.Turn == 5 && _boot.RemainingTenths == 50 && _boot.MarkerCell == Destination && !_boot.HasOrder && _enc.RequestsRaised == 5 &&
                      _enc.ResultsApplied == 5 && _boot.LastMove.StartsWith("Turn 5 (", StringComparison.Ordinal) && !_boot.LastMove.Contains("goes on"),
                      $"on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left; {Counts()}; {_boot.LastMove}");
                _report.results.Add(_enc.LastResult.ToString());
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline($"rpg-encounter-0005 turn-based at [2,1] with 1.0 left; Esc; {EK} ended turn 4 (the 1.0 not spent) and turn 5 walked the route to [4,4] (5.0 left)");

            // 10. Leg F (round 19): the keys, no encounter open, no order. Space (reserved) pressed and held: read by nothing. Enter held
            // down: ONE end of turn. Each other end-turn key: one. All of them in the same frame: one.
            _step = "keys";
            foreach (var key in BrickChunkBootstrap.ReservedKeys)
            {
                string before = KeyState();
                yield return PressKey(key);
                if (_finished) yield break;
                yield return HoldKeys(new[] { key }, KeyHoldFrames);
                if (_finished) yield break;
                var k = key;
                if (!Guard(() =>
                {
                    Check($"{k} (reserved) pressed, then held {KeyHoldFrames} frames, on the map: read by nothing: no turn, no step, no movement, no order, the HUD's last line kept",
                          KeyState() == before, $"before {before}; after {KeyState()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            // Round 21: without the resume route, the resume key is read by nothing here either.
            foreach (var key in BrickChunkBootstrap.ResumeKeys)
            {
                string before = KeyState();
                yield return PressKey(key);
                if (_finished) yield break;
                yield return HoldKeys(new[] { key }, KeyHoldFrames);
                if (_finished) yield break;
                var k = key;
                if (!Guard(() =>
                {
                    Check($"{k} (the resume key) pressed, then held {KeyHoldFrames} frames, on the map, without {BrickChunkBootstrap.EncounterResumeArg}: read by nothing: no turn, no step, no order, the HUD's last line kept",
                          KeyState() == before, $"before {before}; after {KeyState()}");
                    return true;
                }, ExitCheckFailed)) yield break;
            }
            yield return EndsOneTurn($"{EK} held down {KeyHoldFrames} frames", new[] { BrickChunkBootstrap.EndTurnKeys[0] }, KeyHoldFrames);
            if (_finished) yield break;
            foreach (var key in BrickChunkBootstrap.EndTurnKeys.Skip(1))
            {
                yield return EndsOneTurn($"{key} pressed", new[] { key }, 2);
                if (_finished) yield break;
            }
            if (BrickChunkBootstrap.EndTurnKeys.Length > 1)
            {
                yield return EndsOneTurn("every end-turn key down in the same frame", BrickChunkBootstrap.EndTurnKeys, 2);
                if (_finished) yield break;
            }
            Timeline($"keys: Space pressed and held changed nothing; {EK} held, the keypad's Enter, and both together each ended exactly one turn");

            Finish(ExitPass, "");
        }

        /// Round 19: the keys go down together for some frames and are let go: exactly one new turn (a whole one: no order here), the
        /// unit where it was.
        private IEnumerator EndsOneTurn(string how, Key[] keys, int frames)
        {
            int turn = _boot.Turn;
            var at = _boot.MarkerCell;
            int raised = _enc.RequestsRaised, issued = _boot.OrdersIssued;
            yield return HoldKeys(keys, frames);
            if (_finished) yield break;
            Guard(() =>
            {
                int allowance = BrickScaleLadder.TurnAllowanceTenths(_boot.TurnTier);
                Check($"{how}: exactly ONE end of turn (turn {turn} -> {turn + 1}), a whole turn's movement, the unit where it was, nothing raised",
                      _boot.Turn == turn + 1 && _boot.RemainingTenths == allowance && _boot.MarkerCell == at && !_boot.HasOrder &&
                      _enc.RequestsRaised == raised && _boot.OrdersIssued == issued &&
                      _boot.LastMove.StartsWith($"Turn {turn + 1} (", StringComparison.Ordinal),
                      $"turn {turn} -> {_boot.Turn}; {Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed);
        }

        /// Round 19: everything a key could change, in one line (the unit, its turn and movement, its order, the HUD's last line, the
        /// slice's counters, the mode).
        private string KeyState() => $"{MapState()} | {_boot.LastMove}";

        /// Round 21: KeyState without the HUD's last line (a refused command writes one; the map must not change).
        private string MapState() =>
            $"{_boot.MarkerCell} turn {_boot.Turn} left {_boot.RemainingTenths} spent {_boot.SpentTenths} steps {_boot.Steps} order " +
            $"[{string.Join(" > ", _boot.OrderPath)}] issued {_boot.OrdersIssued} cancelled {_boot.OrdersCancelled} mode {_boot.Mode} " +
            $"requests {_enc.RequestsRaised} checked {_enc.StepsChecked} held {_enc.CommandsHeld} applied {_enc.ResultsApplied} " +
            $"refused {_enc.ResultsRefused}";

        /// Round 19 (D7): the walker's own hold, called directly (no input, no director): with the encounter open, every mutating entry
        /// point refuses with Held, touches nothing (no step asked of the gate, no request, no order counted) and the walker stays as
        /// its request froze it.
        private bool CheckWalkerHeld()
        {
            var w = _enc.Walker;
            var open = _enc.Open;
            int asked = _enc.StepsChecked, raised = _enc.RequestsRaised, issued = w.OrdersIssued, cancelled = w.OrdersCancelled, arrived = w.OrdersArrived;
            var next = open.Resume.OrderPath.Count >= 2 ? open.Resume.OrderPath[1] : w.Position;
            var calls = new List<KeyValuePair<string, WalkRefusal>>
            {
                new KeyValuePair<string, WalkRefusal>("TryStep", w.TryStep(next).Refusal),
                new KeyValuePair<string, WalkRefusal>("TryMove", w.TryMove(Destination).Refusal),
                new KeyValuePair<string, WalkRefusal>("EndTurn()", w.EndTurn()),
                new KeyValuePair<string, WalkRefusal>("EndTurn(1)", w.EndTurn(1)),
                new KeyValuePair<string, WalkRefusal>("Issue", w.Issue(Destination).Refusal),
                new KeyValuePair<string, WalkRefusal>("ContinueOrder", w.ContinueOrder().Refusal),
                new KeyValuePair<string, WalkRefusal>("AdvanceTurn", w.AdvanceTurn(0).Refusal),
                new KeyValuePair<string, WalkRefusal>("WalkOn", w.WalkOn(0).Refusal),
                new KeyValuePair<string, WalkRefusal>("ResumeOrder", w.ResumeOrder().Refusal),
                new KeyValuePair<string, WalkRefusal>("CancelOrder", w.CancelOrder() ? null : w.LastRefusal),
            };
            Check("D7: every walker mutator called directly while the encounter is open refused with Held and changed nothing " +
                  "(the walker as frozen; no step asked of the gate; no request; no order issued, cancelled or arrived)",
                  calls.All(c => c.Value != null && c.Value.Code == WalkRefusalCode.Held) && open.Resume.Matches(w) && _enc.Open == open &&
                  _enc.StepsChecked == asked && _enc.RequestsRaised == raised && w.OrdersIssued == issued && w.OrdersCancelled == cancelled &&
                  w.OrdersArrived == arrived,
                  string.Join("; ", calls.Select(c => c.Key + ": " + (c.Value != null ? c.Value.Code.ToString() : "ACCEPTED"))));
            return true;
        }

        // ------------------------------------------------------------------ checks

        private bool CheckSetup()
        {
            _step = "setup";
            Check("the encounter slice is on (launched with " + BrickChunkBootstrap.EncounterSliceArg + ")", _boot.EncounterSliceOn,
                  _boot.EncounterSliceOn ? "on" : "off: launch with " + BrickChunkBootstrap.EncounterSliceArg);
            if (!_boot.EncounterSliceOn) return false;
            _report.variant = _boot.ResumeRouteOn ? $"resume route ({BrickChunkBootstrap.EncounterResumeArg})" : "default slice";
            if (_boot.ResumeRouteOn) return CheckResumeRouteSetup();
            var actor = _enc.Actors.Count == 1 ? _enc.Actors[0] : null;
            Check("two actors with distinct ids: the unit rpg.unit.1 and the wanderer rpg.npc.1",
                  _enc.Unit == BrickChunkBootstrap.UnitActorId && actor != null && actor.Id == BrickChunkBootstrap.WandererId && actor.Id != _enc.Unit &&
                  actor.Cell == BrickChunkBootstrap.WandererCell, $"unit {_enc.Unit}; actors {string.Join(", ", _enc.Actors.Select(a => a.ToString()))}");
            Check("the wanderer's pillar stands on its cell, drawn", _boot.WandererMarker != null && _boot.WandererMarker.enabled &&
                  Near(_boot.WandererMarker.transform.position, _boot.ActorPoint(BrickChunkBootstrap.WandererCell)),
                  _boot.WandererMarker != null ? V(_boot.WandererMarker.transform.position) : "no pillar");
            Check("the banner is up, naming the wanderer; nothing raised; the wanderer armed (out of contact with the start)",
                  _boot.EncounterBannerText != null && _boot.EncounterBannerText.gameObject.activeInHierarchy &&
                  _boot.EncounterBannerText.text.Contains("wanderer (rpg.npc.1) on [3,1] f3") && _enc.RequestsRaised == 0 &&
                  _enc.IsArmed(BrickChunkBootstrap.WandererId), _boot.EncounterBannerText != null ? Shown(_boot.EncounterBannerText.text) : "no banner");
            Check("the unit on [1,0] f2, selected, turn 1 with 8.0", _boot.MarkerCell == BrickChunkBootstrap.MarkerStart && _boot.UnitSelected &&
                  _boot.Turn == 1 && _boot.RemainingTenths == 80, $"{_boot.MarkerCell}, selected {_boot.UnitSelected}, turn {_boot.Turn}");
            _report.port = _enc.Port.Name;
            return true;
        }

        /// Round 21: the resume route's setup: the second actor, its pillar, both in the banner, the key named once and listed.
        private bool CheckResumeRouteSetup()
        {
            var wanderer = _enc.Actors.FirstOrDefault(a => a.Id == BrickChunkBootstrap.WandererId);
            var second = _enc.Actors.FirstOrDefault(a => a.Id == BrickSliceActors.SecondId);
            Check("the resume route: three distinct ids: the unit rpg.unit.1, the wanderer rpg.npc.1 on [3,1] f3, the second wanderer rpg.npc.2 on [4,2] f3",
                  _enc.Unit == BrickChunkBootstrap.UnitActorId && _enc.Actors.Count == 2 && wanderer != null && wanderer.Cell == BrickChunkBootstrap.WandererCell &&
                  second != null && second.Cell == BrickSliceActors.SecondCell && second.Name == BrickSliceActors.SecondName,
                  $"unit {_enc.Unit}; actors {string.Join(", ", _enc.Actors.Select(a => a.ToString()))}");
            Check("both pillars stand on their cells, drawn: the wanderer's (gold) and the second wanderer's (sky blue)",
                  _boot.WandererMarker != null && _boot.WandererMarker.enabled &&
                  Near(_boot.WandererMarker.transform.position, _boot.ActorPoint(BrickChunkBootstrap.WandererCell)) &&
                  _boot.SecondActorMarker != null && _boot.SecondActorMarker.enabled &&
                  Near(_boot.SecondActorMarker.transform.position, _boot.ActorPoint(BrickSliceActors.SecondCell)),
                  (_boot.WandererMarker != null ? V(_boot.WandererMarker.transform.position) : "no wanderer pillar") + "; " +
                  (_boot.SecondActorMarker != null ? V(_boot.SecondActorMarker.transform.position) : "no second pillar"));
            string banner = _boot.EncounterBannerText != null ? _boot.EncounterBannerText.text : "";
            Check("the banner names both actors; nothing raised; both armed (out of contact with the start)",
                  banner.Contains("wanderer (rpg.npc.1) on [3,1] f3") && banner.Contains("second wanderer (rpg.npc.2) on [4,2] f3") &&
                  _enc.RequestsRaised == 0 && _enc.IsArmed(BrickChunkBootstrap.WandererId) && _enc.IsArmed(BrickSliceActors.SecondId), Shown(banner));
            var keys = BrickChunkBootstrap.ResumeKeys;
            Check($"the resume key is named once: the key read ({string.Join(", ", keys)}) is BrickControls.ResumeKey ({GK}), and it is neither {EK} nor the reserved key",
                  keys.Length == 1 && keys[0].ToString() == GK && !BrickChunkBootstrap.EndTurnKeys.Contains(keys[0]) &&
                  !BrickChunkBootstrap.ReservedKeys.Contains(keys[0]), $"read {string.Join(", ", keys)}; named {GK}");
            string status = _boot.StatusText != null ? _boot.StatusText.text : "";
            Check($"the status panel lists it: \"{GK}: resume the kept order with the movement left this turn.\"",
                  status.Contains($"{GK}: resume the kept order with the movement left this turn."), Shown(status));
            Check("the unit on [1,0] f2, selected, turn 1 with 8.0, turn-based", _boot.MarkerCell == BrickChunkBootstrap.MarkerStart && _boot.UnitSelected &&
                  _boot.Turn == 1 && _boot.RemainingTenths == 80 && _boot.Mode == MoveMode.TurnBased,
                  $"{_boot.MarkerCell}, selected {_boot.UnitSelected}, turn {_boot.Turn}, mode {_boot.Mode}");
            _report.port = _enc.Port.Name;
            return true;
        }

        /// Round 21: the resume route's leg (R1-R9 in the class comment), through real input: a click, Esc, G and Enter on the virtual
        /// devices, exactly as a player's mouse and keyboard would. Each step's checks are the proof that the route works: one request per
        /// contact with the right ids and cells, the movement before and after each withdrawal, the same route across it, the resume
        /// through the director (its refusals are the director's; the order count never moves: no reissue), and the hold.
        private IEnumerator RunResumeRoute()
        {
            Key g = BrickChunkBootstrap.ResumeKeys[0];

            // R1. G with no order.
            _step = "resume-route-no-order";
            string before = MapState();
            yield return PressKey(g);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var refusal = _enc.LastCommandRefusal;
                Check($"{GK} with no order: refused by the director (NoOrder, its last command refusal; not a hold): no new turn, nothing walked or raised",
                      refusal != null && refusal.Code == WalkRefusalCode.NoOrder && MapState() == before &&
                      _boot.LastMove.StartsWith($"Resume ({GK}) refused: no order to resume", StringComparison.Ordinal),
                      $"last command refusal {(refusal != null ? refusal.ToString() : "none")}; before {before}; after {MapState()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline($"{GK} with no order: refused by the director (NoOrder); nothing changed");

            // R2. The first contact, by a click on [4,4] f3 (the default slice's first leg exactly).
            _step = "resume-route-first-contact";
            yield return ClickAt(Destination);
            if (_finished) yield break;
            if (!Guard(CheckFirstContact, ExitCheckFailed)) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            if (!Guard(CheckBannerClear, ExitCheckFailed)) yield break;
            var first = _enc.Open;
            var frozen = first.Resume;
            int issued = _boot.OrdersIssued;

            // R3. G while it is open.
            _step = "resume-route-held";
            int held = _enc.CommandsHeld, asked = _enc.StepsChecked;
            yield return PressKey(g);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var refusal = _enc.LastCommandRefusal;
                Check($"{GK} while rpg-encounter-0001 is open: refused Held by the director (counted as held, its last command refusal), nothing changed",
                      _enc.CommandsHeld == held + 1 && refusal != null && refusal.Code == WalkRefusalCode.Held && frozen.Matches(_enc.Walker) &&
                      _enc.Open == first && _enc.RequestsRaised == 1 && _enc.StepsChecked == asked &&
                      _boot.LastMove.StartsWith($"Held ({GK}): rpg-encounter-0001 is open.", StringComparison.Ordinal),
                      $"{Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;

            // R4. Esc withdraws: the map exactly as frozen.
            _step = "resume-route-withdraw";
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("Esc withdrew from rpg-encounter-0001: one result; the map exactly as frozen: [2,1] f3, turn 1, 5.0 left, the same route [2,1] > [3,2] > [3,3] > [4,4]",
                      _enc.ResultsApplied == 1 && _enc.Open == null && _enc.LastReturn != null && _enc.LastReturn.SameAs(frozen) && frozen.Matches(_enc.Walker) &&
                      _boot.MarkerCell == ContactCell && _boot.Turn == 1 && _boot.RemainingTenths == 50 &&
                      _boot.OrderPath.SequenceEqual(RouteLeftAtContact) && _boot.OrderPath.SequenceEqual(frozen.OrderPath),
                      $"{(_enc.LastReturn != null ? _enc.LastReturn.ToString() : "no return")} vs frozen {frozen}; {Counts()}");
                Check($"the HUD names the resume key: \"{GK} resumes the kept order with the 5.0 left this turn; {EK} ends the turn instead\"",
                      _boot.LastMove.Contains($"{GK} resumes the kept order with the 5.0 left this turn; {EK} ends the turn instead (the 5.0 is not spent)."),
                      _boot.LastMove);
                if (_enc.LastResult != null) _report.results.Add(_enc.LastResult.ToString());
                return true;
            }, ExitCheckFailed)) yield break;
            Timeline("click [4,4]: rpg-encounter-0001 (the wanderer) on [2,1] with 5.0 left; G held; Esc: back on the map as frozen, the route kept");

            // R5. G: the resume, through the director, into the second contact.
            _step = "resume-route-second-contact";
            int asked2 = _enc.StepsChecked, raised2 = _enc.RequestsRaised;
            yield return PressKey(g);
            if (_finished) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var open = _enc.Open;
                var walked = _boot.LastOrderStep != null ? _boot.LastOrderStep.Walked.ToArray() : new WalkCell[0];
                Check($"{GK} resumed the kept order through the director in the SAME turn: walked [2,1] f3 > [3,2] f3 (one step, 1.0); no new order (orders issued stays {issued})",
                      _boot.Turn == 1 && walked.SequenceEqual(new[] { ContactCell, SecondContact }) && _boot.OrdersIssued == issued &&
                      _boot.LastMove.StartsWith($"Resumed the order ({GK}) in turn 1: walked 1 step for 1.0", StringComparison.Ordinal),
                      $"walked {string.Join(" > ", walked)}; turn {_boot.Turn}; orders issued {issued} -> {_boot.OrdersIssued}; {_boot.LastMove}");
                Check("the resumed walk met the second actor: exactly ONE new request, rpg-encounter-0002: rpg.unit.1 on [3,2] f3 met rpg.npc.2 on [4,2] f3, turn 1, turn-based, two participants",
                      open != null && _enc.RequestsRaised == raised2 + 1 && open.RequestId == "rpg-encounter-0002" &&
                      open.Initiator == BrickChunkBootstrap.UnitActorId && open.Target == BrickSliceActors.SecondId && open.InitiatorCell == SecondContact &&
                      open.TargetCell == BrickSliceActors.SecondCell && open.Turn == 1 && open.Mode == MoveMode.TurnBased && open.Participants.Count == 2,
                      open != null ? open.ToString() : Counts());
                Check("the map frozen on [3,2] f3 with 4.0 left in turn 1, the rest of the route kept ([3,2] > [3,3] > [4,4]); one committed step checked",
                      open != null && _boot.MarkerCell == SecondContact && _boot.RemainingTenths == 40 && _boot.OrderPath.SequenceEqual(RouteLeftAtSecond) &&
                      open.Resume.Matches(_enc.Walker) && _enc.StepsChecked == asked2 + 1,
                      $"on {_boot.MarkerCell}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left, order {string.Join(" > ", _boot.OrderPath)}; {Counts()}");
                string banner = _boot.EncounterBannerText != null ? _boot.EncounterBannerText.text : "";
                Check("the port was offered it and said unavailable; the banner and the HUD name rpg-encounter-0002 and the second wanderer",
                      _enc.OpenHandoff != null && _enc.OpenHandoff.Status == EncounterHandoffStatus.Unavailable &&
                      banner.Contains("ENCOUNTER rpg-encounter-0002") && banner.Contains("second wanderer (rpg.npc.2)") &&
                      _boot.LastMove.Contains("rpg-encounter-0002: met the second wanderer"),
                      Shown(banner) + " || " + _boot.LastMove);
                Check("the wanderer was not met again (the unit is still in its contact: disarmed, one closed encounter); the second actor is now disarmed",
                      !_enc.IsArmed(BrickChunkBootstrap.WandererId) && _enc.TimesMet(BrickChunkBootstrap.WandererId) == 1 && !_enc.IsArmed(BrickSliceActors.SecondId),
                      $"wanderer armed {_enc.IsArmed(BrickChunkBootstrap.WandererId)}, met {_enc.TimesMet(BrickChunkBootstrap.WandererId)}; second armed {_enc.IsArmed(BrickSliceActors.SecondId)}");
                if (open != null) _report.requests.Add(open + " :: " + open.Resume);
                return true;
            }, ExitCheckFailed)) yield break;
            if (!Guard(CheckBannerClear, ExitCheckFailed)) yield break;
            var second = _enc.Open;
            var frozen2 = second.Resume;
            Timeline($"{GK}: resumed through the director in turn 1: [2,1] > [3,2], met the second wanderer: rpg-encounter-0002, raised once, 4.0 left, no new order");

            // R6. G while rpg-encounter-0002 is open.
            _step = "resume-route-held-again";
            int heldAgain = _enc.CommandsHeld, askedAgain = _enc.StepsChecked;
            yield return PressKey(g);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var refusal = _enc.LastCommandRefusal;
                Check($"{GK} while rpg-encounter-0002 is open: refused Held by the director, nothing changed",
                      _enc.CommandsHeld == heldAgain + 1 && refusal != null && refusal.Code == WalkRefusalCode.Held && frozen2.Matches(_enc.Walker) &&
                      _enc.Open == second && _enc.RequestsRaised == 2 && _enc.StepsChecked == askedAgain &&
                      _boot.LastMove.StartsWith($"Held ({GK}): rpg-encounter-0002 is open.", StringComparison.Ordinal),
                      $"{Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;

            // R7. Esc withdraws again.
            _step = "resume-route-withdraw-again";
            yield return PressKey(Key.Escape);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check("Esc withdrew from rpg-encounter-0002: back on [3,2] f3, turn 1, 4.0 left, the same route [3,2] > [3,3] > [4,4]",
                      _enc.ResultsApplied == 2 && _enc.Open == null && _enc.LastReturn != null && _enc.LastReturn.SameAs(frozen2) && frozen2.Matches(_enc.Walker) &&
                      _boot.MarkerCell == SecondContact && _boot.Turn == 1 && _boot.RemainingTenths == 40 && _boot.OrderPath.SequenceEqual(RouteLeftAtSecond),
                      $"{(_enc.LastReturn != null ? _enc.LastReturn.ToString() : "no return")} vs frozen {frozen2}; {Counts()}");
                if (_enc.LastResult != null) _report.results.Add(_enc.LastResult.ToString());
                return true;
            }, ExitCheckFailed)) yield break;

            // R8. G walks the rest.
            _step = "resume-route-arrive";
            int raised3 = _enc.RequestsRaised;
            yield return PressKey(g);
            if (_finished) yield break;
            yield return WaitWalk();
            if (_finished) yield break;
            if (!Guard(() =>
            {
                Check($"{GK} walked the rest in the SAME turn: [3,3] f3, [4,4] f3, arrived with 2.0 left; nothing more raised (both actors re-armed once out of contact); still no new order",
                      _boot.MarkerCell == Destination && _boot.Turn == 1 && _boot.RemainingTenths == 20 && !_boot.HasOrder && _enc.RequestsRaised == raised3 &&
                      _boot.OrdersIssued == issued && _enc.IsArmed(BrickChunkBootstrap.WandererId) && _enc.IsArmed(BrickSliceActors.SecondId) &&
                      _boot.LastMove.StartsWith($"Resumed the order ({GK}) in turn 1: walked 2 steps for 2.0, arrived on [4,4] f3.", StringComparison.Ordinal),
                      $"on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left; orders issued {_boot.OrdersIssued}; {Counts()}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;

            // R9. G with nothing left; Enter still ends exactly one turn.
            _step = "resume-route-nothing-left";
            string beforeLast = MapState();
            yield return PressKey(g);
            if (_finished) yield break;
            if (!Guard(() =>
            {
                var refusal = _enc.LastCommandRefusal;
                Check($"{GK} with nothing left to resume: refused by the director (NoOrder), nothing changed",
                      refusal != null && refusal.Code == WalkRefusalCode.NoOrder && MapState() == beforeLast &&
                      _boot.LastMove.StartsWith($"Resume ({GK}) refused: no order to resume", StringComparison.Ordinal),
                      $"last command refusal {(refusal != null ? refusal.ToString() : "none")}; {_boot.LastMove}");
                return true;
            }, ExitCheckFailed)) yield break;
            yield return EndsOneTurn($"{EK} with the resume route on", new[] { BrickChunkBootstrap.EndTurnKeys[0] }, 2);
            if (_finished) yield break;
            Timeline($"{GK} held on rpg-encounter-0002; Esc; {GK} walked [3,3] > [4,4] in turn 1 (2.0 left), nothing more raised; {GK} with no order refused; {EK} ended one turn");

            Finish(ExitPass, "");
        }

        private bool CheckFirstContact()
        {
            var open = _enc.Open;
            Check("the click's walk stopped on [2,1] f3, in contact: ONE request, both ids, the cells, turn 1, turn-based",
                  open != null && _enc.RequestsRaised == 1 && open.RequestId == "rpg-encounter-0001" && open.Initiator == BrickChunkBootstrap.UnitActorId &&
                  open.Target == BrickChunkBootstrap.WandererId && open.Participants.Count == 2 && open.InitiatorCell == ContactCell &&
                  open.TargetCell == BrickChunkBootstrap.WandererCell && open.Turn == 1 && open.Mode == MoveMode.TurnBased,
                  open != null ? open.ToString() : Counts());
            Check("the map frozen on [2,1] f3 with 5.0 left and the rest of the order kept", _boot.MarkerCell == ContactCell && _boot.RemainingTenths == 50 &&
                  _boot.OrderPath.SequenceEqual(RouteLeftAtContact) && open != null && open.Resume.Matches(_enc.Walker),
                  $"on {_boot.MarkerCell}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left, order {string.Join(" > ", _boot.OrderPath)}");
            Check("two committed steps were checked, no more", _enc.StepsChecked == 2, Counts());
            Check("the port was offered it and said unavailable, naming what is missing", _enc.OpenHandoff != null &&
                  _enc.OpenHandoff.Status == EncounterHandoffStatus.Unavailable && _enc.OpenHandoff.Detail == UnavailableEncounterPort.MissingCapability,
                  _enc.OpenHandoff != null ? _enc.OpenHandoff.ToString() : "not offered");
            string banner = _boot.EncounterBannerText.text;
            Check("the banner shows the open encounter, the unavailable boundary and the way out", banner.Contains("ENCOUNTER rpg-encounter-0001") &&
                  banner.Contains("UNAVAILABLE") && banner.Contains("withdraw") &&
                  _boot.EncounterBannerPanel.GetComponent<Image>().color == BrickChunkBootstrap.EncounterOpenPanelColor, Shown(banner));
            Check("the HUD's last move names the request", _boot.LastMove.Contains("rpg-encounter-0001: met the wanderer"), _boot.LastMove);
            if (open != null) _report.requests.Add(open + " :: " + open.Resume);
            Timeline("click [4,4] f3: walked [1,0] > [2,0] > [2,1], met the wanderer: rpg-encounter-0001, port unavailable");
            return true;
        }

        /// An encounter just raised by a click: its id, mode, where the unit stands, the turn, the movement left and the route kept.
        private bool CheckOpen(string id, MoveMode mode, WalkCell at, int turn, int left, WalkCell[] route)
        {
            var open = _enc.Open;
            Check($"{id}: raised once, entered {EncounterResume.ModeName(mode)}, on {at} in turn {turn} with {BrickTerrainCosts.Format(left)} left, the route kept",
                  open != null && open.RequestId == id && _enc.RequestsRaised == open.Sequence && open.Mode == mode && open.InitiatorCell == at &&
                  _boot.MarkerCell == at && _boot.Turn == turn && _boot.RemainingTenths == left && _boot.OrderPath.SequenceEqual(route) &&
                  open.Resume.Matches(_enc.Walker) && open.Participants.Count == 2,
                  open != null ? open + " :: " + open.Resume : Counts());
            if (open != null) _report.requests.Add(open + " :: " + open.Resume);
            return true;
        }

        /// Live mode held while an encounter is open, for at least HoldSeconds: no new turn, no same-turn walk, nothing moved.
        private IEnumerator CheckHeldLive(string step, EncounterRequest open)
        {
            _step = step;
            int turns = _boot.LiveTurns, resumes = _boot.LiveResumes;
            bool would = BrickLive.ShouldAdvance(_boot.Mode, _boot.HasOrder, _boot.MarkerAnimating, _boot.LiveStalled);
            yield return Hold();
            if (_finished) yield break;
            Guard(() =>
            {
                Check($"live mode held while {open.RequestId} is open (live mode alone would move on: ShouldAdvance was true)",
                      _boot.Mode == MoveMode.Live && would && _boot.LiveTurns == turns && _boot.LiveResumes == resumes && open.Resume.Matches(_enc.Walker) &&
                      _enc.Open == open, $"ShouldAdvance {would}; live turns {turns} -> {_boot.LiveTurns}; resumes {resumes} -> {_boot.LiveResumes}; {Counts()}");
                return true;
            }, ExitCheckFailed);
        }

        private IEnumerator WaitArrive(WalkCell cell)
        {
            float until = Time.realtimeSinceStartup + 10f;
            while ((_boot.MarkerCell != cell || _boot.MarkerAnimating) && Time.realtimeSinceStartup < until && !_finished) yield return null;
        }

        /// Round 18 review: the open banner clear of the info panels and the H hint. Pixels exist only with a graphics device; without one
        /// the layout is recorded, not judged.
        private bool CheckBannerClear()
        {
            var banner = _boot.EncounterBannerScreenRect();
            var others = new List<Rect>(_boot.HudPanelScreenRects()) { _boot.HudHintScreenRect() };
            bool clear = others.All(r => !r.Overlaps(banner));
            string detail = $"banner {banner}; panels {string.Join(", ", others.Select(r => r.ToString()))}; screen {_cam.pixelWidth}x{_cam.pixelHeight}";
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                Check("the open encounter banner overlaps neither info panel nor the H hint", clear && banner.width > 0f && banner.height > 0f, detail);
            else _report.observations.Add((clear ? "clear: " : "OVERLAP (no graphics device, not judged): ") + detail);
            return true;
        }

        private IEnumerator PressEscAndRightClick()
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Escape));
            QueueMouseState(Parked, right: true);
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            QueueMouseState(Parked);
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
        }

        // ------------------------------------------------------------------ input

        private IEnumerator ClickAt(WalkCell target)
        {
            var aim = AimAt(target);
            if (!Guard(() => { Check($"{target} can be pointed at", aim.HasValue, Point(aim)); return true; }, ExitCheckFailed)) yield break;
            QueueMouse(aim.Value);
            yield return null;
            yield return null;
            QueueMouse(aim.Value, leftDown: true);
            yield return null;
            yield return null;
            QueueMouse(aim.Value);
            yield return null;
            yield return null;
        }

        private IEnumerator WaitWalk()
        {
            float until = Time.realtimeSinceStartup + 5f;
            while (_boot.MarkerAnimating && Time.realtimeSinceStartup < until && !_finished) yield return null;
        }

        /// At least HoldFrames frames and HoldSeconds real seconds, the pointer parked.
        private IEnumerator Hold()
        {
            QueueMouse(Parked);
            float until = Time.realtimeSinceStartup + HoldSeconds;
            for (int i = 0; (i < HoldFrames || Time.realtimeSinceStartup < until) && !_finished; i++) yield return null;
        }

        private void QueueMouse(Vector2 position, bool leftDown = false) => QueueMouseState(position, left: leftDown);

        private void QueueMouseState(Vector2 position, bool left = false, float scrollY = 0f, bool right = false)
        {
            _mouse.MakeCurrent();
            var state = new MouseState { position = position, scroll = new Vector2(0f, scrollY) };
            if (left) state = state.WithButton(MouseButton.Left);
            if (right) state = state.WithButton(MouseButton.Right);
            InputSystem.QueueStateEvent(_mouse, state);
            if (_manualPump) _pumpPending = true;
        }

        /// Round 19: keys held down together for a number of frames, then let go (a hold, not a tap).
        private IEnumerator HoldKeys(Key[] keys, int frames)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            if (_manualPump) _pumpPending = true;
            for (int i = 0; i < frames && !_finished; i++) yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
        }

        private IEnumerator PressKey(Key key)
        {
            _keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            if (_manualPump) _pumpPending = true;
            yield return null;
            yield return null;
        }

        /// A point on the target cell's floor that the camera sees and that the demo's picking resolves to that cell (the round-8
        /// self-test's rule: the four cube tops of its footprint, then points near its centre). Null if none.
        private Vector2? AimAt(WalkCell target)
        {
            var origin = BrickChunkLayout.OriginOf(target.Column);
            var centre = BrickChunkBootstrap.CellCentreWorld(target);
            var candidates = new List<Vector3>
            {
                new Vector3(origin.X + 1.5f, target.Floor, origin.Z + 0.5f),
                new Vector3(origin.X + 0.5f, target.Floor, origin.Z + 0.5f),
                new Vector3(origin.X + 1.5f, target.Floor, origin.Z + 1.5f),
                new Vector3(origin.X + 0.5f, target.Floor, origin.Z + 1.5f),
                new Vector3(centre.x + 0.3f, target.Floor, centre.z - 0.3f),
                new Vector3(centre.x - 0.3f, target.Floor, centre.z - 0.3f),
            };
            foreach (var world in candidates)
            {
                var sp = _cam.WorldToScreenPoint(world * _boot.CellSize);
                if (sp.z <= 0f) continue;
                var screen = new Vector2(sp.x, sp.y);
                var ray = _cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
                var cell = BrickWalkPicking.Pick(_boot.Grid, ray.origin.x / _boot.CellSize, ray.origin.y / _boot.CellSize, ray.origin.z / _boot.CellSize,
                                                 ray.direction.x, ray.direction.y, ray.direction.z, _boot.CutawayLayer, out _, out _);
                if (cell.HasValue && cell.Value == target) return screen;
            }
            return null;
        }

        // ------------------------------------------------------------------ plumbing

        private string Counts() =>
            $"requests {_enc.RequestsRaised}, steps checked {_enc.StepsChecked}, held {_enc.CommandsHeld}, applied {_enc.ResultsApplied}, " +
            $"refused {_enc.ResultsRefused}; unit on {_boot.MarkerCell}, turn {_boot.Turn}, {BrickTerrainCosts.Format(_boot.RemainingTenths)} left";

        private void Timeline(string line)
        {
            _report.timeline.Add($"[frame {_frames}] {line}");
            Log("TIMELINE " + line);
        }

        private void Check(string name, bool pass, string detail)
        {
            _report.checks.Add(new CheckRecord { step = _step, name = name, pass = pass, detail = detail ?? "" });
            if (pass) _report.checksPassed++;
            else
            {
                _report.checksFailed++;
                _stepFailed = true;
            }
            Log($"CHECK {(pass ? "PASS" : "FAIL")} [{_step}] {name} :: {detail}");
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
            if (_pickingTarget != null && _cam != null && _cam.targetTexture == _pickingTarget) _cam.targetTexture = null;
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
            Log($"RESULT {_report.result} exitCode={exitCode} checks={_report.checksPassed}/{_report.checks.Count} reason={_report.failureReason}");
            Application.Quit(exitCode);
        }

        private static void Log(string message) => Debug.Log(LogPrefix + message);
        private static bool Near(Vector3 a, Vector3 b) => (a - b).magnitude < 1e-4f;
        private static string V(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:0.000}, {1:0.000}, {2:0.000})", v.x, v.y, v.z);
        private static string Name(WalkCell? cell) => cell.HasValue ? cell.Value.ToString() : "no cell";
        private static string Point(Vector2? p) => p.HasValue ? string.Format(CultureInfo.InvariantCulture, "screen ({0:0.0}, {1:0.0})", p.Value.x, p.Value.y) : "no visible point";

        private static string Shown(string text)
        {
            text = text ?? "";
            if (text.Length > 600) text = text.Substring(0, 600);
            return text.Replace("\n", " | ");
        }
    }
}
